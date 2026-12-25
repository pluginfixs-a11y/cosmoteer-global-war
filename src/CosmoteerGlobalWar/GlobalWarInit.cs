using System;
using System.Collections.Generic;
using Cosmoteer.Game;
using Cosmoteer.Game.Multiplayer;
using Cosmoteer.Modes;
using Halfling.Serialization;

namespace GlobalWar;

[ReflectiveSerialization(Explicit = true)]
[SerialDerivedType(TypeName = "GlobalWar")]
internal sealed class GlobalWarInit : GameInit
{
    [Serialize]
    public int DifficultyIndex;

    [Serialize]
    public float WorldRadiusMeters;

    [Serialize]
    public int PlayModeIndex;

    public GlobalWarDifficulty Difficulty => (GlobalWarDifficulty)DifficultyIndex;
    public GlobalWarPlayMode PlayMode => (GlobalWarPlayMode)PlayModeIndex;

    public GlobalWarInit(List<MPPlayerInit>? mpPlayers, ulong randSeed, int difficultyIndex, float worldRadiusMeters, int playModeIndex)
        : base(mpPlayers, randSeed)
    {
        if (!Enum.IsDefined(typeof(GlobalWarDifficulty), difficultyIndex))
        {
            throw new ArgumentOutOfRangeException(nameof(difficultyIndex), "Unknown difficulty index: " + difficultyIndex);
        }
        if (!Enum.IsDefined(typeof(GlobalWarPlayMode), playModeIndex))
        {
            throw new ArgumentOutOfRangeException(nameof(playModeIndex), "Unknown play mode index: " + playModeIndex);
        }
        var radiusErrors = GlobalWarStateRules.ValidateRadius(worldRadiusMeters);
        if (radiusErrors.Count > 0)
        {
            throw new ArgumentOutOfRangeException(nameof(worldRadiusMeters), string.Join("; ", radiusErrors));
        }
        var mpErrors = GlobalWarStateRules.ValidateForMultiplayer((GlobalWarPlayMode)playModeIndex, mpPlayers != null);
        if (mpErrors.Count > 0)
        {
            throw new InvalidOperationException(string.Join("; ", mpErrors));
        }
        DifficultyIndex = difficultyIndex;
        WorldRadiusMeters = worldRadiusMeters;
        PlayModeIndex = playModeIndex;
    }

    public override bool HasTeams => false;

    public override GameRoot CreateGame(NetManagerFactory netManager)
    {
        return new GameRoot((GameRoot g) => new GlobalWarGameModeManager(g, this), netManager);
    }
}
