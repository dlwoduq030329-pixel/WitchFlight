using UnityEngine;

// Zoom (instant magic scope) look sensitivity, as a percent of the base sensitivity.
// 100 = same as the base sensitivity. Default comes from FlightCombatTable.
public static partial class ControlSettings
{
    private static float zoomSensitivity = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetZoomSensitivityCache() => zoomSensitivity = -1f;

    public static float DefaultZoomSensitivity
    {
        get
        {
            FlightCombatTable table = FlightCombatTable.Default;
            // Missing table keeps the previous built-in behaviour (15% of the base sensitivity).
            return Mathf.Clamp(Mathf.Round(table != null ? table.instantScopeDefaultZoomSensitivity : 15f), 1f, 100f);
        }
    }

    public static float ZoomSensitivity
    {
        get
        {
            if (zoomSensitivity < 0f)
            {
                float saved = PlayerPrefs.GetFloat(Prefix + "ZoomSensitivity", DefaultZoomSensitivity);
                zoomSensitivity = float.IsNaN(saved) || float.IsInfinity(saved)
                    ? DefaultZoomSensitivity : Mathf.Clamp(Mathf.Round(saved), 1f, 100f);
            }
            return zoomSensitivity;
        }
    }

    public static float ZoomSensitivityMultiplier => ZoomSensitivity / 100f;

    public static void SetZoomSensitivity(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        zoomSensitivity = Mathf.Clamp(Mathf.Round(value), 1f, 100f);
        PlayerPrefs.SetFloat(Prefix + "ZoomSensitivity", zoomSensitivity);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }
}
