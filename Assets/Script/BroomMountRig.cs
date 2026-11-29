using UnityEngine;

// Broom/seat anchors are independent of the animated arm. Saved poses are shared by photo and battle.
// Runs before the skirt solver so collision geometry sees the final arm/broom pose.
[DefaultExecutionOrder(13900)]
[DisallowMultipleComponent]
public sealed class BroomMountRig : MonoBehaviour
{
    public Transform Mount { get; private set; }
    public Transform SeatPoint { get; private set; }
    public Transform LeftGripPoint { get; private set; }
    [Range(0f, 1f)] public float leftHandWeight = 1f;
    public bool alignPelvis = true;
    public Transform HandContactPoint { get; private set; }
    public bool requireSavedPose;
    public float GripError => HandContactPoint != null && LeftGripPoint != null
        ? Vector3.Distance(HandContactPoint.position, LeftGripPoint.position) : 0f;
    private BroomRidePoseLibrary poses;
    private int attachedBroomIndex = -1;
    [Header("Saved Eunseo test pose (local to BroomMount)")]
    public Vector3 seatPosition = new Vector3(.421f, -.177f, -.163f);
    public Vector3 seatEuler = new Vector3(-38.822f, -36.482f, 118.774f);
    private static readonly Vector3 MountPosition = new Vector3(-.01339328f, .7411781f, .1188107f);
    private static readonly Vector3 MountEuler = new Vector3(141.197f, 92.932f, 13.32401f);
    private PlayerEquipment equipment;
    private Animator animator;
    private Transform broom, originalParent, upper, lower, hand, hips, chest;
    private Vector3 originalPosition, originalScale, animatedHips;
    private Quaternion originalRotation, upperRotation, lowerRotation, handRotation, hipsRotation, chestRotation;
    private int sibling;
    private bool poseApplied;

    public void Initialize(Animator body, PlayerEquipment gear)
    {
        animator = body; equipment = gear;
        poses = Resources.Load<BroomRidePoseLibrary>("BroomRidePoses");
        if (body == null || !body.isHuman) return;
        upper = body.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        lower = body.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        hand = body.GetBoneTransform(HumanBodyBones.LeftHand);
        hips = body.GetBoneTransform(HumanBodyBones.Hips);
        chest = body.GetBoneTransform(HumanBodyBones.Chest);
    }
    private void Update() => RestorePose();
    private void RestorePose()
    {
        if (!poseApplied) return;
        if (hips != null) { hips.localPosition = animatedHips; hips.localRotation = hipsRotation; }
        if (chest != null) chest.localRotation = chestRotation;
        if (upper != null) upper.localRotation = upperRotation;
        if (lower != null) lower.localRotation = lowerRotation;
        if (hand != null) hand.localRotation = handRotation;
        poseApplied = false;
    }
    private void LateUpdate()
    {
        if (equipment == null || animator == null || hand == null || hips == null || upper == null || lower == null) return;
        var selected = equipment.VisibleBroomForCloth;
        if (selected != null && !equipment.SupportsIndependentBroomMount(selected)) selected = null;
        if (selected != null && requireSavedPose && (poses == null || poses.Find(equipment.BroomPoseIndex(selected)) == null)) selected = null;
        if (broom != (selected != null ? selected.transform : null))
        {
            Release();
            if (selected != null) Attach(selected.transform);
        }
        if (broom == null || Mount == null) return;
        animatedHips = hips.localPosition; hipsRotation = hips.localRotation;
        Quaternion chestWorld = chest != null ? chest.rotation : Quaternion.identity;
        if (chest != null) chestRotation = chest.localRotation;
        upperRotation = upper.localRotation; lowerRotation = lower.localRotation; handRotation = hand.localRotation;
        poseApplied = true;
        if (alignPelvis)
        {
            hips.SetPositionAndRotation(SeatPoint.position, SeatPoint.rotation);
            if (chest != null) chest.rotation = chestWorld;
        }
        SolveArm();
    }
    private void Attach(Transform item)
    {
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
            leftHandWeight = saved.handWeight; alignPelvis = saved.alignPelvis;
        }
    }
    private void SolveArm()
    {
        if (leftHandWeight <= 0f) return;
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
    private void TurnToward(Transform joint, Vector3 target)
    {
        Vector3 from = hand.position - joint.position, to = target - joint.position;
        if (from.sqrMagnitude < 1e-10f || to.sqrMagnitude < 1e-10f) return;
        joint.rotation = Quaternion.FromToRotation(from, to) * joint.rotation;
    }
    public BroomRidePoseLibrary.Pose CapturePose()
    {
        if (Mount == null || broom == null || HandContactPoint == null) return null;
        return new BroomRidePoseLibrary.Pose {
            broomIndex = attachedBroomIndex, mount = new BroomRidePoseLibrary.LocalPose(Mount),
            seat = new BroomRidePoseLibrary.LocalPose(SeatPoint), grip = new BroomRidePoseLibrary.LocalPose(LeftGripPoint),
            broom = new BroomRidePoseLibrary.LocalPose(broom), handContact = new BroomRidePoseLibrary.LocalPose(HandContactPoint),
            handWeight = leftHandWeight, alignPelvis = alignPelvis
        };
    }
    private void Release()
    {
        RestorePose();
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
    }
    private void OnDisable() => Release();
}
