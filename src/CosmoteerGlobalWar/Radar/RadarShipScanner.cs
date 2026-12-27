using System;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Sensors;
using GlobalWar.Core.Radar;

namespace GlobalWar;

internal sealed class ShipRadarScan
{
    public int RadarBlocks { get; set; }
    public int PartCount { get; set; }
    public int PartSignature { get; set; }
    public string Name { get; set; } = "";
    public float BoundRadius { get; set; }
}

internal static class RadarShipScanner
{
    public static ShipRadarScan Scan(Ship ship)
    {
        var scan = new ShipRadarScan
        {
            Name = SafeName(ship),
            PartCount = ship.Parts != null ? ship.Parts.Count : 0,
            PartSignature = ship.Parts != null ? ship.Parts.Count : 0,
            BoundRadius = ship.WorldBoundingRadius
        };
        int blocks = 0;
        if (ship.Parts != null)
        {
            for (int i = 0; i < ship.Parts.Count; i++)
            {
                Part part = ship.Parts[i];
                if (part == null || part.IsDestroyed || part.Components == null)
                {
                    continue;
                }
                for (int c = 0; c < part.Components.Count; c++)
                {
                    PartComponent component = part.Components[c];
                    if (component is Sensor sensor && sensor.IsOperational)
                    {
                        string id = part.Rules != null && part.Rules.ID != null ? part.Rules.ID.ToString() : "";
                        if (!IsControlRoom(id))
                        {
                            blocks++;
                        }
                    }
                }
            }
        }
        scan.RadarBlocks = blocks;
        return scan;
    }

    public static bool IsControlRoom(string id)
    {
        return id.IndexOf("control_room", StringComparison.OrdinalIgnoreCase) >= 0
            || id.IndexOf("cockpit", StringComparison.OrdinalIgnoreCase) >= 0
            || id.IndexOf("bridge", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string SafeName(Ship ship)
    {
        try
        {
            return ship.Metadata != null && !string.IsNullOrEmpty(ship.Metadata.PlainShipName)
                ? ship.Metadata.PlainShipName
                : ship.Name ?? "";
        }
        catch
        {
            return ship.Name ?? "";
        }
    }

    public static float SignalForNonStrategicShip(Ship ship, RadarTuning tuning)
    {
        float r = ship.WorldBoundingRadius;
        if (r >= 260f) return tuning.SignalLarge;
        if (r >= 120f) return tuning.SignalMedium;
        return tuning.SignalSmall;
    }
}
