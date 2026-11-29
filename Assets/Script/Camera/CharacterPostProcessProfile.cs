using UnityEngine;

[CreateAssetMenu(menuName = "WitchFlight/Character Post Process Profile")]
public sealed class CharacterPostProcessProfile : ScriptableObject
{
    public bool enableColorGrading = true;
    [Range(-2f, 2f), Tooltip("캐릭터 노출(EV)")] public float exposure = 0f;
    [Range(-100f, 100f)] public float saturation = 0f;
    [Range(-50f, 50f)] public float contrast = 0f;
    public Color colorFilter = Color.white;
    public UnityEngine.Rendering.Universal.TonemappingMode tonemapping = UnityEngine.Rendering.Universal.TonemappingMode.Neutral;
    public bool enableBloom = true;
    [Range(0f, 3f)] public float bloomIntensity = 0.5f;
    [Range(0f, 4f)] public float bloomThreshold = 1f;
    [Range(0.01f, 1f)] public float bloomSoftKnee = 0.5f;
    [Range(1f, 12f), Tooltip("1080p 기준 번짐 반경")] public float bloomRadius = 6f;
    public Color bloomTint = Color.white;
    internal void Apply(Material material, int height)
    {
        material.SetVector("_CharacterGrade", enableColorGrading ? new Vector4(Mathf.Pow(2f, exposure), 1f + saturation / 100f, 1f + contrast / 100f, 0f) : new Vector4(1, 1, 1, 0));
        material.SetFloat("_CharacterTonemapping", (float)tonemapping);
        material.SetColor("_CharacterFilter", enableColorGrading ? colorFilter : Color.white);
        material.SetVector("_CharacterBloom", new Vector4(enableBloom ? bloomIntensity : 0f, bloomThreshold, Mathf.Max(0.0001f, bloomThreshold * bloomSoftKnee), bloomRadius * height / 1080f));
        material.SetColor("_CharacterBloomTint", bloomTint);
    }
}
