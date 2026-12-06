using System.Text;
using FileCompare.Core;

namespace FileCompare.Tests;

public sealed class TempTree : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "filecompare_test_" + Guid.NewGuid().ToString("N"));
    public string A => Path.Combine(Root, "A");
    public string B => Path.Combine(Root, "B");
    public TempTree() { Directory.CreateDirectory(A); Directory.CreateDirectory(B); }

    public static string Write(string root, string rel, byte[] data, DateTime? mtimeUtc = null)
    {
        string p = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, data);
        File.SetLastWriteTimeUtc(p, mtimeUtc ?? new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        return p;
    }

    public void Both(string rel, byte[] data) { Write(A, rel, data); Write(B, rel, data); }
    public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
}

public class HashingTests
{
    [Fact]
    public void Crc32MatchesStandardCheckValue()
    {
        using var t = new TempTree();
        string p = TempTree.Write(t.A, "check.txt", Encoding.ASCII.GetBytes("123456789"));
        Assert.Equal("CBF43926", Hashing.Sample(p, 0, null, default).Crc32);
        var full = Hashing.Full(p, null, default);
        Assert.Equal("CBF43926", full.Crc32);
        Assert.Equal("15E2B0D3C33891EBB0F1EF609EC419420C20E320CE94C65FBC8C3312448EB225", full.Sha256);
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(1L << 20, 0L)]                       // fino a 1 MB: tutto il file
    [InlineData((1L << 20) + 1, 64L << 10)]
    [InlineData(100L << 20, 64L << 10)]
    [InlineData((100L << 20) + 1, 256L << 10)]
    [InlineData(5L << 30, 1L << 20)]
    [InlineData(50L << 30, 4L << 20)]
    public void ChunkGrowsWithFileSize(long size, long expected) => Assert.Equal(expected, Hashing.SampleChunk(size));

    [Fact]
    public void FixedChunkLargerThanHalfReadsWholeFile()
    {
        Assert.Equal(0, Hashing.SampleChunk(100, 50));
        Assert.Equal(49, Hashing.SampleChunk(100, 49));
    }

    [Fact]
    public void SampleReadsOnlyHeadAndTail()
    {
        using var t = new TempTree();
        var data = new byte[3 * 1024 * 1024];
        new Random(1).NextBytes(data);
        string p = TempTree.Write(t.A, "big.bin", data);
        var h = Hashing.Sample(p, Hashing.SampleChunk(data.Length), null, default);
        Assert.True(h.Partial);
        Assert.Equal(2 * 64 * 1024, h.BytesRead);
        Assert.Null(h.Sha256);
    }
}

public class EngineTests
{
    private static byte[] Bytes(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }

    private static CompareResult Run(TempTree t, CompareMode mode, bool hashAll = false, IReadOnlyList<string>? excludes = null) =>
        CompareEngine.Run(t.A, t.B, new CompareOptions { Mode = mode, HashAll = hashAll, Excludes = excludes ?? Array.Empty<string>() }, null, null, default);

    private static Outcome Of(CompareResult r, string path) => r.Items.Single(i => i.Path == path).Outcome;

    [Fact]
    public void IdenticalTreesAreVerifiedInFastAndFullMode()
    {
        using var t = new TempTree();
        t.Both("a.txt", Bytes(100, 1));
        t.Both("sub/dir/b.bin", Bytes(5_000_000, 2));
        foreach (var mode in new[] { CompareMode.Fast, CompareMode.Full })
        {
            var r = Run(t, mode);
            Assert.Equal(2, r.Count(Outcome.Identical));
            Assert.True(r.Verified);
            Assert.Equal(0, r.ExitCode);
        }
    }

    [Fact]
    public void MetadataModeNeverClaimsVerification()
    {
        using var t = new TempTree();
        t.Both("a.txt", Bytes(100, 1));
        var r = Run(t, CompareMode.Metadata);
        Assert.Equal(Outcome.MetadataEqual, Of(r, "a.txt"));
        Assert.Null(r.Items[0].HashA);
        Assert.False(r.Verified);
        Assert.Equal(0, r.ExitCode);
        Assert.Contains("NON", r.Verdict);
    }

