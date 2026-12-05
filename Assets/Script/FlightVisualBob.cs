using System.Collections.Generic;
using UnityEngine;

// Additive presentation only: the network root, controller and camera never bob.
[DisallowMultipleComponent]
[RequireComponent(typeof(Player))]
[DefaultExecutionOrder(25)]
public sealed class FlightVisualBob : MonoBehaviour
{
    [Tooltip("서로 겹치지 않는 외형 루트들입니다. Player 루트 자체는 지정하지 않습니다.")]
    [SerializeField] private Transform[] visualRoots;
    [Tooltip("이동 중 상하 흔들림 거리(m). 정지 시 진폭은 Idle Amplitude로 별도 조절합니다.")]
    [SerializeField, Min(0f)] private float amplitude = 0.18f;
    [Tooltip("정지 중 위아래 활공 진폭(m). 외형에만 적용되며 카메라·조준·네트워크 루트는 움직이지 않습니다.")]
    [SerializeField, Min(0f)] private float idleAmplitude = .18f;
    [Tooltip("정지 중 초당 반복 횟수. 0.25는 약 4초에 한 번 오르내립니다.")]
    [SerializeField, Min(0f)] private float idleFrequency = .25f;
    [Tooltip("초당 반복 횟수입니다. 0.6이면 한 주기가 약 1.7초입니다.")]
    [SerializeField, Min(0f)] private float frequency = 0.4f;
    [Tooltip("이 속도 이상에서 최대 진폭을 사용합니다. 후진에도 적용합니다.")]
    [SerializeField, Min(0.01f)] private float fullAmplitudeSpeed = 10f;
    [Tooltip("흔들림이 나타나고 사라지는 반응성입니다.")]
    [SerializeField, Min(0.01f)] private float blendSpeed = 4f;
    [Tooltip("고속에서는 상하 출렁임을 줄여 안정적인 활공 자세를 유지합니다.")]
    [SerializeField, Range(0f, 1f)] private float highSpeedBobMultiplier = .8f;

    [Header("Turn banking")]
    [Tooltip("선회 시 최대 기울기(도). 0이면 기울임을 끕니다.")]
    [SerializeField, Range(0f, 75f)] private float maxBankAngle = 55f;
    [Tooltip("최대 기울기에 도달하는 초당 선회 각도입니다.")]
    [SerializeField, Min(1f)] private float fullBankTurnSpeed = 90f;
    [Tooltip("기울고 원래 자세로 돌아오는 반응성입니다.")]
    [SerializeField, Min(0.01f)] private float bankBlendSpeed = 5f;
    [Tooltip("Player 로컬 좌표 기준 기울임 중심입니다.")]
    [SerializeField] private Vector3 bankPivot = new(0f, 0.6f, 0f);
    [Tooltip("선회 시 외형의 기수가 회전 방향으로 먼저 돌아가는 최대 각도(도). 외형에만 적용되며 0이면 끕니다.")]
    [SerializeField, Range(0f, 30f)] private float maxNoseYawAngle = 13.5f;
    [Tooltip("켜면 기울기가 탄성 스프링으로 움직여 탁 기울었다가 살짝 넘어서 출렁이며 자리잡습니다. 끄면 Bank Blend Speed 방식입니다.")]
    [SerializeField] private bool useBankSpring = false;
    [Tooltip("기울기 스프링의 고유 진동수(Hz)입니다. 높을수록 빠르게 탁 기웁니다.")]
    [SerializeField, Range(.5f, 8f)] private float bankSpringFrequency = 2.4f;
    [Tooltip("기울기 스프링 감쇠비입니다. 1은 튕김 없음, 0.6은 약 10% 넘어섰다 돌아옵니다. 낮을수록 더 출렁입니다.")]
    [SerializeField, Range(.2f, 1f)] private float bankSpringDamping = .6f;

