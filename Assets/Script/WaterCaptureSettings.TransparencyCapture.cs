using Suimono.Core;
using UnityEngine;

// The Suimono transparency camera re-renders the whole scene (characters included) for
// refraction. When it is off, the water shader falls back to URP's opaque texture
// (SampleSceneColor), which the main camera already produces every frame.
public sealed partial class WaterCaptureSettings
{
    private static readonly int CaptureValidId = Shader.PropertyToID("_SuimonoCaptureValid");

    [Tooltip("수면 투명(굴절)용 장면 재렌더 카메라를 사용합니다. 끄면 URP 화면 텍스처로 대체되어 장면을 한 번 더 그리지 않습니다. 수면 아래에 보여줄 지형이 없으면 꺼 두세요.")]
    [SerializeField] private bool transparencyCapture;

    private cameraTools transparencyTools;
    private bool appliedTransparencyCapture = true;

    private void OnEnable() => ApplyTransparencyCapture(true);

    private void LateUpdate() => ApplyTransparencyCapture(false);

    private void OnDisable()
    {
        // Without this component the module returns to its original Suimono behavior.
        if (transparencyTools != null) transparencyTools.enabled = true;
        appliedTransparencyCapture = true;
    }

    private void ApplyTransparencyCapture(bool force)
    {
        if (transparencyTools == null)
        {
            foreach (cameraTools tools in GetComponentsInChildren<cameraTools>(true))
                if (tools.cameraType == suiCamToolType.transparent) { transparencyTools = tools; force = true; break; }
            if (transparencyTools == null) return;
        }
        if (!force && appliedTransparencyCapture == transparencyCapture) return;
        appliedTransparencyCapture = transparencyCapture;
        transparencyTools.enabled = transparencyCapture;
        // A stale capture must not remain bound: 0 selects the scene-color fallback in SuimonoURP.hlsl.
        if (!transparencyCapture) Shader.SetGlobalFloat(CaptureValidId, 0f);
    }
}
