using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlobalWar.Core.Strategy;

public static class StrategyHash
{
    public static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static string CanonicalJson(StrategyState state)
    {
        return JsonSerializer.Serialize(state, JsonOptions);
    }

    public static StrategyState Deserialize(string json)
    {
        StrategyState? state = JsonSerializer.Deserialize<StrategyState>(json, JsonOptions);
        if (state == null)
        {
            throw new InvalidOperationException("StrategyState deserialization returned null");
        }
        return state;
    }

    public static string Compute(StrategyState state)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(CanonicalJson(state));
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < bytes.Length; i++)
        {
            hash ^= bytes[i];
            hash *= 1099511628211UL;
        }
        return hash.ToString("x16");
    }
}

public interface IShipStateCodec
{
    string Encode(byte[] bytes);
    byte[] Decode(string encoded);
}

public sealed class Base64ShipStateCodec : IShipStateCodec
{
    public static readonly Base64ShipStateCodec Instance = new Base64ShipStateCodec();

    public string Encode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes);
    }

    public byte[] Decode(string encoded)
    {
        return Convert.FromBase64String(encoded);
    }
}
