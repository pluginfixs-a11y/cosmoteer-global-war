using System;

namespace GlobalWar.Core.Economy;

/// <summary>
/// 8.2 resource flow counters (schema v6). Properties (not fields): System.Text.Json in both codecs
/// does not enable IncludeFields, so fields would be silently dropped from saves and StrategyHash.
/// </summary>
public sealed class ResourceFlow
{
    public float Produced { get; set; }
    public float Consumed { get; set; }
    public float Transported { get; set; }
    public float Lost { get; set; }
    public float Recycled { get; set; }

    public void AddProduced(float amount)
    {
        Produced = EconomyRules.SafeAdd(Produced, amount);
    }

    public void AddConsumed(float amount)
    {
        Consumed = EconomyRules.SafeAdd(Consumed, amount);
    }

    public void AddTransported(float amount)
    {
        Transported = EconomyRules.SafeAdd(Transported, amount);
    }

    public void AddLost(float amount)
    {
        Lost = EconomyRules.SafeAdd(Lost, amount);
    }

    public void AddRecycled(float amount)
    {
        Recycled = EconomyRules.SafeAdd(Recycled, amount);
    }

    public ResourceFlow Clone()
    {
        return new ResourceFlow { Produced = Produced, Consumed = Consumed, Transported = Transported, Lost = Lost, Recycled = Recycled };
    }

    public bool IsValid()
    {
        return float.IsFinite(Produced) && Produced >= 0f
            && float.IsFinite(Consumed) && Consumed >= 0f
            && float.IsFinite(Transported) && Transported >= 0f
            && float.IsFinite(Lost) && Lost >= 0f
            && float.IsFinite(Recycled) && Recycled >= 0f;
    }
}
