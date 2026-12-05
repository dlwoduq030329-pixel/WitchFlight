using UnityEngine;

// Presentation only: one-shot effects drawn on the body of a player who was just hit.
// Fire: flame tongues flare up around the body ("화륵"). Blade: a black slash cuts across the body.
// A spell empowered by the vision books draws the same shapes in the empowered violet palette.
public sealed class MagicBodyHitVisual : MonoBehaviour
{
    private const int FlameCount = 12;
    private const float FireSeconds = .6f, SlashSeconds = .38f;

    private Player victim;
    private MagicType kind;
    private float startedAt, slashRoll;
    private Vector3 offset;
    private Transform[] parts;
    private float[] partDelay, partAngle, partHeight, partSize;
    private Material material, glowMaterial;
    private bool empowered;
    private Color glowColor = new Color(1f, .55f, .15f, .9f);

    public static void Play(MagicType magic, Player victim, Vector3 point, Vector3 direction, bool empowered = false)
    {
        if (victim == null || (magic != MagicType.Fire && magic != MagicType.Blade)) return;
        var root = new GameObject(magic == MagicType.Fire ? "Fire body flare" : "Blade body slash");
        var visual = root.AddComponent<MagicBodyHitVisual>();
        visual.victim = victim;
        visual.kind = magic;
        visual.empowered = empowered;
        if (empowered) visual.glowColor = new Color(.7f, .3f, 1f, .9f);
        visual.startedAt = Time.time;
        visual.offset = point - victim.LockAimPoint;
        if (magic == MagicType.Fire) visual.BuildFire();
        else visual.BuildSlash(direction);
        visual.LateUpdate();
    }

    private Vector3 Center => victim != null && victim.Object != null && victim.Object.IsValid ? victim.LockAimPoint : transform.position;

    private void BuildFire()
    {
        material = CombatPresentation.CreateEffectMaterial(Color.white);
        material.mainTexture = FlameTexture(empowered);
        glowMaterial = CombatPresentation.CreateEffectMaterial(glowColor);
        glowMaterial.mainTexture = GlowTexture();
        parts = new Transform[FlameCount + 1];
        partDelay = new float[FlameCount]; partAngle = new float[FlameCount]; partHeight = new float[FlameCount]; partSize = new float[FlameCount];
        for (int i = 0; i < FlameCount; i++)
        {
            parts[i] = Quad(material, "Flame").transform;
            partDelay[i] = Random.Range(0f, .1f);
            partAngle[i] = i * Mathf.PI * 2f / FlameCount + Random.Range(-.25f, .25f);
            partHeight[i] = Random.Range(-.7f, .2f);
            partSize[i] = Random.Range(.75f, 1.25f);
        }
        parts[FlameCount] = Quad(glowMaterial, "Flare glow").transform;
    }

    private void BuildSlash(Vector3 direction)
    {
        material = CombatPresentation.CreateEffectMaterial(Color.white);
        material.mainTexture = SlashTexture(empowered);
        // The cut leans along the blade's travel, read on screen as a diagonal.
        Camera view = Camera.main;
        Vector3 screen = view != null ? view.transform.InverseTransformDirection(direction) : Vector3.right;
        slashRoll = Mathf.Atan2(screen.y, screen.x) * Mathf.Rad2Deg;
        if (Mathf.Abs(Mathf.DeltaAngle(slashRoll, 0f)) < 20f || Mathf.Abs(Mathf.DeltaAngle(slashRoll, 180f)) < 20f) slashRoll += 28f;
        parts = new[] { Quad(material, "Slash").transform, Quad(material, "Cross slash").transform };
    }