    [Header("Local pilot turn intent banking")]
    [Tooltip("내 캐릭터는 실제 회전 속도 대신 조준 방향 차이(입력)로 즉시 기웁니다. 다른 플레이어는 기존 방식입니다. 외형에만 적용됩니다.")]
    [SerializeField] private bool useTurnIntentBank = true;
    [Tooltip("입력이 최대일 때 기울기(도)입니다.")]
    [SerializeField, Range(0f, 80f)] private float intentMaxBankAngle = 60f;
    [Tooltip("입력 쪽 기울기에 더하는 실제 회전 속도 기반 기울기의 비율입니다.")]
    [SerializeField, Range(0f, 1f)] private float intentRateBankWeight = .5f;
    [Tooltip("두 기울기를 합친 뒤의 최대 기울기(도)입니다.")]
    [SerializeField, Range(0f, 85f)] private float intentBankClamp = 66f;
    [Tooltip("입력을 주는 동안 옆 방향 힘이 붙는 반응성입니다.")]
    [SerializeField, Min(.1f)] private float intentBuildResponse = 3.4f;
    [Tooltip("입력을 놓은 뒤 옆 방향 힘이 풀리는 반응성입니다.")]
    [SerializeField, Min(.1f)] private float intentReleaseResponse = 2.2f;
    [Tooltip("기울기가 목표 기울기를 따라가는 반응성입니다.")]
    [SerializeField, Min(.1f)] private float intentBankResponse = 6f;
    [Tooltip("몸이 기울 때 머리를 반대로 돌려 수평을 유지하는 비율입니다. 0이면 끕니다.")]
    [SerializeField, Range(0f, 1f)] private float headCounterRollRatio = .42f;

    private sealed class VisualPose
    {
        public Transform Root;
        public Vector3 BasePosition;
        public Vector3 AppliedPosition;
        public Quaternion BaseRotation;
        public Quaternion AppliedRotation;
    }

    private sealed class CapsulePose
    {
        public CapsuleCollider Collider;
        public Vector3 BaseCenter;
        public Vector3 AppliedCenter;
    }

    private readonly List<VisualPose> visuals = new();
    private readonly List<CapsulePose> capsules = new();
    private Player owner;
    private float phase;
    private float blend;
    private float movementBlend;
    private float bankAngle, bankVelocity;
    public float NormalizedBank => maxBankAngle > .001f ? Mathf.Clamp(bankAngle / maxBankAngle, -1f, 1f) : 0f;
    public float BankAngleDegrees => bankAngle;
    private Quaternion previousRotation;
    private bool hasPreviousRotation;
    private bool hasAppliedOffset;
    private float intentLateral;
    private CameraFollow localFollow;
    private Transform head;
    private Quaternion headBaseRotation, headAppliedRotation;
    private bool hasHeadOffset;
    private void Awake()
    {
        owner = GetComponent<Player>();
        Animator animator = GetComponentInChildren<Animator>(true);
        // BroomMountRig falls back to the Head bone when a rig has no Neck and caches
        // it after us; skip that case so the counter-roll can never be re-applied.
        if (animator != null && animator.isHuman && animator.GetBoneTransform(HumanBodyBones.Neck) != null)
            head = animator.GetBoneTransform(HumanBodyBones.Head);
        if (visualRoots == null)
            return;
        var selected = new HashSet<Transform>();
        foreach (Transform root in visualRoots)
            if (root != null && root != transform && root.IsChildOf(transform))
                selected.Add(root);
        foreach (Transform root in selected)
        {
            bool hasSelectedParent = false;
            for (Transform parent = root.parent; parent != null && parent != transform; parent = parent.parent)
                if (selected.Contains(parent))
                {
                    hasSelectedParent = true;
                    break;
                }
            if (hasSelectedParent)
                continue;
            visuals.Add(new VisualPose { Root = root });
            // ChPrefab has two leg capsules under its animated rig. Counter-offset
            // their centers so this cosmetic bob does not change their hit geometry.
            foreach (CapsuleCollider capsule in root.GetComponentsInChildren<CapsuleCollider>(true))
                capsules.Add(new CapsulePose { Collider = capsule });
        }
    }

    private void Update()
    {
        // Undo only our last offset before Animator evaluates a fresh pose. Never
        // reparent bones or overwrite their authored animation with cached bind poses.
        RestorePose();
    }

