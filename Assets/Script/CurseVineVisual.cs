using UnityEngine;

// Presentation only: dark vines that sweep up and coil around a cursed player until the delayed burst.
// Used when the curse "weakness attached" VFX prefab slot is empty. Positions follow the victim every frame.
// The burst area is shown around the mark: a faint sphere with a camera-facing outline and a horizontal rim at the
// real damage radius, plus a ring that closes in from outside and lands on the rim when the burst goes off.
// Curse motifs decorate the area like the thunder boundary: dim latitude rings and slowly turning meridians, a
// thorn crown spinning on the camera-facing outline (readable from any angle), a rune circle on the horizontal rim,
// and dark tendrils that creep over the surface. Widths scale with the radius so they read from lock-on distance.
// An empowered (vision books) curse draws vines and area in the empowered violet palette.
public sealed class CurseVineVisual : MonoBehaviour
{
    private const int RingPoints = 64;
    private const float ClosingStartScale = 1.6f;
    private float burstRadius;
    private bool empowered;
    private Transform area, shell, outline, rim, closing;
    private LineRenderer outlineLine, rimLine, closingLine;
    private Material shellMaterial, areaLineMaterial, closingMaterial;
    private const int TendrilCount = 5, TendrilPoints = 16;
    private Transform surface, meridians, thornRing, runeRing;
    private Material dimMaterial, thornMaterial, runeMaterial, tendrilMaterial;
    private LineRenderer[] tendrils;
    private LineRenderer thornLine, runeLine, latitudeA, latitudeB;
    private LineRenderer[] meridianLines = new LineRenderer[3];
    private Vector3[] tendrilStart, tendrilAxis;
    private float[] tendrilBorn, tendrilLife, tendrilSpan, tendrilCurl;
    private readonly Vector3[] tendrilBuffer = new Vector3[TendrilPoints];
    private const int VineCount = 5, Points = 30;
    private const float GrowSeconds = .45f;
    private Player victim;
    private float startedAt, duration;
    private LineRenderer[] vines, glows;
    private float[] startAngle, turns, phase;
    private Material vineMaterial, glowMaterial;
    private readonly Vector3[] buffer = new Vector3[Points];

    public static CurseVineVisual Attach(GameObject root, Player victim, float burstDelay, float burstRadius = 0f, bool empowered = false)
    {
        var visual = root.AddComponent<CurseVineVisual>();
        visual.victim = victim;
        visual.burstRadius = Mathf.Max(0f, burstRadius);
        visual.empowered = empowered;
        visual.startedAt = Time.time;
        visual.duration = Mathf.Max(.2f, burstDelay);
        visual.Build();
        visual.LateUpdate();
        return visual;
    }

    private void Build()
    {
        vineMaterial = CombatPresentation.CreateEffectMaterial(new Color(.1f, .02f, .12f, 1f));
        glowMaterial = CombatPresentation.CreateEffectMaterial(new Color(.55f, .1f, .8f, .35f));
        vines = new LineRenderer[VineCount];
        glows = new LineRenderer[VineCount];
        startAngle = new float[VineCount]; turns = new float[VineCount]; phase = new float[VineCount];
        for (int i = 0; i < VineCount; i++)
        {
            startAngle[i] = i * Mathf.PI * 2f / VineCount + Random.Range(-.3f, .3f);
            turns[i] = Random.Range(1.1f, 1.6f) * (i % 2 == 0 ? 1f : -1f);
            phase[i] = Random.Range(0f, 10f);
            glows[i] = Line("Vine glow", glowMaterial, .2f, .05f);
            vines[i] = Line("Vine", vineMaterial, .085f, .015f);
        }
        if (burstRadius > 0f) BuildArea();
    }

    private Color AreaColor => empowered ? new Color(.72f, .3f, 1f) : new Color(.62f, .12f, .78f);

