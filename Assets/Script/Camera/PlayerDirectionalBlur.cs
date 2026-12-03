using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[Serializable]
public sealed class PlayerDirectionalBlurSettings
{
    public bool enabled = true;
    [Tooltip("전진 3단계 + 실제 Shift 부스트 중에만 적용. 끄면 3단계부터 적용합니다.")]
    public bool requireBoost = true;
    [Tooltip("이동 반대 방향으로 늘어지는 거리(미터). 캐릭터 메시/포즈는 복제하지 않습니다.")]
    [Range(0f, 0.8f)] public float trailDistance = 0.18f;
    [Tooltip("1080p 기준 화면에서 늘어지는 길이의 상한(px).")]
    [Range(0f, 80f)] public float maximumPixels = 24f;
    [Range(0f, 1f)] public float strength = 0.45f;
    [Tooltip("본체 선명함 유지 정도. 1이면 본체는 유지하고 뒤쪽만 번집니다.")]
    [Range(0f, 1f)] public float preserveBody = 1f;
    [Min(0.01f)] public float responseSpeed = 10f;
}

// Current-frame silhouette + motion projection only. No cloned meshes or pose history.
internal sealed class PlayerDirectionalBlur : IDisposable
{
    private sealed class Source
    {
        public Renderer renderer;
        public MeshFilter filter;
        public SkinnedMeshRenderer skin;
        public Material[] originals, masks;
        public MaskLayout[] layouts;
        public Mesh Mesh => skin != null ? skin.sharedMesh : filter != null ? filter.sharedMesh : null;
    }
    private readonly List<Renderer> found = new();
    private readonly List<Material> materials = new();
    private readonly List<Source> sources = new();
    private readonly List<Source> previousSources = new();
    private readonly List<Material> maskPool = new();
    private Material maskDefaults;
    private readonly MaterialPropertyBlock properties = new();
    private Component owner;
    private Shader shader;
    private float nextRefresh, weight;
    private bool hasPosition;
    private bool hasTrailFrame;
    private Quaternion trailWorldToView;
    private float lastMovingTime;
    private Vector3 previousPosition, velocity;
    private PlayerDirectionalBlurSettings settings;
    public bool ProtectPlayer { get; private set; }
    public bool HasBlur => weight > 0.001f && settings != null && settings.enabled &&
        settings.trailDistance > 0f && settings.maximumPixels > 0f && settings.strength > 0f;
    public bool NeedsMask => ProtectPlayer || HasBlur;
    public Vector4 Trail { get; private set; }
    public Vector4 Anchor { get; private set; }
    public Vector4 ScreenRect { get; private set; }
    public Vector4 ClearRect { get; private set; }

