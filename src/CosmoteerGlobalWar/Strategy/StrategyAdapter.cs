using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Cosmoteer;
using Cosmoteer.Data;
using Cosmoteer.Game;
using Cosmoteer.Generators.Simulation;
using Cosmoteer.Resources;
using Cosmoteer.Ships.Parts;
using Cosmoteer.Ships;
using Cosmoteer.Ships.AI;
using Cosmoteer.Ships.Commands;
using Cosmoteer.Simulation;
using GlobalWar.Core.Combat;
using GlobalWar.Core.Strategy;
using GlobalWar.Core.World;
using Halfling;
using Halfling.Geometry;
using Halfling.ObjectBits;
using Halfling.Serialization.ObjectBits;

namespace GlobalWar;

/// <summary>
/// Game-side materialization helpers for the strategic layer (plan 006): real Ship &lt;-&gt; ShipRecord
/// round-trip via ObjectBits full runtime state, or from vanilla builtin ship blueprints.
/// </summary>
internal static class StrategyAdapter
{
    public const string TagPrefix = "globalwar.strat.";

    public static string TagFor(int shipRecordId)
    {
        return TagPrefix + shipRecordId.ToString(CultureInfo.InvariantCulture);
    }

    public static bool TryParseTag(string tag, out int shipRecordId)
    {
        shipRecordId = 0;
        if (!tag.StartsWith(TagPrefix, StringComparison.Ordinal))
        {
            return false;
        }
        return int.TryParse(tag.Substring(TagPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out shipRecordId);
    }

    public static string StationTagFor(int stationId)
    {
        return StationTagRules.TagFor(stationId);
    }

    public static bool TryParseStationTag(string tag, out int stationId)
    {
        return StationTagRules.TryParse(tag, out stationId);
    }

    public static (int ok, int missing, bool aiOk) VerifyStationBlueprints()
    {
        int ok = 0;
        int missing = 0;
        var missingList = new List<string>();
        foreach (string id in StationBlueprintCatalog.AllIds())
        {
            if (GameApp.Rules.BuiltinShips.TryGetShip(new ID<BuiltinShipRules>(id), out _))
            {
                ok++;
            }
            else
            {
                missing++;
                if (missingList.Count < 8)
                {
                    missingList.Add(id);
                }
            }
        }
        bool aiOk = GameApp.Rules.ShipAIs != null
            && GameApp.Rules.ShipAIs.ContainsKey(new ID<ShipAIRules>("DefensePlatform"));
        if (missing > 0 || !aiOk)
        {
            ModEntry.Log("STRAT station blueprint missing count=" + missing.ToString(CultureInfo.InvariantCulture)
                + " ids=" + string.Join(",", missingList) + " ai=" + (aiOk ? "ok" : "missing:DefensePlatform"));
        }
        return (ok, missing, aiOk);
    }

    /// <summary>7.5: preflight for fleet/convoy ShipAI rules ("Normal").</summary>
    public static bool VerifyFleetAi()
    {
        return GameApp.Rules.ShipAIs != null
            && GameApp.Rules.ShipAIs.ContainsKey(new ID<ShipAIRules>("Normal"));
    }

    /// <summary>
    /// 7.5: assigns a fresh "Normal" ShipAI to a materialized fleet/convoy ship with all strategy
    /// modules removed (they would overwrite confirmed Attack/Move commands). Tactics/targeting/comms
    /// modules stay, so weapons aim and fire at the confirmed AttackCommand target. Origin is reset
    /// to the spawn position (stale patrol origin from a previous materialization is discarded).
    /// </summary>
    public static bool AttachFleetAi(Ship ship, Vector2 spawnPos)
    {
        if (ship == null)
        {
            return false;
        }
        if (GameApp.Rules.ShipAIs == null || !GameApp.Rules.ShipAIs.TryGetValue(new ID<ShipAIRules>("Normal"), out ShipAIRules? aiRules))
        {
            return false;
        }
        var ai = new ShipAI(aiRules);
        var strategyModules = new List<AIStrategyModule>(ai.StrategyModules);
        for (int i = 0; i < strategyModules.Count; i++)
        {
            ai.RemoveModule(strategyModules[i]);
        }
        ai.Origin = spawnPos;
        ShipAI? oldAi = ship.AI;
        if (oldAi != null)
        {
            // Ship.AI setter only detaches (Node = null); dispose the old AI explicitly so its modules
            // do not leak across repeated materialize/dematerialize cycles.
            ship.AI = null;
            try
            {
                oldAi.Dispose();
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT fleet ai dispose error: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
        ship.AI = ai;
        return true;
    }

    /// <summary>
    /// 7.5: AttackCommand serializes its target Ship (and through it the target's whole command/AI
    /// graph) into StateBytes. Before the dematerialization snapshot replace a confirmed AttackCommand
    /// with a plain MoveCommand to the current position; the runtime reissues Attack/Move after remat.
    /// </summary>
    public static void ClearAttackTargetForSnapshot(Ship ship)
    {
        if (ship == null || ship.Commands == null)
        {
            return;
        }
        if (!(ship.Commands.CurConfirmedCommand is AttackCommand))
        {
            return;
        }
        Vector2 center = ship.WorldCenter;
        CommandID cmdId = ship.Commands.AllocGlobalCommandID();
        var move = new MoveCommand(ship, cmdId, new Vector2(center.X, center.Y), null, CollisionAvoidanceFlags.None, isTentative: false);
        ship.Commands.EnqueueCommand(move, append: false, confirmed: true);
    }

    /// <summary>7.4: station health fraction (sum part health / sum max health, same scale as CaptureSummary).</summary>
    public static float CaptureStationHealth(Ship ship)
    {
        if (ship == null) return float.NaN;
        try
        {
            float health = 0f;
            float maxHealth = 0f;
            foreach (Part part in ship.Parts)
            {
                int partMax = part.Rules.MaxHealth;
                if (partMax <= 0)
                {
                    continue;
                }
                health += Math.Min(part.Health, partMax);
                maxHealth += partMax;
            }
            // NaN = could not read (disposed/empty): callers must not overwrite record.Health with it.
            return maxHealth > 0f ? Math.Clamp(health / maxHealth, 0f, 1f) : float.NaN;
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT station health error: " + ex.GetType().Name + ": " + ex.Message);
            return float.NaN;
        }
    }

    /// <summary>7.4: apply the record health fraction to every part; 0 destroys all parts explicitly
    /// (ScalePartHealth clamps to [1, max] for surviving parts).</summary>
    public static void ApplyStationHealth(Ship ship, float health)
    {
        if (ship == null) return;
        float fraction = float.IsNaN(health) || float.IsInfinity(health) ? 1f : Math.Clamp(health, 0f, 1f);
        foreach (Part part in ship.Parts)
        {
            int max = part.Rules.MaxHealth;
            if (max <= 0)
            {
                continue;
            }
            if (fraction <= 0f)
            {
                part.Health = 0;
            }
            else if (fraction >= 0.999f)
            {
                part.Health = max;
            }
            else
            {
                part.Health = StrategyRuntimeRules.ScalePartHealth(max, fraction);
            }
        }
    }

    /// <summary>7.4: keep a live station ship's PlayerIndex in sync with the record faction (H1-M5 pattern).</summary>
    public static void SyncStationOwner(Ship ship, StationRecord record)
    {
        if (ship == null || ship.Metadata == null || record == null)
        {
            return;
        }
        int expected = StrategyFactions.PlayerIndexFor(record.FactionId, StationBlueprintCatalog.IsCivilian(record.Kind));
        int from = ship.Metadata.PlayerIndex;
        if (from == expected)
        {
            return;
        }
        try
        {
            ship.Metadata.PlayerIndex = expected;
            ModEntry.Log("STRAT station owner sync record=S" + record.Id.ToString(CultureInfo.InvariantCulture)
                + " from=" + from.ToString(CultureInfo.InvariantCulture)
                + " to=" + expected.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT station owner sync error record=S" + record.Id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static (int ok, int missing) VerifyBlueprints()
    {
        int ok = 0;
        int missing = 0;
        var missingList = new List<string>();
        foreach (string id in BlueprintCatalog.AllIds())
        {
            if (GameApp.Rules.BuiltinShips.TryGetShip(new ID<BuiltinShipRules>(id), out _))
            {
                ok++;
            }
            else
            {
                missing++;
                if (missingList.Count < 8)
                {
                    missingList.Add(id);
                }
            }
        }
        if (missing > 0)
        {
            ModEntry.Log("STRAT blueprint missing count=" + missing.ToString(CultureInfo.InvariantCulture) + " ids=" + string.Join(",", missingList));
        }
        return (ok, missing);
    }

    public static string EncodeShipState(Ship ship, out int rawBytes)
    {
        var node = new OBNode();
        App.ObjectBitsSerializer.Write(node, ship);
        using var stream = new MemoryStream();
        node.WriteTo(stream);
        byte[] raw = stream.ToArray();
        rawBytes = raw.Length;
        using var compressed = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(raw, 0, raw.Length);
        }
        return Convert.ToBase64String(compressed.ToArray());
    }

    public static Ship? DecodeShipState(string base64, int version)
    {
        // H5-7: one shared max version (StrategyConstants.MaxStateBytesVersion); older v1 raw
        // snapshots still decode, anything newer than the current format is rejected as decode failed.
        if (version <= 0 || version > StrategyConstants.MaxStateBytesVersion)
        {
            throw new InvalidDataException("unsupported stateBytesVersion " + version.ToString(CultureInfo.InvariantCulture));
        }
        byte[] bytes = Convert.FromBase64String(base64);
        if (version < 2)
        {
            using var rawStream = new MemoryStream(bytes);
            var rawNode = new OBNode(rawStream);
            return App.ObjectBitsSerializer.Read<Ship>(rawNode);
        }
        using var input = new MemoryStream(bytes);
        using var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        output.Position = 0;
        var node = new OBNode(output);
        return App.ObjectBitsSerializer.Read<Ship>(node);
    }

    private static readonly (string ResourceId, string CargoKey)[] CargoMap =
    {
        ("iron", "iron"), ("copper", "copper"), ("carbon", "carbon"), ("gold", "gold"),
        ("tritanium", "tritanium"), ("sulfur", "sulfur"), ("uranium", "uranium"), ("hyperium", "hyperium"),
        ("coil", "coil"), ("steel", "steel"), ("processor", "processor"), ("diamond", "diamond"),
        ("tristeel", "tristeel"), ("enriched_uranium", "enriched_uranium")
    };

    private static readonly string[] AmmoResourceIds =
    {
        "bullet", "missile_part_he", "missile_part_emp", "missile_part_nuke", "missile_part_thermal"
    };

    private static float ResourceTotal(Ship ship, string resourceId)
    {
        try
        {
            return ship.Resources.GetResourceTotal(new ID<ResourceRules>(resourceId));
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT resource error id=" + resourceId + ": " + ex.GetType().Name + ": " + ex.Message);
            return 0f;
        }
    }

    public static void CaptureSummary(Ship ship, ShipRecord record, bool captureCargo = true)
    {
        try
        {
            float health = 0f;
            float maxHealth = 0f;
            foreach (Part part in ship.Parts)
            {
                int partMax = part.Rules.MaxHealth;
                if (partMax <= 0)
                {
                    continue;
                }
                health += Math.Min(part.Health, partMax);
                maxHealth += partMax;
            }
            if (maxHealth > 0f)
            {
                record.HealthFraction = Math.Clamp(health / maxHealth, 0f, 1f);
            }
            record.Crew = ship.Crew.Assigned.Count;
            record.CrewFromShip = true;
            record.Position = new WorldVector2(ship.WorldCenter.X, ship.WorldCenter.Y);

            // Summary fields are in strategic 0..100 units (same scale as the initial records).
            float ammo = 0f;
            for (int i = 0; i < AmmoResourceIds.Length; i++)
            {
                ammo += ResourceTotal(ship, AmmoResourceIds[i]);
            }
            float fuel = ResourceTotal(ship, "hyperium");
            float energy = ResourceTotal(ship, "battery");
            record.Ammo = Math.Clamp(ammo, 0f, 100f);
            record.Fuel = Math.Clamp(fuel, 0f, 100f);
            record.Energy = Math.Clamp(energy, 0f, 100f);
            record.Supplies = Math.Clamp((record.Ammo + record.Fuel + record.Energy) / 3f, 0f, 100f);
            // 8.3: convoy ships keep ConvoyRecord.Cargo as the single economic cargo source; the native
            // ship cargo summary is only captured for fleets (ShipRecord.Cargo stays untouched for convoys).
            if (captureCargo)
            {
                record.Cargo.Clear();
                for (int i = 0; i < CargoMap.Length; i++)
                {
                    float amount = ResourceTotal(ship, CargoMap[i].ResourceId);
                    if (amount > 0f)
                    {
                        record.Cargo[CargoMap[i].CargoKey] = amount;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT summary error ship=" + record.Id + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static Vector2 FormationPosition(WorldVector2 basePos, int index, float maxRadius)
    {
        // Index 0 (lead ship) stays exactly on the record position: dematerialization stores the
        // lead ship position back into Fleet/Convoy.Position, so any offset here would drift it.
        float x = basePos.X;
        float y = basePos.Y;
        if (index > 0)
        {
            float angle = index * 2.399963f;
            float radius = 250f + (index % 4) * 150f;
            x += MathF.Cos(angle) * radius;
            y += MathF.Sin(angle) * radius;
        }
        var len = MathF.Sqrt(x * x + y * y);
        if (len > maxRadius && len > 1e-3f)
        {
            float k = maxRadius / len;
            x *= k;
            y *= k;
        }
        return new Vector2(x, y);
    }

    public static Ship? CreateShip(
        GameRoot game,
        ShipRecord record,
        Vector2 position,
        out string error,
        out bool restored,
        float maxR = 0f)
    {
        error = "";
        restored = false;
        Ship? ship = null;
        try
        {
            if (!VerifyFleetAi())
            {
                error = "ai missing: Normal";
                return null;
            }
            if (!string.IsNullOrEmpty(record.StateBytes))
            {
                try
                {
                    ship = DecodeShipState(record.StateBytes!, record.StateBytesVersion);
                }
                catch (Exception decodeEx)
                {
                    // Broken snapshot bytes are a permanent failure for this record, not a transient
                    // error: name the reason so StrategyLifecycleRules stops retrying it every 5 s.
                    error = "decode failed: " + decodeEx.GetType().Name + ": " + decodeEx.Message;
                    return null;
                }
                restored = ship != null;
                if (ship == null)
                {
                    error = "decode returned null";
                    return null;
                }
            }
            else
            {
                if (!GameApp.Rules.BuiltinShips.TryGetShip(new ID<BuiltinShipRules>(record.BlueprintId), out BuiltinShipRules? rules))
                {
                    error = "blueprint missing: " + record.BlueprintId;
                    return null;
                }
                int playerIndex = StrategyFactions.PlayerIndexFor(record.FactionId, record.Class == ShipClass.Civilian);
                ship = rules.File.LoadFullShip(playerIndex, blueprintsOnly: false, centerOnZero: false, spawnWithCrew: true, initializeToMax: true, builtByPlayer: false, randSeed: (ulong)(uint)record.Id);
                if (ship == null)
                {
                    error = "LoadFullShip returned null";
                    return null;
                }
                ship.Metadata.PlayerIndex = playerIndex;
                // H1-B1: a blueprint fallback must not spawn a pristine full ship when the record
                // summary says it was damaged/lost crew; scale health/crew from the summary.
                ApplySummaryFallback(ship, record);
            }
            // The record faction may have changed after the snapshot was taken (capitulation converts
            // remnants to pirates): a restored ship must carry the record's current faction.
            if (ship.Metadata != null)
            {
                ship.Metadata.PlayerIndex = StrategyFactions.PlayerIndexFor(record.FactionId, record.Class == ShipClass.Civilian);
            }
            // 7.2 bugfix: old saves may keep stations/fleets inside the 30 km sun heat zone. Never
            // materialize a ship there: push it radially outside the heat circle inside the same
            // iteration as asteroid avoidance and the 0.9R clamp, so neither can move it back in.
            float heatSafeRadius = CombatRules.SunHeatMaxRangeMeters + (float)ship.WorldBoundingRadius + 500f;
            Vector2 spawnPos = position;
            for (int iter = 0; iter < 6; iter++)
            {
                Vector2 next = EnsureOutsideSunHeat(spawnPos, heatSafeRadius);
                next = AvoidAsteroidOverlap(game.Sim, ship, next);
                if (maxR > 0f)
                {
                    // T34: asteroid push-out must not leave the ship outside the strategic disk (0.9R).
                    WorldVector2 clamped = StrategyInitializer.ClampToDisk(new WorldVector2(next.X, next.Y), maxR);
                    next = new Vector2(clamped.X, clamped.Y);
                }
                Vector2 heatCheck = EnsureOutsideSunHeat(next, heatSafeRadius);
                float hx = heatCheck.X - next.X;
                float hy = heatCheck.Y - next.Y;
                if (hx * hx + hy * hy < 0.0001f)
                {
                    spawnPos = next;
                    break;
                }
                spawnPos = next;
            }
            spawnPos = EnsureOutsideSunHeat(spawnPos, heatSafeRadius);
            if (maxR > 0f)
            {
                // Final clamp + heat check: for R >= 100 km heatSafeRadius (30 km + ship radius + 500 m)
                // is well below 0.9R, so the clamp never pushes the ship back into the sun heat zone;
                // if a tiny custom radius ever makes that impossible, keep it out of heat and log once.
                WorldVector2 finalClamped = StrategyInitializer.ClampToDisk(new WorldVector2(spawnPos.X, spawnPos.Y), maxR);
                spawnPos = new Vector2(finalClamped.X, finalClamped.Y);
                Vector2 finalHeat = EnsureOutsideSunHeat(spawnPos, heatSafeRadius);
                if (finalHeat.X != spawnPos.X || finalHeat.Y != spawnPos.Y)
                {
                    ModEntry.LogOnce("STRAT create unsafe spawn zone record=" + record.Id + " fallback=heat-safe");
                    spawnPos = finalHeat;
                }
            }
            if (!AttachFleetAi(ship, spawnPos))
            {
                error = "ai missing: Normal";
                try { ship.Dispose(); } catch { }
                return null;
            }
            ship.WorldCenter = spawnPos;
            // 7.5.1: a legacy snapshot may still contain a confirmed AttackCommand (and its target
            // graph); sanitize it after the spawn position is known so the fallback Move goes to spawnPos.
            try { ClearAttackTargetForSnapshot(ship); } catch (Exception ex) { ModEntry.LogOnce("STRAT fleet snapshot command sanitize error record=" + record.Id + ": " + ex.GetType().Name + ": " + ex.Message); }
            ship.Tags ??= new HashSet<ID<SimObjectSpawner>>();
            ship.Tags.Add(new ID<SimObjectSpawner>(TagFor(record.Id)));
            game.Sim.Ships.Add(ship, giveDefaultCommand: false, reseedShipRand: false);
            game.Sim.Ships.RefreshShipPosition(ship);
            // Blueprint-loaded ships can keep CanExecuteCommands=false (command providers became operational
            // before the command manager was active); refresh once the ship is in the sim so ShipAI and
            // confirmed Attack/Move commands actually run.
            try { ship.Commands.RefreshCanExecuteCommands(); } catch (Exception ex) { ModEntry.LogOnce("STRAT fleet commands refresh error: " + ex.GetType().Name + ": " + ex.Message); }
            return ship;
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
            if (ship != null && ship.ExistsInSim(game.Sim))
            {
                try
                {
                    game.Sim.Ships.Remove(ship, dispose: true, handleLostShip: false);
                }
                catch (Exception removeEx)
                {
                    ModEntry.LogOnce("STRAT create cleanup error: " + removeEx.GetType().Name + ": " + removeEx.Message);
                }
            }
            return null;
        }
    }

    /// <summary>
    /// H1-B1: applies the record summary (health fraction, crew count) to a blueprint-spawned ship,
    /// so losing StateBytes (cap/far prune or decode failure) does not resurrect a full-health ship.
    /// </summary>
    public static void ApplySummaryFallback(Ship ship, ShipRecord record)
    {
        if (ship == null || record == null)
        {
            return;
        }
        float fraction = float.IsNaN(record.HealthFraction) || float.IsInfinity(record.HealthFraction)
            ? 1f
            : Math.Clamp(record.HealthFraction, 0f, 1f);
        if (fraction < 0.999f)
        {
            foreach (Part part in ship.Parts)
            {
                int max = part.Rules.MaxHealth;
                if (max <= 0 || part.Health <= 0)
                {
                    continue;
                }
                part.Health = StrategyRuntimeRules.ScalePartHealth(max, fraction);
            }
        }
        // 7.5: only a real crew summary (captured from a live ship) may trim the blueprint crew.
        // Blueprint-only records (initializer, old v4 saves) keep the full crew so command providers
        // and weapons stay operational (CanExecuteCommands) after the first materialization.
        if (record.Crew >= 0 && record.CrewFromShip)
        {
            try
            {
                int remove = StrategyRuntimeRules.CrewToRemove(ship.Crew.Assigned.Count, record.Crew);
                if (remove > 0)
                {
                    ship.Crew.DeleteRandomAssigned(remove);
                }
            }
            catch (Exception ex)
            {
                ModEntry.LogOnce("STRAT fallback crew error ship=" + record.Id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    /// <summary>H1-M5: keep ship.Metadata.PlayerIndex in sync with the record's current faction.</summary>
    public static void SyncOwner(Ship ship, ShipRecord record, StrategyRecordKind kind, int recordId)
    {
        if (ship == null || ship.Metadata == null || record == null)
        {
            return;
        }
        int expected = StrategyFactions.PlayerIndexFor(record.FactionId, record.Class == ShipClass.Civilian);
        int from = ship.Metadata.PlayerIndex;
        if (from == expected)
        {
            return;
        }
        try
        {
            ship.Metadata.PlayerIndex = expected;
            ModEntry.Log("STRAT owner sync ship=" + record.Id.ToString(CultureInfo.InvariantCulture)
                + " record=" + (kind == StrategyRecordKind.Fleet ? "F" : kind == StrategyRecordKind.Convoy ? "C" : "S") + recordId.ToString(CultureInfo.InvariantCulture)
                + " from=" + from.ToString(CultureInfo.InvariantCulture)
                + " to=" + expected.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("STRAT owner sync error ship=" + record.Id.ToString(CultureInfo.InvariantCulture) + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    internal static Vector2 EnsureOutsideSunHeat(Vector2 pos, float safeRadius)
    {
        float lenSq = pos.X * pos.X + pos.Y * pos.Y;
        if (lenSq >= safeRadius * safeRadius)
        {
            return pos;
        }
        float len = MathF.Sqrt(lenSq);
        float dx = len < 0.01f ? 1f : pos.X / len;
        float dy = len < 0.01f ? 0f : pos.Y / len;
        ModEntry.LogOnce("STRAT spawn adjusted for sun heat");
        return new Vector2(dx * safeRadius, dy * safeRadius);
    }

    /// <summary>
    /// Stage 7 readiness: a materialized NPC ship must not spawn inside an existing LOD asteroid.
    /// Pushes the desired position out of any overlapping asteroid ships (deterministic by ship order).
    /// </summary>
    internal static Vector2 AvoidAsteroidOverlap(SimRoot sim, Ship ship, Vector2 desired)
    {
        float shipRadius = (float)ship.WorldBoundingRadius;
        float px = desired.X;
        float py = desired.Y;
        bool moved = false;
        for (int pass = 0; pass < 8; pass++)
        {
            bool shifted = false;
            foreach (Ship other in sim.Ships)
            {
                if (other == null || other.IsDisposed)
                {
                    continue;
                }
                try
                {
                    if (other.Rules == null || !other.Rules.IsAsteroid)
                    {
                        continue;
                    }
                    Vector2 c = other.WorldCenter;
                    float minDist = shipRadius + (float)other.WorldBoundingRadius + 100f;
                    float dx = px - c.X;
                    float dy = py - c.Y;
                    float distSq = dx * dx + dy * dy;
                    if (distSq >= minDist * minDist)
                    {
                        continue;
                    }
                    float dist = MathF.Sqrt(distSq);
                    if (dist < 0.01f)
                    {
                        dx = 1f;
                        dy = 0f;
                        dist = 1f;
                    }
                    float push = minDist - dist + 1f;
                    px += dx / dist * push;
                    py += dy / dist * push;
                    shifted = true;
                    moved = true;
                }
                catch
                {
                    // Ignore a disposed asteroid during the overlap pass.
                }
            }
            if (!shifted)
            {
                break;
            }
        }
        if (moved)
        {
            ModEntry.LogOnce("STRAT spawn adjusted for asteroid");
        }
        return new Vector2(px, py);
    }

    public static ShipRecord? FindShipRecord(StrategyState strategy, int shipRecordId, out string owner)
    {
        owner = "";
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            for (int j = 0; j < fleet.Ships.Count; j++)
            {
                if (fleet.Ships[j].Id == shipRecordId)
                {
                    owner = "F" + fleet.Id.ToString(CultureInfo.InvariantCulture);
                    return fleet.Ships[j];
                }
            }
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            for (int j = 0; j < convoy.Ships.Count; j++)
            {
                if (convoy.Ships[j].Id == shipRecordId)
                {
                    owner = "C" + convoy.Id.ToString(CultureInfo.InvariantCulture);
                    return convoy.Ships[j];
                }
            }
        }
        return null;
    }

    public static bool TryFindOwnerKey(StrategyState strategy, int shipRecordId, out StrategyRecordKind kind, out int recordId)
    {
        kind = StrategyRecordKind.Fleet;
        recordId = 0;
        for (int i = 0; i < strategy.Fleets.Count; i++)
        {
            FleetRecord fleet = strategy.Fleets[i];
            for (int j = 0; j < fleet.Ships.Count; j++)
            {
                if (fleet.Ships[j].Id == shipRecordId)
                {
                    kind = StrategyRecordKind.Fleet;
                    recordId = fleet.Id;
                    return true;
                }
            }
        }
        for (int i = 0; i < strategy.Convoys.Count; i++)
        {
            ConvoyRecord convoy = strategy.Convoys[i];
            for (int j = 0; j < convoy.Ships.Count; j++)
            {
                if (convoy.Ships[j].Id == shipRecordId)
                {
                    kind = StrategyRecordKind.Convoy;
                    recordId = convoy.Id;
                    return true;
                }
            }
        }
        return false;
    }
}
