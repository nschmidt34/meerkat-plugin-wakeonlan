using Meerkat.Plugins.WakeOnLan.Waking;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>Where the log lies on Linux and on Windows, tried on both with the same data.</summary>
public class LogPathTests
{
    [Fact]
    public void LogPath_FollowsTheSystem()
    {
        var linux = Path.Combine("/home/me", ".local", "state", "Meerkat", "wakeonlan.log");
        Assert.Equal(linux, WakeLog.PathIn(isWindows: false, null, "/home/me", @"C:\Users\me\AppData\Local"));
        Assert.Equal(linux, WakeLog.PathIn(isWindows: false, string.Empty, "/home/me", string.Empty));

        // Only a full path is taken from the variable.
        Assert.Equal(linux, WakeLog.PathIn(isWindows: false, "state", "/home/me", string.Empty));
        Assert.Equal(Path.Combine("/var/state", "Meerkat", "wakeonlan.log"), WakeLog.PathIn(isWindows: false, "/var/state", "/home/me", string.Empty));

        // Windows has its own place for it, and no XDG variable.
        Assert.Equal(Path.Combine(@"C:\Users\me\AppData\Local", "Meerkat", "wakeonlan.log"), WakeLog.PathIn(isWindows: true, "/var/state", @"C:\Users\me", @"C:\Users\me\AppData\Local"));
        Assert.Equal(Path.Combine(@"C:\Users\me", "AppData", "Local", "Meerkat", "wakeonlan.log"), WakeLog.PathIn(isWindows: true, null, @"C:\Users\me", string.Empty));
    }

    [Fact]
    public void LogPath_OfThisComputer_IsAFullPathInTheFolderOfTheUser()
    {
        var path = WakeLog.DefaultPath;

        Assert.True(Path.IsPathFullyQualified(path));
        Assert.Equal("wakeonlan.log", Path.GetFileName(path));
        Assert.Equal("Meerkat", Path.GetFileName(Path.GetDirectoryName(path)));
        if (OperatingSystem.IsWindows())
        {
            Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), path, StringComparison.OrdinalIgnoreCase);
        }
    }
}
