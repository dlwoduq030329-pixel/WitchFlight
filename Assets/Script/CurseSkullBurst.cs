using UnityEngine;

// Presentation only: the curse burst. Like the spell icon, three glowing teal-to-lavender skulls (the middle one
// largest) pop out over violet wisps and sparkles and float up as they fade, while a dark ring sweeps out to the radius.
// An empowered (vision books) curse bursts in the empowered violet palette instead of teal.
public sealed class CurseSkullBurst : MonoBehaviour
{
    private const float Seconds = 1.05f, RingSeconds = .4f;
    private Transform[] skulls = new Transform[3];
    private Transform wisps, ring, glow;
    private Transform[] sparkles = new Transform[4];
    private Material skullMaterial, wispMaterial, ringMaterial, glowMaterial, sparkleMaterial;
    private float startedAt, radius;
    private Color ringColor = new Color(.35f, .05f, .5f, .9f), glowColor = new Color(.25f, .9f, .8f, .7f), sparkleColor = new Color(.75f, 1f, .95f, 1f);

    private static readonly Vector3[] SkullOffsets = { new Vector3(0f, .2f, 0f), new Vector3(-1.75f, -.07f, .15f), new Vector3(1.75f, -.07f, .15f) };
    private static readonly float[] SkullSizes = { 3.2f, 2.15f, 2.15f };
    private static readonly float[] SkullDelays = { 0f, .05f, .05f };

    public static void Play(Vector3 position, float radius, bool empowered = false)
    {
        var root = new GameObject("Curse skull burst");
        root.transform.position = position;
        root.AddComponent<CurseSkullBurst>().Build(radius, empowered);
    }

    private void Build(float areaRadius, bool empowered)
    {
        if (empowered)
        {
            ringColor = new Color(.4f, .06f, .75f, .9f);
            glowColor = new Color(.68f, .25f, 1f, .7f);
            sparkleColor = new Color(.9f, .7f, 1f, 1f);
        }
        radius = Mathf.Max(1f, areaRadius);
        startedAt = Time.time;
        skullMaterial = Material(SkullTexture(empowered), Color.white);
        wispMaterial = Material(WispTexture(), Color.white);
        ringMaterial = Material(RingTexture(), ringColor);
        glowMaterial = Material(GlowTexture(), glowColor);
        sparkleMaterial = Material(FocusedBladeVisual.SparkleTexture(), sparkleColor);
        ring = Quad(ringMaterial, "Burst ring");
        glow = Quad(glowMaterial, "Burst glow");
        wisps = Quad(wispMaterial, "Violet wisps");
        // Side skulls sit behind the middle one, as on the icon.
        skulls[1] = Quad(skullMaterial, "Skull left");
        skulls[2] = Quad(skullMaterial, "Skull right");
        skulls[0] = Quad(skullMaterial, "Skull");
        for (int i = 0; i < sparkles.Length; i++)
        {
            sparkles[i] = new GameObject("Sparkle").transform;
            sparkles[i].SetParent(transform, false);
            Child(sparkles[i], new Vector3(.9f, .14f, 1f), 0f);
            Child(sparkles[i], new Vector3(.9f, .14f, 1f), 90f);
        }
        LateUpdate();
    }

    private static Material Material(Texture2D texture, Color color)
    {
        var material = CombatPresentation.CreateEffectMaterial(color);
        material.mainTexture = texture;
        return material;
    }

