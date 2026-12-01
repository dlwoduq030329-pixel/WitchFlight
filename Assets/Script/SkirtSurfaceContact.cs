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
    private Transform[][] chains;
    private Transform[] affected;
    private Quaternion[] uncorrected;
    private bool applied;
    [SerializeField, Range(0f, 90f)] private float maximumLift = 78.7f;
    [SerializeField, Range(0f, 1f)] private float hemDrape = 1f;
    [Header("치마 관통 보정 (모든 치마 판)")]
    [Tooltip("앉은 자세가 아니어도 앞·옆·뒤 모든 치마 판의 뼈 사이 구간을 허벅지/빗자루/지팡이 충돌체 밖으로 돌려 냅니다.")]
    [SerializeField] private bool contactAllPanels = true;
    [Tooltip("보정을 시작할 뼈 구간 번호입니다. 0 = 허리 바로 아래부터, 숫자가 클수록 밑단 쪽만 보정합니다.")]
    [SerializeField, Range(0, 4)] private int firstContactSegment = 1;
    [Tooltip("한 프레임에 뼈 하나를 돌릴 수 있는 최대 각도(도)입니다. 너무 크면 치마가 튈 수 있습니다.")]
    [SerializeField, Range(1f, 45f)] private float maxContactTurn = 20f;
    [Tooltip("구간 보정 반복 횟수입니다. 늘리면 더 정확하지만 비용이 늘어납니다.")]
    [SerializeField, Range(1, 4)] private int contactPasses = 2;

    public void Initialize(LobbySkirtSoftBone owner, EZSoftBone cloth, Transform character)
    {
        contact = owner; solver = cloth; model = character;
        animator = character.GetComponentInChildren<Animator>();
        var list = new List<Panel>(); var all = new List<Transform>(); var allChains = new List<Transform[]>();
        foreach (var root in cloth.rootBones)
        {
            if (root == null) continue;
            var chain = new List<Transform>();
            var current = root;
            for (int depth = 0; current != null && depth < 7; depth++)
            {
                chain.Add(current); all.Add(current);
                current = current.childCount > 0 ? current.GetChild(0) : null;
            }
            allChains.Add(chain.ToArray());
            float weight = root.name == "Skirt_F_001" ? 1f : root.name.StartsWith("Skirt_01_001_") ? .85f : 0f;
            if (weight > 0f) list.Add(new Panel { bones = allChains[allChains.Count - 1], weight = weight });
        }
        panels = list.ToArray(); chains = allChains.ToArray();
        affected = all.ToArray(); uncorrected = new Quaternion[affected.Length];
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
        if (contact == null || !contact.isActiveAndEnabled || solver == null || !solver.enabled || animator == null || !animator.isHuman || panels == null) return;
        bool seated = contact.UseSeatedSurfaceCorrection;
        if (!seated && !contactAllPanels) return;
        for (int i = 0; i < affected.Length; i++) uncorrected[i] = affected[i].localRotation;
        float spacing = .012f * Mathf.Abs(model.lossyScale.y);
        if (seated) LiftFrontPanels(spacing);
        if (contactAllPanels) ResolvePanelSegments(spacing);
        applied = true;
    }
    // EZSoftBone only collides joints; a thigh or broom shaft can pass between two joints.
    // Rotate (never translate/stretch) each segment out of the contact capsules, top-down.
    private void ResolvePanelSegments(float spacing)
    {
        foreach (var bones in chains)
            for (int i = firstContactSegment; i < bones.Length - 1; i++)
                for (int pass = 0; pass < contactPasses; pass++)
                    if (!TurnSegmentOutOfContact(bones[i], bones[i + 1], spacing, maxContactTurn)) break;
    }
    private bool TurnSegmentOutOfContact(Transform bone, Transform child, float spacing, float maxTurn)
    {
        if (bone == null || child == null) return false;
        Vector3 direction = child.position - bone.position;
        if (direction.sqrMagnitude < 1e-10f) return false;
        Vector3 correction = Vector3.zero;
        for (int sample = 1; sample <= 4; sample++)
        {
            float t = sample * .25f;
            Vector3 point = bone.position + direction * t, resolved = point;
            contact.ResolveFinalContact(ref resolved, spacing);
            correction += (resolved - point) / t;
        }
        correction *= .25f;
        if (correction.sqrMagnitude < 1e-10f) return false;
        Quaternion turn = Quaternion.FromToRotation(direction, direction + correction);
        bone.rotation = Quaternion.RotateTowards(Quaternion.identity, turn, maxTurn) * bone.rotation;
        return true;
    }
    private void LiftFrontPanels(float spacing)
    {
        float bend = Mathf.Max(Bend(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg), Bend(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg));
        float lift = Mathf.SmoothStep(0f, maximumLift, Mathf.InverseLerp(10f, 50f, bend));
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
            // (When the all-panel pass is on, it covers these segments with a larger turn budget.)
            if (!contactAllPanels)
                for (int i = 3; i < bones.Length - 1; i++)
                    TurnSegmentOutOfContact(bones[i], bones[i + 1], spacing, 5f);
        }
    }
    private float Bend(HumanBodyBones upper, HumanBodyBones lower)
    {
        var a = animator.GetBoneTransform(upper); var b = animator.GetBoneTransform(lower);
        if (a == null || b == null) return 0f;
        Vector3 direction = model.InverseTransformDirection(b.position - a.position);
        return Mathf.Max(0f, Mathf.Atan2(direction.z, -direction.y) * Mathf.Rad2Deg);
    }
}


