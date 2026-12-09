using System.Text;

namespace Meerkat.Plugins.WakeOnLan.Programs;

/// <summary>
/// The two texts Windows takes to start a program: one command line, and one block of environment variables.
/// Pure, so that they can be tried on every system.
/// </summary>
internal static class WindowsCommandLine
{
    /// <summary>
    /// The program and its arguments as one text that the usual way of reading it (CommandLineToArgvW, as the C
    /// runtime does) splits into exactly these arguments again, whatever they contain: spaces, quotes and
    /// backslashes before quotes included. The program is quoted always.
    /// </summary>
    public static string Build(string file, IEnumerable<string> arguments)
    {
        var line = new StringBuilder();
        Quote(line, file, always: true);
        foreach (var argument in arguments)
        {
            line.Append(' ');
            Quote(line, argument, always: false);
        }

        return line.ToString();
    }

    /// <summary>"name=value" for each variable, each ended by a null character and the end by another, sorted by name as Windows expects.</summary>
    public static string EnvironmentBlock(IEnumerable<KeyValuePair<string, string>> variables)
    {
        var block = new StringBuilder();
        foreach (var (name, value) in variables.OrderBy(variable => variable.Key, StringComparer.OrdinalIgnoreCase))
        {
            block.Append(name).Append('=').Append(value).Append('\0');
        }

        // Without any variable the block is still two null characters.
        if (block.Length == 0)
        {
            block.Append('\0');
        }

        return block.Append('\0').ToString();
    }

    private static void Quote(StringBuilder line, string argument, bool always)
    {
        if (!always && argument.Length > 0 && argument.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0)
        {
            line.Append(argument);
            return;
        }

        line.Append('"');
        for (var index = 0; ; index++)
        {
            var backslashes = 0;
            while (index < argument.Length && argument[index] == '\\')
            {
                index++;
                backslashes++;
            }

            if (index == argument.Length)
            {
                // Before the closing quote, so that they do not escape it.
                line.Append('\\', backslashes * 2);
                break;
            }

            if (argument[index] == '"')
            {
                line.Append('\\', (backslashes * 2) + 1).Append('"');
            }
            else
            {
                line.Append('\\', backslashes).Append(argument[index]);
            }
        }

        line.Append('"');
    }
}
