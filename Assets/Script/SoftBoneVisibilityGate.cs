using System.Collections.Generic;
using EZhex1991.EZSoftBone;
using UnityEngine;

// Pauses EZSoftBone (hair, hat, skirt) on other players that no camera can see.
// The local player always simulates. A margin around the main camera view resumes simulation
// before a character enters the screen, so the reset settles off-screen.
[DisallowMultipleComponent]
public sealed class SoftBoneVisibilityGate : MonoBehaviour
{
    [Tooltip("메인 카메라 시야 밖이라도 이 거리(미터) 안쪽이면 머리카락/치마 물리를 계속 계산합니다. 화면에 들어오기 전에 미리 계산을 재개하는 여유 범위입니다.")]
    [SerializeField, Min(0f)] private float viewMargin = 6f;

    private static readonly Dictionary<EZSoftBone, SoftBoneVisibilityGate> owners = new();
    private static readonly Plane[] frustum = new Plane[6];
    private static int frustumFrame = -1;
    private static Camera frustumCamera;

    private Player player;
    private Renderer[] renderers;
    private int evaluatedFrame = -1;
    private bool visible = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        owners.Clear();
        EZSoftBone.SimulationGate = ShouldSimulate;
    }

    private void Awake()
    {
        player = GetComponent<Player>();
        renderers = GetComponentsInChildren<Renderer>(true);
        foreach (EZSoftBone bone in GetComponentsInChildren<EZSoftBone>(true)) owners[bone] = this;
    }

    private void OnDestroy()
    {
        foreach (EZSoftBone bone in GetComponentsInChildren<EZSoftBone>(true))
            if (owners.TryGetValue(bone, out SoftBoneVisibilityGate owner) && owner == this) owners.Remove(bone);
    }

    private static bool ShouldSimulate(EZSoftBone bone)
    {
        // Bones outside battle players (lobby avatars, previews) keep their original behaviour.
        if (!owners.TryGetValue(bone, out SoftBoneVisibilityGate gate) || gate == null || !gate.isActiveAndEnabled) return true;
        return gate.IsVisible();
    }

    private bool IsVisible()
    {
        if (evaluatedFrame == Time.frameCount) return visible;
        evaluatedFrame = Time.frameCount;
        visible = Evaluate();
        return visible;
    }

    private bool Evaluate()
    {
        if (player == null || player == Player.LocalPlayer) return true;
        // Rendered by any camera last frame (main, rear threat views, portraits, shadows).
        bool hasBounds = false;
        Bounds bounds = default;
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
            if (renderer.isVisible) return true;
            if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        if (!hasBounds) return false;
        Camera camera = Camera.main;
        if (camera == null) return true;
        if (frustumFrame != Time.frameCount || frustumCamera != camera)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, frustum);
            frustumFrame = Time.frameCount; frustumCamera = camera;
        }
        bounds.Expand(viewMargin * 2f);
        return GeometryUtility.TestPlanesAABB(frustum, bounds);
    }
}