    [Fact]
    public void ClassifiesMissingExtraSizeAndContent()
    {
        using var t = new TempTree();
        TempTree.Write(t.A, "missing.txt", Bytes(10, 1));
        TempTree.Write(t.B, "planted.exe", Bytes(10, 2));
        TempTree.Write(t.A, "size.txt", Bytes(10, 3));
        TempTree.Write(t.B, "size.txt", Bytes(11, 3));
        TempTree.Write(t.A, "content.txt", Bytes(100, 4));
        TempTree.Write(t.B, "content.txt", Bytes(100, 5));
        var r = Run(t, CompareMode.Fast);
        Assert.Equal(Outcome.OnlyInA, Of(r, "missing.txt"));
        Assert.Equal(Outcome.OnlyInB, Of(r, "planted.exe"));
        Assert.Equal(Outcome.SizeDiffers, Of(r, "size.txt"));
        Assert.Equal(Outcome.ContentDiffers, Of(r, "content.txt"));
        Assert.Equal(1, r.ExitCode);
        Assert.Null(r.Items.Single(i => i.Path == "planted.exe").HashB); // senza --hash-all non si legge
    }

    [Fact]
    public void HashAllHashesUnpairedFiles()
    {
        using var t = new TempTree();
        TempTree.Write(t.B, "planted.exe", Encoding.ASCII.GetBytes("123456789"));
        var r = Run(t, CompareMode.Full, hashAll: true);
        var i = r.Items.Single();
        Assert.Equal(Outcome.OnlyInB, i.Outcome);
        Assert.Equal("CBF43926", i.HashB!.Crc32);
        Assert.NotNull(i.HashB.Sha256);
    }

