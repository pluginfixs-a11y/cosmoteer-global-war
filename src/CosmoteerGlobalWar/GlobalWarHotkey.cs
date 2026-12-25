using System;
using System.Globalization;
using Halfling.Input;

namespace GlobalWar;

internal static class GlobalWarHotkey
{
    public static bool TryParse(string? text, out ViKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        string trimmed = text.Trim();
        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }
        if (!Enum.TryParse<ViKey>(trimmed, ignoreCase: true, out ViKey parsed))
        {
            return false;
        }
        if (!Enum.IsDefined(typeof(ViKey), parsed))
        {
            return false;
        }
        string? canonicalName = Enum.GetName(typeof(ViKey), parsed);
        if (canonicalName == null || !string.Equals(canonicalName, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        key = parsed;
        return true;
    }
}
