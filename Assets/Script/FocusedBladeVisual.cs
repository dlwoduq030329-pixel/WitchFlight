using UnityEngine;

// Presentation only: the dao swords summoned by the blade focus perk while it charges, derived from networked state.
// Each summon pops in with a "ching": an overshooting scale, a star flash and a glint sweeping up the blade.
public sealed class FocusedBladeVisual : MonoBehaviour
{
    private const int MaxSwords = 8;
    private const float PopSeconds = .18f, FlashSeconds = .26f, GlintSeconds = .3f;
    private readonly GameObject[] swords = new GameObject[MaxSwords];
    private readonly bool[] pooled = new bool[MaxSwords];
    private readonly float[] summonedAt = new float[MaxSwords];
    private readonly Transform[] flashes = new Transform[MaxSwords];
    private readonly Transform[] glints = new Transform[MaxSwords];
    private readonly Material[] flashMaterials = new Material[MaxSwords];
    private Player owner;
    private MagicStatEntry entry;

    public void Initialize(Player player)
    {
        owner = player;
        entry = player.MagicTable != null ? player.MagicTable.GetStats(MagicType.BladeRain) : MagicStatTable.DefaultEntry(MagicType.BladeRain);
    }

    public void Refresh()
    {
        if (owner == null || owner.Object == null || !owner.Object.IsValid) { Hide(); return; }
        int count = Mathf.Min(MaxSwords, owner.FocusBladeCount);
        for (int i = 0; i < MaxSwords; i++)
        {
            if (i >= count) { Release(i); continue; }
            if (swords[i] != null) continue;
            Vector3 position = owner.FocusBladePosition(i, owner.FocusBladeCapacity);
            if (entry.rainFocusProjectilePrefab != null)
            {
                swords[i] = MagicVfxPool.Rent(entry.rainFocusProjectilePrefab, position, owner.transform.rotation, transform);
                pooled[i] = true;
            }
            else { swords[i] = DaoSwordModel.Create(transform); pooled[i] = false; }
            swords[i].transform.localScale = Vector3.zero;
            summonedAt[i] = Time.time;
            CreateFlash(i);
            BattleAudio.PlayMagic(MagicType.BladeRain, MagicSound.SwordSummon, position, owner.transform);
        }
    }

    private void LateUpdate()
    {
        if (owner == null || owner.Object == null || !owner.Object.IsValid) return;
        bool visible = !owner.IsHiddenBySmokeFor(Player.LocalPlayer);
        Vector3 target = TargetPoint();
        int capacity = owner.FocusBladeCapacity;
        Camera view = Camera.main;
        for (int i = 0; i < MaxSwords; i++)
        {
            if (swords[i] == null) continue;
            swords[i].SetActive(visible);
            Vector3 position = owner.FocusBladePosition(i, capacity);
            Vector3 forward = target - position;
            if (forward.sqrMagnitude < .001f) forward = owner.transform.forward;
            Quaternion rotation = Quaternion.LookRotation(forward.normalized);
            float age = Time.time - summonedAt[i];
            swords[i].transform.SetPositionAndRotation(position, rotation);
            swords[i].transform.localScale = Vector3.one * PopScale(age);
            UpdateFlash(i, position, rotation, age, visible, view);
        }
    }

    // 0 → 1.25 overshoot → 1: the blade snaps out instead of fading in.
    private static float PopScale(float age)
    {
        if (age >= PopSeconds) return 1f;
        const float peakAt = .07f;
        if (age < peakAt) { float t = age / peakAt; return 1.25f * (1f - (1f - t) * (1f - t)); }
        return Mathf.Lerp(1.25f, 1f, (age - peakAt) / (PopSeconds - peakAt));
    }