    [Fact]
    public void SameContentWithDifferentDateIsReported()
    {
        using var t = new TempTree();
        var data = Bytes(100, 1);
        TempTree.Write(t.A, "x.txt", data, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        TempTree.Write(t.B, "x.txt", data, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(Outcome.SameContentDateDiffers, Of(Run(t, CompareMode.Fast), "x.txt"));
        Assert.Equal(Outcome.DateDiffers, Of(Run(t, CompareMode.Metadata), "x.txt"));
    }

    [Fact]
    public void DateWithinToleranceIsEqual()
    {
        using var t = new TempTree();
        var data = Bytes(100, 1);
        var d = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        TempTree.Write(t.A, "x.txt", data, d);
        TempTree.Write(t.B, "x.txt", data, d.AddSeconds(2));
        Assert.Equal(Outcome.Identical, Of(Run(t, CompareMode.Fast), "x.txt"));
    }

    /// <summary>Contenuto alterato con data e dimensione originali (timestomping): va trovato comunque.</summary>
    [Fact]
    public void ContentChangeWithSameDateAndSizeIsDetected()
    {
        using var t = new TempTree();
        var a = Bytes(4096, 1);
        var b = (byte[])a.Clone();
        b[10] ^= 0xFF;
        TempTree.Write(t.A, "dll.dll", a);
        TempTree.Write(t.B, "dll.dll", b);
        Assert.Equal(Outcome.ContentDiffers, Of(Run(t, CompareMode.Fast), "dll.dll"));
    }

    /// <summary>Limite noto e documentato della modalità superfast: una modifica solo al centro non si vede; la completa sì.</summary>
    [Fact]
    public void MiddleChangeIsMissedByFastButFoundByFull()
    {
        using var t = new TempTree();
        var a = Bytes(4 * 1024 * 1024, 1);
        var b = (byte[])a.Clone();
        b[2 * 1024 * 1024] ^= 0xFF;
        TempTree.Write(t.A, "big.bin", a);
        TempTree.Write(t.B, "big.bin", b);
        Assert.Equal(Outcome.Identical, Of(Run(t, CompareMode.Fast), "big.bin"));
        Assert.Equal(Outcome.ContentDiffers, Of(Run(t, CompareMode.Full), "big.bin"));
    }

    [Fact]
    public void ExcludedFilesAreListedButNotCompared()
    {
        using var t = new TempTree();
        TempTree.Write(t.B, "Temp/x.tmp", Bytes(10, 1));
        var r = Run(t, CompareMode.Fast, excludes: new[] { "Temp/" });
        var i = r.Items.Single();
        Assert.Equal(Outcome.Excluded, i.Outcome);
        Assert.Equal("Temp/", i.ExcludedBy);
        Assert.Equal(0, r.ExitCode);
    }

    [Fact]
    public void MissingRootMakesComparisonIncomplete()
    {
        using var t = new TempTree();
        TempTree.Write(t.A, "a.txt", Bytes(10, 1));
        var r = CompareEngine.Run(t.A, Path.Combine(t.Root, "nope"), new CompareOptions(), null, null, default);
        Assert.False(r.Complete);
        Assert.Equal(2, r.ExitCode);
        Assert.Equal(Outcome.Unreadable, r.Items.Single().Outcome); // non "mancante": la cartella B non è stata letta
    }

    [Fact]
    public void CancelledComparisonIsNeverVerified()
    {
        using var t = new TempTree();
        t.Both("a.txt", Bytes(10, 1));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r = CompareEngine.Run(t.A, t.B, new CompareOptions(), null, null, cts.Token);
        Assert.True(r.Cancelled);
        Assert.False(r.Verified);
        Assert.Equal(2, r.ExitCode);
    }

    [Fact]
    public void SessionWritesCsvAndHtmlReportsAndLogsTheirHashes()
    {
        using var t = new TempTree();
        t.Both("ok.txt", Encoding.ASCII.GetBytes("123456789"));
        TempTree.Write(t.B, "nuovo;file.txt", Bytes(5, 1));
        using var log = CompareLogger.ForApplication(Path.Combine(t.Root, "logs"), "TEST");
        var r = CompareEngine.RunSession(t.A, t.B, new CompareOptions { Mode = CompareMode.Full }, log, null, default);

        var csv = File.ReadAllLines(r.ReportCsv!);
        Assert.Equal(ReportWriter.CsvHeader, csv[0].TrimStart('﻿'));
        Assert.Equal(3, csv.Length);
        var ok = csv.Single(l => l.StartsWith("ok.txt;", StringComparison.Ordinal)).Split(';');
        Assert.Equal("IDENTICAL", ok[2]);
        Assert.Equal("9", ok[3]);
        Assert.Equal("CBF43926", ok[11]);
        Assert.Equal("CBF43926", ok[12]);
        Assert.Equal("sha256+crc32", ok[15]);
        Assert.Contains(csv, l => l.StartsWith("\"nuovo;file.txt\";", StringComparison.Ordinal));

        string html = File.ReadAllText(r.ReportHtml!);
        Assert.Contains("nuovo;file.txt", html);
        Assert.Contains("ONLY_B", html);

        string logText = File.ReadAllText(log.LogFilePath!);
        Assert.Contains("SHA-256 del report CSV: " + Hashing.Sha256OfFile(r.ReportCsv!), logText);
    }

    [Fact]
    public void SessionFolderNameIsSortableAndSafe()
    {
        string n = CompareEngine.SessionFolderName(new DateTime(2026, 12, 6, 9, 5, 0), "/x/Backup pulito", "/y/Server:01");
        Assert.Equal("2026-12-06_09-05-00_Backup_pulito_vs_Server_01", n);
    }
}

public class VersionConsistencyTests
{
    /// <summary>Ogni versione consegnata ha un numero unico, uguale ovunque e documentato in testa al CHANGELOG.</summary>
    [Fact]
    public void VersionIsTheSameEverywhereAndDocumented()
    {
        string root = LocalizationTests.RepoRoot();
        string Read(string rel) => File.ReadAllText(Path.Combine(root, rel));
        string Match(string text, string pattern) =>
            System.Text.RegularExpressions.Regex.Match(text, pattern) is { Success: true } m ? m.Groups[1].Value : "(non trovato)";

        string v = AppInfo.Version;
        Assert.Matches(@"^\d+\.\d+\.\d+$", v);
        foreach (var p in new[] { "src/FileCompare.Core/FileCompare.Core.csproj", "src/FileCompare.Gui/FileCompare.Gui.csproj", "src/FileCompare.Cli/FileCompare.Cli.csproj" })
            Assert.Equal(v, Match(Read(p), @"<Version>([^<]+)</Version>"));
        Assert.Equal(v, Match(Read("CHANGELOG.md"), @"(?m)^## v(\S+)"));
        Assert.Equal(v, Match(Read("README.md"), @"^# FileCompare v(\S+)"));
        Assert.Equal(v, Match(Read("README.it.md"), @"^# FileCompare v(\S+)"));
        Assert.Equal(v, Match(Read("lang/en.json"), @"""app_version"":\s*""([^""]+)"""));
    }
}
