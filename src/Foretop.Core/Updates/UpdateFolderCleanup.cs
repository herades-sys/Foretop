using System.Text.RegularExpressions;

namespace Foretop.Core.Updates;

/// <summary>Files removed from the updates folder.</summary>
public sealed record UpdateFolderCleanupResult(int Files, long Bytes, Version? Kept);

/// <summary>
/// The updater leaves each version's installer, install log and install script in the updates folder. This keeps
/// only the newest version's files (and drops unfinished downloads); older installers can be downloaded again from
/// GitHub. Files the updater did not name are left alone.
/// </summary>
public static partial class UpdateFolderCleanup
{
    // Foretop-1.11.2-x64.msi, Foretop-1.11.2-x64.msi.part, Foretop-1.11.2-x64.install.log, install-1.11.2.ps1
    [GeneratedRegex(@"^(?:Foretop-(?<v>\d+\.\d+\.\d+)-x64\.(?:msi|msi\.part|install\.log)|install-(?<v>\d+\.\d+\.\d+)\.ps1)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UpdateFile();

    public static UpdateFolderCleanupResult Run(string dir)
    {
        if (!Directory.Exists(dir)) return new(0, 0, null);
        var files = new List<(FileInfo File, Version Version)>();
        foreach (var path in Directory.EnumerateFiles(dir))
        {
            var info = new FileInfo(path);
            var m = UpdateFile().Match(info.Name);
            if (m.Success && Version.TryParse(m.Groups["v"].Value, out var v)) files.Add((info, v));
        }
        // The newest version that has a finished installer; without one, nothing counts as worth keeping.
        var keep = files.Where(f => f.File.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Version).DefaultIfEmpty().Max();

        int count = 0;
        long bytes = 0;
        foreach (var (file, version) in files)
        {
            var partial = file.Name.EndsWith(".part", StringComparison.OrdinalIgnoreCase);
            if (version == keep && !partial) continue;
            try
            {
                var size = file.Length;
                file.Delete();
                count++;
                bytes += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In use (an install still running) or locked: try again on the next pass.
            }
        }
        return new(count, bytes, keep);
    }
}
