namespace FileCompare.Core;

/// <summary>Come si confronta il contenuto dei file.</summary>
public enum CompareMode
{
    /// <summary>Solo dimensione e data: il contenuto non viene letto (non è una verifica).</summary>
    Metadata,
    /// <summary>Superfast: CRC32 dei primi e degli ultimi N byte, con N che cresce con la dimensione del file.</summary>
    Fast,
    /// <summary>Completa: SHA-256 e CRC32 dell'intero file.</summary>
    Full,
}

/// <summary>Esito del confronto di un percorso. L'ordine è quello di gravità usato nei report.</summary>
public enum Outcome
{
    /// <summary>Presente in A, manca in B.</summary>
    OnlyInA,
    /// <summary>Presente solo in B (file in più rispetto al riferimento: da esaminare dopo una compromissione).</summary>
    OnlyInB,
    /// <summary>Dimensione diversa.</summary>
    SizeDiffers,
    /// <summary>Stessa dimensione, contenuto diverso (hash diversi).</summary>
    ContentDiffers,
    /// <summary>Non leggibile in A o in B: non verificato.</summary>
    Unreadable,
    /// <summary>Modalità Metadata: stessa dimensione, data diversa (contenuto non letto).</summary>
    DateDiffers,
    /// <summary>Stesso contenuto, data di modifica diversa.</summary>
    SameContentDateDiffers,
    /// <summary>Modalità Metadata: stessa dimensione e data (contenuto non letto).</summary>
    MetadataEqual,
    /// <summary>Stessa dimensione, data e hash (modalità Fast: inizio e fine uguali).</summary>
    Identical,
    /// <summary>Escluso da una regola.</summary>
    Excluded,
}

/// <summary>Dati di un file letti dal file system. Date in UTC.</summary>
public readonly record struct FileMeta(long Size, DateTime ModifiedUtc, DateTime CreatedUtc, FileAttributes Attributes);

/// <summary>Hash di un file. <see cref="Sha256"/> solo nella verifica completa.</summary>
public sealed record FileHash(string Crc32, string? Sha256, long BytesRead, bool Partial, long Chunk);

public sealed class CompareItem
{
    public required string Path { get; init; }
    public FileMeta? A { get; init; }
    public FileMeta? B { get; init; }
    public Outcome Outcome { get; set; }
    public FileHash? HashA { get; set; }
    public FileHash? HashB { get; set; }
    /// <summary>Regola di esclusione (solo per <see cref="Outcome.Excluded"/>).</summary>
    public string? ExcludedBy { get; init; }
    /// <summary>Errore di lettura o altra nota da mostrare.</summary>
    public string? Note { get; set; }

    public bool IsDifference => Outcome is not (Outcome.Identical or Outcome.MetadataEqual or Outcome.Excluded);
}

public sealed class CompareOptions
{
    public CompareMode Mode { get; init; } = CompareMode.Fast;
    public IReadOnlyList<string> Excludes { get; init; } = Array.Empty<string>();
    /// <summary>
    /// Calcola gli hash anche dei file presenti da una parte sola o con dimensione diversa
    /// (utile come evidenza: es. hash dei file comparsi solo in B). Senza: solo le coppie con la stessa dimensione.
    /// </summary>
    public bool HashAll { get; init; }
    /// <summary>Differenza di data tollerata (FAT/exFAT e alcune copie arrotondano a 2 secondi).</summary>
    public TimeSpan DateTolerance { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>File letti in parallelo (null = in base ai processori, massimo 8).</summary>
    public int? Threads { get; init; }
    /// <summary>Modalità Fast: dimensione fissa dei blocchi iniziale e finale (null = automatica in base alla dimensione).</summary>
    public long? ChunkSize { get; init; }
}

public sealed class CompareProgress
{
    private long _filesA, _filesB, _hashDone, _bytesDone;
    public volatile string Phase = "";
    public long FilesA => Interlocked.Read(ref _filesA);
    public long FilesB => Interlocked.Read(ref _filesB);
    public long HashTotal { get; internal set; }
    public long BytesTotal { get; internal set; }
    public long HashDone => Interlocked.Read(ref _hashDone);
    public long BytesDone => Interlocked.Read(ref _bytesDone);
    internal void SetFiles(bool a, long n) { if (a) Interlocked.Exchange(ref _filesA, n); else Interlocked.Exchange(ref _filesB, n); }
    internal void AddHashed(long bytes) { Interlocked.Increment(ref _hashDone); Interlocked.Add(ref _bytesDone, bytes); }
}

public sealed class CompareResult
{
    public required string RootA { get; init; }
    public required string RootB { get; init; }
    public required CompareOptions Options { get; init; }
    public required IReadOnlyList<CompareItem> Items { get; init; }
    /// <summary>Problemi di scansione (cartelle non leggibili, nomi duplicati): il confronto non è completo.</summary>
    public required IReadOnlyList<string> ScanProblems { get; init; }
    public DateTime StartedAt { get; init; }
    public TimeSpan Duration { get; init; }
    public long BytesHashed { get; init; }
    public bool Cancelled { get; init; }
    public string? ReportCsv { get; set; }
    public string? ReportHtml { get; set; }

