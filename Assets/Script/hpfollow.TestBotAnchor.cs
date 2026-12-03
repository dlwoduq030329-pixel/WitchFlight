using UnityEngine;

// Training bots (MagicTestBot) have no head bone, and their models differ in height
// (e.g. GhostBot). Place their HP bar above the top of the model instead of a fixed height.
public sealed partial class hpfollow
{
    [Header("훈련 봇 체력바 위치")]
    [Tooltip("훈련 봇은 머리 본이 없어 모델(렌더러)의 맨 위를 기준으로 체력바를 둡니다. 모델 맨 위에서 이만큼(월드 단위) 위에 표시합니다.")]
    [SerializeField, Min(0f)] private float testBotTopMargin = .5f;
    private Renderer[] testBotRenderers;

    private Vector3 BarAnchorPosition()
    {
        float scale = owner.WorldScaleMultiplier;
        if (headAnchor != null) return headAnchor.position + worldOffset * scale;
        if (owner.IsTestBot && TryGetTestBotTop(out Vector3 top)) return top + Vector3.up * testBotTopMargin;
        return transform.position + Vector3.up * (1.5f * scale) + worldOffset * scale;
    }

    private bool TryGetTestBotTop(out Vector3 top)
    {
        // Snapshot the model renderers once; later children (magic effects, UI) must not move the bar.
        if (testBotRenderers == null)
        {
            var found = new System.Collections.Generic.List<Renderer>();
            foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
                if (candidate is SkinnedMeshRenderer || candidate is MeshRenderer) found.Add(candidate);
            testBotRenderers = found.ToArray();
        }
        bool any = false;
        Bounds bounds = default;
        foreach (Renderer model in testBotRenderers)
        {
            if (model == null || !model.enabled || !model.gameObject.activeInHierarchy) continue;
            if (!any) { bounds = model.bounds; any = true; }
            else bounds.Encapsulate(model.bounds);
        }
        top = any ? new Vector3(bounds.center.x, bounds.max.y, bounds.center.z) : default;
        return any;
    }
}
