using System;
using System.Globalization;

namespace GlobalWar.Core.Strategy;

/// <summary>
/// 7.5: single text key format for strategic units in PendingPairs and the real-battle tracker:
/// F&lt;id&gt; (fleet), C&lt;id&gt; (convoy), S&lt;id&gt; (station). Strict: digits only, id &gt; 0.
/// </summary>
public static class StrategyUnitKey
{
    public static string Text(StrategyRecordKind kind, int id)
    {
        if (id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id), "Record id must be positive");
        }
        char prefix = kind switch
        {
            StrategyRecordKind.Fleet => 'F',
            StrategyRecordKind.Convoy => 'C',
            StrategyRecordKind.Station => 'S',
            _ => throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported strategy record kind: " + kind)
        };
        return prefix + id.ToString(CultureInfo.InvariantCulture);
    }

    public static bool TryParse(string? key, out StrategyRecordKind kind, out int id)
    {
        kind = StrategyRecordKind.Fleet;
        id = 0;
        if (string.IsNullOrEmpty(key) || key!.Length < 2 || key.Length > 11)
        {
            return false;
        }
        switch (key[0])
        {
            case 'F':
                kind = StrategyRecordKind.Fleet;
                break;
            case 'C':
                kind = StrategyRecordKind.Convoy;
                break;
            case 'S':
                kind = StrategyRecordKind.Station;
                break;
            default:
                return false;
        }
        for (int i = 1; i < key.Length; i++)
        {
            if (key[i] < '0' || key[i] > '9')
            {
                return false;
            }
        }
        return int.TryParse(key.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
    }

    public static bool IsStation(string? key)
    {
        return !string.IsNullOrEmpty(key) && key![0] == 'S' && TryParse(key, out StrategyRecordKind kind, out _) && kind == StrategyRecordKind.Station;
    }
}
