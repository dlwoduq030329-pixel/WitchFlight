using UnityEngine;

// Broom/seat anchors are independent of the animated arm. Saved poses are shared by photo and battle.
// Runs before the skirt solver so collision geometry sees the final arm/broom pose.
[DefaultExecutionOrder(13900)]
[DisallowMultipleComponent]
public sealed partial class BroomMountRig : MonoBehaviour
{
    public Transform Mount { get; private set; }
    public Transform SeatPoint { get; private set; }
    public Transform LeftGripPoint { get; private set; }
    [Range(0f, 1f)] public float leftHandWeight = 1f;
    public bool alignPelvis = true;
    [Tooltip("골반을 안장에 맞춘 뒤 척추를 앞으로 더 숙이는 각도(도)입니다. 손이 팔꿈치를 굽힌 채 빗자루에 닿도록 할 때 씁니다. 빗자루별 자세에 저장됩니다.")]
    [Range(-10f, 45f)] public float spineLean;
    [Tooltip("켜면 손이 막대를 감싸는 축은 손잡이 방향에 고정하고, 막대를 축으로 손을 돌려 손목이 가장 덜 꺾이는 각도를 매 프레임 고릅니다. 팔꿈치는 바깥 아래를 향하는 2본 IK로 풉니다.")]
    public bool straightWrist;
    [Tooltip("손목 보정 시 막대가 주먹을 대각선으로 지나가도록 손바닥 평면 안에서 기울일 수 있는 최대 각도(도)입니다. 막대가 팔 방향과 나란할 때 손목이 꺾이지 않게 합니다.")]
    [Range(0f, 45f)] public float maxGripTilt = 30f;
    [Tooltip("양쪽 허벅지를 바깥으로 벌리는 각도(도)입니다. 빗자루 몸통이 다리 사이로 지나가게 할 때 씁니다.")]
    [Range(0f, 45f)] public float legSpread;
    [Tooltip("상체를 숙인 뒤 고개를 드는 각도(도)입니다.")]
    [Range(-10f, 40f)] public float headPitch;
    [Tooltip("로비 미리보기에서만 빗자루와 캐릭터를 안장 기준으로 앞이 들리게 기울이는 각도(도)입니다. 전투에는 적용되지 않습니다.")]
    [Range(-30f, 30f)] public float lobbyPitch;
    private float appliedLobbyPitch;
    [Tooltip("로비 미리보기에서만 캐릭터를 몸의 세로축(정수리 방향) 기준으로 돌리는 각도(도)입니다. 얼굴이 카메라에 보이게 할 때 씁니다. 전투에는 적용되지 않습니다.")]
    [Range(-90f, 90f)] public float lobbyYaw;
    private float appliedLobbyYaw;
    [Tooltip("왼손 손가락을 기본 자세(편 손) 쪽으로 펴는 정도입니다. 0이면 애니메이션의 쥔 손 그대로, 1이면 완전히 편 손입니다. 굵은 기체에 손바닥을 얹을 때 씁니다. 빗자루별 자세에 저장됩니다.")]
    [Range(0f, 1f)] public float openHand;
    [Tooltip("손을 축으로 비튼 양 가운데 아래팔이 나눠 도는 비율입니다. 0이면 손목에 비틀림이 몰려 관절이 짓눌려 보일 수 있습니다. 빗자루별 자세에 저장됩니다.")]
    [Range(0f, 1f)] public float forearmTwist;
    private Quaternion handBindLocal;
    private bool handBindValid;
    private Transform[] leftFingers;
    private Quaternion[] leftFingerRest, leftFingerAnimated;
    // Body axes after the lobby yaw (the character root itself is never rotated; the preview drag owns it).
    private Vector3 bodyRight, bodyUp, bodyForward;
    private Transform leftUpperLeg, rightUpperLeg, neck;
    private Quaternion leftLegRotation, rightLegRotation, neckRotation;
    private Vector3 handWrapAxis, handForward;
    private bool handAxesValid;
    public Transform HandContactPoint { get; private set; }
    public bool requireSavedPose;
    public float GripError => HandContactPoint != null && LeftGripPoint != null
        ? Vector3.Distance(HandContactPoint.position, LeftGripPoint.position) : 0f;
    private BroomRidePoseLibrary poses;
    private int attachedBroomIndex = -1;
    // Cached result of the broom eligibility check (re-run only when the visible broom changes).
    private GameObject lastCheckedBroom, lastSelectedBroom;
    private bool lastCheckedRequireSavedPose;
    [Header("Saved Eunseo test pose (local to BroomMount)")]
    public Vector3 seatPosition = new Vector3(.421f, -.177f, -.163f);
    public Vector3 seatEuler = new Vector3(-38.822f, -36.482f, 118.774f);
    private static readonly Vector3 MountPosition = new Vector3(-.01339328f, .7411781f, .1188107f);
    private static readonly Vector3 MountEuler = new Vector3(141.197f, 92.932f, 13.32401f);
    private PlayerEquipment equipment;
    private Animator animator;
    private Transform broom, originalParent, upper, lower, hand, hips, chest, spine;
    private Vector3 originalPosition, originalScale, animatedHips;
    private Quaternion originalRotation, upperRotation, lowerRotation, handRotation, hipsRotation, chestRotation, spineRotation;
    private int sibling;
    private bool poseApplied;

