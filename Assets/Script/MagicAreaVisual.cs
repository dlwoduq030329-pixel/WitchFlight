using UnityEngine;

// Display only. Radius is the actual spherical damage radius, including at flight altitude.
public sealed class MagicAreaVisual : MonoBehaviour
{
    private Material material;
    private LineRenderer countdown;
    private Vector3 authoredScale = Vector3.one;
    private bool burst;
    private float burstStarted, burstLifetime, burstExpandSeconds, burstStartScale, burstTargetScale;
    private Color burstColor;
    // True when the built-in boundary is drawn (no authored prefab). It is already recolored through SetArea, and its
    // per-frame material alpha must not be overridden by a recolor property block.
    public bool UsesBuiltInBoundary => material != null;

    public static MagicAreaVisual Create(GameObject prefab, string label, bool empowered = false)
    {
        var root = new GameObject(label);
        var visual = root.AddComponent<MagicAreaVisual>();
        var custom = CombatPresentation.InstantiateVfx(prefab,Vector3.zero,Quaternion.identity,root.transform, empoweredVariant: empowered);
        if (custom != null) { visual.authoredScale = root.transform.localScale; return visual; }
        visual.material = CombatPresentation.CreateEffectMaterial(Color.cyan);
        visual.BuildBoundary();
        visual.countdown = Ring(root.transform,visual.material,Quaternion.identity);
        return visual;
    }

    // Built-in boundary (no prefab): a faint charged shell, a bright equator band with a spinning dashed rim,
    // latitude lines, slowly turning meridians, a strike axis, and crackling arcs that skitter over the surface.
    private const int ArcCount = 4, ArcPoints = 12;
    private Material dimMaterial, shellMaterial, arcMaterial, dashMaterial;
    private Transform meridians, dashRing;
    private LineRenderer[] arcs;
    private float nextArcAt;
    private Color areaColor = Color.cyan;

