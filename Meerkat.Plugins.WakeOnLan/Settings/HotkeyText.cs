using System.Globalization;

namespace Meerkat.Plugins.WakeOnLan.Settings;

/// <summary>
/// A combination of keys as Meerkat writes it. Only ones Meerkat is sure to understand are taken: it stores
/// no settings at all while a hotkey of a widget cannot be read.
/// </summary>
public static class HotkeyText
{
    /// <returns>The combination written the usual way, or null: one or more of Ctrl, Alt, Shift and Win, then A to Z, 0 to 9 or F1 to F24.</returns>
    public static string? Normalize(string? text)
    {
        var parts = (text ?? string.Empty).Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return null;
        }

        var modifiers = new HashSet<string>();
        foreach (var part in parts[..^1])
        {
            var modifier = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => "Ctrl",
                "ALT" => "Alt",
                "SHIFT" => "Shift",
                "WIN" or "WINDOWS" => "Win",
                _ => null,
            };
            if (modifier is null)
            {
                return null;
            }

            modifiers.Add(modifier);
        }

        var key = parts[^1].ToUpperInvariant();
        var isKey = (key.Length == 1 && (char.IsAsciiLetterUpper(key[0]) || char.IsAsciiDigit(key[0])))
            || (key.Length is 2 or 3 && key[0] == 'F' && key[1] != '0'
                && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 24);
        string[] order = ["Ctrl", "Alt", "Shift", "Win"];
        return isKey ? string.Join('+', order.Where(modifiers.Contains).Append(key)) : null;
    }
}
