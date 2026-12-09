using System.Diagnostics;
using Meerkat.Plugins.WakeOnLan.Programs;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>
/// The runner on one harmless stand-in program, copied into a folder of its own, which is also the home. The same
/// tests run on Linux and on Windows. Nothing of the computer's user is run.
/// </summary>
public sealed class ProgramRunnerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wol-test-").FullName;

    private ProgramRunner Runner => new(_folder, Environment.GetEnvironmentVariable("PATH"), _folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Tool(string name) => TestTool.CopyTo(_folder, name);

    private async Task<ProgramExit> RunAsync(string program, params string[] arguments)
    {
        var running = Runner.Start(new ProgramCommand { Program = program, Arguments = arguments });
        return await running.Exit.WaitAsync(TimeSpan.FromSeconds(30));
    }

    // Nothing of the output is left behind in the folder where it was collected.
    private void AssertNoOutputLeft() => Assert.Empty(Directory.GetFiles(_folder, "meerkat-wakeonlan-*"));

    [Fact]
    public async Task ArgumentsArriveAsTheyAre_WithoutAShell()
    {
        var program = Tool("show");

        var result = await RunAsync(program, "show", "a b", "$(echo no); echo no", "*", "~/x", "say \"hi\"", @"back\slash\", "");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(
            $"[a b]\n[$(echo no); echo no]\n[*]\n[{Path.Combine(_folder, "x")}]\n[say \"hi\"]\n[back\\slash\\]\n[]\n{_folder}",
            result.Output);
        AssertNoOutputLeft();
    }

    [Fact]
    public async Task BothOutputsAndTheExitCodeComeBack_WithoutTerminalCodes()
    {
        var result = await RunAsync(Tool("noisy"), "noisy");

        Assert.Equal(7, result.ExitCode);
        var lines = result.Output.Split('\n');
        Assert.Equal(ProgramRunner.OutputLines, lines.Length);
        Assert.Equal(("line 29", "red"), (lines[^2], lines[^1]));
    }

    [Fact]
    public async Task TildeStandsForTheHomeFolder_AndOwnProgramsAreOnThePath()
    {
        TestTool.CopyTo(Path.Combine(_folder, ".local", "bin"), "helper-of-the-test");
        Tool("outer");

        var result = await RunAsync("~/outer", "call", "helper-of-the-test", "say", "helped");

        Assert.Equal((0, "helped"), (result.ExitCode, result.Output));
    }

    [Fact]
    public async Task EndingIt_EndsWhatItStartedToo()
    {
        var running = Runner.Start(new ProgramCommand { Program = Tool("hang"), Arguments = ["hang", Path.Combine(_folder, "child")] });
        var child = Path.Combine(_folder, "child");
        for (var tries = 0; tries < 400 && !(File.Exists(child) && File.ReadAllText(child).EndsWith('\n')); tries++)
        {
            await Task.Delay(25);
        }

        var number = int.Parse(File.ReadAllText(child).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(IsGone(number));
        running.End();
        var result = await running.Exit.WaitAsync(TimeSpan.FromSeconds(30));

        // 128 and the number of the signal on Linux; on Windows what the program is ended with.
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 128 + 9, result.ExitCode);
        for (var tries = 0; tries < 400 && !IsGone(number); tries++)
        {
            await Task.Delay(25);
        }

        Assert.True(IsGone(number));
    }

    [Fact]
    public async Task EndingIt_AfterItEnded_DoesNothing()
    {
        var running = Runner.Start(new ProgramCommand { Program = Tool("say"), Arguments = ["say", "done"] });

        var result = await running.Exit.WaitAsync(TimeSpan.FromSeconds(30));
        running.End();

        Assert.Equal((0, "done"), (result.ExitCode, result.Output));
    }

    [Fact]
    public void WhatCannotBeRun_IsRefusedWithAReason()
    {
        // A file that is there but is no program: no ending of a program on Windows, no right to run it on Linux.
        var plain = Path.Combine(_folder, "plain");
        File.WriteAllText(plain, "no");
        var missing = Path.Combine(_folder, "nowhere", "at", "all");

        Assert.Equal("'lab-down' is not a full path.", Assert.Throws<ArgumentException>(() => Runner.Start(new ProgramCommand { Program = "lab-down" })).Message);
        Assert.Throws<FileNotFoundException>(() => Runner.Start(new ProgramCommand { Program = missing }));
        Assert.Contains("could not be started", Assert.ThrowsAny<Exception>(() => Runner.Start(new ProgramCommand { Program = plain })).Message, StringComparison.Ordinal);
        Assert.False(Runner.CanRun(plain));
        Assert.False(Runner.CanRun("plain"));
        Assert.False(Runner.CanRun(missing));
        Assert.True(Runner.CanRun(Tool("ok")));
        Assert.True(Runner.CanRun("~/ok"));
        AssertNoOutputLeft();
    }

    [Fact]
    public void OnWindowsOnlyProgramsAreRun_NotScripts()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // "script.cmd" would be read by cmd.exe, which reads its arguments once more: that is a shell.
        File.WriteAllText(Path.Combine(_folder, "script.cmd"), "@echo off\r\n");
        File.WriteAllText(Path.Combine(_folder, "script.bat"), "@echo off\r\n");
        var tool = Tool("tool");

        Assert.False(Runner.CanRun(Path.Combine(_folder, "script.cmd")));
        Assert.False(Runner.CanRun(Path.Combine(_folder, "script")));
        Assert.False(Runner.CanRun("~/script.bat"));
        Assert.True(Runner.CanRun(Path.Combine(_folder, "tool")));
        Assert.True(Runner.CanRun("~\\tool"));
        Assert.True(Runner.CanRun(tool));
        Assert.Throws<System.ComponentModel.Win32Exception>(() => Runner.Start(new ProgramCommand { Program = Path.Combine(_folder, "script.cmd") }));
    }

    // Gone, or only waiting to be collected.
    private static bool IsGone(int number)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var process = Process.GetProcessById(number);
                return process.HasExited;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }

        var state = $"/proc/{number}/stat";
        return !File.Exists(state) || File.ReadAllText(state).Contains(") Z", StringComparison.Ordinal);
    }
}
