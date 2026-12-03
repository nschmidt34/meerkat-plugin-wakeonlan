using System.Collections;
using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.WakeOnLan.Programs;

/// <param name="ExitCode">-1 where it cannot be known how the program ended.</param>
/// <param name="Output">The last lines it wrote, to either of its outputs; empty if it wrote none.</param>
public sealed record ProgramExit(int ExitCode, string Output);

/// <param name="Exit">Ends when the program does, which may take long.</param>
/// <param name="End">Ends the program and what it started.</param>
public sealed record RunningProgram(Task<ProgramExit> Exit, Action End);

/// <summary>Runs the programs of the user on this computer.</summary>
public interface IProgramRunner
{
    /// <summary>
    /// Starts it without a shell, without input and without more rights than Meerkat has. It goes on when
    /// Meerkat quits.
    /// </summary>
    /// <exception cref="Exception">The program could not be started.</exception>
    RunningProgram Start(ProgramCommand command);

    /// <summary>Whether there is a file at the path that may be run.</summary>
    bool CanRun(string program);
}

/// <param name="home">The user's home folder, where programs are started.</param>
/// <param name="searchPath">The PATH of Meerkat.</param>
/// <param name="outputDirectory">Where the output of a running program is collected.</param>
public sealed class LinuxProgramRunner(string? home = null, string? searchPath = null, string? outputDirectory = null) : IProgramRunner
{
    internal const int OutputLines = 20;
    private const int MaximumLineLength = 300;
    private const int ReadFromTheEnd = 8192;

    // Colors, cursor movements and titles, which scripts write for a terminal.
    private static readonly Regex TerminalCodes = new(@"\x1B(\[[0-9;?]*[ -/]*[@-~]|\][^\x07\x1B]*(\x07|\x1B\\)|.)");

    private readonly string _home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly string _searchPath = searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

    public bool CanRun(string program)
    {
        var file = ProgramCommand.ExpandHome(program, _home);
        return OperatingSystem.IsLinux()
            && ProgramCommand.IsFullPath(program)
            && File.Exists(file)
            && (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    public RunningProgram Start(ProgramCommand command)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("Programs are run on Linux only.");
        }

        if (!ProgramCommand.IsFullPath(command.Program))
        {
            throw new ArgumentException($"'{command.Program}' is not a full path.");
        }

        var file = ProgramCommand.ExpandHome(command.Program, _home);
        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"There is no program at {file}.");
        }

        var environment = Environment.GetEnvironmentVariables()
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty);
        environment["PATH"] = ExtendSearchPath(_searchPath, _home);

        var folder = outputDirectory
            ?? (Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime && Directory.Exists(runtime)
                ? runtime
                : Path.GetTempPath());
        var output = Path.Combine(folder, $"meerkat-wakeonlan-{Guid.NewGuid():N}.log");
        string[] arguments = [file, .. command.Arguments.Select(argument => ProgramCommand.ExpandHome(argument, _home))];
        try
        {
            var (exit, end) = LinuxSpawn.Start(file, arguments, environment, _home, output);
            return new RunningProgram(FollowAsync(exit, output), end);
        }
        catch (Win32Exception exception)
        {
            File.Delete(output);
            throw new Win32Exception(exception.NativeErrorCode, $"{file} could not be started: {new Win32Exception(exception.NativeErrorCode).Message}");
        }
    }

    // Started by the desktop at sign-in, Meerkat may lack the folders a shell would add, which the tools a
    // script calls may be in.
    internal static string ExtendSearchPath(string searchPath, string home)
    {
        var folders = searchPath.Split(':', StringSplitOptions.RemoveEmptyEntries).ToList();
        var ownPrograms = $"{home.TrimEnd('/')}/.local/bin";
        if (!folders.Contains(ownPrograms))
        {
            folders.Insert(0, ownPrograms);
        }

        string[] usual = ["/usr/local/bin", "/usr/bin", "/bin"];
        folders.AddRange(usual.Where(folder => !folders.Contains(folder)));
        return string.Join(':', folders);
    }

    internal static string Tail(string output) => string.Join('\n', TerminalCodes.Replace(output, string.Empty)
        .Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line.TrimEnd())
        .Where(line => line.Length > 0)
        .TakeLast(OutputLines)
        .Select(line => line.Length > MaximumLineLength ? line[..MaximumLineLength] + "…" : line));

    private static async Task<ProgramExit> FollowAsync(Task<int> exit, string output)
    {
        var exitCode = await exit.ConfigureAwait(false);
        try
        {
            using var stream = new FileStream(output, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(Math.Max(0, stream.Length - ReadFromTheEnd), SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var tail = Tail(await reader.ReadToEndAsync().ConfigureAwait(false));
            File.Delete(output);
            return new ProgramExit(exitCode, tail);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // How the program ended matters more than what it said.
            return new ProgramExit(exitCode, string.Empty);
        }
    }
}