    private void BuildArea()
    {
        area = new GameObject("Curse burst area").transform;
        area.SetParent(transform, false);
        shellMaterial = CombatPresentation.CreateEffectMaterial(AreaColor);
        areaLineMaterial = CombatPresentation.CreateEffectMaterial(AreaColor);
        closingMaterial = CombatPresentation.CreateEffectMaterial(AreaColor);
        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "Burst area shell";
        var collider = sphere.GetComponent<Collider>();
        if (collider != null) { collider.enabled = false; Destroy(collider); }
        shell = sphere.transform;
        shell.SetParent(area, false);
        var shellRenderer = sphere.GetComponent<Renderer>();
        shellRenderer.sharedMaterial = shellMaterial;
        shellRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        shellRenderer.receiveShadows = false;
        outlineLine = Ring("Burst area outline", areaLineMaterial, false, out outline);
        rimLine = Ring("Burst area rim", areaLineMaterial, true, out rim);
        closingLine = Ring("Burst closing ring", closingMaterial, true, out closing);
        BuildDecorations();
    }

    // Unit-radius decorations under one transform scaled to the burst radius (line widths stay in world units).
    private void BuildDecorations()
    {
        surface = new GameObject("Curse area decorations").transform;
        surface.SetParent(area, false);
        dimMaterial = CombatPresentation.CreateEffectMaterial(AreaColor);
        thornMaterial = CombatPresentation.CreateEffectMaterial(AreaColor);
        thornMaterial.mainTexture = ThornTexture();
        runeMaterial = CombatPresentation.CreateEffectMaterial(AreaColor);
        runeMaterial.mainTexture = RuneTexture();
        tendrilMaterial = CombatPresentation.CreateEffectMaterial(AreaColor);
        foreach (float height in new[] { .5f, -.5f })
        {
            LineRenderer latitude = Ring("Latitude", dimMaterial, true, out Transform holder);
            holder.SetParent(surface, false);
            holder.localPosition = Vector3.up * height;
            holder.localScale = Vector3.one * Mathf.Sqrt(1f - height * height);
            if (latitudeA == null) latitudeA = latitude; else latitudeB = latitude;
        }
        meridians = new GameObject("Meridians").transform;
        meridians.SetParent(surface, false);
        for (int i = 0; i < 3; i++)
        {
            LineRenderer meridian = Ring("Meridian", dimMaterial, false, out Transform holder);
            holder.SetParent(meridians, false);
            holder.localRotation = Quaternion.Euler(0f, i * 60f, 0f);
            meridianLines[i] = meridian;
        }
        thornLine = Ring("Thorn crown", thornMaterial, false, out thornRing, 28);
        thornRing.SetParent(surface, false);
        thornLine.textureMode = LineTextureMode.RepeatPerSegment;
        runeLine = Ring("Rune circle", runeMaterial, true, out runeRing, 20);
        runeRing.SetParent(surface, false);
        runeLine.textureMode = LineTextureMode.RepeatPerSegment;
        tendrils = new LineRenderer[TendrilCount];
        tendrilStart = new Vector3[TendrilCount]; tendrilAxis = new Vector3[TendrilCount];
        tendrilBorn = new float[TendrilCount]; tendrilLife = new float[TendrilCount];
        tendrilSpan = new float[TendrilCount]; tendrilCurl = new float[TendrilCount];
        for (int i = 0; i < TendrilCount; i++)
        {
            var obj = new GameObject("Creeping tendril");
            obj.transform.SetParent(surface, false);
            var line = obj.AddComponent<LineRenderer>();
            line.sharedMaterial = tendrilMaterial;
            line.useWorldSpace = false;
            line.numCapVertices = 2;
            line.widthCurve = new AnimationCurve(new Keyframe(0f, .3f), new Keyframe(.6f, 1f), new Keyframe(1f, .2f));
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            tendrils[i] = line;
            SpawnTendril(i, Time.time - Random.Range(0f, .8f));
        }
    }

