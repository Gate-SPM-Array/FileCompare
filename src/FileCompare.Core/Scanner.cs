using System.IO.Enumeration;

namespace FileCompare.Core;

public sealed class ScanResult
{
    /// <summary>Chiave: percorso relativo con '/', senza distinzione maiuscole/minuscole (come NTFS).</summary>
    public required Dictionary<string, FileMeta> Files { get; init; }
    /// <summary>Cartelle non leggibili, nomi duplicati, collegamenti non seguiti: ogni voce rende il confronto incompleto.</summary>
    public required List<string> Problems { get; init; }
    /// <summary>Cartelle (relative) il cui contenuto non è stato letto: i file sotto di esse non sono "mancanti".</summary>
    public required List<string> UnreadDirectories { get; init; }
}

/// <summary>Elenco ricorsivo di una cartella, in sola lettura. Gli errori vengono raccolti, non ignorati.</summary>
public static class Scanner
{
    private readonly record struct Entry(bool IsDir, bool IsReparse, string Name, FileMeta Meta);

    public static ScanResult Scan(string root, Action<int>? filesFound, CancellationToken ct)
    {
        var files = new Dictionary<string, FileMeta>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<string>();
        var unread = new List<string>();
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(root))
        {
            problems.Add(L.F("Cartella non trovata: {0}", root));
            unread.Add("");
            return new ScanResult { Files = files, Problems = problems, UnreadDirectories = unread };
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = 0, // file nascosti e di sistema inclusi: dopo una compromissione sono proprio quelli da vedere
            ReturnSpecialDirectories = false,
        };

        var stack = new Stack<string>();
        stack.Push("");
        int n = 0;
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string rel = stack.Pop();
            string full = rel.Length == 0 ? root : Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            List<Entry> entries;
            try
            {
                entries = new FileSystemEnumerable<Entry>(full, (ref FileSystemEntry e) => new Entry(
                    e.IsDirectory, (e.Attributes & FileAttributes.ReparsePoint) != 0, e.FileName.ToString(),
                    new FileMeta(e.IsDirectory ? 0 : e.Length, e.LastWriteTimeUtc.UtcDateTime, e.CreationTimeUtc.UtcDateTime, e.Attributes)),
                    options).ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                problems.Add(L.F("Cartella non leggibile: {0} ({1})", full, ex.Message));
                unread.Add(rel);
                continue;
            }

            foreach (var e in entries)
            {
                string path = rel.Length == 0 ? e.Name : rel + "/" + e.Name;
                if (e.IsDir)
                {
                    // Junction e link simbolici a cartelle non vengono seguiti (si uscirebbe dalla cartella scelta, o si girerebbe in tondo).
                    if (e.IsReparse) problems.Add(L.F("Collegamento a cartella non seguito: {0}", path));
                    else stack.Push(path);
                    continue;
                }
                if (!files.TryAdd(path, e.Meta))
                    problems.Add(L.F("Due file con lo stesso nome a meno di maiuscole/minuscole: {0}", path));
                if (++n % 1000 == 0) filesFound?.Invoke(n);
            }
        }
        filesFound?.Invoke(n);
        return new ScanResult { Files = files, Problems = problems, UnreadDirectories = unread };
    }

    /// <summary>Vero se il percorso è sotto una cartella non letta (il file potrebbe esserci).</summary>
    internal static bool UnderUnread(string path, List<string> unread) =>
        unread.Any(d => d.Length == 0 || path.StartsWith(d + "/", StringComparison.OrdinalIgnoreCase));
}
