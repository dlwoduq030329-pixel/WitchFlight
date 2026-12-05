using UnityEngine;

// Presentation only: the black seed the curse spell fires. Built when the curse projectile VFX prefab slot is empty.
// Forward is +Z. An obsidian husk with a faint violet seam, slowly tumbling, trailing dark violet.
public sealed class CurseSeedModel : MonoBehaviour
{
    private static Material husk, seam, trail;
    private Transform body;

    public static GameObject Create(Transform parent)
    {
        EnsureMaterials();
        var root = new GameObject("Curse seed");
        root.transform.SetParent(parent, false);
        var model = root.AddComponent<CurseSeedModel>();
        model.body = new GameObject("Seed body").transform;
        model.body.SetParent(root.transform, false);
        Part(model.body, PrimitiveType.Sphere, new Vector3(0f, 0f, 0f), new Vector3(.24f, .24f, .4f), husk);
        Part(model.body, PrimitiveType.Sphere, new Vector3(0f, 0f, .17f), new Vector3(.1f, .1f, .16f), husk);
        Part(model.body, PrimitiveType.Cylinder, Vector3.zero, new Vector3(.25f, .004f, .25f), seam, 90f);
        Part(model.body, PrimitiveType.Cylinder, new Vector3(0f, 0f, -.08f), new Vector3(.22f, .004f, .22f), seam, 90f);
        var tail = root.AddComponent<TrailRenderer>();
        tail.sharedMaterial = trail;
        tail.time = .22f;
        tail.startWidth = .2f;
        tail.endWidth = 0f;
        tail.startColor = new Color(.35f, .05f, .5f, .8f);
        tail.endColor = new Color(.05f, 0f, .08f, 0f);
        tail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return root;
    }

    private void Update()
    {
        if (body != null) body.localRotation = Quaternion.Euler(Time.time * 140f, 0f, Time.time * 260f) ;
    }

    private static void Part(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Material material, float pitch = 0f)
    {
        var part = GameObject.CreatePrimitive(type);
        var collider = part.GetComponent<Collider>();
        if (collider != null)
        {
            if (Application.isPlaying) Destroy(collider);
            else DestroyImmediate(collider);
        }
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        part.transform.localScale = scale;
        var renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static void EnsureMaterials()
    {
        if (husk == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader != null)
            {
                husk = new Material(shader) { name = "Curse seed husk" };
                husk.SetColor("_BaseColor", new Color(.04f, .03f, .05f));
                husk.SetFloat("_Metallic", .2f);
                husk.SetFloat("_Smoothness", .85f);
                husk.EnableKeyword("_EMISSION");
                husk.SetColor("_EmissionColor", new Color(.06f, 0f, .1f));
            }
            else husk = CombatPresentation.CreateEffectMaterial(new Color(.05f, .03f, .06f, 1f));
        }
        if (seam == null) seam = CombatPresentation.CreateEffectMaterial(new Color(.75f, .3f, 1f, 1f));
        if (trail == null) trail = CombatPresentation.CreateEffectMaterial(Color.white);
    }
}