    private void BuildBoundary()
    {
        dimMaterial = CombatPresentation.CreateEffectMaterial(Color.cyan);
        shellMaterial = CombatPresentation.CreateEffectMaterial(Color.cyan);
        arcMaterial = CombatPresentation.CreateEffectMaterial(Color.white);
        dashMaterial = CombatPresentation.CreateEffectMaterial(Color.cyan);
        dashMaterial.mainTexture = DashTexture();
        var shell = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        shell.name = "Charged shell";
        var collider = shell.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
        shell.transform.SetParent(transform, false);
        shell.transform.localScale = Vector3.one * 2f; // Unity sphere radius .5 -> authored radius 1.
        var shellRenderer = shell.GetComponent<Renderer>();
        shellRenderer.sharedMaterial = shellMaterial;
        shellRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        shellRenderer.receiveShadows = false;
        Ring(transform, material, Quaternion.identity).widthMultiplier = .26f;
        foreach (float height in new[] { .5f, -.5f })
        {
            LineRenderer latitude = Ring(transform, dimMaterial, Quaternion.identity);
            latitude.transform.localPosition = Vector3.up * height;
            latitude.transform.localScale = Vector3.one * Mathf.Sqrt(1f - height * height);
            latitude.widthMultiplier = .07f;
        }
        meridians = new GameObject("Meridians").transform;
        meridians.SetParent(transform, false);
        for (int i = 0; i < 3; i++) Ring(meridians, dimMaterial, Quaternion.Euler(90f, i * 60f, 0f)).widthMultiplier = .06f;
        dashRing = new GameObject("Dashed rim").transform;
        dashRing.SetParent(transform, false);
        LineRenderer dash = Ring(dashRing, dashMaterial, Quaternion.identity);
        dash.transform.localScale = Vector3.one * 1.06f;
        dash.widthMultiplier = .2f;
        dash.textureMode = LineTextureMode.RepeatPerSegment;
        var axis = new GameObject("Strike axis").AddComponent<LineRenderer>();
        axis.transform.SetParent(transform, false);
        axis.sharedMaterial = dimMaterial; axis.useWorldSpace = false; axis.positionCount = 2;
        axis.SetPosition(0, Vector3.up); axis.SetPosition(1, Vector3.down);
        axis.widthMultiplier = .08f;
        axis.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        arcs = new LineRenderer[ArcCount];
        for (int i = 0; i < ArcCount; i++)
        {
            arcs[i] = new GameObject("Surface arc").AddComponent<LineRenderer>();
            arcs[i].transform.SetParent(transform, false);
            arcs[i].sharedMaterial = arcMaterial; arcs[i].useWorldSpace = false; arcs[i].positionCount = ArcPoints;
            arcs[i].widthCurve = new AnimationCurve(new Keyframe(0f, .02f), new Keyframe(.5f, .11f), new Keyframe(1f, .02f));
            arcs[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        RerollArcs();
    }

    // Each arc follows a short great-circle stretch with jagged offsets, re-rolled several times a second.
    private void RerollArcs()
    {
        if (arcs == null) return;
        for (int i = 0; i < arcs.Length; i++)
        {
            bool on = Random.value < .75f;
            arcs[i].enabled = on;
            if (!on) continue;
            Vector3 a = Random.onUnitSphere, axis = Vector3.Cross(a, Random.onUnitSphere).normalized;
            float span = Random.Range(25f, 60f);
            for (int p = 0; p < ArcPoints; p++)
            {
                float t = p / (ArcPoints - 1f);
                Vector3 point = Quaternion.AngleAxis(span * t, axis) * a;
                float jag = p == 0 || p == ArcPoints - 1 ? 0f : Random.Range(-.035f, .035f);
                arcs[i].SetPosition(p, point * (1.01f + jag) + Vector3.Cross(point, axis) * Random.Range(-.03f, .03f));
            }
        }
        nextArcAt = Time.time + Random.Range(.05f, .09f);
    }

    private void AnimateBoundary()
    {
        if (arcs == null) return;
        if (meridians != null) meridians.localRotation = Quaternion.Euler(0f, Time.time * 12f, 0f);
        if (dashRing != null) dashRing.localRotation = Quaternion.Euler(0f, -Time.time * 25f, 0f);
        if (Time.time >= nextArcAt) RerollArcs();
        float flicker = .65f + .35f * Mathf.PerlinNoise(Time.time * 18f, 0f);
        Color bright = Color.Lerp(areaColor, Color.white, .55f);
        arcMaterial.color = new Color(bright.r, bright.g, bright.b, Mathf.Clamp01(areaColor.a + .1f) * flicker);
        float pulse = .5f + .5f * Mathf.Sin(Time.time * 5f);
        shellMaterial.color = new Color(areaColor.r, areaColor.g, areaColor.b, areaColor.a * Mathf.Lerp(.025f, .05f, pulse));
    }

    private static Texture2D dashTexture;
    private static Texture2D DashTexture()
    {
        if (dashTexture != null) return dashTexture;
        dashTexture = new Texture2D(16, 4, TextureFormat.RGBA32, false) { name = "Area dashed rim", wrapMode = TextureWrapMode.Repeat };
        var pixels = new Color32[16 * 4];
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 16; x++)
                pixels[y * 16 + x] = new Color32(255, 255, 255, (byte)(x >= 2 && x < 9 ? 255 : 0));
        dashTexture.SetPixels32(pixels);
        dashTexture.Apply(false, true);
        return dashTexture;
    }

    public static LineRenderer Ring(Transform parent, Material material, Quaternion rotation)
    {
        var obj = new GameObject("Magic ring");
        obj.transform.SetParent(parent,false);
        obj.transform.localRotation = rotation;
        var ring = obj.AddComponent<LineRenderer>();
        ring.sharedMaterial = material; ring.useWorldSpace = false; ring.loop = true;
        ring.positionCount = 64; ring.widthMultiplier = .14f;
        ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        for (int i=0;i<64;i++)
        {
            float angle = i * Mathf.PI * 2f / 64;
            ring.SetPosition(i,new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle)));
        }
        return ring;
    }

    public void SetArea(Vector3 center, float radius, Color color, float progress)
    {
        transform.position = center;
        transform.localScale = authoredScale * Mathf.Max(.1f,radius);
        if (material != null) material.color = color;
        areaColor = color;
        if (dimMaterial != null) dimMaterial.color = new Color(color.r, color.g, color.b, color.a * .45f);
        if (dashMaterial != null) dashMaterial.color = new Color(color.r, color.g, color.b, color.a * .8f);
        if (countdown != null)
        {
            countdown.gameObject.SetActive(progress > 0f);
            countdown.transform.localScale = Vector3.one * Mathf.Max(.02f,1f-progress);
        }
    }

    public static void ThunderFlash(Vector3 point, float radius, MagicStatEntry stats)
    {
        BattleAudio.PlayMagic(MagicType.Thunder, MagicSound.AreaWarning, point);
        CreateBurst(point, radius, stats.thunderFlashVfxPrefab, stats.thunderVfxReferenceRadius,
            1f, .01f, .14f, stats.visionBooksEmpowered ? new Color(.65f,.18f,1f,.3f) : new Color(1f,.92f,.6f,.3f), stats.visionBooksEmpowered);
    }

    public static void ThunderBurst(Vector3 point, MagicStatEntry stats)
    {
        BattleAudio.PlayMagic(MagicType.Thunder, MagicSound.Impact, point);
        float expand = stats.thunderBurstExpandSeconds > 0f ? stats.thunderBurstExpandSeconds : .12f;
        float start = stats.thunderBurstStartScale > 0f ? stats.thunderBurstStartScale : .08f;
        CreateBurst(point, stats.radius, stats.thunderBurstVfxPrefab != null ? stats.thunderBurstVfxPrefab : stats.impactVfxPrefab,
            stats.thunderVfxReferenceRadius, start, expand, Mathf.Max(expand + .05f, stats.vfxLifetime), stats.visionBooksEmpowered ? new Color(.65f,.18f,1f,.5f) : new Color(.7f,.85f,1f,.5f), stats.visionBooksEmpowered);
    }

    private static void CreateBurst(Vector3 point, float radius, GameObject prefab, float referenceRadius,
        float start, float expand, float lifetime, Color color, bool empowered = false)
    {
        var root = new GameObject("Thunder area flash / burst");
        // Start particle systems only after the initial small scale has been applied.
        root.SetActive(false);
        root.transform.position = point;
        var visual = root.AddComponent<MagicAreaVisual>();
        visual.burst = true;
        visual.burstStarted = Time.time;
        visual.burstLifetime = lifetime;
        visual.burstExpandSeconds = expand;
        visual.burstStartScale = Mathf.Clamp01(start);
        var custom = CombatPresentation.InstantiateVfx(prefab, point, Quaternion.identity, root.transform, empoweredVariant: empowered);
        visual.burstTargetScale = Mathf.Max(.1f, radius) / (custom != null && referenceRadius > 0f ? referenceRadius : 1f);
        if (custom == null)
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var collider = sphere.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
            sphere.transform.SetParent(root.transform, false);
            sphere.transform.localScale = Vector3.one * 2f; // Unity sphere radius .5 -> authored radius 1.
            visual.material = CombatPresentation.CreateEffectMaterial(color);
            var renderer = sphere.GetComponent<Renderer>();
            renderer.sharedMaterial = visual.material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        if(empowered && custom!=null) VisionEmpoweredVisual.Apply(custom,1f);
        visual.burstColor = color;
        root.transform.localScale = Vector3.one * visual.burstTargetScale * visual.burstStartScale;
        root.SetActive(true);
    }

    public static float BurstScale(float elapsed, float expandSeconds, float startScale)
    {
        float t = Mathf.Clamp01(elapsed / Mathf.Max(.01f, expandSeconds));
        return Mathf.Lerp(Mathf.Clamp01(startScale), 1f, 1f - (1f-t)*(1f-t)*(1f-t));
    }

    private void Update()
    {
        if (!burst) { AnimateBoundary(); return; }
        if (BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive)
        { MagicVfxPool.Release(gameObject); return; }
        float age = Time.time - burstStarted;
        if (age >= burstLifetime) { MagicVfxPool.Release(gameObject); return; }
        transform.localScale = Vector3.one * burstTargetScale * BurstScale(age, burstExpandSeconds, burstStartScale);
        if (material != null)
        {
            Color color = burstColor;
            color.a *= 1f - Mathf.Clamp01((age-burstExpandSeconds) / Mathf.Max(.01f,burstLifetime-burstExpandSeconds));
            material.color = color;
        }
    }

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (dimMaterial != null) Destroy(dimMaterial);
        if (shellMaterial != null) Destroy(shellMaterial);
        if (arcMaterial != null) Destroy(arcMaterial);
        if (dashMaterial != null) Destroy(dashMaterial);
    }
}