    public void Initialize(Animator body, PlayerEquipment gear)
    {
        animator = body; equipment = gear;
        poses = Resources.Load<BroomRidePoseLibrary>("BroomRidePoses");
        lastCheckedBroom = null; lastSelectedBroom = null; lastCheckedRequireSavedPose = !requireSavedPose;
        if (body == null || !body.isHuman) return;
        upper = body.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        lower = body.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        hand = body.GetBoneTransform(HumanBodyBones.LeftHand);
        hips = body.GetBoneTransform(HumanBodyBones.Hips);
        chest = body.GetBoneTransform(HumanBodyBones.Chest);
        spine = body.GetBoneTransform(HumanBodyBones.Spine);
        leftUpperLeg = body.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        rightUpperLeg = body.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        neck = body.GetBoneTransform(HumanBodyBones.Neck);
        if (neck == null) neck = body.GetBoneTransform(HumanBodyBones.Head);
        // Hand-space grip axes from the knuckles: fingers wrap around index->little, the hand points at the knuckles.
        var indexKnuckle = body.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
        var littleKnuckle = body.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
        CacheLeftFingers(body);
        handAxesValid = hand != null && indexKnuckle != null && littleKnuckle != null;
        if (handAxesValid)
        {
            Vector3 i = hand.InverseTransformPoint(indexKnuckle.position), l = hand.InverseTransformPoint(littleKnuckle.position);
            handWrapAxis = (l - i).normalized;
            handForward = Vector3.ProjectOnPlane((i + l) * .5f, handWrapAxis).normalized;
        }
    }
    // Rest (bind) rotations of the left-hand fingers from the avatar description: the model's default open hand.
    private void CacheLeftFingers(Animator body)
    {
        leftFingers = null;
        if (body == null || body.avatar == null) return;
        var skeleton = body.avatar.humanDescription.skeleton;
        if (skeleton == null || skeleton.Length == 0) return;
        var fingers = new System.Collections.Generic.List<Transform>();
        var rests = new System.Collections.Generic.List<Quaternion>();
        for (var b = HumanBodyBones.LeftThumbProximal; b <= HumanBodyBones.LeftLittleDistal; b++)
        {
            var bone = body.GetBoneTransform(b);
            if (bone == null) continue;
            for (int i = 0; i < skeleton.Length; i++)
                if (skeleton[i].name == bone.name) { fingers.Add(bone); rests.Add(skeleton[i].rotation); break; }
        }
        leftFingers = fingers.ToArray(); leftFingerRest = rests.ToArray();
        leftFingerAnimated = new Quaternion[leftFingers.Length];
        var handBone = body.GetBoneTransform(HumanBodyBones.LeftHand);
        handBindValid = false;
        if (handBone != null)
            for (int i = 0; i < skeleton.Length; i++)
                if (skeleton[i].name == handBone.name) { handBindLocal = skeleton[i].rotation; handBindValid = true; break; }
    }
    // Move part of the hand's twist about the forearm axis into the lower arm. The hand keeps its world rotation
    // and position (the roll is about the lower arm's own axis through the wrist).
    private void ShareForearmTwist()
    {
        if (forearmTwist <= 0f || !handBindValid || lower == null || hand == null) return;
        Vector3 axis = hand.localPosition;
        if (axis.sqrMagnitude < 1e-10f) return;
        axis.Normalize();
        Quaternion desired = hand.rotation;
        Quaternion delta = hand.localRotation * Quaternion.Inverse(handBindLocal);
        Vector3 projected = axis * Vector3.Dot(new Vector3(delta.x, delta.y, delta.z), axis);
        var twist = new Quaternion(projected.x, projected.y, projected.z, delta.w);
        float length = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
        if (length < 1e-6f) return;
        twist = new Quaternion(twist.x / length, twist.y / length, twist.z / length, twist.w / length);
        lower.localRotation = lower.localRotation * Quaternion.Slerp(Quaternion.identity, twist, forearmTwist);
        hand.rotation = desired;
    }
    private void OpenLeftHand()
    {
        if (openHand <= 0f || leftFingers == null) return;
        for (int i = 0; i < leftFingers.Length; i++)
        {
            leftFingerAnimated[i] = leftFingers[i].localRotation;
            leftFingers[i].localRotation = Quaternion.Slerp(leftFingerAnimated[i], leftFingerRest[i], openHand);
        }
        fingersOpened = true;
    }
    private bool fingersOpened;
    private void Update() => RestorePose();
    private void RestorePose()
    {
        if (!poseApplied) return;
        if (hips != null) { hips.localPosition = animatedHips; hips.localRotation = hipsRotation; }
        if (chest != null) chest.localRotation = chestRotation;
        if (spine != null) spine.localRotation = spineRotation;
        if (leftUpperLeg != null) leftUpperLeg.localRotation = leftLegRotation;
        if (rightUpperLeg != null) rightUpperLeg.localRotation = rightLegRotation;
        if (neck != null) neck.localRotation = neckRotation;
        if (upper != null) upper.localRotation = upperRotation;
        if (lower != null) lower.localRotation = lowerRotation;
        if (hand != null) hand.localRotation = handRotation;
        if (fingersOpened && leftFingers != null)
            for (int i = 0; i < leftFingers.Length; i++) leftFingers[i].localRotation = leftFingerAnimated[i];
        fingersOpened = false;
        poseApplied = false;
    }
    private void LateUpdate()
    {
        if (equipment == null || animator == null || hand == null || hips == null || upper == null || lower == null) return;
        var visible = equipment.VisibleBroomForCloth;
        // The pose lookup allocates (List.Find with a closure), so only re-check when the visible broom changes.
        if (visible != lastCheckedBroom || requireSavedPose != lastCheckedRequireSavedPose)
        {
            lastCheckedBroom = visible; lastCheckedRequireSavedPose = requireSavedPose;
            var candidate = visible;
            if (candidate != null && !equipment.SupportsIndependentBroomMount(candidate)) candidate = null;
            if (candidate != null && requireSavedPose && (poses == null || poses.Find(equipment.BroomPoseIndex(candidate)) == null)) candidate = null;
            lastSelectedBroom = candidate;
        }
        var selected = lastSelectedBroom;
        if (broom != (selected != null ? selected.transform : null))
        {
            Release();
            if (selected != null) Attach(selected.transform);
        }
        if (broom == null || Mount == null) return;
        bool lobby = BattleManager.Instance == null;
        ApplyLobbyTilt(lobby ? lobbyPitch : 0f, lobby ? lobbyYaw : 0f);
        Quaternion yawRotation = Quaternion.AngleAxis(appliedLobbyYaw, transform.up);
        bodyRight = yawRotation * transform.right; bodyUp = transform.up; bodyForward = yawRotation * transform.forward;
        animatedHips = hips.localPosition; hipsRotation = hips.localRotation;
        // The upper body turns with the yawed seat (hips follow SeatPoint, the chest keeps its animated pose relative to it).
        Quaternion chestWorld = chest != null ? yawRotation * chest.rotation : Quaternion.identity;
        if (chest != null) chestRotation = chest.localRotation;
        if (spine != null) spineRotation = spine.localRotation;
        if (leftUpperLeg != null) leftLegRotation = leftUpperLeg.localRotation;
        if (rightUpperLeg != null) rightLegRotation = rightUpperLeg.localRotation;
        if (neck != null) neckRotation = neck.localRotation;
        upperRotation = upper.localRotation; lowerRotation = lower.localRotation; handRotation = hand.localRotation;
        poseApplied = true;
        if (alignPelvis)
        {
            hips.SetPositionAndRotation(SeatPoint.position, SeatPoint.rotation);
            if (chest != null) chest.rotation = chestWorld;
        }
        // Lean the whole upper body forward about the character's right axis (chest follows the spine).
        if (spine != null && Mathf.Abs(spineLean) > .01f)
            spine.rotation = Quaternion.AngleAxis(spineLean, bodyRight) * spine.rotation;
        // Thighs outward about the body forward axis (left leg toward -right, right leg toward +right).
        if (legSpread > .01f)
        {
            if (leftUpperLeg != null) leftUpperLeg.rotation = Quaternion.AngleAxis(-legSpread, bodyForward) * leftUpperLeg.rotation;
            if (rightUpperLeg != null) rightUpperLeg.rotation = Quaternion.AngleAxis(legSpread, bodyForward) * rightUpperLeg.rotation;
        }
        if (neck != null && Mathf.Abs(headPitch) > .01f)
            neck.rotation = Quaternion.AngleAxis(-headPitch, bodyRight) * neck.rotation;
        SolveArm();
        ShareForearmTwist();
        OpenLeftHand();
        ApplyRidingSkinShrink();
    }
    // Lobby only: tilt the whole mount (broom, seat, grip) nose-up, then turn it about the body's vertical axis,
    // both around the seat. The saved pose stays untilted and the character root is never touched.
    private void ApplyLobbyTilt(float pitch, float yaw)
    {
        if (Mount == null || SeatPoint == null) return;
        if (Mathf.Approximately(pitch, appliedLobbyPitch) && Mathf.Approximately(yaw, appliedLobbyYaw)) return;
        Vector3 seat = SeatPoint.position;
        Mount.RotateAround(seat, transform.up, -appliedLobbyYaw);
        Mount.RotateAround(seat, transform.right, appliedLobbyPitch);
        Mount.RotateAround(seat, transform.right, -pitch);
        Mount.RotateAround(seat, transform.up, yaw);
        appliedLobbyPitch = pitch; appliedLobbyYaw = yaw;
    }
    private void Attach(Transform item)
    {
        appliedLobbyPitch = 0f; appliedLobbyYaw = 0f;
        attachedBroomIndex = equipment.BroomPoseIndex(item.gameObject);
        broom = item; originalParent = item.parent; sibling = item.GetSiblingIndex();
        originalPosition = item.localPosition; originalRotation = item.localRotation; originalScale = item.localScale;
        Mount = new GameObject("BroomMount").transform;
        Mount.SetParent(transform, false);
        Mount.SetPositionAndRotation(item.position, item.rotation);
        SeatPoint = new GameObject("SeatPoint").transform;
        SeatPoint.SetParent(Mount, false); SeatPoint.SetPositionAndRotation(hips.position, hips.rotation);
        LeftGripPoint = new GameObject("LeftGripPoint").transform;
        LeftGripPoint.SetParent(Mount, false); LeftGripPoint.SetPositionAndRotation(hand.position, hand.rotation);
        HandContactPoint = new GameObject("HandContactPoint").transform;
        HandContactPoint.SetParent(hand, false);
        // Start at the centre of the curled fingers; editable independently of the wrist.
        var index = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
        var middle = animator.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
        var thumb = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
        if (index != null && middle != null && thumb != null)
            HandContactPoint.position = (index.position + middle.position + thumb.position) / 3f;
        LeftGripPoint.position = HandContactPoint.position;
        item.SetParent(Mount, true);
        Mount.SetLocalPositionAndRotation(MountPosition, Quaternion.Euler(MountEuler));
        SeatPoint.SetLocalPositionAndRotation(seatPosition, Quaternion.Euler(seatEuler));
        var saved = poses != null ? poses.Find(attachedBroomIndex) : null;
        if (saved != null)
        {
            saved.mount.Apply(Mount); saved.seat.Apply(SeatPoint);
            saved.grip.Apply(LeftGripPoint); saved.broom.Apply(broom);
            saved.handContact.Apply(HandContactPoint);
            leftHandWeight = saved.handWeight; alignPelvis = saved.alignPelvis; spineLean = saved.spineLean;
            straightWrist = saved.straightWrist;
            legSpread = saved.legSpread; headPitch = saved.headPitch; lobbyPitch = saved.lobbyPitch;
            lobbyYaw = saved.lobbyYaw;
            openHand = saved.openHand;
            forearmTwist = saved.forearmTwist;
        }
        else { openHand = 0f; forearmTwist = 0f; }
    }
    private void SolveArm()
    {
        if (leftHandWeight <= 0f) return;
        if (straightWrist && handAxesValid && leftHandWeight >= .999f) { SolveStraightWrist(); return; }
        // 1. Wrist orientation first. The target describes the grip centre, not the wrist.
        Quaternion desiredHand = Quaternion.Slerp(hand.rotation,
            LeftGripPoint.rotation * Quaternion.Inverse(HandContactPoint.localRotation), leftHandWeight);
        Vector3 contactOffset = Quaternion.Inverse(hand.rotation) * (HandContactPoint.position - hand.position);
        Vector3 target = Vector3.Lerp(HandContactPoint.position, LeftGripPoint.position, leftHandWeight)
            - desiredHand * contactOffset;
        hand.rotation = desiredHand;
        // 2. Elbow gets the first opportunity; 3. upper arm supplies only residual reach.
        // Rotations only: never stretch bones or move the shoulder/seat/broom to force a hit.
        for (int pass = 0; pass < 24; pass++)
        {
            TurnToward(lower, target);
            hand.rotation = desiredHand;
            if ((hand.position - target).sqrMagnitude < 0.00000025f) break;
            TurnToward(upper, target);
            hand.rotation = desiredHand;
            if ((hand.position - target).sqrMagnitude < 0.00000025f) break;
        }
    }
    // Grip bar axis is fixed by LeftGripPoint; only the twist of the hand around the bar is free.
    // Pick the twist whose two-bone arm (elbow pointing out/down) leaves the wrist straightest.
    private void SolveStraightWrist()
    {
        Vector3 shoulder = upper.position;
        float upperLength = Vector3.Distance(upper.position, lower.position);
        float lowerLength = Vector3.Distance(lower.position, hand.position);
        Quaternion baseRotation = LeftGripPoint.rotation * Quaternion.Inverse(HandContactPoint.localRotation);
        Vector3 bar = baseRotation * handWrapAxis;
        Vector3 contactOffset = Quaternion.Inverse(hand.rotation) * (HandContactPoint.position - hand.position);
        Vector3 pole = -bodyRight * .5f - bodyUp - bodyForward * .3f;
        Vector3 grip = LeftGripPoint.position;
        // Tilt rotates the bar inside the palm plane (diagonal grip), about the palm normal.
        Vector3 palmNormal = Vector3.Cross(handWrapAxis, handForward);
        float bestBend = float.MaxValue, bestAngle = 0f, bestTilt = 0f;
        int tiltSteps = Mathf.CeilToInt(maxGripTilt / 5f);
        for (int t = -tiltSteps; t <= tiltSteps; t++)
            for (int step = 0; step < 60; step++) Evaluate(step * 6f, Mathf.Clamp(t * 5f, -maxGripTilt, maxGripTilt));
        float coarse = bestAngle, coarseTilt = bestTilt;
        for (int t = -2; t <= 2; t++)
            for (int step = -5; step <= 5; step++) Evaluate(coarse + step, Mathf.Clamp(coarseTilt + t * 2f, -maxGripTilt, maxGripTilt));
        Quaternion rotation = Quaternion.AngleAxis(bestAngle, bar) * baseRotation * Quaternion.AngleAxis(bestTilt, palmNormal);
        Vector3 wrist = grip - rotation * contactOffset;
        Vector3 elbow = ElbowFor(shoulder, wrist, upperLength, lowerLength, pole);
        upper.rotation = Quaternion.FromToRotation(lower.position - upper.position, elbow - shoulder) * upper.rotation;
        lower.rotation = Quaternion.FromToRotation(hand.position - lower.position, wrist - lower.position) * lower.rotation;
        hand.rotation = rotation;

        void Evaluate(float angle, float tilt)
        {
            Quaternion r = Quaternion.AngleAxis(angle, bar) * baseRotation * Quaternion.AngleAxis(tilt, palmNormal);
            Vector3 w = grip - r * contactOffset;
            Vector3 e = ElbowFor(shoulder, w, upperLength, lowerLength, pole);
            // Prefer a square grip; tilt only as far as it actually straightens the wrist.
            float bend = Vector3.Angle(r * handForward, w - e) + Mathf.Abs(tilt) * .3f;
            if (bend < bestBend) { bestBend = bend; bestAngle = angle; bestTilt = tilt; }
        }
    }
    private Vector3 ElbowFor(Vector3 shoulder, Vector3 wrist, float upperLength, float lowerLength, Vector3 pole)
    {
        Vector3 toWrist = wrist - shoulder;
        float distance = Mathf.Clamp(toWrist.magnitude, 1e-4f, upperLength + lowerLength - 1e-4f);
        Vector3 direction = toWrist.sqrMagnitude > 1e-10f ? toWrist.normalized : -transform.up;
        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
        float height = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 bendDirection = Vector3.ProjectOnPlane(pole, direction);
        if (bendDirection.sqrMagnitude < 1e-8f) bendDirection = Vector3.ProjectOnPlane(-transform.up, direction);
        return shoulder + direction * along + bendDirection.normalized * height;
    }
    private void TurnToward(Transform joint, Vector3 target)
    {
        Vector3 from = hand.position - joint.position, to = target - joint.position;
        if (from.sqrMagnitude < 1e-10f || to.sqrMagnitude < 1e-10f) return;
        joint.rotation = Quaternion.FromToRotation(from, to) * joint.rotation;
    }
    public BroomRidePoseLibrary.Pose CapturePose()
    {
        if (Mount == null || broom == null || HandContactPoint == null) return null;
        // Save the untilted pose; the lobby tilt is stored separately and re-applied.
        float tilt = appliedLobbyPitch, turn = appliedLobbyYaw;
        ApplyLobbyTilt(0f, 0f);
        var pose = new BroomRidePoseLibrary.Pose {
            broomIndex = attachedBroomIndex, mount = new BroomRidePoseLibrary.LocalPose(Mount),
            seat = new BroomRidePoseLibrary.LocalPose(SeatPoint), grip = new BroomRidePoseLibrary.LocalPose(LeftGripPoint),
            broom = new BroomRidePoseLibrary.LocalPose(broom), handContact = new BroomRidePoseLibrary.LocalPose(HandContactPoint),
            handWeight = leftHandWeight, alignPelvis = alignPelvis, spineLean = spineLean, straightWrist = straightWrist,
            legSpread = legSpread, headPitch = headPitch, lobbyPitch = lobbyPitch, lobbyYaw = lobbyYaw,
            openHand = openHand, forearmTwist = forearmTwist
        };
        ApplyLobbyTilt(tilt, turn);
        return pose;
    }
    private void Release()
    {
        RestorePose();
        RestoreRidingSkinShrink();
        if (broom != null)
        {
            broom.SetParent(originalParent, false);
            broom.SetLocalPositionAndRotation(originalPosition, originalRotation);
            broom.localScale = originalScale; broom.SetSiblingIndex(sibling);
        }
        broom = null;
        if (HandContactPoint != null) Destroy(HandContactPoint.gameObject);
        HandContactPoint = null;
        if (Mount != null) Destroy(Mount.gameObject);
        Mount = null; SeatPoint = null; LeftGripPoint = null;
        appliedLobbyPitch = 0f; appliedLobbyYaw = 0f;
    }
    private void OnDisable() => Release();
}