    private Renderer Quad(Material shared, string label)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = label;
        var collider = quad.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        quad.transform.SetParent(transform, false);
        var renderer = quad.GetComponent<Renderer>();
        renderer.sharedMaterial = shared;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return renderer;
    }

    private void LateUpdate()
    {
        float age = Time.time - startedAt;
        float duration = kind == MagicType.Fire ? FireSeconds : SlashSeconds;
        if (age >= duration) { Destroy(gameObject); return; }
        bool visible = victim == null || !victim.IsHiddenBySmokeFor(Player.LocalPlayer);
        for (int i = 0; i < parts.Length; i++) if (parts[i] != null) parts[i].gameObject.SetActive(visible);
        Camera view = Camera.main;
        Quaternion facing = view != null ? view.transform.rotation : Quaternion.identity;
        transform.position = Center;
        if (kind == MagicType.Fire) UpdateFire(age, view, facing);
        else UpdateSlash(age, facing);
    }

    private void UpdateFire(float age, Camera view, Quaternion facing)
    {
        Vector3 center = Center;
        Vector3 toCamera = view != null ? view.transform.position - center : Vector3.back;
        toCamera.y = 0f;
        Quaternion upright = toCamera.sqrMagnitude > .001f ? Quaternion.LookRotation(-toCamera.normalized, Vector3.up) : Quaternion.identity;
        for (int i = 0; i < FlameCount; i++)
        {
            float t = Mathf.Clamp01((age - partDelay[i]) / (FireSeconds - partDelay[i]));
            // Each tongue whooshes up fast, stretches, then thins out while it rises away.
            float rise = 1f - Mathf.Pow(1f - t, 3f);
            float height = Mathf.Lerp(.25f, 1.55f, Mathf.Min(1f, t * 3f)) * (1f - t * .5f) * partSize[i];
            float width = Mathf.Lerp(.55f, .2f, t) * partSize[i];
            float radius = Mathf.Lerp(.25f, .62f, rise);
            Vector3 ring = new Vector3(Mathf.Cos(partAngle[i]), 0f, Mathf.Sin(partAngle[i])) * radius;
            parts[i].position = center + ring + Vector3.up * (partHeight[i] + rise * .9f + height * .5f);
            parts[i].rotation = upright * Quaternion.Euler(0f, 0f, Mathf.Sin(age * 30f + i) * 6f);
            parts[i].localScale = new Vector3(width, height, 1f) * (age < partDelay[i] ? 0f : 1f);
        }
        float flareT = Mathf.Clamp01(age / .22f);
        parts[FlameCount].position = center + offset * .5f;
        parts[FlameCount].rotation = facing;
        parts[FlameCount].localScale = Vector3.one * Mathf.Lerp(1.1f, 2.6f, 1f - (1f - flareT) * (1f - flareT));
        glowMaterial.color = new Color(glowColor.r, glowColor.g, glowColor.b, glowColor.a * (1f - flareT));
        float fade = Mathf.Clamp01((FireSeconds - age) / .25f);
        material.color = new Color(1f, 1f, 1f, fade);
    }

    private void UpdateSlash(float age, Quaternion facing)
    {
        Vector3 center = Center + offset * .3f;
        for (int i = 0; i < parts.Length; i++)
        {
            float delay = i * .06f;
            float t = Mathf.Clamp01((age - delay) / (SlashSeconds - delay));
            // The cut opens across the body almost instantly, then the gash thins and fades.
            float open = Mathf.Clamp01((age - delay) / .05f);
            float length = (i == 0 ? 3.4f : 2.3f) * (1f - Mathf.Pow(1f - open, 3f));
            float thickness = (i == 0 ? .55f : .4f) * Mathf.Lerp(1f, .08f, t * t);
            float roll = slashRoll + (i == 0 ? 0f : 74f);
            parts[i].position = center + facing * new Vector3(0f, 0f, -.25f - i * .02f);
            parts[i].rotation = facing * Quaternion.Euler(0f, 0f, roll);
            parts[i].localScale = new Vector3(Mathf.Max(.001f, length), Mathf.Max(.001f, thickness), 1f) * (age < delay ? 0f : 1f);
        }
        material.color = new Color(1f, 1f, 1f, Mathf.Clamp01((SlashSeconds - age) / .2f));
    }

    private void OnDestroy()
    {
        if (material != null) Destroy(material);
        if (glowMaterial != null) Destroy(glowMaterial);
    }

    private static Texture2D flameTexture, empoweredFlameTexture, glowTexture, slashTexture, empoweredSlashTexture;

    // Teardrop flame: white-yellow base, orange body, red transparent tip (empowered: white-lilac, violet, deep purple).
    private static Texture2D FlameTexture(bool purple)
    {
        if (purple ? empoweredFlameTexture != null : flameTexture != null) return purple ? empoweredFlameTexture : flameTexture;
        Color baseColor = purple ? new Color(1f, .92f, 1f) : new Color(1f, .98f, .75f);
        Color bodyColor = purple ? new Color(.8f, .4f, 1f) : new Color(1f, .62f, .12f);
        Color tipColor = purple ? new Color(.45f, .08f, .9f) : new Color(.85f, .12f, .03f);
        Color hotColor = purple ? new Color(.97f, .9f, 1f) : new Color(1f, .95f, .8f);
        const int w = 64, h = 128;
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = purple ? "Body flare flame (empowered)" : "Body flare flame", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = y / (h - 1f);
            float halfWidth = .5f * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(Mathf.Clamp01(v * 1.05f), .55f)), 1.1f) * (1f - v * .55f);
            Color body = v < .35f ? Color.Lerp(baseColor, bodyColor, v / .35f)
                : Color.Lerp(bodyColor, tipColor, (v - .35f) / .65f);
            for (int x = 0; x < w; x++)
            {
                float u = Mathf.Abs(x / (w - 1f) - .5f);
                float edge = halfWidth > .001f ? 1f - u / halfWidth : 0f;
                float alpha = Mathf.Clamp01(edge * 2.2f) * Mathf.Clamp01((1f - v) * 1.8f) * Mathf.Clamp01(v * 8f);
                Color c = Color.Lerp(body, hotColor, Mathf.Clamp01(edge - .55f) * (1f - v));
                pixels[y * w + x] = new Color(c.r, c.g, c.b, alpha);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        if (purple) empoweredFlameTexture = texture; else flameTexture = texture;
        return texture;
    }

    private static Texture2D GlowTexture()
    {
        if (glowTexture != null) return glowTexture;
        const int size = 64;
        glowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Body flare glow", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x / (size - 1f) * 2f - 1f, y / (size - 1f) * 2f - 1f).magnitude;
                pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(1f - d), 2f));
            }
        glowTexture.SetPixels32(pixels);
        glowTexture.Apply(false, true);
        return glowTexture;
    }

    // Crescent cut: an ink-black gash pointed at both ends, with a thin dark-crimson rim so it reads on dark skies
    // (empowered: a black-violet gash with a bright violet rim).
    private static Texture2D SlashTexture(bool purple)
    {
        if (purple ? empoweredSlashTexture != null : slashTexture != null) return purple ? empoweredSlashTexture : slashTexture;
        Color rimColor = purple ? new Color(.62f, .18f, 1f) : new Color(.45f, .02f, .06f);
        Color coreColor = purple ? new Color(.07f, .01f, .12f) : new Color(.02f, .01f, .02f);
        const int w = 128, h = 32;
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = purple ? "Blade body slash (empowered)" : "Blade body slash", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (w - 1f), v = y / (h - 1f) * 2f - 1f;
                float bend = .35f * (1f - Mathf.Pow(u * 2f - 1f, 2f));
                float half = .55f * Mathf.Pow(Mathf.Sin(Mathf.PI * u), .8f) * (.35f + .65f * u);
                float d = half > .001f ? Mathf.Abs(v - bend) / half : 2f;
                float core = Mathf.Clamp01((1f - d) * 3f);
                float rim = Mathf.Clamp01(1f - Mathf.Abs(d - 1f) * 4f);
                Color c = Color.Lerp(rimColor, coreColor, core);
                float alpha = Mathf.Max(core, rim * .8f);
                pixels[y * w + x] = new Color(c.r, c.g, c.b, alpha);
            }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        if (purple) empoweredSlashTexture = texture; else slashTexture = texture;
        return texture;
    }
}