    public int Count(Outcome o) => Items.Count(i => i.Outcome == o);
    public int Differences => Items.Count(i => i.IsDifference);
    public bool Complete => !Cancelled && ScanProblems.Count == 0;
    /// <summary>Nessuna differenza, confronto completo e contenuto letto (Fast o Full).</summary>
    public bool Verified => Complete && Differences == 0 && Options.Mode != CompareMode.Metadata;

    /// <summary>Codice di uscita: 0 nessuna differenza, 1 differenze, 2 confronto incompleto o annullato.</summary>
    public int ExitCode => !Complete ? 2 : Differences > 0 ? 1 : 0;

    public string ModeDescription => Describe(Options.Mode);

    public static string Describe(CompareMode mode) => mode switch
    {
        CompareMode.Metadata => L.T("solo dimensione e data (contenuto non letto)"),
        CompareMode.Fast => L.T("superfast: CRC32 di inizio e fine file"),
        _ => L.T("completa: SHA-256 e CRC32 dell'intero file"),
    };

    public static string OutcomeLabel(Outcome o) => o switch
    {
        Outcome.OnlyInA => L.T("Solo in A (manca in B)"),
        Outcome.OnlyInB => L.T("Solo in B (in più)"),
        Outcome.SizeDiffers => L.T("Dimensione diversa"),
        Outcome.ContentDiffers => L.T("Contenuto DIVERSO"),
        Outcome.Unreadable => L.T("Non leggibile"),
        Outcome.DateDiffers => L.T("Data diversa (contenuto non letto)"),
        Outcome.SameContentDateDiffers => L.T("Contenuto uguale, data diversa"),
        Outcome.MetadataEqual => L.T("Dimensione e data uguali (contenuto non letto)"),
        Outcome.Identical => L.T("Identico"),
        _ => L.T("Escluso"),
    };

    /// <summary>Codice fisso (non tradotto) dell'esito, per CSV e filtri automatici.</summary>
    public static string OutcomeCode(Outcome o) => o switch
    {
        Outcome.OnlyInA => "ONLY_A",
        Outcome.OnlyInB => "ONLY_B",
        Outcome.SizeDiffers => "SIZE_DIFF",
        Outcome.ContentDiffers => "CONTENT_DIFF",
        Outcome.Unreadable => "UNREADABLE",
        Outcome.DateDiffers => "DATE_DIFF",
        Outcome.SameContentDateDiffers => "SAME_CONTENT_DATE_DIFF",
        Outcome.MetadataEqual => "META_EQUAL",
        Outcome.Identical => "IDENTICAL",
        _ => "EXCLUDED",
    };

    /// <summary>Esito in una riga: mai "nessuna differenza" se qualcosa non è stato confrontato.</summary>
    public string Verdict
    {
        get
        {
            if (Cancelled) return L.T("CONFRONTO ANNULLATO: risultato parziale, non usarlo come verifica.");
            string incomplete = ScanProblems.Count > 0
                ? " " + L.F("ATTENZIONE: confronto NON completo, {0} problemi di scansione (vedi log).", Format.Number(ScanProblems.Count))
                : "";
            if (Differences > 0)
                return L.F("DIFFERENZE TROVATE: {0} percorsi su {1}.", Format.Number(Differences), Format.Number(Items.Count)) + incomplete;
            string ok = Options.Mode switch
            {
                CompareMode.Metadata => L.F("NESSUNA DIFFERENZA di dimensione e data su {0} file. Il contenuto NON è stato letto.", Format.Number(Items.Count)),
                CompareMode.Fast => L.F("NESSUNA DIFFERENZA su {0} file: dimensione, data e CRC32 di inizio e fine coincidono (verifica a campione, non dell'intero contenuto).", Format.Number(Items.Count)),
                _ => L.F("NESSUNA DIFFERENZA su {0} file: dimensione, data e SHA-256 dell'intero contenuto coincidono.", Format.Number(Items.Count)),
            };
            return ok + incomplete;
        }
    }

    public string Summary
    {
        get
        {
            var parts = Enum.GetValues<Outcome>().Select(o => (o, n: Count(o))).Where(x => x.n > 0)
                .Select(x => OutcomeLabel(x.o) + ": " + Format.Number(x.n));
            return Verdict + Environment.NewLine
                + string.Join(" · ", parts) + Environment.NewLine
                + L.F("Modalità: {0}. Letti {1} in {2}.", ModeDescription, Format.Bytes(BytesHashed), Format.Duration(Duration));
        }
    }
}
