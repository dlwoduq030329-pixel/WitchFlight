using UnityEngine;

// Developer graphics adjustment (brightness / saturation / contrast).
// Stored in PlayerPrefs, so it belongs to this PC and applies to every account that logs in here.
// Never written to the account's cloud data. Brightness is added on top of the user calibration.
public static partial class DisplayCalibration
{
    private const string DeveloperPrefix = Prefix + "Developer.";
    private static bool developerLoaded;
    private static float developerBrightness, developerSaturation = 1f, developerContrast = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetDeveloperCache() => developerLoaded = false;

    public static Vector2 DeveloperBrightnessRange => Range(Defaults != null ? Defaults.developerBrightnessRange : new Vector2(-.5f, .5f), 0f);
    public static Vector2 DeveloperSaturationRange => Range(Defaults != null ? Defaults.developerSaturationRange : new Vector2(0f, 2f), 1f);
    public static Vector2 DeveloperContrastRange => Range(Defaults != null ? Defaults.developerContrastRange : new Vector2(.5f, 1.5f), 1f);

    public static float DeveloperBrightness { get { LoadDeveloper(); return developerBrightness; } }
    public static float DeveloperSaturation { get { LoadDeveloper(); return developerSaturation; } }
    public static float DeveloperContrast { get { LoadDeveloper(); return developerContrast; } }

    // Applies immediately; save=true also writes PlayerPrefs for this PC.
    public static void SetDeveloperGrading(float brightness, float saturation, float contrast, bool save)
    {
        developerLoaded = true;
        developerBrightness = Clamp(brightness, DeveloperBrightnessRange, 0f);
        developerSaturation = Clamp(saturation, DeveloperSaturationRange, 1f);
        developerContrast = Clamp(contrast, DeveloperContrastRange, 1f);
        if (!save) return;
        PlayerPrefs.SetFloat(DeveloperPrefix + "Brightness", developerBrightness);
        PlayerPrefs.SetFloat(DeveloperPrefix + "Saturation", developerSaturation);
        PlayerPrefs.SetFloat(DeveloperPrefix + "Contrast", developerContrast);
        PlayerPrefs.Save();
    }

    public static void ResetDeveloperGrading() => SetDeveloperGrading(0f, 1f, 1f, true);

    private static void LoadDeveloper()
    {
        if (developerLoaded) return;
        developerLoaded = true;
        developerBrightness = Clamp(PlayerPrefs.GetFloat(DeveloperPrefix + "Brightness", 0f), DeveloperBrightnessRange, 0f);
        developerSaturation = Clamp(PlayerPrefs.GetFloat(DeveloperPrefix + "Saturation", 1f), DeveloperSaturationRange, 1f);
        developerContrast = Clamp(PlayerPrefs.GetFloat(DeveloperPrefix + "Contrast", 1f), DeveloperContrastRange, 1f);
    }

    // The neutral value must always be reachable, even if the Inspector range is set badly.
    private static Vector2 Range(Vector2 range, float neutral) =>
        new Vector2(Mathf.Min(range.x, range.y, neutral), Mathf.Max(range.x, range.y, neutral));

    private static float Clamp(float value, Vector2 range, float neutral) =>
        float.IsNaN(value) || float.IsInfinity(value) ? neutral : Mathf.Clamp(value, range.x, range.y);
}