    private void LateUpdate()
    {
        RestorePose();
        BattleManager battle = BattleManager.Instance;
        if (owner == null || owner.Object == null || !owner.Object.IsValid ||
            !owner.IsAlive || battle == null || !battle.IsGameplayActive)
        {
            blend = 0f;
            movementBlend = 0f;
            phase = 0f;
            bankAngle = bankVelocity = intentLateral = 0f;
            hasPreviousRotation = false;
            return;
        }

        float targetMotion = Mathf.Clamp01(Mathf.Abs(owner.CurrentSpeed) / Mathf.Max(0.01f, fullAmplitudeSpeed));
        float smoothing = 1f - Mathf.Exp(-Mathf.Max(0.01f, blendSpeed) * Time.deltaTime);
        blend = Mathf.Lerp(blend, 1f, smoothing);
        movementBlend = Mathf.Lerp(movementBlend, targetMotion, smoothing);
        float bobFrequency = Mathf.Lerp(idleFrequency, frequency, movementBlend);
        float bobAmplitude = Mathf.Lerp(idleAmplitude, amplitude, movementBlend);
        phase = Mathf.Repeat(phase + Time.deltaTime * bobFrequency * Mathf.PI * 2f, Mathf.PI * 2f);
        float glideMultiplier = Mathf.Lerp(1f, highSpeedBobMultiplier,
            Mathf.SmoothStep(0f, 1f, owner.ForwardCruiseSpeedRatio));
        Vector3 worldOffset = bobFrequency > 0f
            ? Vector3.up * (Mathf.Sin(phase) * bobAmplitude * blend * glideMultiplier) : Vector3.zero;

        // Sample the rendered network root, not local keyboard input: opponents bank
        // too, without adding a second network movement/rotation system.
        // Euler Y jumps by 180 degrees across vertical flight. Measure the short
        // quaternion rotation around the pilot's up axis instead (pitch/roll excluded).
        Quaternion rotation = transform.rotation;
        Quaternion delta = rotation * Quaternion.Inverse(hasPreviousRotation ? previousRotation : rotation);
        if (delta.w < 0f) delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
        delta.ToAngleAxis(out float angle, out Vector3 axis);
        float yawDelta = angle > 0.001f && angle < 45f
            ? angle * Vector3.Dot(axis, rotation * Vector3.up) : 0f;
        previousRotation = rotation;
        hasPreviousRotation = true;
        // Ignore pose snaps (e.g. a teleport), rather than banking for one frame.
        float yawSpeed = Time.deltaTime > 0f && Mathf.Abs(yawDelta) < 45f
            ? yawDelta / Time.deltaTime : 0f;
        float targetBank = -Mathf.Clamp(yawSpeed / Mathf.Max(1f, fullBankTurnSpeed), -1f, 1f) * maxBankAngle;
        if (useTurnIntentBank && TrySampleLocalTurnIntent(out float aimTurn))
        {
            // Lateral "force" builds while steering and eases off after release, then the
            // bank follows it: an instant, decisive lean on a flick. Bank < 0 = right turn.
            float response = Mathf.Abs(aimTurn) > .05f ? intentBuildResponse : intentReleaseResponse;
            intentLateral = Mathf.Lerp(intentLateral, aimTurn, 1f - Mathf.Exp(-response * Time.deltaTime));
            float limit = Mathf.Max(0f, intentBankClamp);
            float intentTarget = Mathf.Clamp(-intentLateral * intentMaxBankAngle + targetBank * intentRateBankWeight, -limit, limit);
            bankVelocity = 0f;
            bankAngle = Mathf.Lerp(bankAngle, intentTarget, 1f - Mathf.Exp(-intentBankResponse * Time.deltaTime));
        }
        else if (useBankSpring)
            StepBankSpring(targetBank, Time.deltaTime);
        else
        {
            bankVelocity = 0f;
            bankAngle = Mathf.Lerp(bankAngle, targetBank,
                1f - Mathf.Exp(-Mathf.Max(0.01f, bankBlendSpeed) * Time.deltaTime));
        }
        // Bank is negative while turning right; the nose leads into the turn (yaw right).
        Quaternion worldYaw = Quaternion.AngleAxis(-NormalizedBank * maxNoseYawAngle, transform.up);
        Quaternion worldBank = Quaternion.AngleAxis(bankAngle, transform.forward) * worldYaw;
        Vector3 pivot = transform.TransformPoint(bankPivot);
        foreach (VisualPose visual in visuals)
        {
            if (visual.Root == null)
                continue;
            visual.BasePosition = visual.Root.localPosition;
            visual.BaseRotation = visual.Root.localRotation;
            // Rotate all selected roots around one shared pivot to keep rig, hair
            // and equipment aligned. No hierarchy or animation binding changes.
            Vector3 position = pivot + worldBank * (visual.Root.position - pivot) + worldOffset;
            visual.AppliedPosition = visual.Root.parent.InverseTransformPoint(position);
            visual.AppliedRotation = Quaternion.Inverse(visual.Root.parent.rotation) * worldBank * visual.Root.rotation;
            visual.Root.localPosition = visual.AppliedPosition;
            visual.Root.localRotation = visual.AppliedRotation;
        }
        foreach (CapsulePose capsule in capsules)
        {
            if (capsule.Collider == null)
                continue;
            capsule.BaseCenter = capsule.Collider.center;
            capsule.AppliedCenter = capsule.BaseCenter - capsule.Collider.transform.InverseTransformVector(worldOffset);
            capsule.Collider.center = capsule.AppliedCenter;
        }
        if (head != null && headCounterRollRatio > 0f && head.IsChildOf(transform))
        {
            // Body leans, eyes stay closer to the horizon. Applied after the bank so the
            // head ends at (1 - ratio) of it; restored before the Animator runs.
            headBaseRotation = head.localRotation;
            head.rotation = Quaternion.AngleAxis(-bankAngle * headCounterRollRatio, transform.forward) * head.rotation;
            headAppliedRotation = head.localRotation;
            hasHeadOffset = true;
        }
        hasAppliedOffset = true;
    }

