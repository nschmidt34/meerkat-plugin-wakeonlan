namespace Meerkat.Plugins.WakeOnLan.Programs;

/// <summary>
/// A program on this computer the user set up, and what it is given. It is run as it is, without a shell:
/// every argument arrives as one argument, whatever it contains.
/// </summary>
public sealed record ProgramCommand
{
    /// <summary>The full path; a leading "~/" (on Windows also "~\") stands for the home folder.</summary>
    public string Program { get; init; } = string.Empty;

    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>The name of the file, to speak of the program.</summary>
    public string Name() =>
        Path.GetFileName(Program.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } name ? name : Program;

    /// <summary>The whole of it, to show what is going to be run. Only for reading: nothing parses it.</summary>
    public string Display() =>
        string.Join(' ', Arguments.Prepend(Program).Select(part => part.Length == 0 || part.Any(char.IsWhiteSpace) ? $"\"{part}\"" : part));

    public bool Equals(ProgramCommand? other) =>
        other is not null && Program == other.Program && Arguments.SequenceEqual(other.Arguments);

    public override int GetHashCode() => Arguments.Aggregate(Program.GetHashCode(StringComparison.Ordinal), HashCode.Combine);

    /// <summary>
    /// What a full path looks like on this system, to show where one is asked for: "/usr/local/bin/name" on
    /// Linux, "C:\Tools\name.exe" on Windows, and in both a path below the home folder.
    /// </summary>
    public static string FullPathExample =>
        OperatingSystem.IsWindows() ? "C:\\Tools\\name.exe or ~\\bin\\name.exe" : "/usr/local/bin/name or ~/.local/bin/name";

    /// <summary>
    /// Whether it says where it is, so that no folder of PATH or current folder decides what runs: a path from
    /// the root of the file system, or one below the home folder.
    /// </summary>
    public static bool IsFullPath(string path) =>
        path.StartsWith("~/", StringComparison.Ordinal)
        || (OperatingSystem.IsWindows() ? path.StartsWith("~\\", StringComparison.Ordinal) || Path.IsPathFullyQualified(path) : path.StartsWith('/'));

    /// <summary>"~" and "~/..." (on Windows "~\...", too) stand for the home folder; nothing else is expanded.</summary>
    public static string ExpandHome(string text, string home)
    {
        if (text == "~")
        {
            return home;
        }

        if (!text.StartsWith("~/", StringComparison.Ordinal) && !(OperatingSystem.IsWindows() && text.StartsWith("~\\", StringComparison.Ordinal)))
        {
            return text;
        }

        // The separators of the system, so that "~/bin/tool" is one path on Windows as well.
        var below = text[2..].Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        return $"{home.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)}{Path.DirectorySeparatorChar}{below}";
    }

    /// <summary>From the two fields of the settings: the path, and one argument per line. Null without a path.</summary>
    public static ProgramCommand? Of(string? program, string? argumentLines) =>
        string.IsNullOrWhiteSpace(program)
            ? null
            : new ProgramCommand
            {
                Program = program.Trim(),
                Arguments = (argumentLines ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            };

    // A settings file written by hand may say anything.
    internal static ProgramCommand? Bound(ProgramCommand? command) =>
        string.IsNullOrWhiteSpace(command?.Program)
            ? null
            : new ProgramCommand { Program = command.Program.Trim(), Arguments = [.. (command.Arguments ?? []).Select(argument => argument ?? string.Empty)] };
}
