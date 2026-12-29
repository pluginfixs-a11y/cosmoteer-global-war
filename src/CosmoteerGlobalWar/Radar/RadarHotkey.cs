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
        if (!GlobalWarHotkeySyntax.TryParseRadarHotkey(text, out _, out string keyName))
        {
            return false;
        }
        return GlobalWarHotkey.TryParse(keyName, out _);
    }

    public static bool TryCreate(string? text, InputContext context, out CustomInput? input)
    {
        input = null;
        if (context == null || !GlobalWarHotkeySyntax.TryParseRadarHotkey(text, out string modifier, out string keyName))
        {
            return false;
        }
        if (!GlobalWarHotkey.TryParse(keyName, out ViKey key))
        {
            return false;
        }
        if (modifier.Length == 0)
        {
            input = new CustomInput(context, key);
            return true;
        }
        if (modifier == "Shift")
        {
            input = new CustomInput(context, ViKey.Shift, key);
            return true;
        }
        if (modifier == "Control")
        {
            input = new CustomInput(context, ViKey.Control, key);
            return true;
        }
        if (modifier == "Alt")
        {
            input = new CustomInput(context, ViKey.Alt, key);
            return true;
        }
        return false;
    }
}
