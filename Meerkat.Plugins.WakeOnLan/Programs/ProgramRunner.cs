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

/// <summary>Runs the programs of the user: on Linux with posix_spawn, on Windows with CreateProcess. Never through a shell.</summary>
/// <param name="home">The user's home folder, where programs are started.</param>
/// <param name="searchPath">The PATH of Meerkat.</param>
/// <param name="outputDirectory">Where the output of a running program is collected.</param>
public sealed class ProgramRunner(string? home = null, string? searchPath = null, string? outputDirectory = null) : IProgramRunner
{
    internal const int OutputLines = 20;
    private const int MaximumLineLength = 300;
    private const int ReadFromTheEnd = 8192;

    // ERROR_BAD_EXE_FORMAT: the file is there, but Windows cannot start it.
    private const int NotAProgram = 193;

    // Only programs: "script.cmd" would be started by cmd.exe, which reads the arguments once more, and that is a shell.
    private static readonly string[] WindowsProgramEndings = [".exe", ".com"];

    // Colors, cursor movements and titles, which scripts write for a terminal.
    private static readonly Regex TerminalCodes = new(@"\x1B(\[[0-9;?]*[ -/]*[@-~]|\][^\x07\x1B]*(\x07|\x1B\\)|.)");

    private readonly string _home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly string _searchPath = searchPath ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

    public bool CanRun(string program) =>
        (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
        && ProgramCommand.IsFullPath(program)
        && Executable(ProgramCommand.ExpandHome(program, _home)) is not null;

    public RunningProgram Start(ProgramCommand command)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Programs are run on Linux and Windows only.");
        }

        if (!ProgramCommand.IsFullPath(command.Program))
        {
            throw new ArgumentException($"'{command.Program}' is not a full path.");
        }

        var named = ProgramCommand.ExpandHome(command.Program, _home);
        var file = OperatingSystem.IsWindows() ? Executable(named) : File.Exists(named) ? named : null;
        if (file is null)
        {
            if (!File.Exists(named))
            {
                throw new FileNotFoundException($"There is no program at {named}.");
            }

            // Only on Windows: a file that is there, but no program. On Linux the system refuses what may not be run.
            throw new Win32Exception(NotAProgram, $"{named} could not be started: it is not a program ({string.Join(" or ", WindowsProgramEndings)}).");
        }

        // The names of variables do not differ in case on Windows: "Path" and "PATH" are one.
        var environment = new Dictionary<string, string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var entry in Environment.GetEnvironmentVariables().Cast<DictionaryEntry>())
        {
            environment[(string)entry.Key] = (string?)entry.Value ?? string.Empty;
        }

        environment["PATH"] = ExtendSearchPath(_searchPath, _home, OperatingSystem.IsWindows(), SystemFolder());

        var output = Path.Combine(OutputFolder(), $"meerkat-wakeonlan-{Guid.NewGuid():N}.log");
        string[] arguments = [file, .. command.Arguments.Select(argument => ProgramCommand.ExpandHome(argument, _home))];
        try
        {
            (Task<int> Exit, Action End) spawned;
            if (OperatingSystem.IsWindows())
            {
                spawned = WindowsSpawn.Start(file, arguments, environment, _home, output);
            }
            else if (OperatingSystem.IsLinux())
            {
                spawned = LinuxSpawn.Start(file, arguments, environment, _home, output);
            }
            else
            {
                throw new PlatformNotSupportedException("Programs are run on Linux and Windows only.");
            }

            return new RunningProgram(FollowAsync(spawned.Exit, output), spawned.End);
        }
        catch (Win32Exception exception)
        {
            File.Delete(output);
            throw new Win32Exception(exception.NativeErrorCode, $"{file} could not be started: {new Win32Exception(exception.NativeErrorCode).Message}");
        }
    }

    /// <summary>
    /// The file to start for a path that is there: on Linux the file itself if it may be run, on Windows the
    /// file itself if it is a program, or the same name with the ending of a program, as Windows would do.
    /// Null where there is nothing to run.
    /// </summary>
    internal static string? Executable(string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            return File.Exists(file) && OperatingSystem.IsLinux()
                && (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0
                    ? file
                    : null;
        }

        if (HasWindowsProgramEnding(file) && File.Exists(file))
        {
            return file;
        }

        return WindowsProgramEndings.Select(ending => file + ending).FirstOrDefault(File.Exists);
    }

    private static bool HasWindowsProgramEnding(string file) =>
        OperatingSystem.IsWindows() && WindowsProgramEndings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    // Where the output of a running program is collected: below the runtime folder of the user on Linux, in
    // the folder for temporary files of the user (not shared with others) otherwise.
    private string OutputFolder() =>
        outputDirectory
        ?? (OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } runtime && Directory.Exists(runtime)
            ? runtime
            : Path.GetTempPath());

    private static string SystemFolder() => OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : string.Empty;

    /// <summary>
    /// Started by the desktop at sign-in, Meerkat may lack the folders a shell would add, which the tools a
    /// script calls may be in: those of the user's own programs first, and the usual ones of the system last.
    /// </summary>
    /// <param name="systemFolder">The folder of Windows, such as C:\Windows; only used on Windows.</param>
    internal static string ExtendSearchPath(string searchPath, string home, bool isWindows, string systemFolder)
    {
        var separator = isWindows ? ';' : ':';
        var folders = searchPath.Split(separator, StringSplitOptions.RemoveEmptyEntries).ToList();
        var comparer = isWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var ownPrograms = isWindows
            ? $"{home.TrimEnd('\\', '/')}\\.local\\bin"
            : $"{home.TrimEnd('/')}/.local/bin";
        if (!folders.Contains(ownPrograms, comparer))
        {
            folders.Insert(0, ownPrograms);
        }

        string[] usual = isWindows && systemFolder.Length > 0
            ? [$"{systemFolder.TrimEnd('\\')}\\System32", systemFolder.TrimEnd('\\')]
            : isWindows ? [] : ["/usr/local/bin", "/usr/bin", "/bin"];
        folders.AddRange(usual.Where(folder => !folders.Contains(folder, comparer)));
        return string.Join(separator, folders);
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
