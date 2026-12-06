using System.Diagnostics;

namespace FileCompare.Core;

/// <summary>
/// Confronto di due cartelle: A (riferimento, es. il backup pulito) e B (da verificare, es. il sistema ripristinato).
/// Non modifica mai nulla: legge soltanto.
/// </summary>
public static class CompareEngine
{
    private const int MaxLoggedLines = 200;

    public static CompareResult Run(string rootA, string rootB, CompareOptions options, CompareLogger? log,
        CompareProgress? progress, CancellationToken ct)
    {
        progress ??= new CompareProgress();
        var started = DateTime.Now;
        var sw = Stopwatch.StartNew();
        rootA = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootA));
        rootB = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootB));
        var filter = new PathFilter(options.Excludes);

        log?.Info(L.F("{0} v{1} — confronto avviato da {2} su {3}", AppInfo.Name, AppInfo.Version, Environment.UserName, Environment.MachineName));
        log?.Info(L.F("A (riferimento): {0}", rootA));
        log?.Info(L.F("B (da verificare): {0}", rootB));
        log?.Info(L.F("Modalità: {0}", CompareResult.Describe(options.Mode)));
        log?.Info(L.F("Tolleranza sulle date: {0} s; hash anche dei file non accoppiati: {1}; esclusioni: {2}",
            options.DateTolerance.TotalSeconds, options.HashAll ? L.T("sì") : L.T("no"),
            options.Excludes.Count == 0 ? L.T("nessuna") : string.Join(", ", options.Excludes)));

        bool cancelled = false;
        var problems = new List<string>();
        var items = new List<CompareItem>();
        long hashedBytes = 0;
        try
        {
            progress.Phase = L.T("Scansione delle cartelle");
            // Le due cartelle sono di solito su dischi diversi: si leggono insieme.
            var taskA = Task.Run(() => Scanner.Scan(rootA, n => progress.SetFiles(true, n), ct), ct);
            var taskB = Task.Run(() => Scanner.Scan(rootB, n => progress.SetFiles(false, n), ct), ct);
            var scanA = taskA.GetAwaiter().GetResult();
            var scanB = taskB.GetAwaiter().GetResult();
            problems.AddRange(scanA.Problems.Select(p => "A: " + p));
            problems.AddRange(scanB.Problems.Select(p => "B: " + p));
            log?.Info(L.F("Scansione: {0} file in A, {1} file in B ({2}).", Format.Number(scanA.Files.Count), Format.Number(scanB.Files.Count), Format.Duration(sw.Elapsed)));
            foreach (var p in problems.Take(MaxLoggedLines)) log?.Warn(p);
            if (problems.Count > MaxLoggedLines) log?.Warn(L.F("... e altri {0} problemi di scansione.", Format.Number(problems.Count - MaxLoggedLines)));

            items = Pair(scanA, scanB, filter, options);
            var toHash = options.Mode == CompareMode.Metadata ? new List<CompareItem>() : items.Where(i => NeedsHash(i, options)).ToList();
            progress.HashTotal = toHash.Count;
            progress.BytesTotal = toHash.Sum(i => BytesToRead(i.A, options) + BytesToRead(i.B, options));
            progress.Phase = options.Mode == CompareMode.Full ? L.T("Calcolo SHA-256 e CRC32") : L.T("Calcolo CRC32 di inizio e fine");
            if (toHash.Count > 0)
                log?.Info(L.F("Da leggere: {0} file, {1}.", Format.Number(toHash.Count), Format.Bytes(progress.BytesTotal)));

            int threads = Math.Clamp(options.Threads ?? Math.Min(Environment.ProcessorCount, 4), 1, 64);
            try
            {
                Parallel.ForEach(toHash, new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = ct }, item =>
                {
                    long read = 0;
                    if (item.A is { } a) item.HashA = TryHash(Path.Combine(rootA, item.Path), a, options, item, "A", ref read, ct);
                    if (item.B is { } b) item.HashB = TryHash(Path.Combine(rootB, item.Path), b, options, item, "B", ref read, ct);
                    progress.AddHashed(read);
                });
            }
            catch (OperationCanceledException) { cancelled = true; }
            hashedBytes = progress.BytesDone;
            if (!cancelled) foreach (var i in items) Classify(i, options);
        }
        catch (OperationCanceledException) { cancelled = true; }

        items.Sort((x, y) => StringComparer.OrdinalIgnoreCase.Compare(x.Path, y.Path));
        var result = new CompareResult
        {
            RootA = rootA, RootB = rootB, Options = options, Items = items, ScanProblems = problems,
            StartedAt = started, Duration = sw.Elapsed, BytesHashed = hashedBytes, Cancelled = cancelled,
        };
        if (log is not null) LogResult(result, log);
        return result;
    }

    /// <summary>Accoppia i file per percorso. Esito provvisorio; quello definitivo dopo il calcolo degli hash.</summary>
    internal static List<CompareItem> Pair(ScanResult a, ScanResult b, PathFilter filter, CompareOptions options)
    {
        var items = new List<CompareItem>(Math.Max(a.Files.Count, b.Files.Count));
        foreach (var (path, ma) in a.Files)
        {
            FileMeta? mb = b.Files.TryGetValue(path, out var x) ? x : null;
            items.Add(Make(path, ma, mb, filter, b.UnreadDirectories, "B"));
        }
        foreach (var (path, mb) in b.Files)
            if (!a.Files.ContainsKey(path)) items.Add(Make(path, null, mb, filter, a.UnreadDirectories, "A"));
        return items;
    }

    private static CompareItem Make(string path, FileMeta? a, FileMeta? b, PathFilter filter, List<string> unreadOther, string other)
    {
        if (filter.Match(path) is { } rule) return new CompareItem { Path = path, A = a, B = b, Outcome = Outcome.Excluded, ExcludedBy = rule };
        var item = new CompareItem { Path = path, A = a, B = b };
        if (a is null || b is null)
        {
            if (Scanner.UnderUnread(path, unreadOther))
            {
                item.Outcome = Outcome.Unreadable;
                item.Note = L.F("cartella non leggibile in {0}", other);
            }
            else item.Outcome = a is null ? Outcome.OnlyInB : Outcome.OnlyInA;
        }
        else item.Outcome = a.Value.Size != b.Value.Size ? Outcome.SizeDiffers : Outcome.Identical; // provvisorio
        return item;
    }

    private static bool NeedsHash(CompareItem i, CompareOptions o) => i.Outcome switch
    {
        Outcome.Excluded or Outcome.Unreadable => false,
        Outcome.Identical => true,
        _ => o.HashAll,
    };

    private static long BytesToRead(FileMeta? m, CompareOptions o)
    {
        if (m is null) return 0;
        if (o.Mode == CompareMode.Full) return m.Value.Size;
        long chunk = Hashing.SampleChunk(m.Value.Size, o.ChunkSize);
        return chunk == 0 ? m.Value.Size : 2 * chunk;
    }

    private static FileHash? TryHash(string fullPath, FileMeta meta, CompareOptions o, CompareItem item, string side, ref long read, CancellationToken ct)
    {
        try
        {
            var h = o.Mode == CompareMode.Full
                ? Hashing.Full(fullPath, null, ct)
                : Hashing.Sample(fullPath, Hashing.SampleChunk(meta.Size, o.ChunkSize), null, ct);
            read += h.BytesRead;
            return h;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            lock (item) item.Note = (item.Note is null ? "" : item.Note + "; ") + L.F("{0} non leggibile: {1}", side, ex.Message);
            return null;
        }
    }

    internal static void Classify(CompareItem i, CompareOptions o)
    {
        if (i.A is not { } a || i.B is not { } b || i.Outcome is Outcome.Excluded or Outcome.Unreadable) return;
        if (a.Size != b.Size) { i.Outcome = Outcome.SizeDiffers; return; }
        bool sameDate = (a.ModifiedUtc - b.ModifiedUtc).Duration() <= o.DateTolerance;
        if (o.Mode == CompareMode.Metadata) { i.Outcome = sameDate ? Outcome.MetadataEqual : Outcome.DateDiffers; return; }
        if (i.HashA is null || i.HashB is null) { i.Outcome = Outcome.Unreadable; return; }
        bool sameContent = i.HashA.Crc32 == i.HashB.Crc32 && i.HashA.Sha256 == i.HashB.Sha256;
        i.Outcome = !sameContent ? Outcome.ContentDiffers : sameDate ? Outcome.Identical : Outcome.SameContentDateDiffers;
    }

    private static void LogResult(CompareResult r, CompareLogger log)
    {
        int n = 0;
        foreach (var i in r.Items.Where(i => i.IsDifference).OrderBy(i => i.Outcome))
        {
            if (++n > MaxLoggedLines)
            {
                log.Info(L.F("... e altre {0} differenze (elenco completo nel report CSV).", Format.Number(r.Differences - MaxLoggedLines)));
                break;
            }
            string line = CompareResult.OutcomeLabel(i.Outcome) + ": " + i.Path + (i.Note is null ? "" : " — " + i.Note);
            if (i.Outcome is Outcome.ContentDiffers or Outcome.OnlyInB or Outcome.Unreadable) log.Warn(line); else log.Info(line);
        }
        foreach (var line in r.Summary.Split(Environment.NewLine))
            log.Write(r.Verified ? LogLevel.Info : LogLevel.Warning, line);
    }

    /// <summary>
    /// Confronto completo come lo usano GUI e riga di comando: apre la cartella di log del confronto,
    /// confronta, scrive i report CSV e HTML e ne registra l'impronta SHA-256 nel log.
    /// </summary>
    public static CompareResult RunSession(string rootA, string rootB, CompareOptions options, CompareLogger log,
        CompareProgress? progress, CancellationToken ct, bool htmlAllRows = false)
    {
        log.StartSession(SessionFolderName(DateTime.Now, rootA, rootB));
        var result = Run(rootA, rootB, options, log, progress, ct);
        if (log.LogDirectory is { } dir) ReportWriter.WriteAll(result, dir, log, htmlAllRows);
        else log.Warn(L.T("Cartella di log non disponibile: report non scritti."));
        return result;
    }

    /// <summary>Nome della cartella di log: data e ora (ordine cronologico), poi i nomi delle due cartelle.</summary>
    public static string SessionFolderName(DateTime start, string rootA, string rootB)
    {
        static string Part(string p)
        {
            string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)));
            if (name.Length == 0) name = Path.GetPathRoot(Path.GetFullPath(p))?.TrimEnd('\\', '/', ':') ?? "root";
            var clean = new string(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '_').ToArray()).Trim('_', '.');
            if (clean.Length == 0) clean = "root";
            return clean.Length > 30 ? clean[..30] : clean;
        }
        return start.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) + "_" + Part(rootA) + "_vs_" + Part(rootB);
    }
}
