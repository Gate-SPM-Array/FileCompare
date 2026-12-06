using System.Globalization;
using System.Net;
using System.Text;

namespace FileCompare.Core;

/// <summary>Report del confronto: CSV completo (per Excel e filtri) e HTML leggibile (riepilogo e differenze).</summary>
public static class ReportWriter
{
    /// <summary>Oltre questo numero di righe l'HTML diventa scomodo da aprire: l'elenco completo resta nel CSV.</summary>
    public const int MaxHtmlRows = 50_000;

    /// <summary>Intestazione fissa del CSV (non tradotta: serve a chi lo elabora).</summary>
    public const string CsvHeader =
        "percorso;esito;esito_codice;dimensione_A;dimensione_B;modificato_A;modificato_B;creato_A;creato_B;" +
        "attributi_A;attributi_B;crc32_A;crc32_B;sha256_A;sha256_B;metodo;blocco_byte;note";

    public static void WriteAll(CompareResult r, string directory, CompareLogger? log, bool htmlAllRows = false)
    {
        string stamp = r.StartedAt.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        try
        {
            r.ReportCsv = WriteCsv(r, Path.Combine(directory, $"report_{stamp}.csv"));
            log?.Info(L.F("Report CSV: {0}", r.ReportCsv));
            log?.Info(L.F("SHA-256 del report CSV: {0}", Hashing.Sha256OfFile(r.ReportCsv)));
        }
        catch (Exception ex) { log?.Error(L.F("Report CSV non scritto: {0}", ex.Message)); }
        try
        {
            r.ReportHtml = WriteHtml(r, Path.Combine(directory, $"report_{stamp}.html"), htmlAllRows);
            log?.Info(L.F("Report HTML: {0}", r.ReportHtml));
            log?.Info(L.F("SHA-256 del report HTML: {0}", Hashing.Sha256OfFile(r.ReportHtml)));
        }
        catch (Exception ex) { log?.Error(L.F("Report HTML non scritto: {0}", ex.Message)); }
    }

    public static string Iso(DateTime? utc) =>
        utc is null ? "" : new DateTimeOffset(utc.Value.ToLocalTime()).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    public static string Method(FileHash? h, CompareMode mode) =>
        h is null ? (mode == CompareMode.Metadata ? "meta" : "")
        : h.Sha256 is not null ? "sha256+crc32"
        : h.Partial ? "crc32-head-tail" : "crc32";

    public static string WriteCsv(CompareResult r, string path)
    {
        // BOM: Excel riconosce l'UTF-8 (accenti e nomi non latini) solo così.
        using var w = new StreamWriter(path, false, new UTF8Encoding(true));
        w.WriteLine(CsvHeader);
        foreach (var i in r.Items)
        {
            var h = i.HashA ?? i.HashB;
            w.WriteLine(string.Join(';',
                Csv(i.Path), Csv(CompareResult.OutcomeLabel(i.Outcome)), CompareResult.OutcomeCode(i.Outcome),
                i.A?.Size.ToString(CultureInfo.InvariantCulture) ?? "", i.B?.Size.ToString(CultureInfo.InvariantCulture) ?? "",
                Iso(i.A?.ModifiedUtc), Iso(i.B?.ModifiedUtc), Iso(i.A?.CreatedUtc), Iso(i.B?.CreatedUtc),
                Csv(i.A?.Attributes.ToString() ?? ""), Csv(i.B?.Attributes.ToString() ?? ""),
                i.HashA?.Crc32 ?? "", i.HashB?.Crc32 ?? "", i.HashA?.Sha256 ?? "", i.HashB?.Sha256 ?? "",
                Method(h, r.Options.Mode), h is { Partial: true } ? h.Chunk.ToString(CultureInfo.InvariantCulture) : "",
                Csv(i.ExcludedBy is { } rule ? L.F("regola: {0}", rule) : i.Note ?? "")));
        }
        return path;
    }

