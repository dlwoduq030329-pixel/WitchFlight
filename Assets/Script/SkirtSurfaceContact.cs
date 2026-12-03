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
    private int[] chainDrapeRole; // 0 front centre, 1 front side (01), 2 side (02), 3 back side (03), 4 back (B)
    private float[] chainSide;    // -1 left, +1 right, 0 centre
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
        // The lobby drape also turns side and back chains, so every chain bone is restored each frame.
        var allBones = new HashSet<Transform>(all);
        foreach (var fullChain in allChains) foreach (var bone in fullChain) allBones.Add(bone);
        panels = list.ToArray(); affected = new Transform[allBones.Count]; allBones.CopyTo(affected);
        uncorrected = new Quaternion[affected.Length];
        chains = allChains.ToArray();
        chainDrapeRole = new int[chains.Length]; chainSide = new float[chains.Length];
        for (int c = 0; c < chains.Length; c++)
        {
            string rootName = chains[c][0].name;
            chainDrapeRole[c] = rootName.StartsWith("Skirt_01_") ? 1 : rootName.StartsWith("Skirt_02_") ? 2 :
                rootName.StartsWith("Skirt_03_") ? 3 : rootName.StartsWith("Skirt_B_") ? 4 : 0;
            chainSide[c] = rootName.EndsWith("_L") ? -1f : rootName.EndsWith("_R") ? 1f : 0f;
        }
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
        BuildPanelSamples(owner.SkirtRenderer);
        chainRestRotations = new Quaternion[chains.Length][];
        for (int c = 0; c < chains.Length; c++)
        {
            chainRestRotations[c] = new Quaternion[chains[c].Length];
            for (int j = 0; j < chains[c].Length; j++) chainRestRotations[c][j] = chains[c][j].localRotation;
        }
        mountRig = animator != null ? animator.GetComponent<BroomMountRig>() : null;
    }
    private void Update() { Restore(); }
    private void OnDisable() { Restore(); }
    private readonly List<Transform> hidden = new List<Transform>();
    private readonly List<Vector3> hiddenScale = new List<Vector3>();
    // 물리·보정이 방향을 크게 돌리면 마디가 자기 축으로 비틀려 판의 안쪽 면이 바깥을 향했다(접혀 보임).
    // 각 마디의 방향은 그대로 두고, 비틀림은 허리 쪽 부모 기준 원래 자세에서 가장 적게 돌린 것으로 다시 맞춘다.
    private Quaternion[][] chainRestRotations;
    private readonly List<Vector3> twistDirections = new List<Vector3>();
    private void RemoveTwist(int c, int first)
    {
        var chain = chains[c]; var rests = chainRestRotations[c];
        if (first < 1) return;
        twistDirections.Clear();
        for (int j = first; j < chain.Length - 1; j++) twistDirections.Add(chain[j + 1].position - chain[j].position);
        Quaternion parent = chain[first - 1].rotation;
        for (int j = first; j < chain.Length - 1; j++)
        {
            Transform bone = chain[j], child = chain[j + 1];
            Quaternion rest = parent * rests[j];
            Vector3 restAxis = rest * Vector3.Scale(child.localPosition, bone.localScale);
            Vector3 want = twistDirections[j - first];
            if (restAxis.sqrMagnitude > 1e-12f && want.sqrMagnitude > 1e-12f)
                bone.rotation = Quaternion.FromToRotation(restAxis, want) * rest;
            parent = bone.rotation;
        }
    }
    private void ScaleBone(Transform bone, Vector3 factor)
    {
        if (bone == null) return;
        hidden.Add(bone); hiddenScale.Add(bone.localScale);
        bone.localScale = Vector3.Scale(bone.localScale, factor);
    }
    // 앞판 길이: 레이스 위쪽 천만 체인 방향으로 줄이고, 레이스 시작 마디에서 반대 비율로 되돌린다.
    // 그래서 레이스(밑단)는 원래 크기·모양 그대로 위로 올라오고 앞판 길이만 짧아진다.
    // 두 크기 사이 마디는 자체 회전을 없애야 비율이 정확히 상쇄된다(남으면 레이스가 비틀린다).
    // 레이스 길이보다 짧게는 줄일 수 없다(그 아래로는 위쪽 천이 0이 된다).
    private void ShortenKeepingLace(int c, int first, int laceStart, float frontLength)
    {
        var chain = chains[c]; var rests = chainRestOffsets[c];
        float upper = 0f, total = 0f;
        for (int j = first + 1; j < chain.Length; j++)
        {
            float length = rests[j].magnitude;
            total += length;
            if (j >= first + 2 && j <= laceStart) upper += length;
        }
        if (upper <= 1e-6f) return;
        float k = Mathf.Clamp(1f - (1f - frontLength) * total / upper, .02f, 1f);
        if (k >= 1f) return;
        Vector3 along = rests[first + 2];
        int axis = Mathf.Abs(along.x) > Mathf.Abs(along.y) ? (Mathf.Abs(along.x) > Mathf.Abs(along.z) ? 0 : 2) : (Mathf.Abs(along.y) > Mathf.Abs(along.z) ? 1 : 2);
        Vector3 shrink = Vector3.one, grow = Vector3.one;
        shrink[axis] = k; grow[axis] = 1f / k;
        for (int j = first + 2; j <= laceStart; j++) chain[j].localRotation = Quaternion.identity;
        ScaleBone(chain[first + 1], shrink);
        ScaleBone(chain[laceStart], grow);
    }
    private void Restore()
    {
        for (int i = 0; i < hidden.Count; i++) if (hidden[i] != null) hidden[i].localScale = hiddenScale[i];
        hidden.Clear(); hiddenScale.Clear();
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
        bool drape = (contact.MountedDrape > 0f || contact.MountedFrontLength < 1f) && BattleManager.Instance == null;
        if (!seated && hemLift <= 0f && tuck <= 0f && !clamp && !drape) return;
        for (int i = 0; i < affected.Length; i++) uncorrected[i] = affected[i].localRotation;
        if (clamp) ClampSegmentLengths(maxStretch);
        if (seated) LiftSeatedPanels();
        if (hemLift > 0f) LiftFrontHems(hemLift);
        if (drape && Mounted()) DrapeMounted();
        // The lobby drape replaces the crotch tuck: the tucked centre panel cut through the thighs there.
        if (tuck > 0f && Mounted() && !drape) TuckCenterFront(tuck);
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
            TurnSegmentToward(bone, segment, want, weight, spacing);
        }
    }
    // Largest turn of one segment toward 'want' (scaled by weight) that keeps it outside every collider.
    private void TurnSegmentToward(Transform bone, Vector3 segment, Vector3 want, float weight, float spacing)
    {
        float full = Vector3.Angle(segment, want) * weight;
        if (full < .1f) return;
        Vector3 axis = Vector3.Cross(segment, want);
        if (axis.sqrMagnitude < 1e-10f) return;
        axis.Normalize();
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
    // 로비 빗자루 탑승 중에만 치마 모양을 정한다(물리 결과에서 출발해 mountedDrape 비율만큼 목표 방향으로).
    // - 앞 양옆(01): 허벅지 방향을 따라 허벅지 위에 놓인다.
    // - 옆(02)·뒤옆(03)·뒤(B): 몸 뒤쪽 아래로 흐르며 허벅지·엉덩이·빗자루 표면을 감싼다.
    // - 마디 끝이 충돌체 안이면 표면 밖으로 밀어낸 지점을 향한다. 결과가 수평보다 위를 향하면 수평으로 눕혀 뒤집히지 않는다.
    // - 앞판(F, 01)은 mountedFrontLength만큼 짧게 보이도록 마디를 줄인다(EZSoftBone이 다음 프레임에 위치를 되돌린다).
    private void DrapeMounted()
    {
        var lu = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        var ru = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        var ll = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        var rl = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        if (lu == null || ru == null || ll == null || rl == null || chains == null) return;
        Vector3 up = model.up;
        Vector3 right = Vector3.ProjectOnPlane(ru.position - lu.position, up);
        if (right.sqrMagnitude < 1e-8f) return;
        right.Normalize();
        Vector3 forward = Vector3.Cross(right, up);
        float back = contact.MountedDrapeBack;
        Vector3 flow = (-forward * back - up * (1f - back)).normalized;
        Vector3 leftThigh = (ll.position - lu.position).normalized, rightThigh = (rl.position - ru.position).normalized;
        float weight = Mathf.Clamp01(contact.MountedDrape);
        float frontLength = Mathf.Clamp01(contact.MountedFrontLength);
        float spacing = Mathf.Max(.005f, contact.MountedDrapeClearance) * Mathf.Abs(model.lossyScale.y);
        // The physics has only a small pelvis collider. A drape-only rear volume lets the back panels
        // lie over the buttocks instead of dropping through them and exposing the bloomers.
        var hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);
        rearRadius = hipsBone != null ? contact.RearVolumeRadius * Mathf.Abs(hipsBone.lossyScale.y) : 0f;
        if (rearRadius > 0f)
        {
            Vector3 center = hipsBone.TransformPoint(contact.RearVolumeOffset);
            Vector3 half = hipsBone.TransformVector(Vector3.right * contact.RearVolumeHalfWidth);
            rearA = center - half; rearB = center + half;
        }
        drapeRearActive = rearRadius > 0f;
        for (int c = 0; c < chains.Length; c++)
        {
            int role = chainDrapeRole[c];
            bool front = role <= 1;
            bool shape = weight > 0f;
            if (!shape && !(front && frontLength < 1f)) continue;
            // Centre front (F) follows the average thigh direction, the front sides (01) their own thigh,
            // so the panels between them lie in one flow instead of folding (the folds looked like crumpled frills).
            Vector3 thigh = chainSide[c] < 0f ? leftThigh : chainSide[c] > 0f ? rightThigh : (leftThigh + rightThigh).normalized;
            Vector3 want = front ? thigh : flow;
            var chain = chains[c];
            int first = Mathf.Clamp(solver.startDepth, 0, chain.Length - 2);
            float maxBend = contact.MountedDrapeMaxBend * Mathf.Deg2Rad;
            // 첫 움직이는 마디는 허리에서 허벅지·뒤쪽으로 크게 꺾여야 하므로 제한하지 않는다.
            Vector3 previous = Vector3.zero;
            for (int j = first; j < chain.Length - 1; j++)
            {
                Transform bone = chain[j], child = chain[j + 1];
                Vector3 segment = child.position - bone.position;
                float length = segment.magnitude;
                if (length < 1e-5f) continue;
                if (shape) segment = DrapeSegment(bone, segment, want, weight, spacing, up);
                // 충돌에 밀린 마디가 앞 마디와 크게 꺾이면 천이 접혀 안감이 보였다. 꺾임을 maxBend 안으로 묶는다.
                if (previous.sqrMagnitude > 1e-10f && Vector3.Angle(previous, segment) * Mathf.Deg2Rad > maxBend)
                {
                    Vector3 limited = Vector3.RotateTowards(previous.normalized, segment.normalized, maxBend, 0f) * segment.magnitude;
                    bone.rotation = Quaternion.FromToRotation(segment, limited) * bone.rotation;
                    segment = limited;
                }
                previous = segment;
            }
            if (chainRestRotations != null) RemoveTwist(c, first);
            bool shorten = front && frontLength < 1f;
            int laceStart = Mathf.Clamp(contact.MountedFrontLaceDepth, first + 2, chain.Length - 1);
            if (shorten) ShortenKeepingLace(c, first, laceStart, frontLength);
            // After the whole chain is shaped: a later bone's own turn would swing its cloth back into the thigh.
            // Bones between the two shortening scales must keep no turn of their own (a turn there would shear the lace).
            if (chainSamples != null)
                for (int j = first; j < chain.Length - 1; j++)
                {
                    if (shorten && j > first && j <= laceStart) continue;
                    PushPanelOffThighs(chain[j], chain[j + 1], chainSamples[c][j + 1]);
                }
        }
        drapeRearActive = false;
    }
    // 치마 천은 본에서 최대 10cm 가까이 퍼져 있어(겹·프릴), 본만 허벅지 밖에 두면 천 안쪽 면이 허벅지 옆을 파고든다.
    // 그래서 본마다 실제 천 정점 일부(바인드 포즈 기준 본 로컬 좌표)를 표본으로 저장해 두고,
    // 탑승 보정에서 표본이 허벅지 캡슐 안이면 가장 깊은 만큼 마디를 돌려 천을 허벅지 밖으로 뺀다.
    private Vector3[][][] chainSamples;
    private const int MaxSamplesPerBone = 24;
    private void BuildPanelSamples(SkinnedMeshRenderer renderer)
    {
        chainSamples = null;
        if (renderer == null || renderer.sharedMesh == null || !renderer.sharedMesh.isReadable || chains == null) return;
        var mesh = renderer.sharedMesh;
        var bones = renderer.bones; var bindposes = mesh.bindposes; var weights = mesh.boneWeights; var vertices = mesh.vertices;
        if (bones == null || bindposes.Length != bones.Length || weights.Length != vertices.Length) return;
        var byBone = new Dictionary<Transform, List<Vector3>>();
        for (int i = 0; i < vertices.Length; i++)
        {
            var w = weights[i];
            if (w.weight0 < .5f || w.boneIndex0 < 0 || w.boneIndex0 >= bones.Length || bones[w.boneIndex0] == null) continue;
            var bone = bones[w.boneIndex0];
            if (!byBone.TryGetValue(bone, out var list)) byBone[bone] = list = new List<Vector3>();
            list.Add(bindposes[w.boneIndex0].MultiplyPoint3x4(vertices[i]));
        }
        chainSamples = new Vector3[chains.Length][][];
        for (int c = 0; c < chains.Length; c++)
        {
            chainSamples[c] = new Vector3[chains[c].Length][];
            for (int j = 0; j < chains[c].Length; j++)
            {
                if (!byBone.TryGetValue(chains[c][j], out var list) || list.Count == 0) continue;
                // 여섯 방향 끝점 + 고르게 고른 정점.
                var picked = new List<Vector3>();
                for (int axis = 0; axis < 3; axis++)
                {
                    Vector3 low = list[0], high = list[0];
                    foreach (var p in list) { if (p[axis] < low[axis]) low = p; if (p[axis] > high[axis]) high = p; }
                    picked.Add(low); picked.Add(high);
                }
                int stride = Mathf.Max(1, list.Count / MaxSamplesPerBone);
                for (int i = 0; i < list.Count; i += stride) picked.Add(list[i]);
                chainSamples[c][j] = picked.ToArray();
            }
        }
    }
    private void PushPanelOffThighs(Transform bone, Transform child, Vector3[] samples)
    {
        if (samples == null) return;
        for (int iteration = 0; iteration < 3; iteration++)
        {
            Matrix4x4 toWorld = child.localToWorldMatrix;
            Vector3 push = Vector3.zero; float deepest = 1e-8f;
            for (int i = 0; i < samples.Length; i++)
            {
                Vector3 point = toWorld.MultiplyPoint3x4(samples[i]), resolved = point;
                contact.ResolveThighContact(ref resolved, 0f);
                Vector3 move = resolved - point;
                if (move.sqrMagnitude > deepest) { deepest = move.sqrMagnitude; push = move; }
            }
            if (push == Vector3.zero) return;
            Vector3 segment = child.position - bone.position;
            if (segment.sqrMagnitude < 1e-10f) return;
            bone.rotation = Quaternion.FromToRotation(segment, segment + push) * bone.rotation;
        }
    }
    private bool drapeRearActive;
    private Vector3 rearA, rearB;
    private float rearRadius;
    // Physics colliders plus (during the drape only) the rear volume.
    private void ResolveDrapeContact(ref Vector3 position, float spacing)
    {
        for (int iteration = 0; iteration < 3; iteration++)
        {
            Vector3 before = position;
            contact.ResolveBodyContact(ref position, spacing);
            if (drapeRearActive)
            {
                Vector3 axis = rearB - rearA;
                float t = Mathf.Clamp01(Vector3.Dot(position - rearA, axis) / Mathf.Max(1e-8f, axis.sqrMagnitude));
                Vector3 closest = rearA + axis * t, away = position - closest;
                float r = rearRadius + spacing;
                if (away.sqrMagnitude < r * r && away.sqrMagnitude > 1e-10f) position = closest + away.normalized * r;
            }
            if ((position - before).sqrMagnitude < 1e-10f) break;
        }
    }
    // 물리 결과 방향에서 목표 방향 쪽으로 weight만큼 돌리고, 끝이 충돌체 안이면 표면 밖 지점을 향하게 한다.
    // 그래서 천이 허벅지·엉덩이·빗자루를 뚫지 않고 표면을 따라 흐른다. 결과가 수평보다 위를 향하면(뒤집힘)
    // 수평으로 눕힌다. 길이는 그대로이며 바뀐 마디 벡터를 돌려준다.
    private Vector3 DrapeSegment(Transform bone, Vector3 segment, Vector3 want, float weight, float spacing, Vector3 up)
    {
        float length = segment.magnitude;
        Vector3 direction = Vector3.Slerp(segment / length, want, weight);
        Vector3 origin = bone.position, end = origin + direction * length;
        ResolveDrapeContact(ref end, spacing);
        Vector3 resolved = end - origin;
        if (resolved.sqrMagnitude < 1e-10f) resolved = direction;
        resolved.Normalize();
        if (Vector3.Dot(resolved, up) > 0f)
        {
            Vector3 flat = Vector3.ProjectOnPlane(resolved, up);
            resolved = flat.sqrMagnitude > 1e-8f ? flat.normalized : want;
        }
        Vector3 result = resolved * length;
        bone.rotation = Quaternion.FromToRotation(segment, result) * bone.rotation;
        return result;
    }
    private bool SegmentFree(Vector3 origin, Vector3 segment, float spacing)
    {
        for (int sample = 1; sample <= 3; sample++)
        {
            Vector3 point = origin + segment * (sample / 3f), resolved = point;
            // Outside the drape this is exactly the physics contact check used by the crotch tuck.
            if (drapeRearActive) ResolveDrapeContact(ref resolved, spacing);
            else contact.ResolveFinalContact(ref resolved, spacing);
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