    private void SpawnTendril(int i, float bornAt)
    {
        tendrilStart[i] = Random.onUnitSphere;
        tendrilAxis[i] = Vector3.Cross(tendrilStart[i], Random.onUnitSphere).normalized;
        tendrilBorn[i] = bornAt;
        tendrilLife[i] = Random.Range(.6f, .95f);
        tendrilSpan[i] = Random.Range(35f, 70f);
        tendrilCurl[i] = Random.Range(2.5f, 4f) * (Random.value < .5f ? -1f : 1f);
    }

    // Tendrils creep along the sphere with a curling sway, then wither from the tail and respawn elsewhere.
    private void UpdateDecorations(float age, float charge, float appear, Color c)
    {
        if (surface == null) return;
        float r = burstRadius;
        surface.localScale = Vector3.one * r;
        float speed = Mathf.Lerp(1f, 2.4f, charge);
        meridians.localRotation = Quaternion.Euler(0f, Time.time * 10f * speed, 0f);
        // The thorn crown sits just outside the silhouette and spins around the view axis.
        Camera view = Camera.main;
        Quaternion toCamera = view != null ? Quaternion.LookRotation(view.transform.forward, view.transform.up) : Quaternion.identity;
        thornRing.rotation = toCamera * Quaternion.Euler(0f, 0f, Time.time * 18f * speed);
        thornRing.localScale = Vector3.one * 1.045f;
        runeRing.localRotation = Quaternion.Euler(0f, -Time.time * 16f * speed, 0f);
        // Line widths are in world units: keep them proportional to the area so the pattern reads from afar.
        thornLine.widthMultiplier = r * .12f;
        runeLine.widthMultiplier = r * .1f;
        latitudeA.widthMultiplier = latitudeB.widthMultiplier = r * .007f;
        foreach (LineRenderer meridian in meridianLines) meridian.widthMultiplier = r * .006f;
        foreach (LineRenderer creeping in tendrils) creeping.widthMultiplier = r * .035f;
        dimMaterial.color = new Color(c.r, c.g, c.b, appear * Mathf.Lerp(.22f, .38f, charge));
        thornMaterial.color = new Color(c.r, c.g, c.b, appear * Mathf.Lerp(.7f, 1f, charge));
        Color rune = Color.Lerp(c, Color.white, .3f);
        runeMaterial.color = new Color(rune.r, rune.g, rune.b, appear * Mathf.Lerp(.4f, .85f, charge) * (.75f + .25f * Mathf.Sin(age * 7f)));
        Color tendril = Color.Lerp(new Color(.12f, .02f, .2f), c, .45f + .4f * charge);
        tendrilMaterial.color = new Color(tendril.r, tendril.g, tendril.b, appear * .9f);
        for (int i = 0; i < TendrilCount; i++)
        {
            float t = (Time.time - tendrilBorn[i]) / tendrilLife[i];
            if (t >= 1f) { SpawnTendril(i, Time.time); t = 0f; }
            float head = Mathf.Clamp01(t / .65f), tail = Mathf.Clamp01((t - .55f) / .45f);
            int count = TendrilPoints;
            for (int p = 0; p < count; p++)
            {
                float s = Mathf.Lerp(tail, head, p / (count - 1f));
                Vector3 point = Quaternion.AngleAxis(tendrilSpan[i] * s, tendrilAxis[i]) * tendrilStart[i];
                Vector3 side = Vector3.Cross(point, tendrilAxis[i]);
                float curl = Mathf.Sin(s * tendrilCurl[i] * Mathf.PI + age * 2f + i) * .07f;
                tendrilBuffer[p] = (point + side * curl).normalized * 1.01f;
            }
            tendrils[i].positionCount = count;
            tendrils[i].SetPositions(tendrilBuffer);
            tendrils[i].enabled = head - tail > .02f;
        }
    }

