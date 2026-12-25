using System;
using System.Collections.Generic;
using System.Text;

namespace GlobalWar;

internal sealed class PatchReport
{
    private readonly List<string> _lines = new List<string>();
    public int Failures { get; private set; }

    public void Ok(string name, string? detail = null)
    {
        string line = "PATCH " + name + " ok" + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")");
        _lines.Add(line);
        ModEntry.Log(line);
    }

    public void Fail(string name, Exception ex)
    {
        Failures++;
        string line = "PATCH " + name + " FAILED: " + ex.GetType().Name + ": " + ex.Message;
        _lines.Add(line);
        ModEntry.Log(line);
    }

    public string Summary()
    {
        var sb = new StringBuilder();
        sb.Append("PATCHES applied=").Append(_lines.Count - Failures).Append(" failed=").Append(Failures);
        foreach (string line in _lines)
        {
            sb.Append(Environment.NewLine).Append("  ").Append(line);
        }
        return sb.ToString();
    }
}
