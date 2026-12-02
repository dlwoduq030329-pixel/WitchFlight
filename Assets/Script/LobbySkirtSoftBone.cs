using EZhex1991.EZSoftBone;
using Fusion;
using UnityEngine;

// Runs after the lobby pose/IK, before EZSoftBone (execution order 15100).
// This is a solver-only collider: it creates no Physics colliders or gameplay contacts.
[DefaultExecutionOrder(14000)]
public sealed class LobbySkirtSoftBone : EZSoftBoneColliderBase
{
    [SerializeField] private EZSoftBone solver;
    [SerializeField] private Animator bodyAnimator;
    [SerializeField] private Transform motionRoot;
    [SerializeField] private SkinnedMeshRenderer skirt;
    [SerializeField] private float thighRadius = .09f;
    [SerializeField] private float armRadius = .04f;
    [Header("Pelvis / seat clearance (model units)")]
    [SerializeField, Min(0f)] private float pelvisRadius = .10f;
    [SerializeField, Min(0f)] private float pelvisHalfWidth = .055f;
    [Tooltip("Relative to the initial character axes: X right, Y up, Z forward. Follows the animated hips.")]
    [SerializeField] private Vector3 pelvisOffset = new Vector3(0f, -.025f, -.025f);
    [SerializeField] private float clearance = .008f;
    [SerializeField] private float windStrength = .004f;
    [SerializeField] private float maxWind = .03f;
    [Header("Flight (enabled only on battle prefab)")]
    [SerializeField] private bool flightMode;
    [SerializeField, Min(1f)] private float fullFlutterSpeed = 60f;
    [SerializeField, Range(0f, .03f)] private float flutterStrength = .012f;
    public float FlightFlutterAmount { get; private set; }
    public float FlightBoostAmount { get; private set; }
    private Player flightPlayer;
    [Header("Flight broom contact")]
    [SerializeField] private bool broomContact = true;
    [SerializeField, Min(0f)] private float broomRadius = .045f;
    [SerializeField] private Vector3 broomContactOffset;
    [Header("팔 충돌")]
    [Tooltip("아래팔·손을 치마 충돌체로 씁니다. 팔 동작에 치마가 뒤집히는 일이 잦아 기본으로 끕니다.")]
    [SerializeField] private bool armContact = false;
    [Header("허벅지 충돌")]
    [Tooltip("몸 앞쪽 치마 노드가 허벅지 아래로 밀려 끼이지 않도록, 허벅지 바깥·아래에 닿은 노드를 위쪽으로 밀어냅니다. 허벅지 안쪽에 닿은 노드는 가랑이 쪽으로 밀어냅니다. 끄면 가장 가까운 쪽으로 밀어냅니다(이전 동작).")]
    [SerializeField] private bool thighContactOverTop = true;
    [Tooltip("허벅지 축에서 이 비율(0 = 엉덩이, 1 = 무릎)까지만 위쪽으로 밀어냅니다. 무릎 끝에서 늘어진 밑단은 그대로 둡니다.")]
    [SerializeField, Range(0f, 1f)] private float thighOverTopRange = .85f;
    [Header("앞판 처짐 보정 (줄기별)")]
    [Tooltip("물리 계산 뒤 앞판(Skirt_F) 밑단을 앞·위로 들어 올리는 총 각도(도)입니다. 0이면 끕니다. 로비·전투 모두 적용됩니다.")]
    [SerializeField, Range(0f, 45f)] private float frontHemLift = 0f;
    [Tooltip("앞판 양옆 줄기(Skirt_01_*)에 적용할 비율입니다. 0이면 가운데 앞판만 들어 올립니다.")]
    [SerializeField, Range(0f, 1f)] private float frontSideHemLiftWeight = .5f;
    [Tooltip("들어 올리기 시작할 위치(체인 길이 비율)입니다. 0 = 허리, 1 = 밑단. 클수록 밑단 쪽만 휩니다.")]
    [SerializeField, Range(0f, .9f)] private float frontHemLiftStart = .4f;
    [Header("마디 길이 제한")]
    [Tooltip("물리 계산 뒤 치마 마디가 원래 길이의 몇 배까지 늘어날 수 있는지입니다. 충돌체에 끼인 노드 때문에 메쉬가 길게 늘어나는 것을 막습니다. 1 이하이면 끕니다.")]
    [SerializeField, Range(1f, 2f)] private float maxSegmentStretch = 1.1f;
    public float MaxSegmentStretch => maxSegmentStretch;
    [Header("가운데 앞판 가랑이 접기")]
    [Tooltip("빗자루 탑승 중 가운데 앞판(Skirt_F)을 가랑이 지점으로 당겨 두 허벅지 사이에 끼우는 세기(0~1)입니다. 끼운 아래쪽은 다리 사이로 늘어집니다. 마디 길이는 유지하고 회전만 합니다. 0이면 끕니다.")]
    [SerializeField, Range(0f, 1f)] private float frontCrotchTuck = .35f;
    [Tooltip("끼울 지점: 두 고관절 가운데에서 몸 앞쪽으로 떨어진 거리(m)입니다.")]
    [SerializeField, Range(-.1f, .2f)] private float frontCrotchTuckForward = .10f;
    [Tooltip("끼울 지점: 두 고관절 가운데에서 아래로 떨어진 거리(m)입니다.")]
    [SerializeField, Range(-.05f, .2f)] private float frontCrotchTuckDown = 0f;
    [Tooltip("끼운 지점 아래 천이 늘어지는 방향의 앞쪽 비율입니다. 0 = 바로 아래, 1 = 아래와 앞의 중간.")]
    [SerializeField, Range(0f, 1f)] private float frontCrotchHangForward = .3f;
    [Tooltip("가운데 앞판 양옆 줄기(Skirt_01_*)도 따라 끼우는 비율입니다. 정면에서 V자로 모이게 합니다.")]
    [SerializeField, Range(0f, 1f)] private float frontCrotchSideWeight = 0f;
    [Tooltip("양옆 줄기를 끼울 지점의 좌우 간격(m)입니다.")]
    [SerializeField, Range(0f, .1f)] private float frontCrotchSideSpread = .03f;
    public float FrontCrotchTuck => frontCrotchTuck;
    public float FrontCrotchTuckForward => frontCrotchTuckForward;
    public float FrontCrotchTuckDown => frontCrotchTuckDown;
    public float FrontCrotchHangForward => frontCrotchHangForward;
    public float FrontCrotchSideWeight => frontCrotchSideWeight;
    public float FrontCrotchSideSpread => frontCrotchSideSpread;
    public float FrontHemLift => frontHemLift;
    public float FrontSideHemLiftWeight => frontSideHemLiftWeight;
    public float FrontHemLiftStart => frontHemLiftStart;
    private PlayerEquipment equipment;
    private GameObject currentBroom;
    private struct BroomShape { public Vector3 start, end; public bool valid; }
    private readonly System.Collections.Generic.Dictionary<GameObject, BroomShape> broomShapes = new();
    private BroomShape broomShape;
    private Vector3 broomStart, broomEnd;
    private float broomWorldRadius;
    private NetworkObject owner;
    private bool running;
    private Vector3 lastPosition, wind;
    private Quaternion lastRotation;
    private Transform hips;
    private Quaternion pelvisAxes;
    private struct Capsule
    {
        public Transform from, to;
        public Vector3 a, b;
        public float modelRadius, radius;
    }
    private Capsule[] capsules;
    private struct StaffContact { public Transform root; public Vector3 localA, localB, a, b; public float radius; }
    private StaffContact[] staffs;

