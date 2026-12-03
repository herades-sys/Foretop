using System.IO.Compression;
using Foretop.Core.Data;

namespace Foretop.Tests;

/// <summary>Old logs go into one zip per month; a problem with one zip or one log must not cost anything else.</summary>
public class LogArchiveTests
{
    private readonly string _logs;
    private readonly string _archive;
    private readonly List<string> _warnings = [];

    public LogArchiveTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "foretop-tests", "logs-" + Guid.NewGuid().ToString("N")[..8]);
        _logs = Path.Combine(root, "logs");
        _archive = Path.Combine(root, "archive", "logs");
        Directory.CreateDirectory(_logs);
        Directory.CreateDirectory(_archive);
    }

    private string Log(string day, string content)
    {
        var path = Path.Combine(_logs, $"foretop-{day}.log");
        File.WriteAllText(path, content);
        return path;
    }

    private string Zip(string month) => Path.Combine(_archive, $"logs-{month}.zip");

    private int Pack() => LogArchive.PackOldLogs(_logs, _archive, TimeSpan.FromDays(30), _warnings.Add);

    private static string? Entry(string zipPath, string name)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.GetEntry(name) is not { } e) return null;
        using var reader = new StreamReader(e.Open());
        return reader.ReadToEnd();
    }

    private static void WriteZip(string zipPath, string entryName, string content)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry(entryName).Open());
        w.Write(content);
    }

    [Fact]
    public void A_damaged_monthly_zip_does_not_stop_the_other_months_and_is_left_as_it_is()
    {
        var august = Log("20250801", "august\n");
        var september = Log("20250901", "september\n");
        var october = Log("20251001", "october\n");
        var damaged = new byte[] { 0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5, 6, 7, 8 }; // starts like a zip, is none
        File.WriteAllBytes(Zip("2025-09"), damaged);

        // Before, the damaged zip ended the whole run, at every start: later months were never packed again.
        Assert.Equal(2, Pack());

        Assert.False(File.Exists(august));
        Assert.False(File.Exists(october));
        Assert.Equal("august\n", Entry(Zip("2025-08"), "foretop-20250801.log"));
        Assert.Equal("october\n", Entry(Zip("2025-10"), "foretop-20251001.log"));
        Assert.Equal("september\n", File.ReadAllText(september)); // not packed, so not removed
        Assert.Equal(damaged, File.ReadAllBytes(Zip("2025-09")));  // never deleted or overwritten
        Assert.Contains("logs-2025-09.zip", Assert.Single(_warnings));
        Assert.Empty(Directory.EnumerateFiles(_archive, "*.tmp"));
    }

    [Fact]
    public void A_log_is_removed_only_when_the_zip_holds_its_very_content()
    {
        // An entry of the same name and length but other content: comparing lengths took it for the log and removed the log.
        var different = Log("20250901", "what really happened\n");
        WriteZip(Zip("2025-09"), "foretop-20250901.log", "something else here!\n");
        // An entry that is the log, left by a run that could not remove the log afterwards.
        var same = Log("20250801", "already packed\n");
        WriteZip(Zip("2025-08"), "foretop-20250801.log", "already packed\n");
        var before = File.ReadAllBytes(Zip("2025-08"));

        Assert.Equal(1, Pack());

        Assert.False(File.Exists(same));
        Assert.Equal(before, File.ReadAllBytes(Zip("2025-08"))); // nothing to add: the zip is not rewritten
        Assert.Equal("what really happened\n", File.ReadAllText(different));
        Assert.Equal("something else here!\n", Entry(Zip("2025-09"), "foretop-20250901.log"));
        Assert.Contains("foretop-20250901.log differs", Assert.Single(_warnings));
    }

    [Fact]
    public void A_log_that_cannot_be_read_is_skipped_and_the_rest_of_its_month_is_packed()
    {
        var locked = Log("20250901", "in use\n");
        var free = Log("20250902", "second day\n");
        WriteZip(Zip("2025-09"), "foretop-20250831.log", "earlier\n"); // the month's zip already holds a log (from a late start)
        File.WriteAllText(Zip("2025-09") + ".tmp", "left by an interrupted run");

        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(1, Pack());

        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(free));
        Assert.Equal("second day\n", Entry(Zip("2025-09"), "foretop-20250902.log"));
        Assert.Equal("earlier\n", Entry(Zip("2025-09"), "foretop-20250831.log")); // what the zip held is still there
        Assert.Null(Entry(Zip("2025-09"), "foretop-20250901.log"));
        Assert.Contains("foretop-20250901.log could not be packed", Assert.Single(_warnings));
        Assert.Empty(Directory.EnumerateFiles(_archive, "*.tmp"));

        // Next start, the log is free again: it joins the others in the same zip.
        _warnings.Clear();
        Assert.Equal(1, Pack());
        Assert.Equal("in use\n", Entry(Zip("2025-09"), "foretop-20250901.log"));
        Assert.Equal("second day\n", Entry(Zip("2025-09"), "foretop-20250902.log"));
        Assert.Empty(_warnings);
    }
}
