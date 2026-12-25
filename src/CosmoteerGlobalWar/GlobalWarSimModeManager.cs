using Cosmoteer.Modes;
using Cosmoteer.Simulation;
using Halfling.Serialization;
using Halfling.Serialization.Generic;

namespace GlobalWar;

[ReflectiveSerialization(Explicit = true)]
[SerialDerivedType(TypeName = "GlobalWarSim")]
internal sealed class GlobalWarSimModeManager : SimModeManager
{
    public GlobalWarSimModeManager(SimRoot sim)
        : base(sim)
    {
    }

    [GenericConstructor]
    private GlobalWarSimModeManager(GenericSerialReader reader)
        : base(SerialState.CurrentOperation.GetCustomObject<SimRoot>())
    {
        using SerialState serialState = SerialState.BeginOperation();
        serialState.SetCustomObject((SimModeManager?)this);
        reader.ReflectiveRead(this);
    }
}
