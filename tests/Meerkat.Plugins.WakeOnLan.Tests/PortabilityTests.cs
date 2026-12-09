using Meerkat.Plugins.WakeOnLan.Programs;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>What differs between Linux and Windows, tried on both with the same data.</summary>
public class PortabilityTests
{
    [Fact]
    public void SearchPath_GetsTheOwnProgramsFirst_AndTheUsualFoldersOfTheSystemLast()
    {
        Assert.Equal(
            "/home/me/.local/bin:/opt/tools:/usr/bin:/usr/local/bin:/bin",
            ProgramRunner.ExtendSearchPath("/opt/tools:/usr/bin", "/home/me/", isWindows: false, string.Empty));
        Assert.Equal(
            "/usr/bin:/home/me/.local/bin:/usr/local/bin:/bin",
            ProgramRunner.ExtendSearchPath("/usr/bin:/home/me/.local/bin:/usr/local/bin", "/home/me", isWindows: false, string.Empty));
        Assert.Equal(
            @"C:\Users\me\.local\bin;C:\Tools;C:\Windows\System32;C:\Windows",
            ProgramRunner.ExtendSearchPath(@"C:\Tools;C:\Windows\System32", @"C:\Users\me\", isWindows: true, @"C:\Windows"));
        Assert.Equal(
            @"C:\USERS\ME\.local\bin;C:\Windows\system32;C:\WINDOWS",
            ProgramRunner.ExtendSearchPath(@"C:\USERS\ME\.local\bin;C:\Windows\system32", @"C:\Users\me", isWindows: true, @"C:\WINDOWS"));
    }

    [Fact]
    public void FullPaths_AreThoseOfTheSystem_OrBelowTheHomeFolder()
    {
        Assert.True(ProgramCommand.IsFullPath("~/bin/lab-down"));
        Assert.False(ProgramCommand.IsFullPath("lab-down"));
        Assert.False(ProgramCommand.IsFullPath("./lab-down"));
        Assert.False(ProgramCommand.IsFullPath("bin/lab-down"));
        Assert.False(ProgramCommand.IsFullPath("~lab-down"));
        Assert.False(ProgramCommand.IsFullPath(string.Empty));

        // The same text is the full path of one system and not of the other.
        Assert.Equal(!OperatingSystem.IsWindows(), ProgramCommand.IsFullPath("/usr/local/bin/lab-down"));
        Assert.Equal(OperatingSystem.IsWindows(), ProgramCommand.IsFullPath(@"C:\Tools\lab-down.exe"));
        Assert.Equal(OperatingSystem.IsWindows(), ProgramCommand.IsFullPath(@"~\bin\lab-down.exe"));
        Assert.Equal(OperatingSystem.IsWindows(), ProgramCommand.IsFullPath(@"\\server\share\lab-down.exe"));
        Assert.False(ProgramCommand.IsFullPath(@"C:lab-down.exe"));
    }

    [Fact]
    public void Home_IsExpandedAtTheStartOnly_WithTheSeparatorsOfTheSystem()
    {
        var separator = Path.DirectorySeparatorChar;
        var home = Path.Combine(Path.GetTempPath(), "home");

        Assert.Equal(home, ProgramCommand.ExpandHome("~", home));
        Assert.Equal($"{home}{separator}bin{separator}x", ProgramCommand.ExpandHome("~/bin/x", home));
        Assert.Equal($"{home}{separator}bin{separator}x", ProgramCommand.ExpandHome("~/bin/x", home + separator));
        Assert.Equal("a~/b", ProgramCommand.ExpandHome("a~/b", home));
        Assert.Equal("~x", ProgramCommand.ExpandHome("~x", home));
        Assert.Equal(OperatingSystem.IsWindows() ? $"{home}{separator}x" : @"~\x", ProgramCommand.ExpandHome(@"~\x", home));
    }

    [Fact]
    public void ProgramName_IsTheNameOfTheFile()
    {
        Assert.Equal("lab-down", new ProgramCommand { Program = "/usr/local/bin/lab-down" }.Name());
        Assert.Equal("lab-down", new ProgramCommand { Program = "~/bin/lab-down/" }.Name());
        Assert.Equal(OperatingSystem.IsWindows() ? "lab-down.exe" : @"C:\Tools\lab-down.exe", new ProgramCommand { Program = @"C:\Tools\lab-down.exe" }.Name());
    }

    [Fact]
    public void CommandLine_SplitsIntoExactlyTheArgumentsGiven()
    {
        Assert.Equal(@"""C:\Tools\a.exe"" x", WindowsCommandLine.Build(@"C:\Tools\a.exe", ["x"]));
        Assert.Equal(@"""C:\Program Files\a.exe""", WindowsCommandLine.Build(@"C:\Program Files\a.exe", []));

        // Quotes only where a space or a quote makes them necessary; backslashes only count before a quote.
        Assert.Equal(
            @"""C:\a.exe"" ""two words"" """" ""say \""hi\"""" back\slash\ ""ends with\ "" ""quote\\\""inside"" \\server\share ""a b\\""",
            WindowsCommandLine.Build(@"C:\a.exe", ["two words", string.Empty, @"say ""hi""", @"back\slash\", @"ends with\ ", @"quote\""inside", @"\\server\share", @"a b\"]));
        Assert.Equal(
            @"""C:\a.exe"" trailing\\ ""$(x); rm"" * %PATH%",
            WindowsCommandLine.Build(@"C:\a.exe", [@"trailing\\", "$(x); rm", "*", "%PATH%"]));
    }

    [Fact]
    public void EnvironmentBlock_IsSortedAndEndedByTwoNulls()
    {
        Assert.Equal("a=1\0B=2\0c=3\0\0", WindowsCommandLine.EnvironmentBlock(new Dictionary<string, string> { ["c"] = "3", ["B"] = "2", ["a"] = "1" }));
        Assert.Equal("\0\0", WindowsCommandLine.EnvironmentBlock(new Dictionary<string, string>()));
    }
}
