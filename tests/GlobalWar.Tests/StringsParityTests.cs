using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace GlobalWar.Tests;

public class StringsParityTests
{
    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "mod", "strings", "ru.rules")))
            {
                return dir;
            }
            dir = Path.GetDirectoryName(dir);
        }
        throw new InvalidOperationException("Repo root with mod/strings not found from " + AppContext.BaseDirectory);
    }

    private static List<(string Key, string Value)> Parse(string text)
    {
        var result = new List<(string, string)>();
        var regex = new Regex("^\\s*([A-Za-z_][A-Za-z0-9_]*)\\s*=\\s*\"(.*)\"\\s*$", RegexOptions.Multiline);
        foreach (Match m in regex.Matches(text))
        {
            result.Add((m.Groups[1].Value, m.Groups[2].Value));
        }
        return result;
    }

    private static string Placeholders(string value)
    {
        var list = new List<string>();
        foreach (Match m in Regex.Matches(value, "\\{[0-9]+(?:[^}]*)?\\}"))
        {
            list.Add(m.Value);
        }
        return string.Join("|", list);
    }

    [Fact]
    public void RuEn_KeysAndPlaceholders_MatchInOrder()
    {
        string root = FindRepoRoot();
        var ru = Parse(File.ReadAllText(Path.Combine(root, "mod", "strings", "ru.rules")));
        var en = Parse(File.ReadAllText(Path.Combine(root, "mod", "strings", "en.rules")));
        Assert.True(ru.Count > 200, "unexpectedly few ru keys: " + ru.Count);
        Assert.Equal(ru.Count, en.Count);
        for (int i = 0; i < ru.Count; i++)
        {
            Assert.Equal(ru[i].Key, en[i].Key);
            Assert.Equal(Placeholders(ru[i].Value), Placeholders(en[i].Value));
        }
    }

    [Fact]
    public void RuEn_PlayerTexts_NoSlopSymbols()
    {
        string root = FindRepoRoot();
        foreach (string file in new[] { "ru.rules", "en.rules" })
        {
            var entries = Parse(File.ReadAllText(Path.Combine(root, "mod", "strings", file)));
            foreach ((string key, string value) in entries)
            {
                Assert.DoesNotContain('\u00B7', value); // middle dot
                Assert.DoesNotContain('\u2014', value); // em dash
                foreach (Rune r in value.EnumerateRunes())
                {
                    Assert.True(r.Value <= 0xFFFF, "astral/emoji character in " + file + " key " + key + ": U+" + r.Value.ToString("X"));
                }
            }
        }
    }

    [Fact]
    public void SettingsKeys_ExistsInBothLanguages()
    {
        string root = FindRepoRoot();
        foreach (string key in new[] { "SettingsLoadError", "SettingsInvalidGeneric", "SettingsMultiplayerLocked", "SettingsApplyError" })
        {
            Assert.Contains(key + " =", File.ReadAllText(Path.Combine(root, "mod", "strings", "ru.rules")));
            Assert.Contains(key + " =", File.ReadAllText(Path.Combine(root, "mod", "strings", "en.rules")));
        }
    }
}
