using System.Buffers;
using System.IO.Hashing;
using System.Security.Cryptography;

namespace FileCompare.Core;

/// <summary>
/// Calcolo degli hash. I file vengono aperti in sola lettura, condivisi con altri programmi, senza mai modificarli.
/// </summary>
public static class Hashing
{
    private const int BufferSize = 1024 * 1024;

    /// <summary>
    /// Blocco letto all'inizio e alla fine del file nella modalità superfast, in base alla dimensione:
    /// fino a 1 MB tutto il file; fino a 100 MB 64 KB; fino a 1 GB 256 KB; fino a 10 GB 1 MB; oltre 4 MB.
    /// Restituisce 0 quando conviene leggere tutto il file (blocco iniziale e finale si toccherebbero).
    /// </summary>
    public static long SampleChunk(long size, long? fixedChunk = null)
    {
        long chunk = fixedChunk ?? size switch
        {
            <= 1L << 20 => 0,
            <= 100L << 20 => 64L << 10,
            <= 1L << 30 => 256L << 10,
            <= 10L << 30 => 1L << 20,
            _ => 4L << 20,
        };
        return chunk <= 0 || 2 * chunk >= size ? 0 : chunk;
    }

    private static FileStream Open(string path) =>
        new(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.SequentialScan,
            BufferSize = 0,
        });

    /// <summary>
    /// Superfast: CRC32 dei primi e degli ultimi <paramref name="chunk"/> byte (concatenati).
    /// Con chunk 0 (file piccoli) CRC32 dell'intero file. Una modifica solo nella parte centrale NON viene vista.
    /// </summary>
    public static FileHash Sample(string path, long chunk, Action<long>? progress, CancellationToken ct)
    {
        using var fs = Open(path);
        long size = fs.Length;
        if (chunk <= 0 || 2 * chunk >= size)
        {
            var whole = new Crc32();
            long n = Pump(fs, long.MaxValue, whole, null, progress, ct);
            return new FileHash(Hex(whole.GetCurrentHash()), null, n, false, 0);
        }
        var crc = new Crc32();
        long read = Pump(fs, chunk, crc, null, progress, ct);
        fs.Seek(-chunk, SeekOrigin.End);
        read += Pump(fs, chunk, crc, null, progress, ct);
        return new FileHash(Hex(crc.GetCurrentHash()), null, read, true, chunk);
    }

    /// <summary>Completa: SHA-256 e CRC32 dell'intero file in una sola lettura.</summary>
    public static FileHash Full(string path, Action<long>? progress, CancellationToken ct)
    {
        using var fs = Open(path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var crc = new Crc32();
        long n = Pump(fs, long.MaxValue, crc, sha, progress, ct);
        return new FileHash(Hex(crc.GetCurrentHash()), Convert.ToHexString(sha.GetHashAndReset()), n, false, 0);
    }

    /// <summary>CRC32 come si scrive di solito (es. "CBF43926" per "123456789"): Crc32 di .NET lo restituisce little-endian.</summary>
    private static string Hex(byte[] littleEndian)
    {
        Array.Reverse(littleEndian);
        return Convert.ToHexString(littleEndian);
    }

    private static long Pump(Stream s, long max, Crc32 crc, IncrementalHash? sha, Action<long>? progress, CancellationToken ct)
    {
        byte[] buf = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            long total = 0;
            while (total < max)
            {
                ct.ThrowIfCancellationRequested();
                int want = (int)Math.Min(BufferSize, max - total);
                int n = s.Read(buf, 0, want);
                if (n == 0) break;
                crc.Append(buf.AsSpan(0, n));
                sha?.AppendData(buf, 0, n);
                total += n;
                progress?.Invoke(n);
            }
            return total;
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    /// <summary>SHA-256 di un file (per registrare nel log l'impronta dei report prodotti).</summary>
    public static string Sha256OfFile(string path) => Full(path, null, CancellationToken.None).Sha256!;
}