    private static Texture2D sparkleTexture;
    // Soft streak: bright core fading to transparent toward both ends and edges, so crossed quads read as a sparkle.
    internal static Texture2D SparkleTexture()
    {
        if (sparkleTexture != null) return sparkleTexture;
        const int size = 64;
        sparkleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Blade focus sparkle", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = Mathf.Abs(x / (size - 1f) * 2f - 1f), v = Mathf.Abs(y / (size - 1f) * 2f - 1f);
                float along = Mathf.Pow(1f - u, 2.2f), across = Mathf.Pow(Mathf.Clamp01(1f - v), 1.6f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(along * across) * 255f));
            }
        sparkleTexture.SetPixels32(pixels);
        sparkleTexture.Apply(false, true);
        return sparkleTexture;
    }

    private void CreateFlash(int index)
    {
        var material = CombatPresentation.CreateEffectMaterial(new Color(.85f, .95f, 1f, 1f));
        material.mainTexture = SparkleTexture();
        flashMaterials[index] = material;
        var flash = new GameObject("Summon flash").transform;
        flash.SetParent(transform, false);
        Streak(flash, new Vector3(2.2f, .16f, 1f), 0f, material);
        Streak(flash, new Vector3(2.2f, .16f, 1f), 90f, material);
        Streak(flash, new Vector3(1.1f, .1f, 1f), 45f, material);
        Streak(flash, new Vector3(1.1f, .1f, 1f), -45f, material);
        Streak(flash, new Vector3(.45f, .45f, 1f), 0f, material);
        flashes[index] = flash;
        var glint = new GameObject("Blade glint").transform;
        glint.SetParent(transform, false);
        Streak(glint, new Vector3(.7f, .1f, 1f), 0f, material);
        Streak(glint, new Vector3(.7f, .1f, 1f), 90f, material);
        glints[index] = glint;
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

    private void UpdateFlash(int index, Vector3 position, Quaternion bladeRotation, float age, bool visible, Camera view)
    {
        if (flashes[index] == null) return;
        if (age >= Mathf.Max(FlashSeconds, GlintSeconds)) { DestroyFlash(index); return; }
        Quaternion facing = view != null ? view.transform.rotation : bladeRotation;
        float flashT = Mathf.Clamp01(age / FlashSeconds);
        flashes[index].gameObject.SetActive(visible && flashT < 1f);
        flashes[index].SetPositionAndRotation(position, facing * Quaternion.Euler(0f, 0f, age * 240f));
        flashes[index].localScale = Vector3.one * Mathf.Lerp(.25f, 1.6f, 1f - (1f - flashT) * (1f - flashT));
        // The glint rides up the blade from guard to tip once the sword has snapped out.
        float glintT = Mathf.Clamp01((age - .05f) / (GlintSeconds - .05f));
        glints[index].gameObject.SetActive(visible && age >= .05f && glintT < 1f);
        glints[index].SetPositionAndRotation(position + bladeRotation * new Vector3(0f, -.02f, glintT * 1.45f), facing);
        glints[index].localScale = Vector3.one * (1f - Mathf.Abs(glintT * 2f - 1f) * .6f);
        if (flashMaterials[index] != null)
            flashMaterials[index].color = new Color(.85f, .95f, 1f, Mathf.Clamp01(1.2f - Mathf.Max(flashT, glintT)));
    }

    private Vector3 TargetPoint()
    {
        var id = owner.GetRainTarget(0);
        if (owner.Runner != null && owner.Runner.TryFindObject(id, out var obj) && obj != null && obj.IsValid)
        {
            var victim = obj.GetComponent<Player>();
            return victim != null ? victim.LockAimPoint : obj.transform.position;
        }
        return owner.MagicCastPosition + owner.transform.forward * 10f;
    }

    private void DestroyFlash(int index)
    {
        if (flashes[index] != null) Destroy(flashes[index].gameObject);
        if (glints[index] != null) Destroy(glints[index].gameObject);
        if (flashMaterials[index] != null) Destroy(flashMaterials[index]);
        flashes[index] = glints[index] = null;
        flashMaterials[index] = null;
    }

    private void Release(int index)
    {
        DestroyFlash(index);
        if (swords[index] == null) return;
        if (pooled[index]) MagicVfxPool.Release(swords[index]);
        else Destroy(swords[index]);
        swords[index] = null;
    }

    public void Hide()
    {
        for (int i = 0; i < MaxSwords; i++) Release(i);
    }

    private void OnDisable() => Hide();
    private void OnDestroy() => Hide();
}
