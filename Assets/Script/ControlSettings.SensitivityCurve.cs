using UnityEngine;

// Base look sensitivity curve. The settings value stays 0~100 with 50 = 1x.
// Each step multiplies by a constant ratio, so low values are finely adjustable
// and high values grow faster and faster. Range comes from FlightCombatTable.
public static partial class ControlSettings
{
    public static float SensitivityMultiplierFor(float value)
    {
        FlightCombatTable table = FlightCombatTable.Default;
        // Missing table: keep the previous 1/50 linear end points (0.02x .. 2x).
        float min = Mathf.Clamp(table != null ? table.sensitivityMinMultiplier : .02f, .001f, 1f);
        float max = Mathf.Max(1f, table != null ? table.sensitivityMaxMultiplier : 2f);
        float t = (Mathf.Clamp(value, 0f, 100f) - 50f) / 50f;
        return t >= 0f ? Mathf.Pow(max, t) : Mathf.Pow(min, -t);
    }
}
