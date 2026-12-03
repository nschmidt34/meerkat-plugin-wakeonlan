using System.Globalization;

namespace Meerkat.Plugins.WakeOnLan.Waking;

public sealed record WakeLogEntry(DateTimeOffset At, string Machine, string Text, bool IsFailure)
{
    public string Time => At.ToString("dd MMM HH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>
/// What was sent and what came of it, kept in a small file of its own so that it is still there after a
/// restart. Passwords never get into it. A file that cannot be written costs the history, nothing else.
/// </summary>
public sealed class WakeLog
{
    private const int Kept = 200;
    private const long MaximumBytes = 64 * 1024;

    private readonly string? _path;
    private readonly TimeProvider _time;
    private readonly List<WakeLogEntry> _entries = [];

    /// <param name="path">Null keeps the log in memory only.</param>
    public WakeLog(string? path, TimeProvider time)
    {
        _path = path;
        _time = time;
        Read();
    }

    public event EventHandler? Changed;

    /// <summary>The newest first.</summary>
    public IReadOnlyList<WakeLogEntry> Entries => _entries;

    /// <summary>Where the state of programs belongs on Linux.</summary>
    public static string DefaultPath
    {
        get
        {
            var state = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            if (string.IsNullOrEmpty(state) || !Path.IsPathRooted(state))
            {
                state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
            }

            return Path.Combine(state, "Meerkat", "wakeonlan.log");
        }
    }

    public void Add(string machine, string text, bool isFailure = false)
    {
        var entry = new WakeLogEntry(_time.GetLocalNow(), OneLine(machine), OneLine(text), isFailure);
        _entries.Insert(0, entry);
        if (_entries.Count > Kept)
        {
            _entries.RemoveRange(Kept, _entries.Count - Kept);
        }

        Write(entry);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string OneLine(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private static string Line(WakeLogEntry entry) =>
        $"{entry.At.ToString("O", CultureInfo.InvariantCulture)}\t{(entry.IsFailure ? "failed" : "ok")}\t{entry.Machine}\t{entry.Text}\n";

    private void Read()
    {
        if (_path is null || !File.Exists(_path))
        {
            return;
        }

        try
        {
            foreach (var line in File.ReadLines(_path))
            {
                var fields = line.Split('\t', 4);
                if (fields.Length == 4 && DateTimeOffset.TryParse(fields[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at))
                {
                    _entries.Add(new WakeLogEntry(at, fields[2], fields[3], fields[1] == "failed"));
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }

        _entries.Reverse();
        if (_entries.Count > Kept)
        {
            _entries.RemoveRange(Kept, _entries.Count - Kept);
        }
    }

    private void Write(WakeLogEntry entry)
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.AppendAllText(_path, Line(entry));

            // Grown too large, the file starts over with the newer half.
            if (new FileInfo(_path).Length > MaximumBytes)
            {
                File.WriteAllText(_path, string.Concat(_entries.Take(Kept / 2).Reverse().Select(Line)));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
