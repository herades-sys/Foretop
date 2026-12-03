using System.Text.Json;
using Foretop.App.Services;
using Foretop.App.ViewModels;
using Microsoft.Extensions.Logging;

namespace Foretop.App.Tests;

public class ReplaySceneTests
{
    [Theory]
    [InlineData(0f, 1f, 1f)]
    [InlineData(1f, 0f, -1f)]
    [InlineData(3f, -3f, 0.2831853f)]   // across the ±π seam: the short way, not almost a full turn back
    [InlineData(-3f, 3f, -0.2831853f)]
    [InlineData(0f, 6.2831853f, 0f)]    // a full turn is no turn
    public void A_heading_turns_the_short_way_round(float from, float to, float turn) =>
        Assert.Equal(turn, SceneShip.ShortestTurn(from, to), 4);

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    [InlineData(1e30f)]                 // so large that subtracting 2π never changed it: the old loop did not end
    [InlineData(-1e30f)]
    [InlineData(float.MaxValue)]
    public void A_damaged_heading_gives_a_bounded_turn_at_once(float bad)
    {
        foreach (var turn in new[] { SceneShip.ShortestTurn(0, bad), SceneShip.ShortestTurn(bad, 0), SceneShip.ShortestTurn(bad, bad) })
        {
            Assert.True(float.IsFinite(turn));
            Assert.InRange(turn, -MathF.PI - 0.001f, MathF.PI + 0.001f);
        }
    }
}

public class FileLoggerTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "foretop-tests", "log-" + Guid.NewGuid().ToString("N")[..8]);

    [Fact]
    public void An_error_that_ends_the_app_is_in_the_log_file_before_the_call_returns()
    {
        var dir = TempDir();

        var file = FileLoggerProvider.WriteNow(dir, LogLevel.Critical, "Foretop", "Startup failed", new IOException("the settings file is in use"));

        Assert.NotNull(file);
        Assert.StartsWith(dir, file);
        using var entry = JsonDocument.Parse(File.ReadAllLines(file!).Single());
        Assert.Equal("Critical", entry.RootElement.GetProperty("level").GetString());
        Assert.Equal("Startup failed", entry.RootElement.GetProperty("msg").GetString());
        Assert.Contains("the settings file is in use", entry.RootElement.GetProperty("error").GetString());

        // A second entry is added to the same file, not written over the first.
        Assert.Equal(file, FileLoggerProvider.WriteNow(dir, LogLevel.Critical, "Foretop", "Again", null));
        Assert.Equal(2, File.ReadAllLines(file!).Length);
    }

    [Fact]
    public void A_log_folder_that_cannot_be_written_is_reported_not_thrown()
    {
        // A file where the folder should be: the folder cannot be created.
        var blocker = TempDir();
        Directory.CreateDirectory(Path.GetDirectoryName(blocker)!);
        File.WriteAllText(blocker, "");

        Assert.Null(FileLoggerProvider.WriteNow(Path.Combine(blocker, "logs"), LogLevel.Critical, "Foretop", "Startup failed", null));
    }
}
