using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BottomVisualizer.Desktop;

/// <summary>
/// Zahlen aus JSON-Werten lesen, egal ob sie aus einer Datei kommen oder im
/// Programm als int/long/double erzeugt wurden. (JsonValue.TryGetValue&lt;double&gt;
/// liefert bei einem als int erzeugten Wert false – daher dieser Umweg.)
/// </summary>
public static class JsonNum
{
    public static bool TryGet(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        switch (v.GetValueKind())
        {
            case JsonValueKind.Number:
                return double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                       && double.IsFinite(value);
            case JsonValueKind.String:
                return double.TryParse(v.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                       && double.IsFinite(value);
            case JsonValueKind.True:
                value = 1;
                return true;
            case JsonValueKind.False:
                value = 0;
                return true;
            default:
                return false;
        }
    }

    public static double Get(JsonNode? node, double fallback) => TryGet(node, out var v) ? v : fallback;
}
