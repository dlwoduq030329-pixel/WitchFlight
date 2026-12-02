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
    private Dictionary<Transform, Vector3> restOffsets;
    // Per-frame lookups cached at Initialize: rest offset of chain[j] (index j, j>=1) and the front/side role of each chain.
    private Vector3[][] chainRestOffsets;
    private int[] chainTuckRole; // 0 none, 1 front centre, 2 side left, 3 side right
    private BroomMountRig mountRig;
    private Transform[] affected;
    private Quaternion[] uncorrected;
    private bool applied;
    // 탑승 마운트(BroomMountRig)로 앉으면 앞판을 크게 들어 올려 뒤집혀 보였다. 10마디 물리 + 허벅지 충돌로 대신한다.
    [SerializeField, Range(0f, 90f)] private float maximumLift = 0f;
    [SerializeField, Range(0f, 1f)] private float hemDrape = 1f;

    // SkirtBoneSubdivider가 마디 사이에 넣는 중간 본의 이름 접미사.
    public const string MidBoneSuffix = "_mid";
    // 치마 체인의 다음 본. 리본 가지(Ribbon_*)보다 Skirt_* 자식을 우선한다.
    public static Transform NextChainBone(Transform bone)
    {
        if (bone == null || bone.childCount == 0) return null;
        for (int i = 0; i < bone.childCount; i++)
            if (bone.GetChild(i).name.StartsWith("Skirt_")) return bone.GetChild(i);
        return bone.GetChild(0);
    }
    // 중간 본이 들어간 체인이면 2, 아니면 1.
    public static int ChainSubdivision(Transform root)
    {
        var next = NextChainBone(root);
        return next != null && next.name.EndsWith(MidBoneSuffix) ? 2 : 1;
    }

    public void Initialize(LobbySkirtSoftBone owner, EZSoftBone cloth, Transform character)
    {
        contact = owner; solver = cloth; model = character;
        animator = character.GetComponentInChildren<Animator>();
        var list = new List<Panel>(); var all = new List<Transform>();
        var allChains = new List<Transform[]>();
        restOffsets = new Dictionary<Transform, Vector3>();
        foreach (var root in cloth.rootBones)
        {
            if (root == null) continue;
            var full = new List<Transform>();
            for (var c = root; c != null; c = NextChainBone(c))
            {
                full.Add(c);
                if (c != root) restOffsets[c] = c.localPosition;
            }
            allChains.Add(full.ToArray());
            float weight = root.name == "Skirt_F_001" ? 1f : root.name.StartsWith("Skirt_01_001_") ? .85f : 0f;
            if (weight == 0f) continue;
            var chain = new List<Transform>();
            var current = root;
            int maxDepth = 7 * ChainSubdivision(root);
            for (int depth = 0; current != null && depth < maxDepth; depth++)
            {
                chain.Add(current); all.Add(current);
                current = NextChainBone(current);
            }
            list.Add(new Panel { bones = chain.ToArray(), weight = weight });
        }
        panels = list.ToArray(); affected = all.ToArray(); uncorrected = new Quaternion[affected.Length];
        chains = allChains.ToArray();
        chainRestOffsets = new Vector3[chains.Length][];
        chainTuckRole = new int[chains.Length];
        for (int c = 0; c < chains.Length; c++)
        {
            var chain = chains[c];
            var offsets = new Vector3[chain.Length];
            for (int j = 1; j < chain.Length; j++) offsets[j] = restOffsets[chain[j]];
            chainRestOffsets[c] = offsets;
            string name = chain[0].name;
            chainTuckRole[c] = name == "Skirt_F_001" ? 1 : name.StartsWith("Skirt_01_001_") ? (name.EndsWith("_L") ? 2 : 3) : 0;
        }
        mountRig = animator != null ? animator.GetComponent<BroomMountRig>() : null;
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
        float hemLift = contact.FrontHemLift;
        float tuck = contact.FrontCrotchTuck;
        float maxStretch = contact.MaxSegmentStretch;
        bool clamp = maxStretch > 1f;
        if (!seated && hemLift <= 0f && tuck <= 0f && !clamp) return;
        for (int i = 0; i < affected.Length; i++) uncorrected[i] = affected[i].localRotation;
        if (clamp) ClampSegmentLengths(maxStretch);
        if (seated) LiftSeatedPanels();
        if (hemLift > 0f) LiftFrontHems(hemLift);
        if (tuck > 0f && Mounted()) TuckCenterFront(tuck);
        applied = true;
    }
    // EZSoftBone은 길이 제약 뒤에 충돌을 풀기 때문에, 충돌체에 끼인 노드가 마디를 크게 늘릴 수 있다.
    // 위쪽 마디부터 자식 본을 원래 길이 × maxStretch 안으로 당긴다(방향 유지, 아래 체인은 함께 이동).
    // 시뮬레이션되는 본(startDepth보다 깊은 본)만 옮긴다. EZSoftBone이 다음 프레임 Update에서 위치를 되돌린다.
    private void ClampSegmentLengths(float maxStretch)
    {
        if (chains == null) return;
        int fixedDepth = solver.startDepth;
        for (int c = 0; c < chains.Length; c++)
        {
            var chain = chains[c]; var rests = chainRestOffsets[c];
            for (int i = 0; i < chain.Length - 1; i++)
            {
                if (i + 1 <= fixedDepth) continue;
                Transform bone = chain[i], child = chain[i + 1];
                Vector3 offset = child.position - bone.position;
                float rest = bone.TransformVector(rests[i + 1]).magnitude * maxStretch;
                float length = offset.magnitude;
                if (length > rest && length > 1e-6f) child.position = bone.position + offset * (rest / length);
            }
        }
    }
    // 빗자루 탑승 중에만: 가운데 앞판을 가랑이 지점으로 당겨 두 허벅지 사이에 끼우고, 그 아래는 다리 사이로 늘어뜨린다.
    // 양옆 판(Skirt_01_*)은 일부만 따라와 정면에서 V자로 모인다. 회전만 하므로 마디 길이는 그대로다.
    private void TuckCenterFront(float weight)
    {
        var lu = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        var ru = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        if (lu == null || ru == null || chains == null) return;
        Vector3 up = model.up;
        Vector3 right = Vector3.ProjectOnPlane(ru.position - lu.position, up);
        if (right.sqrMagnitude < 1e-8f) return;
        right.Normalize();
        // Body frame from the hips, so the lobby yaw (which turns the body, not the root) is respected.
        Vector3 forward = Vector3.Cross(right, up);
        float scale = Mathf.Abs(model.lossyScale.y);
        Vector3 crotch = (lu.position + ru.position) * .5f;
        Vector3 target = crotch + forward * (contact.FrontCrotchTuckForward * scale) - up * (contact.FrontCrotchTuckDown * scale);
        Vector3 hang = (-up + forward * contact.FrontCrotchHangForward).normalized;
        float side = weight * contact.FrontCrotchSideWeight;
        float spread = contact.FrontCrotchSideSpread * scale;
        for (int c = 0; c < chains.Length; c++)
        {
            int role = chainTuckRole[c];
            if (role == 1) TuckChain(chains[c], target, hang, weight);
            else if (role >= 2 && side > 0f)
                TuckChain(chains[c], target + right * (role == 2 ? -spread : spread), hang, side);
        }
    }
    // 위쪽 마디부터 하나씩 가랑이 지점 쪽으로 돌린다. 다만 마디가 허벅지·골반·빗자루 충돌체에 닿기 직전 각도에서 멈춘다.
    // 그래서 천이 허벅지를 뚫지 않고 표면을 따라 미끄러져 두 허벅지 사이 홈으로 들어간다.
    // 가랑이 지점에 닿은 뒤의 마디는 같은 방식으로 아래(다리 사이)로 늘어진다.
    private void TuckChain(Transform[] chain, Vector3 target, Vector3 hang, float weight)
    {
        int first = Mathf.Clamp(solver.startDepth, 0, chain.Length - 2);
        float spacing = .012f * Mathf.Abs(model.lossyScale.y);
        bool reached = false;
        for (int j = first; j < chain.Length - 1; j++)
        {
            Transform bone = chain[j], child = chain[j + 1];
            Vector3 segment = child.position - bone.position;
            float length = segment.magnitude;
            if (length < 1e-5f) continue;
            Vector3 toTarget = target - bone.position;
            if (!reached && toTarget.magnitude <= length * 1.2f) reached = true;
            Vector3 want = reached || toTarget.sqrMagnitude < 1e-10f ? hang : toTarget.normalized;
            float full = Vector3.Angle(segment, want) * weight;
            if (full < .1f) continue;
            Vector3 axis = Vector3.Cross(segment, want);
            if (axis.sqrMagnitude < 1e-10f) continue;
            axis.Normalize();
            // Largest turn toward 'want' that keeps the segment outside every collider.
            float turn = full;
            if (!SegmentFree(bone.position, Quaternion.AngleAxis(full, axis) * segment, spacing))
            {
                float free = 0f, blocked = full;
                for (int step = 0; step < 8; step++)
                {
                    float middle = (free + blocked) * .5f;
                    if (SegmentFree(bone.position, Quaternion.AngleAxis(middle, axis) * segment, spacing)) free = middle;
                    else blocked = middle;
                }
                turn = free;
            }
            if (turn > .01f) bone.rotation = Quaternion.AngleAxis(turn, axis) * bone.rotation;
        }
    }
    private bool SegmentFree(Vector3 origin, Vector3 segment, float spacing)
    {
        for (int sample = 1; sample <= 3; sample++)
        {
            Vector3 point = origin + segment * (sample / 3f), resolved = point;
            contact.ResolveFinalContact(ref resolved, spacing);
            if ((resolved - point).sqrMagnitude > 1e-8f) return false;
        }
        return true;
    }
    private bool Mounted()
    {
        // The rig is added at runtime when the rider first mounts, so look it up until it exists.
        if (mountRig == null && animator != null) mountRig = animator.GetComponent<BroomMountRig>();
        return mountRig != null && mountRig.isActiveAndEnabled && mountRig.Mount != null;
    }
    // 앞판 줄기별 처짐 보정: 체인 아래쪽 마디들을 앞·위로 고르게 휘어 밑단이 덜 내려가게 한다.
    // 길이는 그대로 두고 회전만 한다. 매 프레임 Update에서 원래 회전으로 되돌리므로 누적되지 않는다.
    private void LiftFrontHems(float hemLift)
    {
        foreach (var panel in panels)
        {
            var bones = panel.bones;
            float weight = bones[0].name == "Skirt_F_001" ? 1f : contact.FrontSideHemLiftWeight;
            if (weight <= 0f || bones.Length < 3) continue;
            int last = bones.Length - 2;
            int start = Mathf.Clamp(Mathf.RoundToInt(contact.FrontHemLiftStart * last), 0, last);
            float step = -hemLift * weight / (last - start + 1);
            for (int i = start; i <= last; i++)
                bones[i].rotation = Quaternion.AngleAxis(step, model.right) * bones[i].rotation;
        }
    }
    private void LiftSeatedPanels()
    {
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
            // 원래 5마디 기준 004부터. 10마디 체인에서도 같은 높이(체인의 절반)부터 시작한다.
            for (int i = bones.Length / 2; i < bones.Length - 1; i++)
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
    }
    private float Bend(HumanBodyBones upper, HumanBodyBones lower)
    {
        var a = animator.GetBoneTransform(upper); var b = animator.GetBoneTransform(lower);
        if (a == null || b == null) return 0f;
        Vector3 direction = model.InverseTransformDirection(b.position - a.position);
        return Mathf.Max(0f, Mathf.Atan2(direction.z, -direction.y) * Mathf.Rad2Deg);
    }
}


