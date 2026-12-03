using UnityEngine;

public static partial class DisplayCalibration
{
    private const string Prefix = "WitchFlight.DisplayCalibration.v1.";
    private static bool loaded;
    private static float brightness;
    private static DisplayCalibrationDefaults defaults;
    private static bool overrideDefaults;
    private static float previewIntensity, previewScene;
    public static DisplayCalibrationDefaults Defaults => defaults != null ? defaults : (defaults = Resources.Load<DisplayCalibrationDefaults>("DisplayCalibrationDefaults"));
    public static float ReferenceIntensity => overrideDefaults ? previewIntensity : Defaults != null ? Defaults.referenceIntensity : 1f;
    public static float SceneBaseline => overrideDefaults ? previewScene : Defaults != null ? Defaults.sceneBrightness : 0f;
    public static float UserBrightness { get { Load(); return brightness; } }
    public static float Brightness => SceneBaseline + UserBrightness + DeveloperBrightness;
    public static float Saturation => DeveloperSaturation;
    public static float Contrast => DeveloperContrast;
    // Per-PC preference; intentionally never written into the account's cloud data.
    public static bool IsConfiguredOnThisPC => PlayerPrefs.GetInt(Prefix + "BrightnessConfigured", 0) == 1;
    public static bool Active => Mathf.Abs(Brightness) > .0001f || Mathf.Abs(Saturation - 1f) > .0001f || Mathf.Abs(Contrast - 1f) > .0001f;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() { loaded = false; defaults = null; overrideDefaults = false; }
    private static void Load()
    {
        if (loaded) return;
        brightness = Mathf.Clamp(PlayerPrefs.GetFloat(Prefix + "Brightness", 0f), -.5f, .5f);
        loaded = true;
    }
    public static void Preview(float light, float color)
    { Load(); brightness = Mathf.Clamp(light, -.5f, .5f); }
    public static void PreviewBaseline(float intensity, float scene)
    {
        overrideDefaults = true;
        previewIntensity = Mathf.Clamp(intensity, .1f, 3f);
        previewScene = Mathf.Clamp(scene, -.5f, .5f);
    }
    public static void ClearBaselinePreview() { overrideDefaults = false; }
    public static void Save()
    {
        PlayerPrefs.SetFloat(Prefix + "Brightness", UserBrightness);
        PlayerPrefs.SetInt(Prefix + "BrightnessConfigured", 1);
        PlayerPrefs.Save();
    }
    public static Color GradeSample(Color c) => Grade(c, Brightness);
    public static Color GradeReferenceSample(Color c)
    {
        c.r *= ReferenceIntensity; c.g *= ReferenceIntensity; c.b *= ReferenceIntensity;
        return Grade(c, UserBrightness);
    }
    private static Color Grade(Color c, float value)
    {
        float power = Mathf.Pow(2f, -value);
        return new Color(Mathf.Pow(Mathf.Clamp01(c.r), power),
            Mathf.Pow(Mathf.Clamp01(c.g), power), Mathf.Pow(Mathf.Clamp01(c.b), power), c.a);
    }
}
