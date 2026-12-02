using Foretop.Core.Updates;

namespace Foretop.Tests;

public sealed class UpdateFolderCleanupTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("foretop-updates-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private void Touch(params string[] names)
    {
        foreach (var n in names) File.WriteAllText(Path.Combine(_dir, n), n);
    }

    private string[] Left() => Directory.GetFiles(_dir).Select(Path.GetFileName).Order().ToArray()!;

    [Fact]
    public void Keeps_only_the_newest_versions_files()
    {
        Touch("Foretop-1.9.0-x64.msi", "Foretop-1.9.0-x64.install.log", "install-1.9.0.ps1",
              "Foretop-1.10.0-x64.msi", "Foretop-1.10.0-x64.install.log", "install-1.10.0.ps1",
              "Foretop-1.11.2-x64.msi", "Foretop-1.11.2-x64.install.log", "install-1.11.2.ps1");

        var r = UpdateFolderCleanup.Run(_dir);

        Assert.Equal(6, r.Files); // 1.10.0 sorts above 1.9.0 as a version, not as text
        Assert.Equal(new Version(1, 11, 2), r.Kept);
        Assert.Equal(["Foretop-1.11.2-x64.install.log", "Foretop-1.11.2-x64.msi", "install-1.11.2.ps1"], Left());
    }

    [Fact]
    public void Unfinished_downloads_go_and_do_not_count_as_newest()
    {
        Touch("Foretop-1.11.2-x64.msi", "Foretop-1.12.0-x64.msi.part", "Foretop-1.11.2-x64.msi.part");

        var r = UpdateFolderCleanup.Run(_dir);

        Assert.Equal(new Version(1, 11, 2), r.Kept);
        Assert.Equal(["Foretop-1.11.2-x64.msi"], Left());
    }

    [Fact]
    public void Other_files_are_left_alone()
    {
        Touch("Foretop-1.4.0-x64.msi", "Foretop-1.5.0-x64.msi", "notes.txt", "Foretop-1.4.0-portable-x64.zip");

        UpdateFolderCleanup.Run(_dir);

        Assert.Equal(["Foretop-1.4.0-portable-x64.zip", "Foretop-1.5.0-x64.msi", "notes.txt"], Left());
    }

    [Fact]
    public void A_locked_file_is_skipped_and_removed_on_a_later_pass()
    {
        Touch("Foretop-1.4.0-x64.msi", "Foretop-1.5.0-x64.msi");
        using (File.Open(Path.Combine(_dir, "Foretop-1.4.0-x64.msi"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(0, UpdateFolderCleanup.Run(_dir).Files);
        }
        Assert.Equal(1, UpdateFolderCleanup.Run(_dir).Files);
        Assert.Equal(["Foretop-1.5.0-x64.msi"], Left());
    }

    [Fact]
    public void Missing_or_empty_folder_is_fine()
    {
        Assert.Equal(0, UpdateFolderCleanup.Run(Path.Combine(_dir, "missing")).Files);
        Assert.Null(UpdateFolderCleanup.Run(_dir).Kept);
    }
}
