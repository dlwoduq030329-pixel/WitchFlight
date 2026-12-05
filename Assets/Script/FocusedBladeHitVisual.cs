using UnityEngine;

// Presentation only: the "ching" when a blade focus sword strikes. A large star flash snaps open at the hit point,
// thin sparks shoot outward, and the same summon ching plays, so the hit matches the summon.
// An empowered (vision books) strike flashes in the empowered violet palette.
public sealed class FocusedBladeHitVisual : MonoBehaviour
{
    private const float Seconds = .34f, SparkCount = 8;
    private Transform star, sparks;
    private Material starMaterial, sparkMaterial;
    private float startedAt, size;
    private Color starColor = new Color(1f, .97f, .85f, 1f), sparkColor = new Color(.8f, .93f, 1f, 1f);

    public static void Play(Vector3 position, float scale = 1f, bool empowered = false)
    {
        BattleAudio.PlayMagic(MagicType.BladeRain, MagicSound.SwordSummon, position);
        var root = new GameObject("Blade focus hit");
        root.transform.position = position;
        var visual = root.AddComponent<FocusedBladeHitVisual>();
        if (empowered) { visual.starColor = new Color(.95f, .78f, 1f, 1f); visual.sparkColor = new Color(.72f, .38f, 1f, 1f); }
        visual.Build(Mathf.Max(.1f, scale));
    }

    private void Build(float scale)
    {
        size = scale;
        startedAt = Time.time;
        starMaterial = Material(starColor);
        sparkMaterial = Material(sparkColor);
        star = new GameObject("Star").transform;
        star.SetParent(transform, false);
        Streak(star, new Vector3(3.4f, .24f, 1f), 0f, starMaterial);
        Streak(star, new Vector3(3.4f, .24f, 1f), 90f, starMaterial);
        Streak(star, new Vector3(1.7f, .14f, 1f), 45f, starMaterial);
        Streak(star, new Vector3(1.7f, .14f, 1f), -45f, starMaterial);
        Streak(star, new Vector3(.9f, .9f, 1f), 0f, starMaterial);
        sparks = new GameObject("Sparks").transform;
        sparks.SetParent(transform, false);
        for (int i = 0; i < SparkCount; i++)
            Streak(sparks, new Vector3(.8f, .07f, 1f), i * 360f / SparkCount + 22.5f, sparkMaterial);
        LateUpdate();
    }

    private static Material Material(Color color)
    {
        var material = CombatPresentation.CreateEffectMaterial(color);
        material.mainTexture = FocusedBladeVisual.SparkleTexture();
        return material;
    }

    private static void Streak(Transform parent, Vector3 scale, float roll, Material material)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var collider = quad.GetComponent<Collider>();
        if (collider != null) Destroy(collider);
        quad.transform.SetParent(parent, false);
        quad.transform.localRotation = Quaternion.Euler(0f, 0f, roll);
        quad.transform.localScale = scale;
        quad.GetComponent<Renderer>().sharedMaterial = material;
    }

    private void LateUpdate()
    {
        float age = Time.time - startedAt, t = Mathf.Clamp01(age / Seconds);
        if (t >= 1f) { Destroy(gameObject); return; }
        Camera view = Camera.main;
        Quaternion facing = view != null ? view.transform.rotation : Quaternion.identity;
        // The star snaps open in the first frames, then keeps widening slowly while it fades.
        float open = age < .06f ? Mathf.Lerp(.2f, 1f, 1f - Mathf.Pow(1f - age / .06f, 2f)) : Mathf.Lerp(1f, 1.35f, (age - .06f) / (Seconds - .06f));
        star.rotation = facing * Quaternion.Euler(0f, 0f, 15f + age * 220f);
        star.localScale = Vector3.one * open * size;
        starMaterial.color = new Color(starColor.r, starColor.g, starColor.b, Mathf.Clamp01(1.3f - t * 1.4f));
        // Sparks fly outward from the center and thin out.
        float burst = 1f - (1f - t) * (1f - t);
        sparks.rotation = facing;
        sparks.localScale = Vector3.one * size;
        for (int i = 0; i < sparks.childCount; i++)
        {
            Transform spark = sparks.GetChild(i);
            float angle = (i * 360f / SparkCount + 22.5f) * Mathf.Deg2Rad;
            spark.localPosition = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * Mathf.Lerp(.25f, 1.9f, burst);
            spark.localScale = new Vector3(Mathf.Lerp(.9f, .35f, t), .07f, 1f);
        }
        sparkMaterial.color = new Color(sparkColor.r, sparkColor.g, sparkColor.b, Mathf.Clamp01(1.2f - t));
    }

    private void OnDestroy()
    {
        if (starMaterial != null) Destroy(starMaterial);
        if (sparkMaterial != null) Destroy(sparkMaterial);
    }
}