    private void CacheStaffs()
    {
        var list = new System.Collections.Generic.List<StaffContact>();
        if (equipment != null && equipment.ClothContactStaffs != null)
            foreach (var item in equipment.ClothContactStaffs)
            {
                if (item == null) continue;
                Bounds bounds = default; bool found = false;
                foreach (var renderer in item.GetComponentsInChildren<MeshRenderer>(true))
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var sign = new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                        var p = item.transform.InverseTransformPoint(renderer.transform.TransformPoint(renderer.localBounds.center + Vector3.Scale(renderer.localBounds.extents, sign)));
                        if (!found) { bounds = new Bounds(p, Vector3.zero); found = true; } else bounds.Encapsulate(p);
                    }
                if (!found) continue;
                var e = bounds.extents;
                int axis = e.x >= e.y && e.x >= e.z ? 0 : e.y >= e.z ? 1 : 2;
                var half = Vector3.zero; half[axis] = e[axis];
                list.Add(new StaffContact { root = item.transform, localA = bounds.center - half, localB = bounds.center + half });
            }
        staffs = list.ToArray();
    }

    // Each character owns its cloth contacts; remote and offline avatars also need them.
    public bool UseSeatedSurfaceCorrection
    {
        get
        {
            // Keep the explicit photo test, but do not lift skirts in lobby previews.
            bool photoTest = motionRoot != null && motionRoot.GetComponent<BroomMountRig>() != null;
            bool battle = flightMode && flightPlayer != null && flightPlayer.Object != null &&
                flightPlayer.Object.IsValid && flightPlayer.IsAlive && BattleManager.Instance != null;
            if (!photoTest && !battle) return false;
            var broom = equipment != null ? equipment.VisibleBroomForCloth : null;
            return broom != null && equipment.SupportsIndependentBroomMount(broom);
        }
    }

    public override bool AppliesTo(EZSoftBone target) => target == solver;
    private new void OnEnable() { }
    private new void OnDisable() { StopSimulation(); }
    private void Awake()
    {
        if (solver == null || bodyAnimator == null || motionRoot == null || skirt == null || !bodyAnimator.isHuman)
        { enabled = false; return; }
        owner = motionRoot.GetComponent<NetworkObject>();
        if (flightMode) flightPlayer = motionRoot.GetComponent<Player>();
        equipment = motionRoot.GetComponentInChildren<PlayerEquipment>(true);
        CacheStaffs();
        solver.enabled = false;
        if (flightMode) solver.sleepThreshold = Mathf.Min(solver.sleepThreshold, 1e-8f);
        solver.customForce = GetWind;
        var surface = GetComponent<SkirtSurfaceContact>();
        if (surface == null) surface = gameObject.AddComponent<SkirtSurfaceContact>();
        surface.Initialize(this, solver, motionRoot);
        hips = bodyAnimator.GetBoneTransform(HumanBodyBones.Hips);
        if (hips != null) pelvisAxes = Quaternion.Inverse(hips.rotation) * motionRoot.rotation;
        capsules = new Capsule[9];
        Cache(0, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, thighRadius);
        Cache(1, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, thighRadius);
        Cache(2, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, .055f);
        Cache(3, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, .055f);
        Cache(4, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, armRadius);
        Cache(5, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, armRadius);
        Cache(7, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, .045f);
        Cache(8, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, .045f);
    }
    private void Cache(int i, HumanBodyBones from, HumanBodyBones to, float radius)
    {
        Transform a = bodyAnimator.GetBoneTransform(from), b = bodyAnimator.GetBoneTransform(to);
        capsules[i] = new Capsule { from = a, to = b != null ? b : a, modelRadius = radius };
    }
    private void LateUpdate()
    {
        bool active = skirt != null && skirt.enabled && skirt.gameObject.activeInHierarchy && skirt.isVisible;
        if (!active) { StopSimulation(); return; }
        FlightBoostAmount = Mathf.MoveTowards(FlightBoostAmount,
            flightPlayer != null && owner != null && owner.IsValid && flightPlayer.IsVisualBoostActive ? 1f : 0f, Time.deltaTime * 5f);
        float scale = Mathf.Max(.001f, Mathf.Abs((flightMode ? bodyAnimator.transform : motionRoot).lossyScale.y));
        UpdateBroomContact(scale);
        for (int i = 0; i < staffs.Length; i++)
        {
            var staff = staffs[i];
            staff.radius = staff.root != null && staff.root.gameObject.activeInHierarchy ? (.028f + clearance) * scale : 0f;
            if (staff.radius > 0f) { staff.a = staff.root.TransformPoint(staff.localA); staff.b = staff.root.TransformPoint(staff.localB); }
            staffs[i] = staff;
        }
        for (int i = 0; i < capsules.Length; i++)
        {
            if (capsules[i].from == null || capsules[i].to == null) continue;
            // 0, 1: thighs follow the Inspector value live, so it can be matched to the visible leg.
            if (i <= 1) capsules[i].modelRadius = thighRadius;
            capsules[i].a = capsules[i].from.position;
            capsules[i].b = capsules[i].to.position;
            capsules[i].radius = (capsules[i].modelRadius + clearance) * scale;
            // 4, 5: lower arms, 7, 8: hands.
            if (!armContact && (i == 4 || i == 5 || i == 7 || i == 8)) capsules[i].radius = 0f;
        }
        if (hips != null)
        {
            // Bone axes vary between models. Calibrate to the character once,
            // then follow the final animated/seat-adjusted pelvis, including tilt.
            Quaternion axes = hips.rotation * pelvisAxes;
            Vector3 center = hips.position + axes * (pelvisOffset * scale);
            Vector3 side = axes * Vector3.right * (pelvisHalfWidth * scale);
            capsules[6].a = center - side;
            capsules[6].b = center + side;
            capsules[6].radius = pelvisRadius > 0f ? (pelvisRadius + clearance) * scale : 0f;
        }
        Vector3 position = motionRoot.position;
        Quaternion rotation = motionRoot.rotation;
        float teleportDistance = flightMode ? Mathf.Max(5f, fullFlutterSpeed * Time.deltaTime * 3f) : 2f;
        bool reset = !running || Time.deltaTime > .1f ||
            (position - lastPosition).sqrMagnitude > teleportDistance * teleportDistance || Quaternion.Angle(rotation, lastRotation) > 90f;
        if (!running)
        {
            base.OnEnable();
            solver.enabled = true;
            running = true;
        }
        if (reset) { solver.SetRestState(); wind = Vector3.zero; FlightFlutterAmount = 0f; }
        else if (Time.deltaTime > .00001f)
        {
            Vector3 velocity = (position - lastPosition) / Time.deltaTime;
            if (flightMode)
            {
                float speed = Mathf.Clamp01(velocity.magnitude / Mathf.Max(1f, fullFlutterSpeed));
                FlightFlutterAmount = Mathf.Lerp(FlightFlutterAmount, speed, 1f - Mathf.Exp(-6f * Time.deltaTime));
                // Remove vertical wind so climbing cannot turn the skirt inside out.
                Vector3 back = Vector3.ProjectOnPlane(-velocity, motionRoot.up).normalized;
                float pulse = Mathf.Sin(Time.time * 11f) * .65f + Mathf.Sin(Time.time * 17f) * .35f;
                Vector3 target = back * (maxWind * speed * .7f) + motionRoot.right * (pulse * flutterStrength * speed);
                wind = Vector3.Lerp(wind, Vector3.ClampMagnitude(target, maxWind), 1f - Mathf.Exp(-8f * Time.deltaTime));
            }
            else wind = Vector3.ClampMagnitude(-velocity * windStrength, maxWind);
        }
        lastPosition = position; lastRotation = rotation;
    }
    private Vector3 GetWind(float length) { return wind * length; }
    private void UpdateBroomContact(float scale)
    {
        broomWorldRadius = 0f;
        if (!broomContact || equipment == null) return;
        GameObject selected = equipment.VisibleBroomForCloth;
        if (selected != currentBroom)
        {
            currentBroom = selected;
            broomShape = default;
            if (selected != null && !broomShapes.TryGetValue(selected, out broomShape))
            {
                // Build a shaft proxy only on equipment change, never read meshes each frame.
                Bounds bounds = default; bool found = false;
                foreach (var renderer in selected.GetComponentsInChildren<Renderer>(true))
                {
                    if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                    Bounds local = renderer.localBounds;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        Vector3 sign = new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                        Vector3 p = selected.transform.InverseTransformPoint(renderer.transform.TransformPoint(local.center + Vector3.Scale(local.extents, sign)));
                        if (!found) { bounds = new Bounds(p, Vector3.zero); found = true; } else bounds.Encapsulate(p);
                    }
                }
                Vector3 e = bounds.extents;
                int axis = e.x >= e.y && e.x >= e.z ? 0 : e.y >= e.z ? 1 : 2;
                Vector3 half = Vector3.zero; half[axis] = e[axis] * .9f;
                broomShape = new BroomShape { start = bounds.center - half, end = bounds.center + half, valid = found };
                broomShapes[selected] = broomShape;
            }
        }
        if (selected == null || !selected.activeInHierarchy || !broomShape.valid) return;
        broomStart = selected.transform.TransformPoint(broomShape.start + broomContactOffset);
        broomEnd = selected.transform.TransformPoint(broomShape.end + broomContactOffset);
        broomWorldRadius = (broomRadius + clearance) * scale;
    }
    public void ResolveBroomContact(ref Vector3 position, float spacing)
    {
        if (!running || broomWorldRadius <= 0f) return;
        Vector3 axis = broomEnd - broomStart;
        float length = axis.sqrMagnitude;
        Vector3 nearest = broomStart + axis * (length > .000001f ? Mathf.Clamp01(Vector3.Dot(position - broomStart, axis) / length) : 0f);
        Vector3 away = position - nearest;
        float r = broomWorldRadius + spacing;
        if (away.sqrMagnitude < r * r)
            position = nearest + (away.sqrMagnitude > .000001f ? away.normalized : motionRoot.up) * r;
    }
    private void StopSimulation()
    {
        base.OnDisable();
        if (solver != null) solver.enabled = false;
        running = false;
        FlightFlutterAmount = 0f;
        FlightBoostAmount = 0f;
    }
    public override void Collide(ref Vector3 position, float spacing)
    {
        if (!running || capsules == null) return;
        for (int i = 0; i < capsules.Length; i++)
        {
            Capsule c = capsules[i];
            if (c.radius <= 0f) continue;
            Vector3 axis = c.b - c.a;
            float length = axis.sqrMagnitude;
            float t = length > .000001f ? Mathf.Clamp01(Vector3.Dot(position - c.a, axis) / length) : 0f;
            Vector3 closest = c.a + axis * t;
            Vector3 away = position - closest;
            float r = c.radius + spacing;
            if (away.sqrMagnitude >= r * r) continue;
            // Thighs (0, 1): a front node that sank under the thigh would be pushed further down and
            // stay trapped there, stretching its segment. Reflect the push to the top side instead.
            // Inner-thigh contacts keep the nearest (toward the crotch) push so the center panel can tuck between the legs.
            if (thighContactOverTop && i <= 1 && hips != null && t < thighOverTopRange)
            {
                Vector3 up = motionRoot.up;
                float down = Vector3.Dot(away, up);
                bool inboard = Vector3.Dot(away, motionRoot.right) * Vector3.Dot(closest - hips.position, motionRoot.right) < 0f;
                if (down < 0f && !inboard && Vector3.Dot(position - hips.position, motionRoot.forward) > 0f) away -= 2f * down * up;
            }
            position = closest + (away.sqrMagnitude > .000001f ? away.normalized : motionRoot.forward) * r;
        }
        ResolveBroomContact(ref position, spacing);
        foreach (var staff in staffs)
        {
            if (staff.radius <= 0f) continue;
            Vector3 axis = staff.b - staff.a;
            Vector3 closest = staff.a + axis * (axis.sqrMagnitude > .000001f ? Mathf.Clamp01(Vector3.Dot(position - staff.a, axis) / axis.sqrMagnitude) : 0f);
            Vector3 away = position - closest;
            float radius = staff.radius + spacing;
            if (away.sqrMagnitude < radius * radius)
                position = closest + (away.sqrMagnitude > .000001f ? away.normalized : motionRoot.up) * radius;
        }
    }
    // A broom projection can re-enter a thigh capsule (and vice versa).
    // Bounded iterations resolve these overlapping constraints after visual flutter.
    public void ResolveFinalContact(ref Vector3 position, float spacing)
    {
        if (!running) return;
        for (int iteration = 0; iteration < 4; iteration++)
        {
            Vector3 before = position;
            Collide(ref position, spacing);
            if ((position - before).sqrMagnitude < 0.00000001f) break;
        }
    }
    private void OnDestroy()
    {
        StopSimulation();
        if (solver != null) solver.customForce = null;
    }
}