    internal static string Csv(string s) =>
        s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static string WriteHtml(CompareResult r, string path, bool allRows)
    {
        var sb = new StringBuilder();
        string lang = L.Code;
        sb.Append($"<!DOCTYPE html><html lang=\"{H(lang)}\"><head><meta charset=\"utf-8\"><title>{H(L.T("Report di confronto"))} — {H(AppInfo.Name)}</title>");
        sb.Append("""
            <style>
            body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#1b1b1b}
            h1{font-size:22px;margin:0 0 4px} h2{font-size:17px;margin:24px 0 8px}
            .verdict{padding:12px 16px;border-radius:6px;font-weight:600;margin:16px 0}
            .ok{background:#e6f4ea;border:1px solid #6cbf84}.ko{background:#fdecea;border:1px solid #e57373}.warn{background:#fff8e1;border:1px solid #f0b400}
            table{border-collapse:collapse;font-size:13px}td,th{border:1px solid #ccc;padding:4px 8px;text-align:left;vertical-align:top}
            th{background:#f2f2f2}td.n{text-align:right;font-variant-numeric:tabular-nums}code{font-family:Consolas,monospace;font-size:12px}
            tr.ONLY_B td,tr.CONTENT_DIFF td{background:#fdecea}tr.ONLY_A td,tr.SIZE_DIFF td,tr.UNREADABLE td{background:#fff3e0}
            .muted{color:#666;font-size:12px}
            </style></head><body>
            """);
        sb.Append($"<h1>{H(L.T("Report di confronto"))}</h1><div class=\"muted\">{H(AppInfo.Name)} v{H(AppInfo.Version)} · {H(Iso(r.StartedAt.ToUniversalTime()))}</div>");
        string cls = r.Verified ? "ok" : r.Differences > 0 || r.Cancelled ? "ko" : "warn";
        sb.Append($"<div class=\"verdict {cls}\">{H(r.Verdict)}</div>");

        sb.Append($"<h2>{H(L.T("Parametri"))}</h2><table>");
        void Row(string k, string v) => sb.Append($"<tr><th>{H(k)}</th><td>{H(v)}</td></tr>");
        Row(L.T("A (riferimento)"), r.RootA);
        Row(L.T("B (da verificare)"), r.RootB);
        Row(L.T("Modalità"), r.ModeDescription);
        if (r.Options.Mode == CompareMode.Fast)
            Row(L.T("Blocchi letti a inizio e fine"), r.Options.ChunkSize is { } c
                ? Format.Bytes(c)
                : L.T("automatici: fino a 1 MB tutto il file; fino a 100 MB 64 KB; fino a 1 GB 256 KB; fino a 10 GB 1 MB; oltre 4 MB"));
        Row(L.T("Tolleranza sulle date"), r.Options.DateTolerance.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " s");
        Row(L.T("Esclusioni"), r.Options.Excludes.Count == 0 ? L.T("nessuna") : string.Join(", ", r.Options.Excludes));
        Row(L.T("Eseguito da"), Environment.UserName + " @ " + Environment.MachineName);
        Row(L.T("Durata"), Format.Duration(r.Duration) + " · " + Format.Bytes(r.BytesHashed));
        sb.Append("</table>");

        sb.Append($"<h2>{H(L.T("Riepilogo"))}</h2><table><tr><th>{H(L.T("Esito"))}</th><th>{H(L.T("File"))}</th></tr>");
        foreach (var o in Enum.GetValues<Outcome>())
        {
            int n = r.Count(o);
            if (n > 0) sb.Append($"<tr class=\"{CompareResult.OutcomeCode(o)}\"><td>{H(CompareResult.OutcomeLabel(o))}</td><td class=\"n\">{H(Format.Number(n))}</td></tr>");
        }
        sb.Append($"<tr><th>{H(L.T("Totale"))}</th><th class=\"n\">{H(Format.Number(r.Items.Count))}</th></tr></table>");

        if (r.ScanProblems.Count > 0)
        {
            sb.Append($"<h2>{H(L.T("Problemi di scansione"))}</h2><ul>");
            foreach (var p in r.ScanProblems.Take(1000)) sb.Append($"<li>{H(p)}</li>");
            if (r.ScanProblems.Count > 1000) sb.Append($"<li>{H(L.F("... e altri {0}.", Format.Number(r.ScanProblems.Count - 1000)))}</li>");
            sb.Append("</ul>");
        }

        var rows = r.Items.Where(i => allRows || i.IsDifference).OrderBy(i => i.Outcome).ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
        sb.Append($"<h2>{H(allRows ? L.T("Tutti i file") : L.T("Differenze"))}</h2>");
        if (rows.Count == 0) sb.Append($"<p>{H(L.T("Nessuna."))}</p>");
        else
        {
            bool full = r.Options.Mode == CompareMode.Full;
            sb.Append($"<table><tr><th>{H(L.T("Percorso"))}</th><th>{H(L.T("Esito"))}</th><th>{H(L.T("Dimensione A"))}</th><th>{H(L.T("Dimensione B"))}</th>" +
                      $"<th>{H(L.T("Modificato A"))}</th><th>{H(L.T("Modificato B"))}</th><th>CRC32 A</th><th>CRC32 B</th>" +
                      (full ? "<th>SHA-256 A</th><th>SHA-256 B</th>" : "") + $"<th>{H(L.T("Note"))}</th></tr>");
            foreach (var i in rows.Take(MaxHtmlRows))
            {
                sb.Append($"<tr class=\"{CompareResult.OutcomeCode(i.Outcome)}\"><td>{H(i.Path)}</td><td>{H(CompareResult.OutcomeLabel(i.Outcome))}</td>" +
                          $"<td class=\"n\">{H(i.A is { } a ? Format.Number(a.Size) : "")}</td><td class=\"n\">{H(i.B is { } b ? Format.Number(b.Size) : "")}</td>" +
                          $"<td>{H(Iso(i.A?.ModifiedUtc))}</td><td>{H(Iso(i.B?.ModifiedUtc))}</td>" +
                          $"<td><code>{H(i.HashA?.Crc32)}</code></td><td><code>{H(i.HashB?.Crc32)}</code></td>" +
                          (full ? $"<td><code>{H(i.HashA?.Sha256)}</code></td><td><code>{H(i.HashB?.Sha256)}</code></td>" : "") +
                          $"<td>{H(i.ExcludedBy is { } rule ? L.F("regola: {0}", rule) : i.Note)}</td></tr>");
            }
            sb.Append("</table>");
            if (rows.Count > MaxHtmlRows)
                sb.Append($"<p>{H(L.F("Mostrate le prime {0} righe su {1}: l'elenco completo è nel report CSV.", Format.Number(MaxHtmlRows), Format.Number(rows.Count)))}</p>");
        }
        if (r.Options.Mode == CompareMode.Fast)
            sb.Append($"<p class=\"muted\">{H(L.T("La verifica superfast legge solo l'inizio e la fine dei file: una modifica solo nella parte centrale non viene rilevata. Per una verifica dell'intero contenuto usare la modalità completa."))}</p>");
        sb.Append("</body></html>");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        return path;
    }
}
