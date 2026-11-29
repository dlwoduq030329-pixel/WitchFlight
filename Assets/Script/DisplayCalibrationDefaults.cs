using UnityEngine;

[CreateAssetMenu(menuName = "WitchFlight/Display calibration defaults")]
public sealed class DisplayCalibrationDefaults : ScriptableObject
{
    [Range(.1f, 3f)] public float referenceIntensity = 1f;
    [Range(-.5f, .5f)] public float sceneBrightness = 0f;
}
