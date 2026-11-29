using System.Collections.Generic;
using UnityEngine;
using EZhex1991.EZSoftBone;

// Lift only the front panels. Keep bone lengths intact and let the hem hang down.
[DefaultExecutionOrder(15400)]
public sealed class SkirtSurfaceContact : MonoBehaviour
{
    private LobbySkirtSoftBone contact;
    private EZSoftBone solver;
    private Transform model;
    private Animator animator;
    private sealed class Panel { public Transform[] bones; public float weight; public Quaternion[] drape; }
    private Panel[] panels;
    private Transform[] affected;
    private Quaternion[] uncorrected;
    private bool applied;
    [System.NonSerialized] public float photoGravityDrape;
    [System.NonSerialized] public float photoDrapeResponse = 7f;
    [SerializeField, Range(0f, 90f)] private float maximumLift = 78.7f;
    [SerializeField, Range(0f, 1f)] private float hemDrape = 1f;

    public void Initialize(LobbySkirtSoftBone owner, EZSoftBone cloth, Transform character)
    {
        contact = owner; solver = cloth; model = character;
        animator = character.GetComponentInChildren<Animator>();
        var list = new List<Panel>(); var all = new List<Transform>();
        foreach (var root in cloth.rootBones)
        {
            if (root == null) continue;
            float weight = root.name == "Skirt_F_001" ? 1f : root.name.StartsWith("Skirt_01_001_") ? .85f : 0f;
            if (weight == 0f) continue;
            var chain = new List<Transform>();
            var current = root;
            for (int depth = 0; current != null && depth < 7; depth++)
            {
                chain.Add(current); all.Add(current);
                current = current.childCount > 0 ? current.GetChild(0) : null;
            }
            var drape = new Quaternion[chain.Count];
            for (int i = 0; i < drape.Length; i++) drape[i] = Quaternion.identity;
            list.Add(new Panel { bones = chain.ToArray(), weight = weight, drape = drape });
        }
        panels = list.ToArray(); affected = all.ToArray(); uncorrected = new Quaternion[affected.Length];
    }
    private void Update() { Restore(); }
    private void OnDisable() { Restore(); }
    private void Restore()
    {
        if (!applied) return;
        for (int i = 0; i < affected.Length; i++) if (affected[i] != null) affected[i].localRotation = uncorrected[i];
        applied = false;
    }
    private void LateUpdate()
    {
        if (contact == null || !contact.isActiveAndEnabled || !contact.UseSeatedSurfaceCorrection || solver == null || !solver.enabled || animator == null || !animator.isHuman || panels == null) return;
        for (int i = 0; i < affected.Length; i++) uncorrected[i] = affected[i].localRotation;
        float bend = Mathf.Max(Bend(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg), Bend(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg));
        float lift = Mathf.SmoothStep(0f, maximumLift, Mathf.InverseLerp(10f, 50f, bend));
        float spacing = .012f * Mathf.Abs(model.lossyScale.y);
        foreach (var panel in panels)
        {
            var bones = panel.bones;
            bones[0].rotation = Quaternion.AngleAxis(-lift * panel.weight, model.right) * bones[0].rotation;
            if (photoGravityDrape <= 0f)
            {
                // Preserve the battle/lobby implementation; the new drape is photo-only.
                for (int i = 2; i < bones.Length - 1; i++)
                    bones[i].rotation = Quaternion.AngleAxis(lift * panel.weight * hemDrape / Mathf.Max(1, bones.Length - 3), model.right) * bones[i].rotation;
            }
            else
            {
                // One distributed bend, not a full return bend PLUS gravity at every joint.
                // A bounded curvature budget prevents neighbouring joints folding into a stack.
                int count = Mathf.Max(1, bones.Length - 3);
                float weightSum = count * (count + 1f) * .5f;
                float response = 1f - Mathf.Exp(-photoDrapeResponse * Mathf.Min(Time.deltaTime, .05f));
                Vector3 down = solver.gravity.sqrMagnitude > 0f ? solver.gravity.normalized : Vector3.down;
                for (int i = 2; i < bones.Length - 1; i++)
                {
                    Vector3 direction = bones[i + 1].position - bones[i].position;
                    if (direction.sqrMagnitude < 1e-10f) continue;
                    float arcWeight = (i - 1f) / weightSum;
                    float budget = (lift * panel.weight * hemDrape + 45f * photoGravityDrape) * arcWeight;
                    Quaternion worldTurn = Quaternion.RotateTowards(Quaternion.identity,
                        Quaternion.FromToRotation(direction, down), Mathf.Min(35f, budget));
                    Quaternion parent = bones[i].parent.rotation;
                    Quaternion localTurn = Quaternion.Inverse(parent) * worldTurn * parent;
                    panel.drape[i] = Quaternion.Slerp(panel.drape[i], localTurn, response);
                    bones[i].localRotation = panel.drape[i] * bones[i].localRotation;
                }
            }
            // Sample between joints too: a shaft can cross a segment while both ends are outside.
            // Rotate rather than translate joints, so ruffles cannot bunch through shortened bones.
            for (int i = 3; i < bones.Length - 1; i++)
            {
                var bone = bones[i]; var child = bones[i + 1];
                for (int pass = 0; pass < 1; pass++)
                {
                    Vector3 direction = child.position - bone.position;
                    Vector3 correction = Vector3.zero;
                    for (int sample = 1; sample <= 4; sample++)
                    {
                        float t = sample * .25f;
                        Vector3 point = bone.position + direction * t, resolved = point;
                        contact.ResolveFinalContact(ref resolved, spacing);
                        correction += (resolved - point) / t;
                    }
                    correction *= .25f;
                    if (correction.sqrMagnitude < 1e-10f) break;
                    Quaternion turn = Quaternion.FromToRotation(direction, direction + correction);
                    bone.rotation = Quaternion.RotateTowards(Quaternion.identity, turn, 5f) * bone.rotation;
                }
            }
        }
        applied = true;
    }
    private float Bend(HumanBodyBones upper, HumanBodyBones lower)
    {
        var a = animator.GetBoneTransform(upper); var b = animator.GetBoneTransform(lower);
        if (a == null || b == null) return 0f;
        Vector3 direction = model.InverseTransformDirection(b.position - a.position);
        return Mathf.Max(0f, Mathf.Atan2(direction.z, -direction.y) * Mathf.Rad2Deg);
    }
}


