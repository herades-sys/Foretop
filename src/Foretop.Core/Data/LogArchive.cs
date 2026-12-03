using System.IO.Compression;
namespace Foretop.Core.Data;

/// <summary>Keeps the log folder small without losing anything.</summary>
public static class LogArchive
{
    /// <summary>
    /// Daily logs older than <paramref name="keep"/> go into one zip per month under the archive folder (about ten
    /// times smaller). Nothing is lost: a log file is removed only after its zip entry was read back and holds every
    /// byte of it. Each month is on its own: a zip that cannot be read or written (damaged, in use) is left exactly
    /// as it is, its logs stay in the log folder, and the other months are still packed.
    /// </summary>
    /// <param name="warn">Told what could not be packed and why (for the log).</param>
    public static int PackOldLogs(string logDir, string archiveDir, TimeSpan keep, Action<string>? warn = null)
    {
        var packed = 0;
        try
        {
            var cutoff = DateTime.Now - keep;
            var months = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(logDir, "*.log"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var stamp = name[(name.LastIndexOf('-') + 1)..];
                if (!DateTime.TryParseExact(stamp, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var day) || day >= cutoff.Date) continue;
                var zipPath = Path.Combine(archiveDir, $"logs-{day:yyyy-MM}.zip");
                if (!months.TryGetValue(zipPath, out var list)) months[zipPath] = list = [];
                list.Add(file);
            }
            if (months.Count > 0) Directory.CreateDirectory(archiveDir);
            foreach (var (zipPath, files) in months)
            {
                try
                {
                    packed += PackMonth(zipPath, files, warn);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // One month's zip must not stop the others. It is not deleted or replaced: try again next start.
                    warn?.Invoke($"Log archive {Path.GetFileName(zipPath)} could not be updated ({ex.Message}); it is left as it is and its {files.Count} log file(s) stay in the log folder.");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn?.Invoke($"Old logs were not packed ({ex.Message}); trying again at the next start."); // the folders themselves
        }
        return packed;
    }

    /// <summary>
    /// Adds the logs of one month to its zip. The zip is never changed in place: the new version is written beside it,
    /// read back and compared with the logs, and only then put in its place in one step. A crash or a full disk on
    /// the way leaves the old zip and the logs as they were.
    /// </summary>
    private static int PackMonth(string zipPath, List<string> files, Action<string>? warn)
    {
        var tmp = zipPath + ".tmp";
        try
        {
            if (File.Exists(zipPath)) File.Copy(zipPath, tmp, overwrite: true);
            else File.Delete(tmp); // left by an interrupted run

            var added = new List<string>();
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Update)) // InvalidDataException for a damaged zip
            {
                foreach (var file in files)
                {
                    var entryName = Path.GetFileName(file);
                    if (zip.GetEntry(entryName) is not null) continue; // packed by an earlier run that could not remove the log
                    try
                    {
                        zip.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                        added.Add(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        zip.GetEntry(entryName)?.Delete(); // a half-written entry must not reach the zip
                        warn?.Invoke($"Log {entryName} could not be packed ({ex.Message}); it stays in the log folder.");
                    }
                }
            }

            // Read back what the zip now holds and compare it with each log, byte for byte.
            var same = new List<string>();
            using (var check = ZipFile.OpenRead(tmp))
            {
                foreach (var file in files)
                {
                    if (check.GetEntry(Path.GetFileName(file)) is { } entry && SameContent(entry, file)) same.Add(file);
                    else if (added.Contains(file))
                        throw new InvalidDataException($"{Path.GetFileName(file)} did not read back from the zip as it was written");
                    else if (check.GetEntry(Path.GetFileName(file)) is not null)
                        warn?.Invoke($"Log {Path.GetFileName(file)} differs from its copy in {Path.GetFileName(zipPath)}; it stays in the log folder.");
                }
            }
            if (added.Count > 0) File.Move(tmp, zipPath, overwrite: true);

            var removed = 0;
            foreach (var file in same)
            {
                try
                {
                    File.Delete(file); // its content is in the zip
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warn?.Invoke($"Log {Path.GetFileName(file)} is packed but could not be removed ({ex.Message}).");
                }
            }
            return removed;
        }
        finally
        {
            try { File.Delete(tmp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warn?.Invoke($"Temporary file {Path.GetFileName(tmp)} could not be removed ({ex.Message}).");
            }
        }
    }

    private static bool SameContent(ZipArchiveEntry entry, string file)
    {
        using var log = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (entry.Length != log.Length) return false;
        using var zipped = entry.Open();
        var a = new byte[81920];
        var b = new byte[81920];
        while (true)
        {
            var n = log.ReadAtLeast(a, a.Length, throwOnEndOfStream: false);
            var m = zipped.ReadAtLeast(b, b.Length, throwOnEndOfStream: false);
            if (n != m || !a.AsSpan(0, n).SequenceEqual(b.AsSpan(0, m))) return false;
            if (n == 0) return true;
        }
    }
}
