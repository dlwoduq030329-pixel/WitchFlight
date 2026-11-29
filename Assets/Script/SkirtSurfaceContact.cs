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
    private sealed class Panel { public Transform[] bones; public float weight; }
    private Panel[] panels;
    private Transform[] affected;
    private Quaternion[] uncorrected;
    private bool applied;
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
            list.Add(new Panel { bones = chain.ToArray(), weight = weight });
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
            // Start draping immediately after the supported root. Leaving the first
            // two segments straight projected the front hem too far past the knees.
            // Keep the same total return angle and authored lengths; spread the bend
            // toward the upper chain instead of stretching/scaling the skirt shorter.
            int count = bones.Length - 2;
            float weightSum = count * (count + 1f) * .5f;
            for (int i = 1; i < bones.Length - 1; i++)
            {
                float share = (count - i + 1f) / Mathf.Max(1f, weightSum);
                float angle = lift * panel.weight * hemDrape * share;
                bones[i].rotation = Quaternion.AngleAxis(angle, model.right) * bones[i].rotation;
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


