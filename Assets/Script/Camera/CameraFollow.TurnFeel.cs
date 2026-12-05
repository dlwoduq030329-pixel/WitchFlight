using UnityEngine;

// Local presentation only: shifts the displayed camera POSITION while turning so the
// pilot snaps toward the turn on screen. View rotation (aim), steering input,
// lock-on and firing rays are unchanged.
public partial class CameraFollow
{
    [Header("Turn feel (local presentation only)")]
    [Tooltip("선회 중 카메라 위치가 회전 바깥쪽으로 빠져 캐릭터가 화면에서 회전 방향으로 치우쳐 보입니다. 조준 방향은 바뀌지 않습니다.")]
    [SerializeField] private bool enableTurnFeel = true;
    [Tooltip("최대 선회 시 카메라가 회전 바깥쪽으로 이동하는 거리(m)입니다. 캐릭터 크기 배율이 곱해집니다.")]
    [SerializeField, Range(0f, 2f)] private float turnLagSideMeters = .2f;
    [Tooltip("최대 상승/하강 선회 시 카메라가 반대쪽으로 이동하는 거리(m)입니다.")]
    [SerializeField, Range(0f, 2f)] private float turnLagVerticalMeters = .45f;
    [Tooltip("최대 선회 시 카메라가 캐릭터 주위를 회전 바깥쪽 사선으로 도는 각도(도)입니다.")]
    [SerializeField, Range(0f, 30f)] private float turnSideOrbitDegrees = 4.5f;
    [Tooltip("조준점이 캐릭터 진행 방향에서 이 각도(도)만큼 벗어나면 최대 쏠림입니다. 낮을수록 작은 마우스 움직임에도 크게 쏠립니다.")]
    [SerializeField, Range(5f, 90f)] private float turnFeelFullAimDegrees = 25f;
    [Tooltip("카메라 쏠림 반응성입니다. 처음에 빠르게 출발해 도착할수록 느려집니다(빠름-느림). 높을수록 빠릅니다.")]
    [SerializeField, Min(.1f)] private float turnFeelResponse = 4.5f;
    [Tooltip("켜면 화면이 캐릭터 기울기를 비율대로 따라 함께 회전합니다. 끄면 기존 Turn Roll Degrees 고정 각도 방식을 사용합니다.")]
    [SerializeField] private bool turnRollFollowBank = true;
    [Tooltip("캐릭터 기울기 대비 화면 기울기 비율입니다. 0.24면 캐릭터가 66° 기울 때 화면은 약 16° 기웁니다.")]
    [SerializeField, Range(0f, 1f)] private float turnRollBankRatio = .24f;
    [Tooltip("화면 기울기가 캐릭터 기울기를 따라오는 반응성입니다. 높을수록 함께 붙어서 돕니다.")]
    [SerializeField, Min(.1f)] private float turnRollFollowResponse = 5f;

    private Vector3 turnFeelOffset;
    private int turnFeelFrame = -1;

    private float CurrentTurnRollResponse => turnRollFollowBank ? turnRollFollowResponse : turnRollResponse;

    // Same sign as the pilot's visual bank: the view rolls together with the character.
    private float EvaluateTurnRollTarget()
    {
        if (turnBankSource == null) return 0f;
        return turnRollFollowBank
            ? turnBankSource.BankAngleDegrees * turnRollBankRatio
            : turnBankSource.NormalizedBank * turnRollDegrees;
    }

    private void ResetTurnFeel()
    {
        turnFeelOffset = Vector3.zero;
        turnFeelFrame = -1;
    }

    // displayOffset is in the view's local frame, before the model scale is applied.
    private Vector3 ApplyTurnFeelOffset(Vector3 displayOffset, bool allowed, bool snap)
    {
        if (snap || !enableTurnFeel)
            ResetTurnFeel();
        if (!enableTurnFeel)
            return displayOffset;

        // Several renders can call UpdateCamera in one frame: advance the filter once.
        if (turnFeelFrame != Time.frameCount)
        {
            turnFeelFrame = Time.frameCount;
            Vector3 wanted = Vector3.zero;
            if (allowed && SampleTurnIntent(out float turn, out float climb))
            {
                // turn > 0 means turning right: orbit the camera to the outside (left),
                // keeping its distance, plus a lateral shift. Climbing lowers the camera.
                Quaternion orbit = Quaternion.AngleAxis(turn * turnSideOrbitDegrees, Vector3.up);
                wanted = orbit * displayOffset - displayOffset;
                wanted += new Vector3(-turn * turnLagSideMeters, -climb * turnLagVerticalMeters, 0f);
            }
            // Exponential ease-out: moves fastest at the start and slows as it arrives.
            turnFeelOffset = Vector3.Lerp(turnFeelOffset, wanted, GetExponentialBlend(turnFeelResponse));
        }
        return displayOffset + turnFeelOffset;
    }

    // For FlightVisualBob: the local pilot's horizontal turn intent, -1..1 (+ = right).
    public bool TryGetPilotTurnIntent(Player player, out float turn)
    {
        turn = 0f;
        if (player == null || player != targetPlayer || !isActiveAndEnabled || !enableMouseAimSteering ||
            IsFreeLooking || IsBoundaryPresentationActive || target == null)
            return false;
        return SampleTurnIntent(out turn, out _);
    }

    // Turn intent, -1..1 each. Mouse-aim flight uses the gap between the aim and the
    // pilot's heading: it jumps on a flick and fades as the pilot catches up.
    private bool SampleTurnIntent(out float turn, out float climb)
    {
        turn = climb = 0f;
        if (target == null) return false;
        if (!enableMouseAimSteering)
        {
            if (turnBankSource == null || turnBankSource.gameObject != targetPlayer?.gameObject)
                turnBankSource = targetPlayer != null ? targetPlayer.GetComponent<FlightVisualBob>() : null;
            turn = turnBankSource != null ? -turnBankSource.NormalizedBank : 0f;
            return turnBankSource != null;
        }
        Vector3 local = Quaternion.Inverse(target.transform.rotation) * (mouseAimRotation * Vector3.forward);
        float full = Mathf.Max(1f, turnFeelFullAimDegrees);
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        float pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
        turn = Mathf.Clamp(yaw / full, -1f, 1f);
        climb = Mathf.Clamp(pitch / full, -1f, 1f);
        return true;
    }
}
