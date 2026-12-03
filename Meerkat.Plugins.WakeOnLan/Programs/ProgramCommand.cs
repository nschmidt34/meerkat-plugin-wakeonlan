namespace Meerkat.Plugins.WakeOnLan.Programs;

/// <summary>
/// A program on this computer the user set up, and what it is given. It is run as it is, without a shell:
/// every argument arrives as one argument, whatever it contains.
/// </summary>
public sealed record ProgramCommand
{
    /// <summary>The full path; a leading "~/" stands for the home folder.</summary>
    public string Program { get; init; } = string.Empty;

    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>The name of the file, to speak of the program.</summary>
    public string Name() => Path.GetFileName(Program.TrimEnd('/')) is { Length: > 0 } name ? name : Program;

    /// <summary>The whole of it, to show what is going to be run. Only for reading: nothing parses it.</summary>
    public string Display() =>
        string.Join(' ', Arguments.Prepend(Program).Select(part => part.Length == 0 || part.Any(char.IsWhiteSpace) ? $"\"{part}\"" : part));

    public bool Equals(ProgramCommand? other) =>
        other is not null && Program == other.Program && Arguments.SequenceEqual(other.Arguments);

    public override int GetHashCode() => Arguments.Aggregate(Program.GetHashCode(StringComparison.Ordinal), HashCode.Combine);

    /// <summary>Whether it says where it is, so that no folder of PATH or current folder decides what runs.</summary>
    public static bool IsFullPath(string path) => path.StartsWith('/') || path.StartsWith("~/", StringComparison.Ordinal);

    /// <summary>"~" and "~/..." stand for the home folder; nothing else is expanded.</summary>
    public static string ExpandHome(string text, string home) =>
        text == "~" ? home
        : text.StartsWith("~/", StringComparison.Ordinal) ? $"{home.TrimEnd('/')}{text[1..]}"
        : text;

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
