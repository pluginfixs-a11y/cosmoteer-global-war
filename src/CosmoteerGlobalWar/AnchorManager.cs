using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Ships;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships.Parts.Logic;
using Cosmoteer.Ships.Parts.Resources;
using Cosmoteer.Ships.Parts.UI;
using Cosmoteer.Simulation;
using GlobalWar.Core.Stations;
using GlobalWar.Core.World;

namespace GlobalWar;

/// <summary>8.7 (O-14): per-ship anchor runtime state; never serialized (CWT, reset on logical time rewind).</summary>
internal sealed class ShipAnchorRuntime
{
    public readonly AnchorState State = new AnchorState();
    public bool EverHadAnchor;
    public float DrainAccumulator;
}

/// <summary>
/// 8.7 (O-14): the mod side of the <c>globalwar.station_anchor</c> part and GlobalWar solar gravity.
/// Runs inside the existing SimRoot.FixedUpdate postfix (no new Harmony targets; patches stay 32).
/// Anchor: holds a ship at its activation point (Activating pull -> Anchored pin), drains the part's
/// battery (vanilla ResourceStorage, refilled by crew from reactors), drops the hold when the part is
/// destroyed, the on/off toggle is off or the battery is empty. Gravity: anchor-capable stations near
/// the sun drift without an active anchor (vanilla has no gravity; ordinary ships/stations are untouched).
/// </summary>
internal static class AnchorManager
{
    public const string AnchorPartIdText = "globalwar.station_anchor";
    public const string AnchorStationBlueprintIdText = "globalwar.anchor_station";
    private const float FixedDtMin = 0.001f;
    private const float FixedDtMax = 0.1f;

    private static readonly Lazy<ID<PartRules>> AnchorPartIdLazy = new Lazy<ID<PartRules>>(() => new ID<PartRules>(AnchorPartIdText));
    private static readonly Lazy<ID<PartComponentRules>> BatteryStorageIdLazy =
        new Lazy<ID<PartComponentRules>>(() => new ID<PartComponentRules>("BatteryStorage"));
    private static readonly Lazy<ID<PartComponentRules>> IsOperationalIdLazy =
        new Lazy<ID<PartComponentRules>>(() => new ID<PartComponentRules>("IsOperational"));
    private static readonly Lazy<ID<PartToggleGuiRules>> OnOffToggleIdLazy =
        new Lazy<ID<PartToggleGuiRules>>(() => new ID<PartToggleGuiRules>("on_off"));

    private static readonly ConditionalWeakTable<Ship, ShipAnchorRuntime> States = new ConditionalWeakTable<Ship, ShipAnchorRuntime>();
    private static readonly ConditionalWeakTable<Ship, ShipAnchorRuntime>.CreateValueCallback StateFactory = static _ => new ShipAnchorRuntime();
    // iceman-06 perf: cache "can carry an anchor" per ShipRules (O(1) skip for every ordinary ship).
    private sealed class RulesAnchorCapability
    {
        public bool CanAnchor;
    }
    private static readonly ConditionalWeakTable<ShipRules, RulesAnchorCapability> RulesCapabilities = new ConditionalWeakTable<ShipRules, RulesAnchorCapability>();
    private static int _tickErrors;
    private static int _loggedActive;
    private static int _loggedAnchored;

    public static bool IsAnchorPart(Part? part)
    {
        return part != null && part.Rules != null && part.Rules.ID == AnchorPartIdLazy.Value;
    }

    private static bool IsAnchorBlueprintRules(ShipRules? rules)
    {
        return rules != null && string.Equals(rules.ID.ToString(), AnchorStationBlueprintIdText, StringComparison.Ordinal);
    }

    public static bool IsAnchorBlueprint(Ship ship)
    {
        return ship?.Rules != null && IsAnchorBlueprintRules(ship.Rules);
    }

    private static bool RulesCanAnchor(ShipRules? rules)
    {
        if (rules == null) return false;
        if (RulesCapabilities.TryGetValue(rules, out RulesAnchorCapability? cached)) return cached.CanAnchor;
        bool can;
        try
        {
            can = IsAnchorBlueprintRules(rules)
                || (rules.PartsByID != null && rules.PartsByID.ContainsKey(AnchorPartIdLazy.Value));
        }
        catch
        {
            can = false;
        }
        RulesCapabilities.Add(rules, new RulesAnchorCapability { CanAnchor = can });
        return can;
    }

