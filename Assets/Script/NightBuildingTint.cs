using System.Collections.Generic;
using UnityEngine;

// Per-renderer overrides: never edits shared materials or another scene.
[ExecuteAlways, DisallowMultipleComponent]
public sealed class NightBuildingTint : MonoBehaviour
{
    [SerializeField] private Material[] buildingMaterials;
    [SerializeField, Range(0f, 1f)] private float brightness = .45f;
    [SerializeField, Range(0f, 1f), Tooltip("나무에만 추가로 적용하는 밝기 배율. 작을수록 더 어둡습니다.")]
    private float treeBrightnessMultiplier = .6f;
    [SerializeField] private Color tint = new Color(.8f, .86f, 1f, 1f);
    private sealed class Slot
    {
        public Renderer renderer;
        public int index;
        public Material material;
        public MaterialPropertyBlock original;
    }
    private readonly List<Slot> slots = new();
    private bool dirty;
    [System.Serializable] private struct VegetationMaterial { public Material source, night; }
    [SerializeField] private VegetationMaterial[] vegetationMaterials;
    [SerializeField, Range(0f, 1f)] private float vegetationBrightnessMultiplier = .6f;
    private readonly Dictionary<Renderer, Material[]> originalMaterials = new();
    private static readonly string[] Colors = { "_BaseColor", "_Color", "_1st_ShadeColor", "_2nd_ShadeColor", "_HighColor", "_RimLightColor", "_Color1", "_Color2", "_HighlightColor" };
    private void OnEnable() { Rebuild(); }
    private void Start() { Rebuild(); }
    private void OnValidate() { dirty = true; }
    private void Update() { if (dirty) { dirty = false; Rebuild(); } }
    private void Rebuild()
    {
        Restore();
        if (buildingMaterials == null || !gameObject.scene.IsValid() || !gameObject.scene.isLoaded) return;
        var allowed = new HashSet<Material>(buildingMaterials);
        var allowedNames = new HashSet<string>();
        foreach (var material in buildingMaterials) if (material != null) allowedNames.Add(material.name);

        foreach (var root in gameObject.scene.GetRootGameObjects())
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var materials = renderer.sharedMaterials;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                var prefabRenderer = UnityEditor.PrefabUtility.GetCorrespondingObjectFromSource(renderer);
                if (prefabRenderer != null)
                {
                    var authored = prefabRenderer.sharedMaterials;
                    bool repaired = false;
                    for (int k = 0; k < materials.Length && k < authored.Length; k++)
                        if (materials[k] == null || (materials[k].shader != null && materials[k].shader.name == "WitchFlight/NightVegetation"))
                        { materials[k] = authored[k]; repaired = true; }
                    if (repaired) renderer.sharedMaterials = materials;
                }
            }
#endif
            for (int i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                if (material != null && vegetationMaterials != null)
                    foreach (var entry in vegetationMaterials)
                        if (entry.source != null && entry.night != null &&
                            (material == entry.source || material.name == entry.source.name + " (Flight Wind)"))
                        {
                            if (!originalMaterials.ContainsKey(renderer)) originalMaterials.Add(renderer, renderer.sharedMaterials);
                            materials[i] = entry.night;
                            renderer.sharedMaterials = materials;
                            material = entry.night;
                            break;
                        }
                if (material == null) continue;
                string shaderName = material.shader != null ? material.shader.name : "";
                bool vegetation = shaderName.Contains("TFF_CustomGrass") || shaderName.Contains("TFF_CustomToonVegetation") || (shaderName == "WitchFlight/NightVegetation" || shaderName == "WitchFlight/NightGrass");
                bool tree = renderer.GetComponentInParent<TFFTreeBend>() != null;
                if (!tree)
                    for (Transform parent = renderer.transform; parent != null; parent = parent.parent)
                        if (TFFTreeBend.IsStandingTree(parent.name)) { tree = true; break; }
                if (!allowed.Contains(material) && !allowedNames.Contains(material.name.Replace(" (Flight Wind)", "")) && !vegetation && !tree) continue;
                var original = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(original, i);
                slots.Add(new Slot { renderer = renderer, index = i, material = material, original = original });
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block, i);
                foreach (string property in material.HasProperty("_NightTint") ? System.Array.Empty<string>() : Colors)
                {
                    if (!material.HasProperty(property)) continue;
                    Color source = block.HasColor(property) ? block.GetColor(property) : material.GetColor(property);
                    Color adjusted = source * tint * brightness * (tree ? treeBrightnessMultiplier : 1f);
                    adjusted.a = source.a;
                    block.SetColor(property, adjusted);
                }
                if (material.HasProperty("_NightTint")) block.SetColor("_NightTint", tint * brightness * (tree ? treeBrightnessMultiplier : vegetationBrightnessMultiplier));
                renderer.SetPropertyBlock(block, i);
            }
        }
    }
    private void Restore()
    {
        foreach (var slot in slots)
            if (slot.renderer != null) slot.renderer.SetPropertyBlock(slot.original.isEmpty ? null : slot.original, slot.index);
        slots.Clear();
        foreach (var pair in originalMaterials) if (pair.Key != null) pair.Key.sharedMaterials = pair.Value;
        originalMaterials.Clear();

    }
    private void OnDisable() { Restore(); }
}
