using System;
using Cosmoteer.Input;
using Halfling.Input;

namespace GlobalWar;

/// <summary>Parses radar hotkeys like "O", "Shift+O", "Ctrl+O", "Alt+O" into CustomInput.</summary>
internal static class RadarHotkey
{
    /// <summary>Pure syntax check for config validation (no input context / CustomInput needed).</summary>
    public static bool IsValid(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        string[] parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Length > 2)
        {
            return false;
        }
        if (!GlobalWarHotkey.TryParse(parts[parts.Length - 1], out _))
        {
            return false;
        }
        if (parts.Length == 1)
        {
            return true;
        }
        string mod = parts[0];
        return mod.Equals("Shift", StringComparison.OrdinalIgnoreCase)
            || mod.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
            || mod.Equals("Control", StringComparison.OrdinalIgnoreCase)
            || mod.Equals("Alt", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryCreate(string? text, InputContext context, out CustomInput? input)
    {
        input = null;
        if (string.IsNullOrWhiteSpace(text) || context == null)
        {
            return false;
        }
        string[] parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Length > 2)
        {
            return false;
        }
        string keyName = parts[parts.Length - 1];
        if (!GlobalWarHotkey.TryParse(keyName, out ViKey key))
        {
            return false;
        }
        if (parts.Length == 2)
        {
            string mod = parts[0];
            if (mod.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                input = new CustomInput(context, ViKey.Shift, key);
                return true;
            }
            if (mod.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || mod.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                input = new CustomInput(context, ViKey.Control, key);
                return true;
            }
            if (mod.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                input = new CustomInput(context, ViKey.Alt, key);
                return true;
            }
            return false;
        }
        input = new CustomInput(context, key);
        return true;
    }
}
