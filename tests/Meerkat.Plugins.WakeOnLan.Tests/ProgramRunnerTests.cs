using System.Runtime.Versioning;
using Meerkat.Plugins.WakeOnLan.Programs;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>
/// The runner on harmless scripts written into a folder of their own, which is also their home. Nothing of the
/// computer's user is run.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class ProgramRunnerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wol-test-").FullName;

    private LinuxProgramRunner Runner => new(_folder, "/usr/bin:/bin", _folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Script(string name, string body)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private async Task<ProgramExit> RunAsync(string program, params string[] arguments)
    {
        var running = Runner.Start(new ProgramCommand { Program = program, Arguments = arguments });
        return await running.Exit.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task ArgumentsArriveAsTheyAre_WithoutAShell()
    {
        var program = Script("show", "for a in \"$@\"; do echo \"[$a]\"; done; pwd; cat");

        var result = await RunAsync(program, "a b", "$(echo no); echo no", "*", "~/x");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal($"[a b]\n[$(echo no); echo no]\n[*]\n[{_folder}/x]\n{_folder}", result.Output);
        Assert.Equal([program], Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task BothOutputsAndTheExitCodeComeBack_WithoutTerminalCodes()
    {
        var program = Script("fail", "i=0; while [ $i -lt 30 ]; do echo line $i; i=$((i+1)); done; printf '\\033[31mred\\033[0m\\n' >&2; exit 7");

        var result = await RunAsync(program);

        Assert.Equal(7, result.ExitCode);
        var lines = result.Output.Split('\n');
        Assert.Equal(LinuxProgramRunner.OutputLines, lines.Length);
        Assert.Equal(("line 29", "red"), (lines[^2], lines[^1]));
    }

    [Fact]
    public async Task TildeStandsForTheHomeFolder_AndOwnProgramsAreOnThePath()
    {
        Directory.CreateDirectory(Path.Combine(_folder, ".local", "bin"));
        Script(Path.Combine(".local", "bin", "helper-of-the-test"), "echo helped");
        Script("outer", "helper-of-the-test");

        var result = await RunAsync("~/outer");

        Assert.Equal((0, "helped"), (result.ExitCode, result.Output));
    }

    [Fact]
    public async Task EndingIt_EndsWhatItStartedToo()
    {
        var program = Script("hang", "sleep 60 & echo $! > child; wait");
        var running = Runner.Start(new ProgramCommand { Program = program });
        var child = Path.Combine(_folder, "child");
        for (var tries = 0; tries < 200 && !(File.Exists(child) && File.ReadAllText(child).EndsWith('\n')); tries++)
        {
            await Task.Delay(25);
        }

        var number = File.ReadAllText(child).Trim();
        running.End();
        var result = await running.Exit.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(128 + 9, result.ExitCode);

        // Gone, or only waiting to be collected.
        var state = $"/proc/{number}/stat";
        for (var tries = 0; tries < 200 && File.Exists(state) && !File.ReadAllText(state).Contains(") Z", StringComparison.Ordinal); tries++)
        {
            await Task.Delay(25);
        }

        Assert.True(!File.Exists(state) || File.ReadAllText(state).Contains(") Z", StringComparison.Ordinal));
    }

    [Fact]
    public void WhatCannotBeRun_IsRefusedWithAReason()
    {
        var plain = Path.Combine(_folder, "plain");
        File.WriteAllText(plain, "no");

        Assert.Equal("'lab-down' is not a full path.", Assert.Throws<ArgumentException>(() => Runner.Start(new ProgramCommand { Program = "lab-down" })).Message);
        Assert.Throws<FileNotFoundException>(() => Runner.Start(new ProgramCommand { Program = "/nowhere/at/all" }));
        Assert.Contains("could not be started", Assert.ThrowsAny<Exception>(() => Runner.Start(new ProgramCommand { Program = plain })).Message, StringComparison.Ordinal);
        Assert.False(Runner.CanRun(plain));
        Assert.False(Runner.CanRun("plain"));
        Assert.True(Runner.CanRun(Script("ok", "exit 0")));
        Assert.True(Runner.CanRun("~/ok"));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }
}
