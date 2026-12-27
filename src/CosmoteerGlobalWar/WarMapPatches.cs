using System;
using System.Reflection;
using Cosmoteer.Game;
using Cosmoteer.Game.Gui;
using Halfling;
using Halfling.Application;
using HarmonyLib;

namespace GlobalWar;

/// <summary>
/// Global War only: replaces the vanilla galaxy map button action with the war map dialog.
/// The button itself (icon, 40x40 size, top-left position, ToggleMap hotkey) stays vanilla.
/// In other game modes the prefix returns true and the vanilla galaxy map opens as before.
/// </summary>
internal static class WarMapPatches
{
    public static void Patch(Harmony harmony, PatchReport report)
    {
        try
        {
            MethodBase? target = AccessTools.DeclaredMethod(typeof(GameGui), "OnToggleMapClicked", new[] { typeof(object), typeof(EventArgs) });
            if (target == null)
            {
                throw new MissingMethodException("GameGui.OnToggleMapClicked(object, EventArgs) not found");
            }
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(WarMapPatches), nameof(OnToggleMapClickedPrefix)) { priority = 600 });
            report.Ok("gui.OnToggleMapClicked");
        }
        catch (Exception ex)
        {
            report.Fail("gui.OnToggleMapClicked", ex);
        }
    }

    private static bool OnToggleMapClickedPrefix(GameGui __instance)
    {
        GameRoot? game = __instance?.Game;
        if (game == null || game.Gui == null)
        {
            return true;
        }
        if (!(game.Mode is GlobalWarGameModeManager))
        {
            return true;
        }
        // Global War: never fall through to the vanilla galaxy map (replay/spectator included).
        try
        {
            if (game.NetManager != null && (game.NetManager.IsViewingReplay || (game.NetManager.IsMultiplayer && game.LocalPlayerIndex < 0)))
            {
                return false;
            }
            WarMapGui? open = null;
            foreach (IAppState state in App.Director.States)
            {
                if (state is WarMapGui warMap)
                {
                    open = warMap;
                    break;
                }
            }
            if (open != null)
            {
                if (ReferenceEquals(App.Director.PeekState(), open))
                {
                    App.Director.PopState(open);
                }
                else
                {
                    // Map is open under another state (dialog): do not toggle blindly, just note it.
                    ModEntry.LogOnce("WORLD map buried under another state");
                }
            }
            else
            {
                // NetManager == null (no sim network context): the map still opens read-only; IssueOrder
                // rejects orders with reason=no-netmanager.
                App.Director.PushState(new WarMapGui(game));
            }
        }
        catch (Exception ex)
        {
            ModEntry.LogOnce("WORLD map toggle error: " + ex.GetType().Name + ": " + ex.Message);
        }
        return false;
    }
}