    /// <summary>The anchor part is alive and currently operational (power toggle on + battery present).</summary>
    public static bool IsActiveAnchorPart(Part? part)
    {
        if (part == null || part.IsDestroyed || part.Health <= 0 || !IsAnchorPart(part))
        {
            return false;
        }
        try
        {
            PartUIToggle? toggle = PartUIToggle.GetOnPart(part, OnOffToggleIdLazy.Value);
            if (toggle == null || !toggle.IsToggleOn)
            {
                return false;
            }
            if (part.TryGetComponent<IPartComponentToggle>(IsOperationalIdLazy.Value, out IPartComponentToggle? op) && op != null)
            {
                return op.IsToggleOn;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True when the ship has at least one active (live, toggled on, powered) anchor part.</summary>
    public static bool HasActiveAnchor(Ship? ship)
    {
        if (ship == null) return false;
        try
        {
            if (!RulesCanAnchor(ship.Rules)) return false;
            foreach (Part part in ship.Parts)
            {
                if (IsActiveAnchorPart(part)) return true;
            }
        }
        catch
        {
            // Disposed ship: no anchor.
        }
        return false;
    }

    /// <summary>True when the ship carries an anchor part at all (even if toggled off / unpowered).</summary>
    public static bool HasAnchorPart(Ship? ship)
    {
        if (ship == null) return false;
        try
        {
            if (!RulesCanAnchor(ship.Rules)) return false;
            foreach (Part part in ship.Parts)
            {
                if (!part.IsDestroyed && IsAnchorPart(part)) return true;
            }
        }
        catch
        {
            // ignore disposed
        }
        return false;
    }

    public static void Tick(SimRoot sim)
    {
        if (sim == null) return;
        Cosmoteer.Game.GameRoot? game = sim.Game;
        if (game == null) return;
        // Multiplayer: anchors/gravity are local physics, not synced (stage 13) - fail-closed off.
        if (game.NetManager != null && game.NetManager.IsMultiplayer) return;
        if (game.Mode is not GlobalWarGameModeManager gm || gm.State?.World == null) return;
        double now = sim.LogicalTime.Seconds;
        float dt = 0f;
        try
        {
            dt = (float)sim.FixedUpdater.Interval.Seconds;
        }
        catch
        {
            dt = 0f;
        }
        if (!float.IsFinite(dt) || dt <= 0f) return;
        if (dt < FixedDtMin) dt = FixedDtMin;
        if (dt > FixedDtMax) dt = FixedDtMax;

        int activeCount = 0;
        int anchoredCount = 0;
        foreach (Ship ship in sim.Ships)
        {
            if (ship == null) continue;
            try
            {
                if (ship.IsDisposed || !ship.ExistsInSim(sim) || ship.Rules == null) continue;
                if (ship.IsJunk || ship.Rules.IsAsteroid) continue;
                // iceman-06 perf: ordinary ships are skipped before touching the CWT state.
                if (!RulesCanAnchor(ship.Rules)) continue;
                var body = ship.Physics?.Body;
                if (body == null) continue;

                ShipAnchorRuntime rt = States.GetValue(ship, StateFactory);
                bool stationBlueprint = IsAnchorBlueprintRules(ship.Rules);
                Part? activePart = null;
                foreach (Part part in ship.Parts)
                {
                    if (part == null || !IsAnchorPart(part)) continue;
                    // iceman-02 minor: a destroyed anchor part still makes the ship anchor-capable after
                    // a fresh CWT (load/recreate), so gravity keeps pulling it.
                    rt.EverHadAnchor = true;
                    if (activePart == null && IsActiveAnchorPart(part))
                    {
                        activePart = part;
                    }
                }
                if (!rt.EverHadAnchor && stationBlueprint)
                {
                    rt.EverHadAnchor = true;
                }
                if (!rt.EverHadAnchor)
                {
                    continue;
                }

                float batteryFraction = 0f;
                ResourceStorage? battery = null;
                if (activePart != null && activePart.TryGetComponent<ResourceStorage>(BatteryStorageIdLazy.Value, out ResourceStorage? storage) && storage != null)
                {
                    battery = storage;
                    int max = storage.MaxResources;
                    batteryFraction = max > 0 ? Math.Clamp((float)storage.Resources / max, 0f, 1f) : 0f;
                }
                bool active = activePart != null;
                var wc = body.WorldCenter;
                var pos = new WorldVector2((float)wc.X, (float)wc.Y);
                var velN = body.LinearVelocity;
                var vel = new WorldVector2(velN.X, velN.Y);
                WorldVector2 desired = AnchorRules.Step(rt.State, active, batteryFraction, pos, vel, dt, now);
                if (rt.State.Phase == AnchorPhase.Off)
                {
                    // iceman-02 minor: no fractional drain may leak across a reset/deactivation edge.
                    rt.DrainAccumulator = 0f;
                }
                if (rt.State.Phase != AnchorPhase.Off)
                {
                    // Desired velocity is applied directly (like TunnelManager.AlignTick); physics runs next tick.
                    body.LinearVelocity = new System.Numerics.Vector2(desired.X, desired.Y);
                    body.AngularVelocity = 0f;
                    if (rt.State.Phase == AnchorPhase.Anchored) anchoredCount++; else activeCount++;
                    if (battery != null)
                    {
                        rt.DrainAccumulator += AnchorRules.DrainRate(rt.State.Phase) * dt;
                        if (rt.DrainAccumulator >= 1f)
                        {
                            int whole = (int)rt.DrainAccumulator;
                            rt.DrainAccumulator -= whole;
                            battery.AddResources(-whole);
                        }
                    }
                    continue;
                }
                if (!rt.EverHadAnchor)
                {
                    continue;
                }
                // No active hold: GlobalWar solar gravity pulls anchor-capable stations toward the sun.
                WorldVector2 accel = SolarGravityRules.AccelerationAt(pos);
                if (accel.X != 0f || accel.Y != 0f)
                {
                    var cur = body.LinearVelocity;
                    body.LinearVelocity = new System.Numerics.Vector2(cur.X + accel.X * dt, cur.Y + accel.Y * dt);
                }
            }
            catch (Exception ex)
            {
                _tickErrors++;
                if (_tickErrors <= 5 || _tickErrors % 100 == 0)
                {
                    ModEntry.Log("ANCHOR tick error ship=" + (ship != null ? ship.UniqueID.ToString() : "null") + " #" + _tickErrors.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
        if (activeCount != _loggedActive || anchoredCount != _loggedAnchored)
        {
            _loggedActive = activeCount;
            _loggedAnchored = anchoredCount;
            if (activeCount + anchoredCount > 0)
            {
                ModEntry.Log("ANCHOR active=" + activeCount.ToString(CultureInfo.InvariantCulture)
                    + " anchored=" + anchoredCount.ToString(CultureInfo.InvariantCulture));
            }
        }
    }
}
