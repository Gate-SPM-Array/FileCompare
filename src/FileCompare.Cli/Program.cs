using System.Globalization;
using CompareOptions = FileCompare.Core.CompareOptions;
using FileCompare.Core;

namespace FileCompare.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        foreach (var m in L.Load(LanguageFromArgs(args))) Console.Error.WriteLine(m);
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help" or "/?")
        {
            Console.WriteLine($"{AppInfo.Name} v{AppInfo.Version}");
            Console.WriteLine(L.T("""
            FileCompare (riga di comando) — confronto di due cartelle per la verifica dopo un ripristino

            Uso:
              filecompare-cli <cartella A> <cartella B> [opzioni]

              A = riferimento (es. backup pulito), B = da verificare (es. sistema ripristinato). Non modifica mai nulla.

            Opzioni:
              --mode <modalità>      meta = solo dimensione e data (il contenuto non viene letto)
                                     fast = superfast: CRC32 dei primi e ultimi byte di ogni file (predefinita)
                                     full = completa: SHA-256 e CRC32 dell'intero file
              --chunk <dimensione>   (fast) blocco fisso letto a inizio e fine, es. 64K, 1M (predefinito: in base alla dimensione del file)
              --hash-all             calcola gli hash anche dei file presenti da una parte sola o con dimensione diversa
              --tolerance <secondi>  differenza di data tollerata (predefinita 2)
              --exclude <modello>    esclusione (ripetibile), es. --exclude "*.tmp" --exclude "Temp/"
              --threads <n>          file letti in parallelo (predefinito: processori, massimo 4)
              --log-dir <cartella>   dove creare la cartella del confronto con log e report (predefinita: logs accanto al programma)
              --html-all             nel report HTML elenca tutti i file, non solo le differenze
              --list                 stampa le differenze a schermo
              --lang <codice>        lingua dei messaggi (it, en, ... = file lang\<codice>.json)

            Codici di uscita: 0 = nessuna differenza, 1 = differenze trovate, 2 = confronto incompleto o annullato, 3 = errore di utilizzo.
            """));
            return args.Length == 0 ? 3 : 0;
        }

        Args a;
        try { a = Args.Parse(args); }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(L.F("Errore: {0}", ex.Message));
            Console.Error.WriteLine(L.T("Usa --help per l'elenco delle opzioni."));
            return 3;
        }
        foreach (var (dir, name) in new[] { (a.FolderA, "A"), (a.FolderB, "B") })
            if (!Directory.Exists(dir)) { Console.Error.WriteLine(L.F("Errore: la cartella {0} non esiste: {1}", name, dir)); return 3; }

        var options = new CompareOptions
        {
            Mode = a.Mode, ChunkSize = a.Chunk, HashAll = a.HashAll, DateTolerance = TimeSpan.FromSeconds(a.Tolerance),
            Excludes = a.Excludes, Threads = a.Threads,
        };
        using var log = CompareLogger.ForApplication(a.LogDir ?? AppPaths.LogDirectory, "CLI");
        // A schermo solo gli errori; con --list tutto il log (differenze comprese). Il log completo resta su file.
        log.EntryWritten += e => { if (a.List || e.Level == LogLevel.Error) Console.WriteLine(e.ToString()); };

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); Console.Error.WriteLine(L.T("Annullamento in corso...")); };

        var progress = new CompareProgress();
        bool interactive = !Console.IsErrorRedirected;
        using var timer = new Timer(_ =>
        {
            if (!interactive) return;
            string line = progress.HashTotal > 0
                ? L.F("{0}: {1}/{2} file, {3} di {4}", progress.Phase, Format.Number(progress.HashDone), Format.Number(progress.HashTotal),
                    Format.Bytes(progress.BytesDone), Format.Bytes(progress.BytesTotal))
                : L.F("{0}: {1} file in A, {2} in B", progress.Phase, Format.Number(progress.FilesA), Format.Number(progress.FilesB));
            int w = 0;
            try { w = Console.WindowWidth - 1; } catch { /* nessuna finestra */ }
            if (w > 0 && line.Length > w) line = line[..w];
            Console.Error.Write("\r" + (w > 0 ? line.PadRight(w) : line));
        }, null, 1000, 1000);

        CompareResult r;
        try { r = CompareEngine.RunSession(a.FolderA, a.FolderB, options, log, progress, cts.Token, a.HtmlAll); }
        catch (Exception ex)
        {
            log.System(LogLevel.Error, L.F("Errore imprevisto: {0}", ex));
            return 2;
        }
        timer.Change(Timeout.Infinite, Timeout.Infinite);
        if (interactive) Console.Error.WriteLine();

        Console.WriteLine();
        Console.WriteLine(r.Summary);
        if (r.ReportHtml is not null) Console.WriteLine(L.F("Report HTML: {0}", r.ReportHtml));
        if (r.ReportCsv is not null) Console.WriteLine(L.F("Report CSV: {0}", r.ReportCsv));
        if (log.LogFilePath is not null) Console.WriteLine(L.F("Log: {0}", log.LogFilePath));
        return r.ExitCode;
    }

    private static string? LanguageFromArgs(string[] args)
    {
        int i = Array.IndexOf(args, "--lang");
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : AppSettings.Load().Language;
    }

    internal sealed class Args
    {
        public string FolderA = "", FolderB = "";
        public CompareMode Mode = CompareMode.Fast;
        public long? Chunk;
        public bool HashAll, HtmlAll, List;
        public double Tolerance = 2;
        public List<string> Excludes = new();
        public int? Threads;
        public string? LogDir;

        public static Args Parse(string[] args)
        {
            var a = new Args();
            var positional = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(L.F("manca il valore di {0}", args[i]));
                switch (args[i])
                {
                    case "--mode":
                        a.Mode = Next().ToLowerInvariant() switch
                        {
                            "meta" or "metadata" => CompareMode.Metadata,
                            "fast" or "superfast" => CompareMode.Fast,
                            "full" => CompareMode.Full,
                            var v => throw new ArgumentException(L.F("modalità sconosciuta: {0} (meta, fast, full)", v)),
                        };
                        break;
                    case "--chunk": a.Chunk = ParseSize(Next()); break;
                    case "--hash-all": a.HashAll = true; break;
                    case "--html-all": a.HtmlAll = true; break;
                    case "--list": a.List = true; break;
                    case "--tolerance":
                        string t = Next();
                        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out a.Tolerance) || a.Tolerance < 0)
                            throw new ArgumentException(L.F("tolleranza non valida: {0}", t));
                        break;
                    case "--exclude": a.Excludes.Add(Next()); break;
                    case "--threads":
                        string n = Next();
                        if (!int.TryParse(n, out int th) || th < 1 || th > 64) throw new ArgumentException(L.F("numero di thread non valido: {0} (1-64)", n));
                        a.Threads = th;
                        break;
                    case "--log-dir": a.LogDir = Next(); break;
                    case "--lang": Next(); break;
                    default:
                        if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(L.F("opzione sconosciuta: {0}", args[i]));
                        positional.Add(args[i]);
                        break;
                }
            }
            if (positional.Count != 2) throw new ArgumentException(L.T("indicare due cartelle: A (riferimento) e B (da verificare)"));
            (a.FolderA, a.FolderB) = (positional[0], positional[1]);
            return a;
        }

        /// <summary>"65536", "64K", "1M", "2G" → byte.</summary>
        internal static long ParseSize(string s)
        {
            string v = s.Trim().ToUpperInvariant().TrimEnd('B');
            long mult = 1;
            if (v.EndsWith('K')) { mult = 1L << 10; v = v[..^1]; }
            else if (v.EndsWith('M')) { mult = 1L << 20; v = v[..^1]; }
            else if (v.EndsWith('G')) { mult = 1L << 30; v = v[..^1]; }
            if (!long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out long n) || n <= 0)
                throw new ArgumentException(L.F("dimensione non valida: {0} (es. 64K, 1M)", s));
            return n * mult;
        }
    }
}
