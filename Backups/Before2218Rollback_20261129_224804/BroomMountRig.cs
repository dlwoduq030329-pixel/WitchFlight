using UnityEngine;

// Test rig: the broom is anchored to the character, then the left arm follows its grip.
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
    [Tooltip("Unreachable grips must not twist the shoulder to force contact.")]
    [Range(0f, 90f)] public float maximumUpperArmCorrection = 35f;
    private Vector3 elbowHintLocal;
    private bool hasElbowHint;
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
        broom = item; originalParent = item.parent; sibling = item.GetSiblingIndex();
        originalPosition = item.localPosition; originalRotation = item.localRotation; originalScale = item.localScale;
        Mount = new GameObject("BroomMount (Test)").transform;
        Mount.SetParent(transform, false);
        Mount.SetPositionAndRotation(item.position, item.rotation);
        SeatPoint = new GameObject("SeatPoint").transform;
        SeatPoint.SetParent(Mount, false); SeatPoint.SetPositionAndRotation(hips.position, hips.rotation);
        LeftGripPoint = new GameObject("LeftGripPoint").transform;
        LeftGripPoint.SetParent(Mount, false); LeftGripPoint.SetPositionAndRotation(hand.position, hand.rotation);
        item.SetParent(Mount, true);
        Mount.SetLocalPositionAndRotation(MountPosition, Quaternion.Euler(MountEuler));
        SeatPoint.SetLocalPositionAndRotation(seatPosition, Quaternion.Euler(seatEuler));
        // Calibrate the hand AFTER fixing the mount: moving the mount must not drag
        // a grip captured in the temporary animation-space frame away from the arm.
        LeftGripPoint.SetPositionAndRotation(hand.position, hand.rotation);
        var reference = chest != null ? chest : transform;
        elbowHintLocal = reference.InverseTransformDirection(lower.position - upper.position);
        hasElbowHint = true;
    }
    private void SolveArm()
    {
        Vector3 a = upper.position, b = lower.position, c = hand.position;
        Vector3 target = Vector3.Lerp(c, LeftGripPoint.position, leftHandWeight);
        float ab = Vector3.Distance(a,b), bc = Vector3.Distance(b,c);
        Vector3 delta = target-a;
        if (ab < .0001f || bc < .0001f || delta.sqrMagnitude < .000001f) return;
        float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(ab-bc)+.0001f, ab+bc-.0001f);
        Vector3 axis = delta.normalized;
        // Preserve the animated elbow plane; do not force a mirrored elbow bend.
        var reference = chest != null ? chest : transform;
        Vector3 hint = hasElbowHint ? reference.TransformDirection(elbowHintLocal) : b-a;
        Vector3 bend = Vector3.ProjectOnPlane(hint, axis);
        if (bend.sqrMagnitude < .000001f) bend = Vector3.ProjectOnPlane(-transform.forward, axis);
        if (bend.sqrMagnitude < .000001f) bend = Vector3.ProjectOnPlane(transform.up, axis);
        float along = (ab*ab-bc*bc+distance*distance)/(2f*distance);
        Vector3 elbow = a + axis*along + bend.normalized*Mathf.Sqrt(Mathf.Max(0f,ab*ab-along*along));
        Quaternion swing = Quaternion.FromToRotation(b-a, elbow-a);
        swing = Quaternion.RotateTowards(Quaternion.identity, swing, maximumUpperArmCorrection);
        upper.rotation = swing * upper.rotation;
        lower.rotation = Quaternion.FromToRotation(hand.position-lower.position,a+axis*distance-lower.position)*lower.rotation;
        hand.rotation = Quaternion.Slerp(hand.rotation,LeftGripPoint.rotation,leftHandWeight);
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
        broom = null; hasElbowHint = false;
        if (Mount != null) Destroy(Mount.gameObject);
        Mount = null; SeatPoint = null; LeftGripPoint = null;
    }
    private void OnDisable() => Release();
}
