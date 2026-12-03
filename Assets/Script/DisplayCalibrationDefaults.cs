using UnityEngine;

[CreateAssetMenu(menuName = "WitchFlight/Display calibration defaults")]
public sealed class DisplayCalibrationDefaults : ScriptableObject
{
    [Range(.1f, 3f)] public float referenceIntensity = 1f;
    [Range(-.5f, .5f)] public float sceneBrightness = 0f;
    [Header("개발자 그래픽 설정 범위 (전투씬 좌하단 버튼, PC별 저장)")]
    [Tooltip("개발자 밝기 슬라이더의 최소/최대값입니다. 0이 기본이며 기존 밝기 보정 위에 더해집니다.")]
    public Vector2 developerBrightnessRange = new Vector2(-.5f, .5f);
    [Tooltip("개발자 채도 슬라이더의 최소/최대값입니다. 1이 원본, 0이면 흑백입니다.")]
    public Vector2 developerSaturationRange = new Vector2(0f, 2f);
    [Tooltip("개발자 대비 슬라이더의 최소/최대값입니다. 1이 원본입니다.")]
    public Vector2 developerContrastRange = new Vector2(.5f, 1.5f);
}