    private Transform Quad(Material material, string label)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = label;
        var collider = quad.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        quad.transform.SetParent(transform, false);
        var renderer = quad.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return quad.transform;
    }

    private void Child(Transform parent, Vector3 scale, float roll)
    {
        Transform quad = Quad(sparkleMaterial, "Sparkle streak");
        quad.SetParent(parent, false);
        quad.localRotation = Quaternion.Euler(0f, 0f, roll);
        quad.localScale = scale;
    }

    private void LateUpdate()
    {
        float age = Time.time - startedAt;
        if (age >= Seconds) { Destroy(gameObject); return; }
        Camera view = Camera.main;
        Quaternion facing = view != null ? view.transform.rotation : Quaternion.identity;
        Vector3 right = facing * Vector3.right, up = facing * Vector3.up, back = facing * Vector3.back;
        Vector3 center = transform.position;
        float rise = Mathf.Lerp(0f, 1.1f, 1f - Mathf.Pow(1f - age / Seconds, 2f));
        float fade = Mathf.Clamp01((Seconds - age) / .45f);

        for (int i = 0; i < skulls.Length; i++)
        {
            float local = Mathf.Max(0f, age - SkullDelays[i]);
            skulls[i].position = center + right * SkullOffsets[i].x + up * (SkullOffsets[i].y + rise) - back * SkullOffsets[i].z;
            skulls[i].rotation = facing * Quaternion.Euler(0f, 0f, i == 0 ? 0f : (i == 1 ? 10f : -10f));
            skulls[i].localScale = Vector3.one * SkullSizes[i] * Pop(local) * (age < SkullDelays[i] ? 0f : 1f);
        }
        skullMaterial.color = new Color(1f, 1f, 1f, fade);

        wisps.position = center + up * (-1.3f + rise * .8f) + back * .05f;
        wisps.rotation = facing;
        wisps.localScale = new Vector3(6.4f, 2.2f, 1f) * Mathf.Lerp(.6f, 1.08f, 1f - Mathf.Pow(1f - Mathf.Clamp01(age / .25f), 2f));
        wispMaterial.color = new Color(1f, 1f, 1f, fade * .95f);

        for (int i = 0; i < sparkles.Length; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f, row = i < 2 ? 0f : 1f;
            float twinkle = Mathf.Clamp01(Mathf.Sin((age * 9f) + i * 1.7f) * .5f + .6f);
            sparkles[i].position = center + right * side * (1.1f + row * 1.7f) + up * (-2.1f + row * .35f + rise * .7f) + back * .1f;
            sparkles[i].rotation = facing;
            sparkles[i].localScale = Vector3.one * (row == 0f ? .65f : .45f) * twinkle * Pop(age);
        }
        sparkleMaterial.color = new Color(sparkleColor.r, sparkleColor.g, sparkleColor.b, fade);

        // The dark ring sweeps out to the damage radius, so the area hit reads at a glance.
        float ringT = Mathf.Clamp01(age / RingSeconds);
        ring.position = center;
        ring.rotation = facing;
        ring.localScale = Vector3.one * radius * 2f * (1f - Mathf.Pow(1f - ringT, 3f));
        ringMaterial.color = new Color(ringColor.r, ringColor.g, ringColor.b, ringColor.a * (1f - ringT));
        float glowT = Mathf.Clamp01(age / .3f);
        glow.position = center + back * .1f;
        glow.rotation = facing;
        glow.localScale = Vector3.one * Mathf.Lerp(2f, 6.5f, 1f - (1f - glowT) * (1f - glowT));
        glowMaterial.color = new Color(glowColor.r, glowColor.g, glowColor.b, glowColor.a * (1f - glowT));
    }

    // 0 → 1.18 → 1: the skulls punch out of the burst.
    private static float Pop(float age)
    {
        const float peakAt = .09f, settle = .2f;
        if (age >= settle) return 1f;
        if (age < peakAt) { float t = age / peakAt; return 1.18f * (1f - (1f - t) * (1f - t)); }
        return Mathf.Lerp(1.18f, 1f, (age - peakAt) / (settle - peakAt));
    }

    private void OnDestroy()
    {
        if (skullMaterial != null) Destroy(skullMaterial);
        if (wispMaterial != null) Destroy(wispMaterial);
        if (ringMaterial != null) Destroy(ringMaterial);
        if (glowMaterial != null) Destroy(glowMaterial);
        if (sparkleMaterial != null) Destroy(sparkleMaterial);
    }

    private static Texture2D skullTexture, empoweredSkullTexture, wispTexture, ringTexture, glowTexture;

    private static float Box(Vector2 p, Vector2 half, float round)
    {
        Vector2 q = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y)) - half + Vector2.one * round;
        return Vector2.Max(q, Vector2.zero).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - round;
    }

    private static float Ellipse(Vector2 p, Vector2 center, Vector2 radii, float tilt)
    {
        Vector2 d = p - center;
        float c = Mathf.Cos(tilt), s = Mathf.Sin(tilt);
        d = new Vector2(c * d.x + s * d.y, -s * d.x + c * d.y);
        return (new Vector2(d.x / radii.x, d.y / radii.y).magnitude - 1f) * Mathf.Min(radii.x, radii.y);
    }

    // Cartoon skull like the icon: rounded cranium and jaw, slanted eye sockets, nose, teeth; teal top to lavender bottom
    // (empowered: pale lilac top to violet bottom).
    internal static Texture2D SkullTexture(bool purple)
    {
        if (purple ? empoweredSkullTexture != null : skullTexture != null) return purple ? empoweredSkullTexture : skullTexture;
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = purple ? "Curse burst skull (empowered)" : "Curse burst skull", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        Color top = purple ? new Color(.93f, .8f, 1f) : new Color(.55f, 1f, .9f);
        Color bottom = purple ? new Color(.6f, .28f, 1f) : new Color(.72f, .62f, 1f);
        Color socket = purple ? new Color(.22f, .05f, .4f) : new Color(.12f, .42f, .45f);
        Color glowColor = purple ? new Color(.75f, .4f, 1f) : new Color(.45f, 1f, .9f);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x / (size - 1f) * 2f - 1f, y / (size - 1f) * 2f - 1f);
                float cranium = (p - new Vector2(0f, .14f)).magnitude - .66f;
                float jaw = Box(p - new Vector2(0f, -.48f), new Vector2(.4f, .3f), .14f);
                float shape = Mathf.Min(cranium, jaw);
                float aa = 1.5f / size;
                float inside = Mathf.Clamp01(.5f - shape / aa);
                float outerGlow = Mathf.Pow(Mathf.Clamp01(1f - shape / .22f), 2f) * .45f * (1f - inside);
                float eyes = Mathf.Min(Ellipse(p, new Vector2(-.27f, -.02f), new Vector2(.2f, .15f), -.35f),
                    Ellipse(p, new Vector2(.27f, -.02f), new Vector2(.2f, .15f), .35f));
                float nose = Box(p - new Vector2(0f, -.27f), new Vector2(.055f, .075f), .04f);
                float teeth = 1f;
                if (p.y < -.48f && p.y > -.7f)
                    for (int t = -1; t <= 1; t++) teeth = Mathf.Min(teeth, Mathf.Abs(p.x - t * .16f) - .025f);
                float dark = Mathf.Clamp01(.5f - Mathf.Min(eyes, Mathf.Min(nose, teeth)) / aa);
                float v = Mathf.Clamp01((p.y + .8f) / 1.6f);
                Color c = Color.Lerp(bottom, top, v);
                float shine = Mathf.Clamp01(1f - (p - new Vector2(-.28f, .45f)).magnitude / .35f) * .35f;
                c = Color.Lerp(c, Color.white, shine);
                c = Color.Lerp(c, socket, dark * .9f);
                Color result = inside > 0f ? c : glowColor;
                pixels[y * size + x] = new Color(result.r, result.g, result.b, Mathf.Max(inside, outerGlow));
            }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        if (purple) empoweredSkullTexture = texture; else skullTexture = texture;
        return texture;
    }

    // Two violet crescent swooshes curling outward under the skulls.
    private static Texture2D WispTexture()
    {
        if (wispTexture != null) return wispTexture;
        const int w = 256, h = 96;
        wispTexture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Curse burst wisps", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (w - 1f) * 2f - 1f, v = y / (h - 1f);
                float a = Mathf.Abs(u);
                // Crescent rising toward the outer tips.
                float curve = .25f + .6f * a * a;
                float thick = .2f * Mathf.Sin(Mathf.PI * Mathf.Clamp01((a - .08f) / .92f));
                float d = Mathf.Abs(v - curve);
                float alpha = thick > .001f ? Mathf.Clamp01(1f - d / thick) : 0f;
                alpha = Mathf.Pow(alpha, .7f);
                Color c = Color.Lerp(new Color(.85f, .55f, 1f), new Color(.55f, .3f, .95f), a);
                pixels[y * w + x] = new Color(c.r, c.g, c.b, alpha);
            }
        wispTexture.SetPixels32(pixels);
        wispTexture.Apply(false, true);
        return wispTexture;
    }

    private static Texture2D RingTexture()
    {
        if (ringTexture != null) return ringTexture;
        const int size = 128;
        ringTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Curse burst ring", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x / (size - 1f) * 2f - 1f, y / (size - 1f) * 2f - 1f).magnitude;
                float band = Mathf.Clamp01(1f - Mathf.Abs(d - .9f) / .1f);
                float inner = Mathf.Clamp01(1f - d) * .25f * Mathf.Clamp01(d / .9f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Max(band * band, inner));
            }
        ringTexture.SetPixels32(pixels);
        ringTexture.Apply(false, true);
        return ringTexture;
    }

    private static Texture2D GlowTexture()
    {
        if (glowTexture != null) return glowTexture;
        const int size = 64;
        glowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Curse burst glow", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x / (size - 1f) * 2f - 1f, y / (size - 1f) * 2f - 1f).magnitude;
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(1f - d), 2.2f));
            }
        glowTexture.SetPixels32(pixels);
        glowTexture.Apply(false, true);
        return glowTexture;
    }
}