    // Local pilot only: the turn intent from this machine's mouse-aim camera.
    private bool TrySampleLocalTurnIntent(out float turn)
    {
        turn = 0f;
        if (owner == null || owner.Object == null || !owner.Object.HasInputAuthority)
        {
            intentLateral = 0f;
            return false;
        }
        if (localFollow == null || !localFollow.isActiveAndEnabled)
        {
            Camera main = Camera.main;
            localFollow = main != null ? main.GetComponent<CameraFollow>() : null;
        }
        if (localFollow == null || !localFollow.TryGetPilotTurnIntent(owner, out turn))
        {
            intentLateral = 0f;
            return false;
        }
        return true;
    }

    // Underdamped spring: leans fast, overshoots slightly, then settles. Substeps keep
    // it stable on long frames; the clamp stops a hitch from flipping the model.
    private void StepBankSpring(float target, float deltaTime)
    {
        float omega = Mathf.Max(.5f, bankSpringFrequency) * Mathf.PI * 2f;
        float zeta = Mathf.Clamp(bankSpringDamping, .2f, 1f);
        int steps = Mathf.Clamp(Mathf.CeilToInt(deltaTime * 240f), 1, 8);
        float dt = deltaTime / steps;
        for (int i = 0; i < steps; i++)
        {
            float accel = omega * omega * (target - bankAngle) - 2f * zeta * omega * bankVelocity;
            bankVelocity += accel * dt;
            bankAngle += bankVelocity * dt;
        }
        float limit = maxBankAngle * 1.3f;
        if (Mathf.Abs(bankAngle) > limit)
        {
            bankAngle = Mathf.Sign(bankAngle) * limit;
            bankVelocity = 0f;
        }
    }

    private void RestorePose()
    {
        if (!hasAppliedOffset)
            return;
        foreach (VisualPose visual in visuals)
        {
            if (visual.Root == null)
                continue;
            if (visual.Root.localPosition == visual.AppliedPosition)
                visual.Root.localPosition = visual.BasePosition;
            if (visual.Root.localRotation == visual.AppliedRotation)
                visual.Root.localRotation = visual.BaseRotation;
        }
        foreach (CapsulePose capsule in capsules)
            if (capsule.Collider != null && capsule.Collider.center == capsule.AppliedCenter)
                capsule.Collider.center = capsule.BaseCenter;
        if (hasHeadOffset && head != null && head.localRotation == headAppliedRotation)
            head.localRotation = headBaseRotation;
        hasHeadOffset = false;
        hasAppliedOffset = false;
    }

    private void OnDisable()
    {
        RestorePose();
        blend = 0f;
        movementBlend = 0f;
        phase = 0f;
        bankAngle = bankVelocity = intentLateral = 0f;
        hasPreviousRotation = false;
    }
}