    // Unit circle; horizontal rings lie in XZ, the outline in XY so it can face the camera.
    private LineRenderer Ring(string label, Material material, bool horizontal, out Transform holder, int points = RingPoints)
    {
        var obj = new GameObject(label);
        holder = obj.transform;
        holder.SetParent(area, false);
        var line = obj.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = false;
        line.loop = true;
        line.positionCount = points;
        for (int i = 0; i < points; i++)
        {
            float angle = i * Mathf.PI * 2f / points;
            line.SetPosition(i, horizontal ? new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) : new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f));
        }
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }

    private void UpdateArea(float age, float charge)
    {
        if (area == null) return;
        // The root sits on the burst center but turns with the victim; the area stays level.
        area.rotation = Quaternion.identity;
        Camera view = Camera.main;
        float r = burstRadius;
        float width = Mathf.Clamp(r * .018f, .1f, .35f);
        float pulse = .5f + .5f * Mathf.Sin(age * Mathf.Lerp(6f, 22f, charge));
        float appear = Mathf.Clamp01(age / .25f);
        Color c = AreaColor;
        shell.localScale = Vector3.one * r * 2f;
        shellMaterial.color = new Color(c.r, c.g, c.b, appear * Mathf.Lerp(.04f, .11f, charge) * (.75f + .25f * pulse));
        outline.localScale = rim.localScale = Vector3.one * r;
        outline.rotation = view != null ? Quaternion.LookRotation(view.transform.forward, view.transform.up) : Quaternion.identity;
        outlineLine.widthMultiplier = rimLine.widthMultiplier = width;
        areaLineMaterial.color = new Color(c.r, c.g, c.b, appear * Mathf.Lerp(.45f, .85f, charge));
        // Closing ring: starts outside and lands exactly on the damage radius when the burst fires.
        float close = 1f - (1f - charge) * (1f - charge);
        closing.localScale = Vector3.one * r * Mathf.Lerp(ClosingStartScale, 1f, close);
        closingLine.widthMultiplier = width * Mathf.Lerp(.7f, 1.6f, charge);
        Color hot = Color.Lerp(c, Color.white, .35f * charge);
        closingMaterial.color = new Color(hot.r, hot.g, hot.b, appear * Mathf.Lerp(.35f, 1f, charge));
        UpdateDecorations(age, charge, appear, c);
    }

    private static Texture2D thornTexture, runeTexture;

    // One thorn per segment: a sharp spike pointing outward from the rim, with a thin base vine.
    private static Texture2D ThornTexture()
    {
        if (thornTexture != null) return thornTexture;
        const int w = 32, h = 16;
        thornTexture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Curse thorn rim", wrapMode = TextureWrapMode.Repeat };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (w - 1f), v = y / (h - 1f);
                float spike = 1f - Mathf.Abs(u - .4f) / .32f; // a leaning triangle
                float thorn = Mathf.Clamp01((spike - v * 1.1f) * 6f) * (v > .35f ? 1f : 0f);
                float vine = Mathf.Clamp01(1f - Mathf.Abs(v - .3f) / .1f);
                pixels[y * w + x] = new Color(1f, 1f, 1f, Mathf.Max(thorn, vine));
            }
        thornTexture.SetPixels32(pixels);
        thornTexture.Apply(false, true);
        return thornTexture;
    }

    // Rune circle: a diamond glyph with a dot, separated by short dashes.
    private static Texture2D RuneTexture()
    {
        if (runeTexture != null) return runeTexture;
        const int w = 32, h = 16;
        runeTexture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "Curse rune circle", wrapMode = TextureWrapMode.Repeat };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (w - 1f), v = y / (h - 1f);
                float diamond = Mathf.Abs(u - .3f) / .18f + Mathf.Abs(v - .5f) / .45f;
                float outline = Mathf.Clamp01(1f - Mathf.Abs(diamond - .85f) / .18f);
                float dot = Mathf.Clamp01(1f - diamond / .3f);
                float dash = (u > .62f && u < .9f && Mathf.Abs(v - .5f) < .1f) ? 1f : 0f;
                pixels[y * w + x] = new Color(1f, 1f, 1f, Mathf.Max(outline, Mathf.Max(dot, dash)));
            }
        runeTexture.SetPixels32(pixels);
        runeTexture.Apply(false, true);
        return runeTexture;
    }

    private LineRenderer Line(string label, Material material, float start, float end)
    {
        var obj = new GameObject(label);
        obj.transform.SetParent(transform, false);
        var line = obj.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = true;
        line.numCornerVertices = 2;
        line.numCapVertices = 2;
        line.widthCurve = new AnimationCurve(new Keyframe(0f, start), new Keyframe(.85f, Mathf.Lerp(start, end, .6f)), new Keyframe(1f, end));
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }

    private void LateUpdate()
    {
        if (victim == null || victim.Object == null || !victim.Object.IsValid) { SetVisible(false); return; }
        bool visible = !victim.IsHiddenBySmokeFor(Player.LocalPlayer);
        SetVisible(visible);
        if (!visible) return;
        float age = Time.time - startedAt;
        float grow = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / GrowSeconds), 2f);
        float charge = Mathf.Clamp01(age / duration);
        Transform body = victim.transform;
        Vector3 center = victim.LockAimPoint;
        Vector3 up = body.up, right = body.right, forward = body.forward;
        // The coils tighten and throb as the burst approaches.
        float radius = Mathf.Lerp(.5f, .38f, charge * charge) * (1f + Mathf.Sin(age * Mathf.Lerp(8f, 26f, charge)) * .04f * charge);
        for (int i = 0; i < VineCount; i++)
        {
            int count = Mathf.Clamp(Mathf.CeilToInt(grow * (Points - 1)) + 1, 2, Points);
            for (int p = 0; p < count; p++)
            {
                float s = Mathf.Min(p / (Points - 1f), grow);
                float angle = startAngle[i] + turns[i] * s * Mathf.PI * 2f;
                float wobble = Mathf.Sin(s * 18f + phase[i] + age * 3f) * .05f;
                float r = (radius + wobble) * Mathf.Lerp(1.35f, .95f, Mathf.Clamp01(s * 3f));
                float height = Mathf.Lerp(-1.05f, .65f, s);
                buffer[p] = center + up * height + (right * Mathf.Cos(angle) + forward * Mathf.Sin(angle)) * r;
            }
            vines[i].positionCount = glows[i].positionCount = count;
            for (int p = 0; p < count; p++) { vines[i].SetPosition(p, buffer[p]); glows[i].SetPosition(p, buffer[p]); }
        }
        if (empowered)
        {
            vineMaterial.color = Color.Lerp(new Color(.32f, .07f, .6f, 1f), new Color(.6f, .22f, 1f, 1f), charge);
            glowMaterial.color = new Color(.78f, .42f, 1f, Mathf.Lerp(.35f, .75f, charge) * (.8f + .2f * Mathf.Sin(age * 20f)));
        }
        else
        {
            vineMaterial.color = Color.Lerp(new Color(.08f, .01f, .1f, 1f), new Color(.25f, .02f, .3f, 1f), charge);
            glowMaterial.color = new Color(.6f, .12f, .9f, Mathf.Lerp(.25f, .6f, charge) * (.8f + .2f * Mathf.Sin(age * 20f)));
        }
        UpdateArea(age, charge);
    }

    private void SetVisible(bool visible)
    {
        if (area != null && area.gameObject.activeSelf != visible) area.gameObject.SetActive(visible);
        if (vines == null) return;
        for (int i = 0; i < VineCount; i++)
        {
            if (vines[i] != null && vines[i].enabled != visible) vines[i].enabled = visible;
            if (glows[i] != null && glows[i].enabled != visible) glows[i].enabled = visible;
        }
    }

    private void OnDestroy()
    {
        if (vineMaterial != null) Destroy(vineMaterial);
        if (glowMaterial != null) Destroy(glowMaterial);
        if (shellMaterial != null) Destroy(shellMaterial);
        if (areaLineMaterial != null) Destroy(areaLineMaterial);
        if (closingMaterial != null) Destroy(closingMaterial);
        if (dimMaterial != null) Destroy(dimMaterial);
        if (thornMaterial != null) Destroy(thornMaterial);
        if (runeMaterial != null) Destroy(runeMaterial);
        if (tendrilMaterial != null) Destroy(tendrilMaterial);
    }
}