    // Alpha-aware, depth-tested silhouette without enabling motion effects.
    internal void PrepareSilhouette(Transform root)
    {
        if (owner != root) { ReleaseSources(); owner = root; nextRefresh = 0f; }
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.5f;
            RefreshSources();
        }
    }

    public void Update(Player player, bool canShow, bool protect, PlayerDirectionalBlurSettings options, bool allowDirectional = true)
    {
        settings = options;
        if (!canShow || player == null) { ProtectPlayer = false; ResetMotion(); return; }
        if (owner != player)
        {
            ReleaseSources(); owner = player; nextRefresh = 0f; ResetMotion();
        }
        ProtectPlayer = protect;
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.5f;
            RefreshSources();
        }
        Vector3 position = player.transform.position;
        Vector3 travelled = hasPosition ? position - previousPosition : Vector3.zero;
        previousPosition = position;
        bool continuous = hasPosition && travelled.sqrMagnitude < 144f;
        if (travelled.sqrMagnitude > 0.000001f) lastMovingTime = Time.unscaledTime;
        // A single unchanged network/interpolation frame must not recapture a rotated camera.
        if (!continuous || Time.unscaledTime - lastMovingTime > 0.25f) hasTrailFrame = false;
        hasPosition = true;
        float dt = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
        // Actual displacement rather than requested speed: a blocked player cannot smear.
        Vector3 targetVelocity = continuous ? travelled / dt : Vector3.zero;
        velocity = continuous ? Vector3.Lerp(velocity, targetVelocity, 1f - Mathf.Exp(-20f * dt)) : Vector3.zero;
        bool show = allowDirectional && continuous && ShouldBlur(options.enabled, player.CurrentSpeedStage, player.IsBoosting,
            options.requireBoost) && targetVelocity.sqrMagnitude > 0.04f;
        weight = show ? Mathf.Lerp(weight, 1f, 1f - Mathf.Exp(-Mathf.Max(0.01f, options.responseSpeed) * dt)) : 0f;
    }

    internal static bool ShouldBlur(bool enabled, int stage, bool boosting, bool requireBoost) =>
        enabled && stage == 3 && (!requireBoost || boosting);

    private void ResetMotion()
    {
        hasPosition = false; velocity = Vector3.zero; weight = 0f; Trail = Vector4.zero;
        hasTrailFrame = false;
    }

    public void Prepare(Camera camera)
    {
        Trail = Vector4.zero;
        ScreenRect = new Vector4(1f, 1f, 0f, 0f);
        ClearRect = new Vector4(1f, 1f, 0f, 0f);
        if (!NeedsMask || owner == null) return;
        Vector3 center = camera.WorldToViewportPoint(owner is Player player ? player.LockAimPoint : owner.transform.position);
        if (center.z <= camera.nearClipPlane) return;
        Vector2 min = new Vector2(1f, 1f), max = Vector2.zero;
        foreach (Source source in sources)
        {
            if (!IsVisible(source, camera)) continue;
            Bounds bounds = source.renderer.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 p = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
                Vector3 uv = camera.WorldToViewportPoint(p);
                if (uv.z <= camera.nearClipPlane) continue;
                min = Vector2.Min(min, uv); max = Vector2.Max(max, uv);
            }
        }
        if (min.x > max.x || min.y > max.y) return;
        Vector2 size = new Vector2(Mathf.Max(1, camera.scaledPixelWidth), Mathf.Max(1, camera.scaledPixelHeight));
        // A small conservative guard also protects vertex-deformed / transparent
        // character surfaces when their auxiliary silhouette differs from the color pass.
        if (ProtectPlayer)
            ClearRect = new Vector4(min.x - 3f / size.x, min.y - 3f / size.y,
                max.x + 3f / size.x, max.y + 3f / size.y);
        if (!HasBlur) return;
        // Capture an orientation for this continuous flight segment. Camera orbit,
        // shoulder dolly and camera shake cannot turn a forward tail into a side tail.
        // Actual changes to world travel direction still change the trail direction.
        if (!hasTrailFrame)
        {
            trailWorldToView = Quaternion.Inverse(camera.transform.rotation);
            hasTrailFrame = true;
        }
        Vector3 localTravel = trailWorldToView * velocity.normalized * settings.trailDistance;
        float backDepth = center.z - localTravel.z;
        if (backDepth <= camera.nearClipPlane) return;
        float scale = camera.orthographic ? 0f : center.z / backDepth - 1f;
        float halfHeight = camera.orthographic ? camera.orthographicSize :
            backDepth * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * 0.5f);
        Vector2 shift = new Vector2(-localTravel.x / (2f * halfHeight * camera.aspect),
            -localTravel.y / (2f * halfHeight));
        Vector2 radius = Vector2.Max(new Vector2(Mathf.Abs(min.x - center.x), Mathf.Abs(min.y - center.y)),
            new Vector2(Mathf.Abs(max.x - center.x), Mathf.Abs(max.y - center.y)));
        float pixels = Mathf.Clamp(settings.maximumPixels, 0f, 80f) * size.y / 1080f;
        float limit = ProjectionLimit(shift, scale, radius, size, pixels);
        Trail = new Vector4(shift.x * limit, shift.y * limit, scale * limit, Mathf.Clamp01(settings.strength) * weight);
        Anchor = new Vector4(center.x, center.y, (backDepth - center.z) * limit, Mathf.Clamp01(settings.preserveBody));
        ScreenRect = new Vector4(min.x - pixels / size.x, min.y - pixels / size.y, max.x + pixels / size.x, max.y + pixels / size.y);
    }

    internal static float ProjectionLimit(Vector2 shift, float scale, Vector2 radius, Vector2 size, float maximumPixels)
    {
        float distance = Vector2.Scale(shift, size).magnitude + Mathf.Abs(scale) * Vector2.Scale(radius, size).magnitude;
        return distance > 0.0001f ? Mathf.Clamp01(maximumPixels / distance) : 0f;
    }

    private void RefreshSources()
    {
        owner.GetComponentsInChildren(true, found);
        int index = 0; bool changed = false;
        foreach (Renderer renderer in found)
        {
            if (!IsModelRenderer(renderer)) continue;
            if (index >= sources.Count || sources[index].renderer != renderer) { changed = true; break; }
            renderer.GetSharedMaterials(materials);
            Material[] old = sources[index].originals;
            if (old.Length != materials.Count) { changed = true; break; }
            for (int i = 0; i < old.Length; i++) if (old[i] != materials[i]) { changed = true; break; }
            if (changed) break;
            index++;
        }
        if (!changed && index == sources.Count) return;
        // Outline toggles and death fades swap material arrays often. Rebuild only renderers whose
        // materials changed, and recycle their masks instead of creating new Material objects.
        previousSources.Clear(); previousSources.AddRange(sources); sources.Clear();
        if (shader == null) shader = Resources.Load<Shader>("PlayerMotionMask");
        foreach (Renderer renderer in found)
        {
            if (!IsModelRenderer(renderer)) continue;
            renderer.GetSharedMaterials(materials);
            Source unchanged = TakeUnchangedSource(renderer);
            if (unchanged != null) { sources.Add(unchanged); continue; }
            var source = new Source { renderer = renderer, skin = renderer as SkinnedMeshRenderer,
                filter = renderer.GetComponent<MeshFilter>(), originals = materials.ToArray() };
            source.masks = new Material[source.originals.Length];
            for (int i = 0; i < source.originals.Length; i++)
                if (shader != null && source.originals[i] != null)
                    source.masks[i] = RentMask();
            sources.Add(source);
        }
        foreach (Source stale in previousSources)
            foreach (Material mask in stale.masks)
                if (mask != null) maskPool.Add(mask);
        previousSources.Clear();
    }

    private Source TakeUnchangedSource(Renderer renderer)
    {
        for (int s = 0; s < previousSources.Count; s++)
        {
            Source candidate = previousSources[s];
            if (candidate.renderer != renderer || candidate.originals.Length != materials.Count) continue;
            bool same = true;
            for (int i = 0; i < materials.Count && same; i++) same = candidate.originals[i] == materials[i];
            if (!same) continue;
            previousSources.RemoveAt(s);
            return candidate;
        }
        return null;
    }

    private Material RentMask()
    {
        if (maskDefaults == null)
            maskDefaults = new Material(shader) { name = "Player motion mask defaults", hideFlags = HideFlags.HideAndDontSave };
        int last = maskPool.Count - 1;
        if (last < 0)
            return new Material(shader) { name = "Player motion mask (runtime)", hideFlags = HideFlags.HideAndDontSave };
        Material mask = maskPool[last];
        maskPool.RemoveAt(last);
        // DrawMask writes only the properties the new original has; clear values left by the previous one.
        mask.CopyPropertiesFromMaterial(maskDefaults);
        return mask;
    }

    private static bool IsModelRenderer(Renderer renderer) => renderer is SkinnedMeshRenderer ||
        (renderer is MeshRenderer && renderer.GetComponent<MeshFilter>() != null);
    private static bool IsVisible(Source source, Camera camera) => source.renderer != null && source.renderer.enabled &&
        !source.renderer.forceRenderingOff && source.renderer.gameObject.activeInHierarchy && source.Mesh != null &&
        source.renderer.shadowCastingMode != ShadowCastingMode.ShadowsOnly && (camera.cullingMask & (1 << source.renderer.gameObject.layer)) != 0;

    // Renderers outside the camera frustum write no mask pixels; skipping them leaves the mask identical.
    private static readonly Plane[] frustumPlanes = new Plane[6];
    internal void DrawMask(RasterCommandBuffer cmd, Camera camera, Texture depth)
    {
        GeometryUtility.CalculateFrustumPlanes(camera, frustumPlanes);
        foreach (Source source in sources)
        {
            if (!IsVisible(source, camera) || !GeometryUtility.TestPlanesAABB(frustumPlanes, source.renderer.bounds)) continue;
            int count = Mathf.Min(source.Mesh.subMeshCount, source.masks.Length);
            for (int i = 0; i < count; i++)
            {
                Material mask = source.masks[i], original = source.originals[i];
                if (mask == null || original == null) continue;
                // Same values as before, read every draw; only the shader-constant lookups are cached.
                MaskLayout layout = LayoutFor(source, i, original);
                mask.SetFloat(UseAlphaId, layout.UsesAlpha(original) ? 1f : 0f);
                source.renderer.GetPropertyBlock(properties, i);
                if (layout.texture != 0)
                {
                    mask.SetTexture(MainTexId, properties.HasTexture(layout.texture) ? properties.GetTexture(layout.texture) : original.GetTexture(layout.texture));
                    mask.SetTextureScale(MainTexId, original.GetTextureScale(layout.texture));
                    mask.SetTextureOffset(MainTexId, original.GetTextureOffset(layout.texture));
                }
                mask.SetTexture(SceneDepthId, depth);
                if (layout.color != 0) mask.SetColor(ColorId, original.GetColor(layout.color));
                if (layout.alphaMask) mask.SetTexture(AlphaMaskId, original.GetTexture(AlphaMaskId));
                for (int f = 0; f < CopiedFloatIds.Length; f++)
                    if ((layout.copiedFloats & (1 << f)) != 0) mask.SetFloat(CopiedFloatIds[f], original.GetFloat(CopiedFloatIds[f]));
                cmd.DrawRenderer(source.renderer, mask, i, 0);
            }
        }
    }
    private static readonly int UseAlphaId = Shader.PropertyToID("_UseAlpha");
    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int SceneDepthId = Shader.PropertyToID("_SpeedSceneDepth");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int AlphaMaskId = Shader.PropertyToID("_AlphaMask");
    private static readonly int AlphaClipId = Shader.PropertyToID("_AlphaClip");
    private static readonly int[] CopiedFloatIds =
    {
        Shader.PropertyToID("_AlphaMaskMode"), Shader.PropertyToID("_AlphaMaskScale"), Shader.PropertyToID("_AlphaMaskValue"),
        Shader.PropertyToID("_Cutoff"), Shader.PropertyToID("_Cull"), Shader.PropertyToID("_Invisible")
    };

    // Which properties exist and the RenderType tag depend only on the shader, so they are
    // resolved once per shader instead of by string every draw. Values are still read each draw.
    private struct MaskLayout
    {
        public Shader shader;
        public bool alphaTag, alphaClip, alphaMask;
        public int texture, color, copiedFloats;
        public bool UsesAlpha(Material material) => alphaTag || material.renderQueue > (int)RenderQueue.GeometryLast ||
            material.IsKeywordEnabled("_ALPHATEST_ON") || (alphaClip && material.GetFloat(AlphaClipId) > 0.5f);
    }

    private static MaskLayout LayoutFor(Source source, int index, Material original)
    {
        if (source.layouts == null || source.layouts.Length != source.originals.Length)
            source.layouts = new MaskLayout[source.originals.Length];
        ref MaskLayout layout = ref source.layouts[index];
        Shader shader = original.shader;
        if (layout.shader == shader && shader != null) return layout;
        string renderType = original.GetTag("RenderType", false, "Opaque");
        layout.shader = shader;
        layout.alphaTag = renderType == "Transparent" || renderType == "TransparentCutout";
        layout.alphaClip = original.HasProperty(AlphaClipId);
        layout.texture = original.HasProperty(MainTexId) ? MainTexId : original.HasProperty(BaseMapId) ? BaseMapId : 0;
        layout.color = original.HasProperty(ColorId) ? ColorId : original.HasProperty(BaseColorId) ? BaseColorId : 0;
        layout.alphaMask = original.HasProperty(AlphaMaskId);
        layout.copiedFloats = 0;
        for (int f = 0; f < CopiedFloatIds.Length; f++)
            if (original.HasProperty(CopiedFloatIds[f])) layout.copiedFloats |= 1 << f;
        return layout;
    }

    private static bool UsesSourceAlpha(Material material)
    {
        string renderType = material.GetTag("RenderType", false, "Opaque");
        return renderType == "Transparent" || renderType == "TransparentCutout" ||
            material.renderQueue > (int)RenderQueue.GeometryLast || material.IsKeywordEnabled("_ALPHATEST_ON") ||
            (material.HasProperty("_AlphaClip") && material.GetFloat("_AlphaClip") > 0.5f);
    }
    private void ReleaseSources()
    {
        foreach (Source source in sources) foreach (Material mask in source.masks)
            if (mask != null) UnityEngine.Object.Destroy(mask);
        sources.Clear();
        foreach (Material mask in maskPool) if (mask != null) UnityEngine.Object.Destroy(mask);
        maskPool.Clear();
        if (maskDefaults != null) { UnityEngine.Object.Destroy(maskDefaults); maskDefaults = null; }
    }
    public void Dispose()
    {
        ReleaseSources(); found.Clear(); materials.Clear(); owner = null; ProtectPlayer = false; ResetMotion();
    }
}
