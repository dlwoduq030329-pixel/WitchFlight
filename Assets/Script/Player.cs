using Fusion;
using UnityEngine;
using Unity.Profiling;

public partial class Player : NetworkBehaviour, IAfterRender, IBeforeAllTicks, IAfterAllTicks
{
    private static readonly ProfilerMarker flightMarker = new("WitchFlight.Player.Simulate");
    private static readonly ProfilerMarker combatMarker = new("WitchFlight.Player.AuthoritativeCombat");
    [Header("Automatic cruise experiment")]
    [SerializeField] private bool automaticCruise = true;
    [SerializeField, Min(.05f)] private float glideStopSeconds = 1.5f;
    [SerializeField, Min(.05f)] private float burstBoostSeconds = 1.5f;
    [SerializeField, Min(1f)] private float burstAccelerationMultiplier = 4f;
    [Networked] private float GlideElapsed { get; set; }
    [Networked] private float GlideStartSpeed { get; set; }
    [Networked] private TickTimer BurstBoostTimer { get; set; }
    [Networked] private TickTimer DashWindupTimer { get; set; }
    [Networked] public float DashWindupDuration { get; private set; }
    public bool IsDashWindingUp => networkSpawned && Object != null && Object.IsValid && DashWindupTimer.IsRunning;
    public float DashWindupProgress => IsDashWindingUp
        ? Mathf.Clamp01(1f - (DashWindupTimer.RemainingTime(Runner) ?? 0f) / Mathf.Max(.001f, DashWindupDuration)) : 0f;
    public bool UsesAutomaticCruise => automaticCruise && !IsMatchBot && !IsTestBot;
    public bool IsGliding => UsesAutomaticCruise && GlideElapsed > 0f;
    public float GlideStopSeconds => Mathf.Max(.05f, glideStopSeconds);
    public float BurstBoostSeconds => Mathf.Max(.05f, burstBoostSeconds);
    public float BurstAccelerationMultiplier => burstAccelerationMultiplier;

    private void ProcessCruiseInput(NetworkButtons buttons, bool allowBoost)
    {
        bool braking = buttons.IsSet(PlayerInputButton.Decelerate);
        bool boostHeld = buttons.IsSet(PlayerInputButton.Boost);
        if (!boostHeld) boostNeedsRelease = false;
        if (braking)
        {
            DashWindupTimer = TickTimer.None;
            BurstBoostTimer = TickTimer.None;
            if (GlideElapsed <= 0f) GlideStartSpeed = Mathf.Max(0f, Speed);
            GlideElapsed = Mathf.Min(glideStopSeconds, GlideElapsed + Runner.DeltaTime);
            SpeedStage = 0;
            IsBoosting = false;
            return;
        }
        GlideElapsed = 0f;
        TickDashWindup();
        if (allowBoost && buttons.WasPressed(previousButtons, PlayerInputButton.Boost) &&
            !DashWindupTimer.IsRunning && !TimerIsActive(BurstBoostTimer) && !boostNeedsRelease && !IsBound && !IsHitStunned)
        {
            if (TryConsumeDashCharge()) BeginDashWindup();
        }
        IsBoosting = TimerIsActive(BurstBoostTimer) && !IsBound && !IsHitStunned;
        SpeedStage = IsBoosting ? 3 : 2;
    }

    private void BeginDashWindup()
    {
        DashWindupDuration = Mathf.Max(0f, FlightCombatTable.Default != null ? FlightCombatTable.Default.dashWindupSeconds : .08f);
        if (DashWindupDuration <= 0f) { StartCruiseBoost(); return; }
        DashWindupTimer = TickTimer.CreateFromSeconds(Runner, DashWindupDuration);
    }

    private void TickDashWindup()
    {
        if (!DashWindupTimer.IsRunning) return;
        if (!IsAlive || IsBound || IsHitStunned || IsReturningToMap || CobraActive)
        {
            DashWindupTimer = TickTimer.None;
            return;
        }
        // The simulation owns the release; cameras observe it, never delay gameplay independently.
        if (DashWindupTimer.Expired(Runner)) StartCruiseBoost();
    }

    // Shared by Shift release and booster pickups. Repeated activation refreshes the burst,
    // without multiplying speed bonuses or shortening an existing longer burst.
    private void StartCruiseBoost()
    {
        DashWindupTimer = TickTimer.None;
        float remaining = BurstBoostTimer.RemainingTime(Runner) ?? 0f;
        BurstBoostTimer = TickTimer.CreateFromSeconds(Runner, Mathf.Max(remaining, Mathf.Max(.05f, burstBoostSeconds)));
        GlideElapsed = 0f;
        IsBoosting = !IsBound && !IsHitStunned;
        if (IsBoosting)
        {
            SpeedStage = 3;
            StartDashGuard();
        }
    }

    [Header("Movement")]
    [SerializeField] private float maxSpeed = 60f;
    [Tooltip("Host/Client 모드에서 내 비행을 즉시 예측합니다. 비교 테스트 시에만 꺼 주세요. 모든 빌드에서 동일하게 설정합니다.")]
    [SerializeField] private bool enableMovementPrediction = true;
    [SerializeField, Min(0.01f)] private float mousePitchSensitivity = 2.5f;
    [SerializeField] private float maxPitch = 60f;
    [Tooltip("전진/후진 최고 속도 단계(3/-3)에서 벽에 부딪혔을 때 받는 피해입니다. 낮은 단계에는 강제 정지와 피해가 없습니다.")]
    [SerializeField] private float wallDamage = 20f;
    [SerializeField] private float wallDamageCooldown = 0.5f;
    [SerializeField] private float collisionRadius = 0.22f;
    [Tooltip("좌우 각 반쪽에서 스침을 허용하는 바깥쪽 비율. 0.5면 전체 너비의 양 끝 25%씩 허용하고 가운데 50%는 충돌 영역입니다. 월드 스케일 자동 반영. 0이면 기존 충돌 판정.")]
    [SerializeField, Range(0f, .8f)] private float wallSlideSideRatio = .5f;
    [SerializeField] private float collisionHeight = 1.2f;
    [SerializeField] private float baseAcceleration = 60f;
    [SerializeField] private EquipmentStatTable equipmentStatTable;
    [Header("Network presentation")]
    [Tooltip("PlayerData 정보 UI용 마나 복사 주기입니다. 실제 전투 마나/이동의 틱 주기는 변경하지 않습니다.")]
    [SerializeField, Min(0.05f)] private float infoApSyncInterval = 0.1f;

    [Header("Head look (visual only; flight / lower body unchanged)")]
    [SerializeField] private PlayerHeadLook headLook = new PlayerHeadLook();
    // Two quantized angles reuse the existing aim input, with no per-frame RPC.
    [Networked] private Vector2 HeadLookAngles { get; set; }

    [Header("Lock on")]
    [Tooltip("큰 원(목표 방향)과 작은 원(실제 정면)이 일치했다고 보는 허용 각도입니다. HUD의 정렬 색상에 사용합니다.")]
    [SerializeField, Range(0.1f, 10f)] private float lockAimAlignmentTolerance = 1.5f;
    [Tooltip("이전 IsWithinLockAim 호출과의 호환용 값. 새 마법의 정면 180도 록온 판정에는 사용하지 않습니다.")]
    [SerializeField, Range(0f, 45f)] private float lockAimOffset = 3f;
    [SerializeField, Min(1f)] private float maxLockDistance = 250f;
    [Tooltip("캐릭터 로컬 Y축 기준 록온 높이입니다. 뒤집히거나 기울어져도 몸과 함께 회전합니다.")]
    [SerializeField, Min(0f)] private float lockAimHeight = 0.8f;
    [SerializeField] private LayerMask lockObstructionMask = ~0;

    [Header("Combat")]
    [Tooltip("마법 발사 위치와 록온 완료 VFX의 기준점입니다. ChPrefab에 이미 연결된 MAGICROOT를 사용합니다. 비우면 발사는 LockAimPoint, 부착 VFX는 Player Transform을 사용합니다. 발사 방향은 기존 조준/록온 규칙을 유지합니다.")]
    [SerializeField] private Transform magicCastRoot;
    [Tooltip("실제 체력 회복 후 몸의 Healing 상태 VFX를 표시하는 시간. 회복 마법과 HP 포션에 공통 적용됩니다.")]
    [SerializeField, Min(0.05f)] private float healingFeedbackSeconds = 1.5f;
    [Networked] private TickTimer HealingFeedbackTimer { get; set; }
    [SerializeField] private MagicStatTable magicStatTable;
    [SerializeField] private NetworkPrefabRef magicProjectilePrefab;
    [SerializeField, Min(0.01f)] private float parryWindowSeconds = 0.4f;
    [SerializeField, Min(0f)] private float parryCooldownSeconds = 0.3f;
    [SerializeField, Min(0f)] private float defaultHitStunSeconds = 0.25f;
    [SerializeField, Min(0.01f)] private float knockbackDamping = 30f;
    [SerializeField] private string hitReactionState = "AS_Broom_SitFly_Arm_Hit_React";
    [SerializeField] private string deathAnimationState = "AS_Broom_SitFly_Arm_Knock1_Start";
    [Header("Broom animation (visual only)")]
    [SerializeField] private PlayerBroomAnimation broomAnimation = new PlayerBroomAnimation();
    [SerializeField] private PlayerBladeSwing bladeSwing = new PlayerBladeSwing();

    [Networked] private float Speed { get; set; }
    [Networked] private int SpeedStage { get; set; }
    [Networked] private float acceleration { get; set; }
    [Networked] private float turnSpeed { get; set; }
    [Networked] private float flightMaxSpeed { get; set; }
    [Networked] private PlayerRef LastAttacker { get; set; }
    public MagicType LastDamageMagic { get; private set; }
    [Networked] private HatType Hat { get; set; }
    [Networked] private BroomType Broom { get; set; }
    [Networked] private MagicType Magic1 { get; set; }
    [Networked] private MagicType Magic2 { get; set; }
    [Networked] private PlayerConfig AppearanceConfig { get; set; }
    [Networked] private int LoadoutVersion { get; set; }
    [Networked] private NetworkId LockTargetId { get; set; }
    // Index = MagicType (0=None, 1..13=spells). Duplicate equipped spells share a timer.
    [Networked, Capacity(18)] private NetworkArray<TickTimer> MagicCooldowns => default;
    [Networked] private TickTimer ParryTimer { get; set; }
    [Networked] private TickTimer ParryCooldown { get; set; }
    [Networked] private TickTimer WallDamageTimer { get; set; }
    [Networked] private TickTimer WallContactTimer { get; set; }
    [Networked] private Vector3 LastFlightVelocity { get; set; }
    public Vector3 FlightVisualVelocity => LastFlightVelocity;
    public Vector3 FlightIndicatorDirection => LastFlightVelocity.sqrMagnitude > .01f
        ? LastFlightVelocity.normalized : transform.forward;
    [Networked] public bool IsBoosting { get; private set; }
    [Networked] public bool IsReturningToMap { get; private set; }
    [Networked] public bool DiedFromAltitude { get; private set; }
    [Networked] public TickTimer RespawnTimer { get; private set; }
    [Networked] private TickTimer RespawnAnimationTimer { get; set; }
    [Networked] private TickTimer HitStunTimer { get; set; }
    [Networked] private TickTimer SlowTimer { get; set; }
    [Networked] private TickTimer BindingTimer { get; set; }
    [Networked] public MagicType ChannelMagic { get; private set; }
    [Networked] public Vector3 ChannelEnd { get; private set; }
    [Networked] public NetworkId ChannelTargetId { get; private set; }
    [Networked] private float SlowMultiplier { get; set; }
    [Networked] private Vector3 KnockbackVelocity { get; set; }

    [Networked, OnChangedRender(nameof(NotifyHealthChanged))] public float MaxHp { get; set; }
    [Networked, OnChangedRender(nameof(NotifyHealthChanged))] public float NowHp { get; set; }
    [Networked] public float MaxAp { get; private set; }
    [Networked] public float NowAp { get; private set; }
    [Networked] public float ApRecoveryPerSecond { get; private set; }
    [Networked] public int CurrentMagicSlot { get; private set; }
    [Networked] public int TeamIndex { get; private set; }
    [Networked] public bool IsAlive { get; private set; }
    [Networked] public float LockProgress { get; private set; }
    [Networked] public bool IsFullyLocked { get; private set; }
    [Networked] public float LastReceivedDamage { get; private set; }
    [Networked] public MagicType LastCastMagic { get; private set; }
    [Networked] public int CastSequence { get; private set; }
    [Networked] public int HitSequence { get; private set; }
    // Successful parries have a separate sequence. This counts accepted parry inputs,
    // so even a remote observer which misses the short timer can see the gesture.
    [Networked] public int ParryStartSequence { get; private set; }
    [Networked] public int ParrySequence { get; private set; }
    [Networked] public Vector3 ParryFacingDirection { get; private set; }
    [Networked] public Vector3 ParryHitOffset { get; private set; }
    [Networked] public int DeathSequence { get; private set; }

    [SerializeField] private PlayerEquipment equipment;

    private CharacterController characterController;
    private NetworkTransform portalNetworkTransform;
    private bool hasPendingPortalTeleport;
    private Vector3 pendingPortalPosition;
    private Quaternion pendingPortalRotation;
    private TickTimer portalReentryTimer;
    private readonly Collider[] portalExitOverlaps = new Collider[64];
    [Networked] public int PortalExitSequence { get; private set; }
    [Networked] public Quaternion PortalExitRotation { get; private set; }
    // Replay must start with the SAME path and progress as the server snapshot.
    [Networked] private Vector3 mapReturnStart { get; set; }
    [Networked] private Vector3 mapReturnControl1 { get; set; }
    [Networked] private Vector3 mapReturnControl2 { get; set; }
    [Networked] private Vector3 mapReturnEnd { get; set; }
    [Networked] private Vector3 mapReturnEntryDirection { get; set; }
    [Networked] private Quaternion mapReturnStartRotation { get; set; }
    [Networked] private float mapReturnElapsed { get; set; }
    [Networked] private float mapReturnDuration { get; set; }
    [Networked] private float mapReturnHeight { get; set; }
    [Networked] private float mapReturnSpeed { get; set; }
    [Networked] private int mapReturnSpeedStage { get; set; }
    private CameraFollow localCameraFollow;
    private bool controllerNeedsRenderReset;
    private PlayerAppearance appearance;
    private Animator animator;
    [Header("Aim spell head hits")]
    [SerializeField] private Transform damageHeadBone;
    [SerializeField] private Vector3 damageHeadOffset = Vector3.zero;
    [SerializeField, Min(0.01f)] private float damageHeadRadius = 0.22f;
    [SerializeField, Min(1f)] private float visionHeadMultiplier = 4f;
    [SerializeField, Min(1f)] private float darkHeadMultiplier = 2f;
    [SerializeField, Min(1f)] private float bladeHeadMultiplier = 3f;
    private bool damageHeadResolved;

    // Invoked only for an already confirmed direct hit on the authority. No extra colliders,
    // scene searches per frame, or client-supplied headshot flags.
    public MagicStatEntry ResolveHeadHit(MagicStatEntry stats, Vector3 origin, Vector3 direction,
        float contactDistance, float castRadius)
    {
        float multiplier = stats.magic == MagicType.Vision ? visionHeadMultiplier :
            stats.magic == MagicType.Dark ? darkHeadMultiplier :
            stats.magic == MagicType.Blade ? bladeHeadMultiplier :
            stats.focusedBlade ? Mathf.Max(1f, stats.rainFocusHeadMultiplier) : 1f;
        if (multiplier <= 1f || stats.requiresTarget || direction.sqrMagnitude < .0001f) return stats;
        if (!damageHeadResolved)
        {
            damageHeadResolved = true;
            if (damageHeadBone == null && animator != null && animator.isHuman && animator.avatar != null && animator.avatar.isValid)
                damageHeadBone = animator.GetBoneTransform(HumanBodyBones.Head);
            if (damageHeadBone == null)
                foreach (Transform bone in GetComponentsInChildren<Transform>(true))
                    if (bone.name == "Head" && (damageHeadBone == null || bone.childCount > damageHeadBone.childCount))
                        damageHeadBone = bone;
        }
        if (damageHeadBone == null) return stats;
        Vector3 center = damageHeadBone.TransformPoint(damageHeadOffset);
        float radius = damageHeadRadius * WorldScaleMultiplier;
        // Blade's wide body sweep must not turn a torso hit into a head hit.
        float allowance = Mathf.Min(Mathf.Max(0f, castRadius), .05f * WorldScaleMultiplier);
        Vector3 ray = direction.normalized;
        float distance = Vector3.Dot(center - origin, ray);
        float limit = Mathf.Max(0f, contactDistance) + Mathf.Max(0f, castRadius) + radius * 2f;
        if (distance < 0f || distance > limit) return stats;
        if ((center - (origin + ray * distance)).sqrMagnitude <= (radius + allowance) * (radius + allowance))
            stats.damage *= multiplier;
        return stats;
    }
    private TimeVfxSpeed timeAnimationClock;
    [Networked] private NetworkButtons previousButtons { get; set; }
    private int lastMagicSlot = -1;
    private int renderedLoadoutVersion = -1;
    [Networked] private float currentPitch { get; set; }
    [Networked] private float currentYaw { get; set; }
    [Networked] private float currentAimTurnSpeed { get; set; }
    [Networked] private float currentTurnSpeed { get; set; }
    private float lockOnTurnSpeed = 360f;
    // Selected broom constants are initialized by the host and replicated once;
    // prediction must not use a client's uninitialized/default equipment values.
    [Networked] private float turnAccel { get; set; }
    [Networked] private float returnSpeed { get; set; }
    [Networked] private float stageTransitionSpeed { get; set; }
    [Networked] private float brakeSpeed { get; set; }
    [Networked] private float boostMultiplier { get; set; }
    [Networked] private float boostApCostPerSecond { get; set; }
    [Networked] private bool boostNeedsRelease { get; set; }
    [Networked] private MagicType pendingMagic { get; set; }
    [Networked] private bool instantScopeArmed { get; set; }
    public bool IsInstantScopeAiming => Object != null && Object.IsValid && IsAlive && !IsHitStunned &&
        !IsReturningToMap && !IsParrying && instantScopeArmed && CurrentMagicSlot > 0 && CurrentMagicSlot < 3 &&
        SelectedMagicStats.UsesInstantScope && BladeCharges <= 0 && !IsMagicStormActive;
    private float pendingRaiseRemaining, weaponRaiseHeldSeconds;
    private Vector3 pendingAreaPoint;
    [Networked] private bool channelRaising { get; set; }
    private float channelRaiseRemaining;
    private bool predictedRaisePending;
    private float predictedRaiseRemaining, predictedCastDelay;
    private MagicStatEntry predictedRaiseStats;
    private Player predictedRaiseTarget;
    private MagicProjectile predictedRaiseSummon;
    private int predictedRaiseTick;
    private NetworkId pendingTargetId;
    private TickTimer castTimer;
    private int castInputTick, pendingInputTick;
    private Vector3 castAimDirection, pendingAimDirection;
    private float channelDamageTime;
    private bool channelNeedsRelease;
    public bool IsChanneling => ChannelMagic != MagicType.None;
    public bool IsBound => TimerIsActive(BindingTimer);

    // Read existing replicated timers; the HUD must not start its own duration or
    // send extra RPCs. New status categories need only an enum entry and a query here.
    public bool HasStatusEffect(StatusEffectType status)
    {
        if (Object == null || !Object.IsValid || Runner == null || !Runner.IsRunning || !IsAlive)
            return false;
        return status switch
        {
            StatusEffectType.Binding => TimerIsActive(BindingTimer),
            StatusEffectType.Slow => TimerIsActive(SlowTimer) || TimerIsActive(CurseSlowTimer) || TimerIsActive(StormSlowTimer),
            StatusEffectType.HitStun => TimerIsActive(HitStunTimer),
            StatusEffectType.Burn => HasBurnStatus,
            StatusEffectType.Healing => TimerIsActive(HealingFeedbackTimer),
            StatusEffectType.Wound => TimerIsActive(WoundTimer),
            _ => false
        };
    }

    private CombatPresentation presentation;
    private RaycastHit[] lockHits = new RaycastHit[32];
    private RaycastHit[] instantShotHits = new RaycastHit[32];
    private TickTimer nextInfoApSync;
    private TickTimer nextHitMarkerFeedback;
    private float publishedHp = float.NaN, publishedMaxHp = float.NaN;
    public event System.Action<float, float> HealthChanged;

    // Fusion invokes this only when a received/rendered HP property changes.
    // Both properties may change in one snapshot; publish that pair only once.
    private void NotifyHealthChanged()
    {
        if (publishedHp == NowHp && publishedMaxHp == MaxHp) return;
        publishedHp = NowHp;
        publishedMaxHp = MaxHp;
        HealthChanged?.Invoke(publishedHp, publishedMaxHp);
    }

    private static readonly System.Collections.Generic.HashSet<Player> combatants = new();
    public static ReadOnlySetView<Player> ActiveCombatants => new(combatants);
    private MagicTestBot testBot;
    public bool IsTestBot => testBot != null;

    public static Player LocalPlayer { get; private set; }
    public bool IsPresentationReady => Object != null && Object.IsValid && LoadoutVersion > 0 &&
        renderedLoadoutVersion == LoadoutVersion && TeamIndex > 0 && IsAlive;
    public int CurrentSpeedStage => SpeedStage;
    public float CurrentSpeed => Speed;
    private bool SimulatesMovement => Object.HasStateAuthority ||
        (enableMovementPrediction && Object.HasInputAuthority);
    // Use the exact server-selected broom constant, also on the predicting owner.
    public float ForwardCruiseSpeedRatio => Mathf.Clamp01(Mathf.Max(0f, Speed) /
        Mathf.Max(1f, flightMaxSpeed));

    public float SteeringTurnRate => Mathf.Max(0f, turnSpeed * GetTurnMultiplier());
    public MagicStatEntry SelectedMagicStats => GetMagicStats(GetSelectedMagic());
    private int localMagicInputSlot = -1;
    public int LocalMagicInputSlot => localMagicInputSlot >= 0 && localMagicInputSlot <= 2 ? localMagicInputSlot :
        Object != null && Object.IsValid ? CurrentMagicSlot : 1;
    public MagicStatEntry InputMagicStats => LocalMagicInputSlot == 0 ? BasicAttackSettings.Stats : GetMagicStats(GetMagicInSlot(LocalMagicInputSlot));
    public bool MagicInputHeld => ControlSettings.Held(ControlAction.MagicUse);
    public void SetLocalMagicInputSlot(int slot)
    {
        if (localMagicInputSlot == slot) return;
        localMagicInputSlot = slot;
        ResetLocalAreaAim();
        previewNeedsRelease = false;
    }
    public MagicStatTable MagicTable => magicStatTable;
    public float SelectedMagicApCost => CurrentMagicSlot == 3
        ? (magicStatTable != null ? magicStatTable.parryApCost : 16f) : SelectedMagicStats.apCost;
    // Channels show one second of actual consumption; health costs are not MP costs.
    public float GetMagicManaCostPercent(int slot)
    {
        MagicType magic = GetMagicInSlot(slot);
        if (magic == MagicType.None || MaxAp <= 0f) return 0f;
        MagicStatEntry stats = GetPerkMagicStats(magic, slot);
        float cost = stats.IsChanneled ? stats.ChannelManaPerSecond(MaxAp) : stats.apCost;
        return Mathf.Max(0f, cost) / MaxAp * 100f;
    }
    public float GetMagicHealthCost(int slot)
    {
        MagicType magic = GetMagicInSlot(slot);
        return magic == MagicType.None ? 0f : Mathf.Max(0f, VisionHealthCost(GetPerkMagicStats(magic, slot)));
    }
    public bool IsParrying => TimerIsActive(ParryTimer);
    // Presentation reads the simulation deadline, never starts its own 0.4s timer.
    public float ParryRemainingSeconds => Object != null && Object.IsValid && Runner != null && IsParrying
        ? Mathf.Max(0f, ParryTimer.RemainingTime(Runner) ?? 0f) : 0f;
    // Read-only HUD eligibility; actual input and damage still run on StateAuthority.
    public float ParryWindowSeconds => Mathf.Max(0f,
        magicStatTable != null ? magicStatTable.parryWindowSeconds : parryWindowSeconds);
    public bool CanStartParryNow => Object != null && Object.IsValid && IsAlive && !IsReturningToMap &&
        BattleManager.Instance != null && BattleManager.Instance.IsGameplayActive &&
        !IsHitStunned && !TimerIsActive(ParryCooldown) &&
        NowAp >= Mathf.Max(0f, magicStatTable != null ? magicStatTable.parryApCost : 16f);
    public Vector3 ParryHintVelocity => (IsBound || IsHitStunned || IsTestBot ? Vector3.zero : transform.forward * Speed) + KnockbackVelocity;
    public float ParryHintRadius => characterController != null
        ? characterController.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z))
        : collisionRadius;
    public bool IsHitStunned => TimerIsActive(HitStunTimer);
    public bool IsStealthed => false; // Compatibility for external presentation components.
    // Smoke is presentation-only concealment, NOT stealth / untargetability.
    public bool IsHiddenBySmokeFor(Player observer) => Object != null && Object.IsValid &&
        observer != null && observer.Object != null &&
        observer.Object.IsValid && observer.Runner == Runner && observer != this &&
        TeamIndex > 0 && observer.TeamIndex > 0 && TeamIndex != observer.TeamIndex && CombatSmoke.Contains(Runner, LockAimPoint);
    public bool HasActiveMine => Object != null && MagicProjectile.HasMineOwnedBy(ParticipantRef, Runner);
    public float MaxLockDistance => maxLockDistance;
    // Keep the shared aiming point attached to the body during inverted flight.
    public Vector3 LockAimPoint => transform.TransformPoint(Vector3.up * lockAimHeight);
    [Header("Character size experiment (restore checkpoint: CharacterScaleBackup_20261105)")]
    [SerializeField, Min(.1f)] private float worldCharacterScale = 2f;
    private Vector3 authoredCharacterScale;
    public float WorldScaleMultiplier { get; private set; } = 1f;
    private bool networkSpawned;
    public bool IsVisualBoostActive => networkSpawned && Object != null && Object.IsValid && IsBoosting;
    public float TimeFieldSpeed => networkSpawned && Object != null && Object.IsValid
        ? MagicProjectile.TimeMovementMultiplier(Runner, transform.position, TeamIndex) : 1f;
    public Vector3 MagicCastPosition => magicCastRoot != null ? magicCastRoot.position : LockAimPoint;
    // Reuse the authored MAGICROOT reference for attached presentation; no second Inspector binding.
    public Transform MagicCastAnchor => magicCastRoot != null ? magicCastRoot : transform;

    public bool IsAimAligned(Vector3 desiredDirection)
    {
        return IsFiniteDirection(desiredDirection) && desiredDirection.sqrMagnitude > 0.0001f &&
            Vector3.Angle(transform.forward, desiredDirection) <= Mathf.Clamp(lockAimAlignmentTolerance, 0.1f, 10f);
    }

    public bool IsWithinLockAim(Vector3 desiredDirection)
    {
        float allowedAngle = Mathf.Clamp(lockAimAlignmentTolerance, 0.1f, 10f) + Mathf.Clamp(lockAimOffset, 0f, 45f);
        return IsFiniteDirection(desiredDirection) && desiredDirection.sqrMagnitude > 0.0001f &&
            Vector3.Angle(transform.forward, desiredDirection) <= allowedAngle;
    }

    private void Awake()
    {
        authoredCharacterScale = transform.localScale;
        testBot = GetComponent<MagicTestBot>();
        characterController = GetComponent<CharacterController>();
        if (characterController == null)
        {
            characterController = gameObject.AddComponent<CharacterController>();
            characterController.radius = collisionRadius;
            characterController.height = collisionHeight;
            characterController.center = new Vector3(0f, collisionHeight * 0.5f, 0f);
            characterController.stepOffset = 0.3f;
            characterController.skinWidth = 0.08f;
        }

        equipment ??= GetComponent<PlayerEquipment>();
        appearance = GetComponent<PlayerAppearance>();
        animator = GetComponent<Animator>();
        presentation = GetComponent<CombatPresentation>();
    }

    public void InitPlayer(PlayerData data, bool isRespawn = false)
    {
        using var workTimer = new RespawnWorkTimer("Player.InitPlayer", this);
        manaBuffContacts.Clear();
        if (!Object.HasStateAuthority || data == null)
            return;

        ManaBuffActive = false;
        DeathMatchMigrationIdentity = data.DeathMatchIdentity;
        MatchBotSlot = data.MatchBotSlot;
        botRole = data.BotRole;
        botTeamOrder = data.BotTeamOrder;
        HatStatEntry hatStats = GetHatStats(data.hat);
        BroomStatEntry broomStats = GetBroomStats(data.broom);

        MaxAp = Mathf.Max(1f, hatStats.maxAp);
        NowAp = MaxAp;
        ApRecoveryPerSecond = Mathf.Max(0f, hatStats.apRecoveryPerSecond);

        MaxHp = Mathf.Max(1f, broomStats.maxHp);
        NowHp = MaxHp;
        flightMaxSpeed = Mathf.Max(1f, broomStats.maxSpeed);
        turnSpeed = Mathf.Max(0f, broomStats.turnSpeed);
        lockOnTurnSpeed = Mathf.Max(0f, broomStats.lockOnTurnSpeed);
        turnAccel = Mathf.Max(0.01f, broomStats.turnAcceleration);
        returnSpeed = Mathf.Max(0.01f, broomStats.turnReturnSpeed);
        stageTransitionSpeed = Mathf.Max(0.01f, broomStats.speedStageTransitionSpeed);
        brakeSpeed = Mathf.Max(0.01f, broomStats.brakeSpeed);
        boostMultiplier = Mathf.Max(1f, broomStats.boostMultiplier);
        boostApCostPerSecond = Mathf.Max(0f, broomStats.boostApCostPerSecond);

        acceleration = Mathf.Max(0f, baseAcceleration);
        CurrentMagicSlot = 0;
        TeamIndex = RaceCourse.Instance != null ? data.RaceCompetitorTeam : data.teamIndex;
        IsAlive = true;
        Speed = 0f;
        SpeedStage = UsesAutomaticCruise ? 2 : 0;
        GlideElapsed = 0f;
        DashWindupTimer = TickTimer.None;
        BurstBoostTimer = TickTimer.None;
        ResetItemBoost();
        ResetDashCharges(broomStats.DashChargeCapacity);
        LastReceivedDamage = 0f;
        LastCastMagic = MagicType.None;
        LockTargetId = default;
        LockProgress = 0f;
        IsFullyLocked = false;
        for (int i = 0; i < MagicCooldowns.Length; i++) MagicCooldowns.Set(i, TickTimer.None);
        ParryTimer = TickTimer.None;
        ParryCooldown = TickTimer.None;
        WallDamageTimer = TickTimer.None;
        WallContactTimer = TickTimer.None;
        LastFlightVelocity = Vector3.zero;
        SubmergedSeconds = 0f;
        RamCooldown = CobraTimer = CobraCooldown = TickTimer.None;
        CobraActive = false;
        IsBoosting = false;
        boostNeedsRelease = false;
        IsReturningToMap = false;
        DiedFromAltitude = false;
        RespawnTimer = TickTimer.None;
        SpawnProtectionPending = true;
        SpawnProtectionTimer = TickTimer.None;
        RespawnAnimationTimer = isRespawn
            ? TickTimer.CreateFromSeconds(Runner, broomAnimation.RecoverySeconds) : TickTimer.None;
        nextHitMarkerFeedback = TickTimer.None;
        HitStunTimer = TickTimer.None;
        SlowTimer = TickTimer.None;
        StormSlowTimer = TickTimer.None;
        StormSlowAmount = 0f;
        BindingTimer = TickTimer.None;
        HealingFeedbackTimer = TickTimer.None;
        ResetBladeState();
        ResetBasicAttack();
        CancelBladeRain();
        ResetMeowFestival();
        ResetVisionEffects();
        timeFieldHealing = timeFieldHealElapsed = 0f;
        StopMagicStorm();
        ChannelMagic = MagicType.None;
        ChannelTargetId = default;
        channelDamageTime = 0f;
        channelNeedsRelease = false;
        SlowMultiplier = 1f;
        KnockbackVelocity = default;
        currentPitch = NormalizePitch(transform.eulerAngles.x);
        currentYaw = transform.eulerAngles.y;
        currentAimTurnSpeed = 0f;
        currentTurnSpeed = 0f;
        previousButtons = default;
        HeadLookAngles = Vector2.zero;
        if (!IsAlive || IsReturningToMap || BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive)
        { DashWindupTimer = TickTimer.None; BurstBoostTimer = TickTimer.None; GlideElapsed = 0f; }
        pendingMagic = MagicType.None;
        castTimer = TickTimer.None;

        Hat = data.hat;
        Broom = data.broom;
        Magic1 = data.magic1;
        Magic2 = data.magic2;
        AppearanceConfig = data.GetPlayerConfig().Sanitized();
        LoadoutVersion++;

        InitializePerkVitals(data);
        SyncHealthToPlayerData();
        SyncApToPlayerData();
    }

    private HatStatEntry GetHatStats(HatType selectedHat)
    {
        if (equipmentStatTable != null)
            return equipmentStatTable.GetHatStats(selectedHat);

        Debug.LogError("ChPrefab has no EquipmentStatTable. Using fallback hat stats.", this);
        return new HatStatEntry
        {
            hat = HatType.None,
            maxAp = 100f,
            apRecoveryPerSecond = 5f
        };
    }

    private BroomStatEntry GetBroomStats(BroomType selectedBroom)
    {
        if (equipmentStatTable != null)
            return equipmentStatTable.GetBroomStats(selectedBroom);

        Debug.LogError("ChPrefab has no EquipmentStatTable. Using fallback broom stats.", this);
        return new BroomStatEntry
        {
            broom = BroomType.None,
            maxHp = 200f,
            maxSpeed = Mathf.Max(1f, maxSpeed),
            turnSpeed = 180f,
            turnAcceleration = 18f,
            turnReturnSpeed = 30f,
            lockOnTurnSpeed = 360f,
            speedStageTransitionSpeed = 60f,
            brakeSpeed = 80f,
            boostMultiplier = 1.35f,
            boostApCostPerSecond = 40f
        };
    }

    private MagicStatEntry GetMagicStats(MagicType magic)
    {
        if (magic == MagicType.BasicAttack) return BasicAttackSettings.Stats;
        int slot = GetMagicInSlot(CurrentMagicSlot) == magic ? CurrentMagicSlot : Magic1 == magic ? 1 : Magic2 == magic ? 2 : 0;
        return GetPerkMagicStats(magic, slot);
    }

    private MagicStatEntry GetPerkMagicStats(MagicType magic, int slot)
    {
        if (magicStatTable == null) magicStatTable = Resources.Load<MagicStatTable>("MagicStatTable");
        MagicStatEntry raw = magicStatTable != null ? magicStatTable.GetStats(magic) : MagicStatTable.DefaultEntry(magic);
        return ApplyPerkStats(raw, slot);
    }

    private bool diagnosticFirstRender;
    private bool diagnosticDeath;
    public override void Spawned()
    {
        instantScopeArmed = false;
        weaponRaiseHeldSeconds = 0f;
        if (Object.HasStateAuthority) VisionOpenBooks = 0;
        if (GetComponent<VisionBookOrbit>() == null) gameObject.AddComponent<VisionBookOrbit>();
        if (GetComponent<ConstraintRestPin>() == null) gameObject.AddComponent<ConstraintRestPin>();
        if (GetComponent<SoftBoneVisibilityGate>() == null) gameObject.AddComponent<SoftBoneVisibilityGate>();
        renderedLoadoutVersion = lastMagicSlot = localMagicInputSlot = -1;
        localCameraFollow = null;
        predictedRaisePending = false; predictedRaiseTarget = null; predictedRaiseSummon = null;
        pendingMagic = MagicType.None; pendingTargetId = default; castTimer = TickTimer.None;
        channelNeedsRelease = false; channelDamageTime = channelRaiseRemaining = 0f;
        perkOwner = null; perkBurns.Clear(); iceMarks.Clear(); nextInfoApSync = TickTimer.None;
        botDecisionTime = botAttackTime = botHeldTime = botAimRefresh = 0f;
        botHolding = botReleaseFrame = botRecovering = botAimMiss = false;
        botTarget = botAimTarget = botCarrier = botCastAlly = botFormationTarget = null;
        botHealthPickup = null; botDenyHealthPickup = null; botBasicAttackTime = 0f; botNextMagicSlot = 1;
        botParryHandled.Clear(); botParryExpired.Clear();
        botParryRound = botMobilityRound = -1;
        botParryProbabilityOffset = 0f;
        botTacticalRoster.Clear(); botPortals.Clear(); botPortalEntries.Clear(); botPortalExits.Clear();
        botEvasionRemaining = botEvasionDelay = botEvasionRetry = botEvasionScan = 0f;
        botEvasionThreat = null; botAvoiding = botProgressSampled = false;
        botPortal = null; botPortalRefresh = botRouteRefresh = botRouteRemaining = botStuckTime = 0f;
        diagnosticFirstRender = false; diagnosticDeath = false;
        RespawnWorkTimer.Mark("Player.Spawned.begin", this);
        RespawnWorkTimer.WatchFrames();
        using var workTimer = new RespawnWorkTimer("Player.Spawned", this);
        manaBuffLayer = LayerMask.NameToLayer("ManaBuff");
        manaBuffContacts.Clear();
        // Absolute assignment: pooled respawns and host migration must never multiply twice.
        WorldScaleMultiplier = Mathf.Max(.1f, worldCharacterScale);
        transform.localScale = authoredCharacterScale * WorldScaleMultiplier;
        networkSpawned = true;
        broomAnimation.Reset();
        combatants.Add(this);
        if (testBot != null && Object.HasStateAuthority) InitializeTestBot();
        if (presentation == null) presentation = gameObject.AddComponent<CombatPresentation>();
        // Predicted input owners use Fusion's local timeline; remote characters
        // interpolate server snapshots. The fallback remains available for A/B tests.
        Object.ForceRemoteRenderTimeframe = !SimulatesMovement;
        publishedHp = publishedMaxHp = float.NaN;
        NotifyHealthChanged(); // OnChangedRender does not initialize the spawn snapshot.
        if (GetComponent<hpfollow>() == null) gameObject.AddComponent<hpfollow>();
        if (GetComponent<CatBattleCompanion>() == null) gameObject.AddComponent<CatBattleCompanion>();
        // Network characters must never follow this client's global lobby settings.
        appearance ??= GetComponent<PlayerAppearance>();
        appearance?.UnbindFromDataConfig();
        if (characterController != null)
        {
            characterController.enabled = false;
            characterController.enabled = true;
        }

        if (!Object.HasInputAuthority)
            return;

        LocalPlayer = this;
        if (GetComponent<DrowningWarning>() == null) gameObject.AddComponent<DrowningWarning>();

        bool releaseCursor = BattleManager.Instance == null ||
            !BattleManager.Instance.IsGameplayActive || CombatPresentation.MenuOpen || BattlePerkUI.TabCapturesMouse;
        Cursor.lockState = releaseCursor ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = releaseCursor;

        CameraManager cameraManager = CameraManager.Instance;
        if (cameraManager == null)
            cameraManager = FindFirstObjectByType<CameraManager>();

        if (cameraManager != null)
        {
            localCameraFollow = cameraManager.GetComponent<CameraFollow>();
            cameraManager.SetTarget(gameObject);
        }
        else
            Debug.LogError("Battle scene has no CameraManager.");
    }

    public override void FixedUpdateNetwork()
    {
        if (!SimulatesMovement || LoadoutVersion <= 0 ||
            (NetworkGameManager.Instance != null && NetworkGameManager.Instance.IsDeathMatch && Object.InputAuthority == PlayerRef.None))
            return;
        EnforceMapFloor();
        int castSequenceBeforeTick = CastSequence;
        try { SimulateMovementTick(); }
        finally
        {
            UpdateSkillCompletion(castSequenceBeforeTick);
            EnforceMapFloor();
            if (RaceCourse.Instance != null && Object.HasStateAuthority)
                RaceCourse.Instance.TickHost(this, RaceData);
        }
    }

    private void EnforceMapFloor()
    {
        BattleManager battle = BattleManager.Instance;
        if (battle == null || !battle.IsGameplayActive || !IsAlive || battle.MapBoundary == null) return;
        Vector3 position = transform.position;
        Vector3 constrained = IsMatchBot || (CatTutorialDirector.TrainingSessionActive && !IsTestBot)
            ? battle.MapBoundary.ClampBotPosition(position) : battle.MapBoundary.ClampToLowerLimit(position);
        if ((constrained - position).sqrMagnitude < .000001f) return;

        // Enforce on host and predicted owner, including portal/bot/return paths.
        // Only height changes: no U-turn, speed-stage reset or collision damage.
        bool controllerWasEnabled = characterController != null && characterController.enabled;
        if (controllerWasEnabled) characterController.enabled = false;
        transform.position = constrained;
        if (controllerWasEnabled) characterController.enabled = true;
        if (KnockbackVelocity.y < 0f)
            KnockbackVelocity = new Vector3(KnockbackVelocity.x, 0f, KnockbackVelocity.z);
    }

    private Vector3 ConstrainMapMovement(Vector3 movement)
    {
        MapBoundaryTable table = BattleManager.Instance != null ? BattleManager.Instance.MapBoundary : null;
        if (table == null) return movement;
        return IsMatchBot ? table.ClampBotPosition(transform.position + movement) - transform.position :
            table.ConstrainMovement(transform.position, movement);
    }

    private void SimulateMovementTick()
    {
        using var simulationSample = flightMarker.Auto();

        HeadLookAngles = Vector2.zero;

        // Also invalidate a charged lock on ticks with no input, before mana regeneration.
        if (!CanAcquireMagicTarget()) ClearLockTargetInternal();

        if (Object.HasStateAuthority && (BattleManager.Instance == null ||
            !BattleManager.Instance.IsGameplayActive || !IsAlive || IsReturningToMap || IsHitStunned))
        { StopChannel(); StopMagicStorm(); CancelBladeRain(); ClearBladeAbility(); }

        if (!IsAlive || IsReturningToMap || IsBound || IsHitStunned || CobraActive ||
            BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive || RaceFinished)
            DashWindupTimer = TickTimer.None;

        // Recompute boost state from the replicated timer each simulation tick.
        IsBoosting = false;

        if (BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive || RaceFinished)
        {
            // Countdown itself protects the starting players. Do not carry an extra
            // respawn protection timer into gameplay; real mid-round respawns still get it.
            if (Object.HasStateAuthority && IsCountdownProtected)
            {
                SpawnProtectionPending = false;
                SpawnProtectionTimer = TickTimer.None;
            }
            CobraActive = false;
            if (Object.HasStateAuthority) ResetItemBoost();
            areaAimArmed = false;
            IsReturningToMap = false;
            hasPendingPortalTeleport = false;
            if (Object.HasStateAuthority) SubmergedSeconds = 0f;
            bool coasting = BattleManager.Instance != null && BattleManager.Instance.Phase == BattleStartPhase.RoundResult && IsAlive;
            if (coasting) TickRoundEndCoast();
            else Speed = 0f;
            SpeedStage = 0;
            currentTurnSpeed = 0f;
            previousButtons = default;
            nextContractSummon = TickTimer.None;
            pendingMagic = MagicType.None;
            pendingTargetId = default;
            castTimer = TickTimer.None;
            if (!coasting) KnockbackVelocity = Vector3.zero;
            ClearLockTargetInternal();
            return;
        }
        if (!IsAlive)
        {
            nextContractSummon = TickTimer.None;
            if (Object.HasStateAuthority) SubmergedSeconds = 0f;
            areaAimArmed = false;
            IsReturningToMap = false;
            hasPendingPortalTeleport = false;
            return;
        }

        ResetControllerAfterRender();
        TickContractSummon();
        TickManaBuffArea();
        TickDashRecharge();
        TickBasicAttackRecharge();
        if (Object.HasStateAuthority && SpawnProtectionPending)
        {
            SpawnProtectionPending = false;
            float seconds = FlightCombatTable.Default != null ? FlightCombatTable.Default.spawnProtectionSeconds : 2.5f;
            SpawnProtectionTimer = seconds > 0f ? TickTimer.CreateFromSeconds(Runner, seconds) : TickTimer.None;
        }
        TickBladeAbility();
        TickPerkEffects();
        TickMeowFestival();
        TickVisionEffects();
        TickTimeFieldHealing();
        TickMagicStorm();
        TickBladeRainVolley();
        if (CatTutorialDirector.TrainingSessionActive && !CatTutorialDirector.ManaRecoveryPracticeActive && !IsTestBot && Object.HasStateAuthority)
            RestoreAp(MaxAp);
        if (!IsAlive) return;
        if (TickDrowning()) return;
        if (testBot != null)
        {
            if (Object.HasStateAuthority) testBot.Simulate(this);
            return;
        }
        if (CheckAltitudeLimit())
            return;
        if (Object.HasStateAuthority && hasPendingPortalTeleport)
        {
            ApplyPortalTeleport();
            CheckAltitudeLimit();
            return;
        }
        if (UpdateMapBoundaryReturn())
        {
            DashWindupTimer = TickTimer.None;
            CobraActive = false;
            CobraTimer = TickTimer.None;
            areaAimArmed = false;
            if (CheckAltitudeLimit())
                return;
            // Consume edge inputs without executing them when control resumes.
            previousButtons = GetInput(out NetworkInputData ignoredInput) ? ignoredInput.buttons : default;
            RegenerateAp();
            return;
        }
        if (CobraActive)
        {
            previousButtons = GetInput(out NetworkInputData cobraInput) ? cobraInput.buttons : default;
            TickCobra();
            CheckAltitudeLimit();
            RegenerateAp();
            return;
        }
        BattleUpdraft.TickPlayer(this);
        if (!ReadCombatInput(out NetworkInputData data))
        {
            if (Object.HasStateAuthority) StopChannel();
            ContinueWithoutActions();
            if (CheckAltitudeLimit())
                return;
            RegenerateAp();
            return;
        }

        // Read suppression BEFORE executing a delayed cast: opening Space must not release/fire it.
        if (data.suppressCombat || data.suppressActions) CancelCombatForPerks();
        else if (Object.HasStateAuthority) UpdatePendingCast();
        ProcessInput(data);
        if (!data.suppressActions && !IsReturningToMap && !IsHitStunned)
            HeadLookAngles = headLook.GetAngles(transform, data.aimDirection);
        if (CheckAltitudeLimit())
            return;
        if (!IsBoosting || HasManaBuff)
            RegenerateAp();
    }

    private bool CheckAltitudeLimit()
    {
        if (!Object.HasStateAuthority) return false;
        if (CatTutorialDirector.TrainingSessionActive && !IsTestBot) return false;
        // Scripted return arcs, updrafts and portal arrivals must obey the bot box too.
        if (IsMatchBot) EnforceMapFloor();
        MapBoundaryTable table = BattleManager.Instance != null ? BattleManager.Instance.MapBoundary : null;
        if (!IsAlive || table == null || !table.ExceedsAltitudeLimit(transform.position.y))
            return false;

        // Environmental death: no parry and no stale attacker kill credit.
        // Reuse health replication, flag drop and the existing respawn sequence.
        DiedFromAltitude = true;
        hasPendingPortalTeleport = false;
        TakeDamage(Mathf.Max(1f, NowHp), PlayerRef.None, MagicType.None, false, 0f, 0f);
        return true;
    }

    private bool UpdateMapBoundaryReturn()
    {
        if (!IsReturningToMap)
        {
            MapBoundaryTable table = BattleManager.Instance.MapBoundary;
            if (table == null || !table.boundaryEnabled || !table.HasValidBounds || table.Contains(transform.position))
                return false;

            Vector3 travel = transform.forward * (Speed < -0.01f ? -1f : 1f);
            travel.y = 0f;
            if (travel.sqrMagnitude < 0.0001f)
                travel = Quaternion.Euler(0f, transform.eulerAngles.y, 0f) * Vector3.forward;
            mapReturnEntryDirection = travel.normalized;
            mapReturnStart = transform.position;
            mapReturnStartRotation = transform.rotation;
            table.CreateReturnPath(mapReturnStart, mapReturnEntryDirection,
                out Vector3 control1, out Vector3 control2, out Vector3 end);
            mapReturnControl1 = control1;
            mapReturnControl2 = control2;
            mapReturnEnd = end;
            mapReturnElapsed = 0f;
            mapReturnDuration = Mathf.Max(0.25f, table.returnDuration);
            mapReturnHeight = Mathf.Max(0f, table.climbHeight);
            mapReturnSpeedStage = Mathf.Clamp(Mathf.Abs(SpeedStage), 1, 3);
            mapReturnSpeed = Mathf.Max(Mathf.Abs(Speed), flightMaxSpeed * mapReturnSpeedStage / 3f);
            IsReturningToMap = true;
            pendingMagic = MagicType.None;
            castTimer = TickTimer.None;
            KnockbackVelocity = Vector3.zero;
            currentTurnSpeed = 0f;
            ClearLockTargetInternal();
        }

        mapReturnElapsed += Runner.DeltaTime;
        float t = Mathf.Clamp01(mapReturnElapsed / mapReturnDuration);
        MapBoundaryTable.EvaluateReturnPath(mapReturnStart, mapReturnControl1, mapReturnControl2,
            mapReturnEnd, mapReturnHeight, t, out Vector3 position, out Vector3 tangent);
        Quaternion rotation = tangent.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(tangent.normalized, Vector3.up) : transform.rotation;
        rotation = Quaternion.Slerp(mapReturnStartRotation, rotation, Mathf.Clamp01(t * 5f));
        if (t >= 1f)
        {
            position = mapReturnEnd;
            rotation = Quaternion.LookRotation(-mapReturnEntryDirection, Vector3.up);
        }

        // Scripted flight ignores blocking scenery; keep the actual network root moving.
        // Never call Teleport every tick: other clients should see a continuous U-turn.
        bool controllerWasEnabled = characterController != null && characterController.enabled;
        if (controllerWasEnabled) characterController.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        if (controllerWasEnabled) characterController.enabled = true;
        controllerNeedsRenderReset = false;

        if (t >= 1f)
        {
            currentPitch = 0f;
            currentYaw = rotation.eulerAngles.y;
            currentAimTurnSpeed = 0f;
            currentTurnSpeed = 0f;
            KnockbackVelocity = Vector3.zero;
            SpeedStage = mapReturnSpeedStage;
            Speed = mapReturnSpeed;
            IsReturningToMap = false;
        }
        return true;
    }

    // Physics callbacks may run outside Fusion ticks; only queue the request here.
    public bool TryQueuePortalTeleport(Vector3 destination, float reentryDelay)
    {
        return TryQueuePortalTeleport(destination, transform.rotation, reentryDelay);
    }

    public bool TryQueuePortalTeleport(Vector3 destination, Quaternion exitRotation, float reentryDelay)
    {
        if (Object == null || !Object.IsValid || !Object.HasStateAuthority ||
            Runner == null || !Runner.IsRunning || !IsAlive || IsReturningToMap ||
            BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive ||
            hasPendingPortalTeleport || !portalReentryTimer.ExpiredOrNotRunning(Runner))
            return false;

        if (portalNetworkTransform == null)
            portalNetworkTransform = GetComponent<NetworkTransform>();
        if (portalNetworkTransform == null)
        {
            Debug.LogWarning("Portal requires NetworkTransform on the Player root.", this);
            return false;
        }

        if (!CanOccupyPortalExit(destination, exitRotation))
        {
            Debug.LogWarning("Portal: exit overlaps a solid obstacle. Adjust Destination, Exit Direction or Exit Forward Offset. Teleport cancelled to prevent getting stuck.", this);
            return false;
        }

        pendingPortalPosition = destination;
        pendingPortalRotation = exitRotation;
        hasPendingPortalTeleport = true;
        portalReentryTimer = TickTimer.CreateFromSeconds(Runner, Mathf.Max(0.1f, reentryDelay));
        return true;
    }

    private void ApplyPortalTeleport()
    {
        hasPendingPortalTeleport = false;
        // A moving obstacle may have entered the exit since the trigger callback.
        if (!CanOccupyPortalExit(pendingPortalPosition, pendingPortalRotation)) return;
        bool controllerWasEnabled = characterController != null && characterController.enabled;
        if (controllerWasEnabled)
            characterController.enabled = false;
        try
        {
            PortalEntryPosition = transform.position;
            CobraActive = false;
            // Replicate a teleport, not an interpolated flight across the map.
            // Preserve speed magnitude, HP/equipment and authority, but leave FORWARD
            // even if the pilot entered in reverse. No leftover impulse into the wall.
            portalNetworkTransform.Teleport(pendingPortalPosition, pendingPortalRotation);
            currentPitch = NormalizePitch(pendingPortalRotation.eulerAngles.x);
            currentYaw = pendingPortalRotation.eulerAngles.y;
            currentAimTurnSpeed = 0f;
            currentTurnSpeed = 0f;
            KnockbackVelocity = Vector3.zero;
            SpeedStage = Mathf.Abs(SpeedStage);
            Speed = Mathf.Abs(Speed);
            PortalExitRotation = pendingPortalRotation;
            PortalExitSequence++;
        }
        finally
        {
            if (controllerWasEnabled)
                characterController.enabled = true;
        }
        controllerNeedsRenderReset = false;
    }

    private bool CanOccupyPortalExit(Vector3 position, Quaternion rotation)
    {
        BattleFlag.GetCapsule(this, out Vector3 center, out Vector3 halfAxis, out float radius);
        Quaternion delta = rotation * Quaternion.Inverse(transform.rotation);
        center = position + delta * (center - transform.position);
        halfAxis = delta * halfAxis;
        // Use this runner's physics scene, not another peer's colliders in multi-peer mode.
        int count = Runner.GetPhysicsScene().OverlapCapsule(center - halfAxis, center + halfAxis,
            radius + 0.05f, portalExitOverlaps, ~0, QueryTriggerInteraction.Ignore);
        if (count >= portalExitOverlaps.Length) return false; // Fail safely on buffer overflow.
        for (int i = 0; i < count; i++)
        {
            Collider hit = portalExitOverlaps[i];
            if (hit == null || hit.transform.IsChildOf(transform) ||
                hit.GetComponentInParent<Player>() != null || hit.GetComponentInParent<MagicProjectile>() != null ||
                Physics.GetIgnoreLayerCollision(gameObject.layer, hit.gameObject.layer) ||
                (characterController != null && Physics.GetIgnoreCollision(characterController, hit)))
                continue;
            return false;
        }
        return true;
    }

    private void ResetControllerAfterRender()
    {
        if (!controllerNeedsRenderReset)
            return;
        controllerNeedsRenderReset = false;
        if (characterController == null || !characterController.enabled)
            return;

        // NetworkTransform.BeforeAllTicks has already restored the simulation pose.
        // Reset the controller's cached render-space pose before the first Move call,
        // just as Fusion's NetworkCharacterController does when restoring its state.
        // Do this once per simulation batch, not once per catch-up simulation tick.
        Vector3 simulationPosition = transform.position;
        Quaternion simulationRotation = transform.rotation;
        characterController.enabled = false;
        transform.SetPositionAndRotation(simulationPosition, simulationRotation);
        characterController.enabled = true;
    }

    void IBeforeAllTicks.BeforeAllTicks(bool resimulation, int tickCount)
    {
        // A single frame may contain a rollback batch AND a forward batch. Reset
        // the CC cache at the first movement tick of EACH batch, after Fusion's
        // NetworkTransform has restored the correct simulation pose.
        if (tickCount > 0) controllerNeedsRenderReset = true;
    }

    void IAfterAllTicks.AfterAllTicks(bool resimulation, int tickCount)
    {
        // Coalesce informational UI state after simulation, never during owner replay.
        // Also flush a final partial value when regeneration is zero or play is paused.
        if (Object.HasStateAuthority && LoadoutVersion > 0 && tickCount > 0)
            SyncApToPlayerData();
    }

    void IAfterRender.AfterRender()
    {
        controllerNeedsRenderReset = true;
        if (Object != null && Object.IsValid && Object.HasInputAuthority && localCameraFollow != null)
            localCameraFollow.FollowRenderedPlayer(this);
    }

    private void ProcessInput(NetworkInputData data)
    {
        NetworkButtons buttons = data.buttons;

        if (data.suppressActions)
        {
            instantScopeArmed = false;
            weaponRaiseHeldSeconds = 0f;
            areaAimArmed = false;
            if (Object.HasStateAuthority) StopChannel();
            ClearLockTargetInternal();
            pendingMagic = MagicType.None;
            previousButtons = default;
            ContinueWithoutActions();
            return;
        }

        if (!IsAlive)
        {
            instantScopeArmed = false;
            previousButtons = buttons;
            return;
        }

        if (!UsesAutomaticCruise && buttons.WasPressed(previousButtons, PlayerInputButton.Accelerate))
            SpeedStage = Mathf.Min(SpeedStage + 1, 3);

        if (!UsesAutomaticCruise && buttons.WasPressed(previousButtons, PlayerInputButton.Decelerate))
        {
            SpeedStage = Mathf.Max(SpeedStage - 1, -3);
        }

        SelectInputMagicSlot(data);
        if (data.suppressCombat || IsHitStunned || IsParrying) instantScopeArmed = false;
        if (CurrentMagicSlot == 0 || CurrentMagicSlot == 3 || !SelectedMagicStats.UsesInstantScope || BladeCharges > 0 || IsMagicStormActive)
            instantScopeArmed = false;
        if (buttons.IsSet(PlayerInputButton.Lock)) weaponRaiseHeldSeconds += Runner.DeltaTime * TimeFieldSpeed;
        else if (!previousButtons.IsSet(PlayerInputButton.Lock)) weaponRaiseHeldSeconds = 0f;

        bool stormFlight = IsMagicStormActive && !IsMatchBot && !IsTestBot;
        if (UsesAutomaticCruise) ProcessCruiseInput(stormFlight ? default : buttons, !data.suppressCombat);
        else UpdateHeldBoost(buttons.IsSet(PlayerInputButton.Boost));

        if (!IsHitStunned)
        {
            var turnButtons = buttons;
            if (stormFlight)
            {
                turnButtons.Set(PlayerInputButton.TurnLeft, false);
                turnButtons.Set(PlayerInputButton.TurnRight, false);
            }
            PlayerTurn(data, turnButtons);
        }

        // Never replay attacks, spawning, damage, RPCs or another player's state
        // while predicting/re-simulating this owner's movement.
        if (!data.suppressCombat && Object.HasInputAuthority && Runner.IsForward &&
            ShouldShowInsufficientMana(buttons))
            BattleHud.ShowInsufficientMana(this);
        if (data.suppressCombat) CancelCombatForPerks();
        else if (Object.HasStateAuthority) ProcessAuthoritativeCombat(data, buttons);
        else if (Object.HasInputAuthority) ProcessPredictedProjectileInput(data, buttons);

        if (IsBound)
        {
            Speed = 0f;
            KnockbackVelocity = Vector3.zero;
        }
        else if (IsHitStunned)
        {
            Speed = Mathf.MoveTowards(Speed, 0f, brakeSpeed * Runner.DeltaTime);
        }
        else
        {
            UpdateSpeed();

            GoForward(IsMagicStormActive && !IsMatchBot && !IsTestBot ? StormFlightDirection(buttons) : (Vector3?)null);
        }

        ApplyKnockback();
        previousButtons = buttons;
    }

    private bool ShouldShowInsufficientMana(NetworkButtons buttons)
    {
        if (!IsAlive || IsHitStunned || IsReturningToMap || pendingMagic != MagicType.None)
            return false;
        bool pressed = buttons.WasPressed(previousButtons, PlayerInputButton.Lock);
        bool parryPressed = buttons.WasPressed(previousButtons, PlayerInputButton.Parry);
        if (parryPressed || (pressed && CurrentMagicSlot == 3))
        {
            float cost = magicStatTable != null ? magicStatTable.parryApCost : 16f;
            if (!TimerIsActive(ParryCooldown) && NowAp < Mathf.Max(0f, cost)) return true;
        }
        if (CurrentMagicSlot == 3 || CurrentMagicSlot == 0) return false;
        MagicStatEntry stats = SelectedMagicStats;
        if (stats.magic == MagicType.BladeRain) return false;
        int index = (int)stats.magic;
        if (index <= 0 || index >= MagicCooldowns.Length || TimerIsActive(MagicCooldowns[index]))
            return false;
        // A failed lock-on/area aim never reaches TryConsumeAp, so also check the initial press.
        if (BladeCharges > 0 || IsMagicStormActive) return false;
        bool released = !buttons.IsSet(PlayerInputButton.Lock) && previousButtons.IsSet(PlayerInputButton.Lock);
        bool confirming = released && (stats.requiresTarget && IsFullyLocked || areaAimArmed);
        if (!pressed && !confirming) return false;
        if (stats.IsChanneled)
        {
            float perSecond = stats.ChannelManaPerSecond(MaxAp);
            return perSecond > 0f && Mathf.Min(Runner.DeltaTime, NowAp / perSecond) <= .000001f;
        }
        return NowAp < Mathf.Max(0f, stats.apCost);
    }

    private void ProcessAuthoritativeCombat(NetworkInputData data, NetworkButtons buttons)
    {
        castInputTick = Runner.Tick.Raw;
        castAimDirection = data.magicAimDirection;
        UpdateMagicStormAim(data.magicAimDirection);
        using var combatSample = combatMarker.Auto();
        if (buttons.WasPressed(previousButtons, PlayerInputButton.Parry)) TryStartParry();
        bool held = buttons.IsSet(PlayerInputButton.Lock);
        bool pressed = buttons.WasPressed(previousButtons, PlayerInputButton.Lock);
        bool released = !held && previousButtons.IsSet(PlayerInputButton.Lock);
        MagicStatEntry stats = SelectedMagicStats;

        if (!held) channelNeedsRelease = false;
        if (IsHitStunned) { areaAimArmed = false; StopChannel(); CancelBladeRain(); ClearBladeAbility(); ClearLockTargetInternal(); return; }

        if (RainFiring) return;
        if (stats.magic == MagicType.BladeRain && CurrentMagicSlot != 3)
        {
            StopChannel(); areaAimArmed = false;
            ProcessBladeRain(data, held, released);
            return;
        }
        if (IsMagicStormActive) { StopChannel(); ClearLockTargetInternal(); areaAimArmed = false; return; }
        if (BladeCharges > 0 && CurrentMagicSlot != 3)
        {
            StopChannel(); ClearLockTargetInternal(); areaAimArmed = false;
            if (pressed) FireBlade();
            return;
        }
        if (CurrentMagicSlot == 0)
        {
            StopChannel(); ClearLockTargetInternal(); areaAimArmed = false;
            if (pressed) FireBasicAttack();
            return;
        }
        if (stats.effect == MagicEffectKind.DelayedArea)
        {
            StopChannel(); ClearLockTargetInternal();
            ProcessAreaAim(data, held, pressed, released);
            return;
        }
        areaAimArmed = false;

        if (stats.TargetsAllies)
        {
            StopChannel();
            UpdateHealingTarget(data.lockTarget);
            if (pressed) TryCastSelectedMagic();
            return;
        }

        if (stats.IsChanneled)
        {
            ClearLockTargetInternal();
            if (held && !channelNeedsRelease) UpdateChannel(stats, data.lockTarget,
                IsMatchBot ? data.magicAimDirection : data.aimDirection);
            else StopChannel();
            return;
        }
        StopChannel();
        if (stats.requiresTarget)
        {
            int failuresBeforeInput = LockFailureSequence;
            if (held || released) SetInputLockTarget(data.lockTarget);
            if (held) UpdateLockCharge();
            if (released)
            {
                int beforeCast = CastSequence;
                TryCastSelectedMagic();
                if (CastSequence == beforeCast && LockFailureSequence == failuresBeforeInput)
                    LockFailureSequence++;
                ClearLockTargetInternal(false);
            }
        }
        else
        {
            ClearLockTargetInternal();
            if (stats.UsesInstantScope)
            {
                if (UpdateInstantScopeInput(held, pressed, released)) TryCastSelectedMagic();
            }
            else if (pressed) TryCastSelectedMagic();
        }
    }

    // Only lock progress is rollback-predicted here. No gameplay cast, mana mutation,
    // damage, NetworkObject spawn or RPC may run on the predicting client.
    private void ProcessPredictedProjectileInput(NetworkInputData data, NetworkButtons buttons)
    {
        MagicStatEntry stats = SelectedMagicStats;
        bool held = buttons.IsSet(PlayerInputButton.Lock);
        bool released = !held && previousButtons.IsSet(PlayerInputButton.Lock);
        bool pressed = buttons.WasPressed(previousButtons, PlayerInputButton.Lock);
        if (BladeCharges > 0)
        {
            ClearLockTargetInternal();
            if (pressed && !IsHitStunned && CurrentMagicSlot != 3 && !TimerIsActive(BladeShotCooldown) &&
                magicProjectilePrefab.IsValid && (magicStatTable == null || magicStatTable.predictLocalProjectiles))
                ProjectilePredictionView.Predict(this, null, GetMagicStats(MagicType.Blade), Runner.Tick.Raw, null, data.magicAimDirection);
            return;
        }
        if (CurrentMagicSlot == 0) { ClearLockTargetInternal(); return; }
        if (stats.magic == MagicType.BladeRain)
        {
            if (held && !stats.focusedBlade && !RainCharging && !RainFiring) { SetInputLockTarget(data.lockTarget); UpdateLockCharge(); }
            if (released) ClearLockTargetInternal(false);
            return;
        }
        if (stats.magic == MagicType.Blade || stats.magic == MagicType.MagicStorm || IsMagicStormActive) { ClearLockTargetInternal(); return; }
        if (IsHitStunned || CurrentMagicSlot == 3 || stats.IsChanneled ||
            stats.effect == MagicEffectKind.DelayedArea || stats.effect == MagicEffectKind.PursuitSummon)
        { ClearLockTargetInternal(); return; }
        if (stats.TargetsAllies)
        {
            castAimDirection = data.magicAimDirection;
            UpdateHealingTarget(data.lockTarget);
            return; // Predict target feedback only; healing/MP remain authoritative.
        }
        if (stats.requiresTarget)
        {
            if (held || released) SetInputLockTarget(data.lockTarget);
            if (held) UpdateLockCharge();
            if (released)
            {
                if (!stats.requiresFullLock || IsFullyLocked) TryPredictProjectile(stats);
                ClearLockTargetInternal();
            }
        }
        else
        {
            ClearLockTargetInternal();
            if (stats.UsesInstantScope)
            {
                if (UpdateInstantScopeInput(held, pressed, released)) TryPredictProjectile(stats);
            }
            else if (pressed) TryPredictProjectile(stats);
        }
    }

    private bool UpdateInstantScopeInput(bool held, bool pressed, bool released)
    {
        if (pressed && !IsParrying) instantScopeArmed = true;
        bool fire = released && instantScopeArmed;
        if (!held) instantScopeArmed = false;
        return fire;
    }

    private void TryPredictProjectile(MagicStatEntry stats)
    {
        int magicIndex = (int)stats.magic;
        if (!Runner.IsForward || !magicProjectilePrefab.IsValid || stats.projectileSpeed <= 0f ||
            (magicStatTable != null && !magicStatTable.predictLocalProjectiles) ||
            magicIndex <= 0 || magicIndex >= MagicCooldowns.Length || stats.IsChanneled ||
            TimerIsActive(MagicCooldowns[magicIndex]) || NowAp < stats.apCost ||
            (VisionHealthCost(stats) > 0f && NowHp <= VisionHealthCost(stats))) return;
        Player target = null;
        MagicProjectile summon = null;
        if (stats.requiresTarget && !TryGetMagicTarget(LockTargetId, out target, out summon, out _)) return;
        float raised = stats.requiresTarget ? LockProgress * Mathf.Max(0, stats.lockChargeSeconds) : stats.UsesInstantScope ? weaponRaiseHeldSeconds : 0;
        float remaining = Mathf.Max(0, broomAnimation.GetAttackRaiseSeconds(stats) - raised);
        if (remaining <= 0 && stats.castSeconds <= 0)
            ProjectilePredictionView.Predict(this, target, stats, Runner.Tick.Raw, summon);
        else if (!predictedRaisePending)
        {
            predictedRaisePending = true;
            predictedRaiseRemaining = remaining;
            predictedCastDelay = Mathf.Max(0, stats.castSeconds);
            predictedRaiseStats = stats; predictedRaiseTarget = target; predictedRaiseSummon = summon;
            predictedRaiseTick = Runner.Tick.Raw;
        }
    }

    private void UpdatePredictedWandRelease()
    {
        if (!predictedRaisePending) return;
        if (!IsAlive || IsHitStunned || IsReturningToMap || CombatPresentation.MenuOpen ||
            GetSelectedMagic() != predictedRaiseStats.magic || BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive)
        { predictedRaisePending = false; return; }
        predictedRaiseRemaining -= Time.deltaTime * TimeFieldSpeed;
        predictedCastDelay -= Time.deltaTime;
        if (predictedRaiseRemaining > .00001f || predictedCastDelay > .00001f) return;
        predictedRaisePending = false;
        ProjectilePredictionView.Predict(this, predictedRaiseTarget, predictedRaiseStats, predictedRaiseTick, predictedRaiseSummon);
    }

    private void ContinueWithoutActions()
    {
        if (UsesAutomaticCruise) ProcessCruiseInput(default, false);
        if (IsBound) { Speed = 0f; KnockbackVelocity = Vector3.zero; return; }
        if (IsHitStunned)
            Speed = Mathf.MoveTowards(Speed, 0f, brakeSpeed * Runner.DeltaTime);
        else { UpdateSpeed(); GoForward(); }
        ApplyKnockback();
    }

    private void SelectInputMagicSlot(NetworkInputData data)
    {
        NetworkButtons buttons = data.buttons;
        if (data.usesToggleSelection && data.selectedMagicSlot >= 0 && data.selectedMagicSlot <= 2)
        {
            if (CurrentMagicSlot != data.selectedMagicSlot || lastMagicSelectionRevision != data.magicSelectionRevision)
            {
                lastMagicSelectionRevision = data.magicSelectionRevision;
                var previous = previousButtons;
                previous.Set(PlayerInputButton.Lock, false);
                previousButtons = previous;
                weaponRaiseHeldSeconds = 0f;
                instantScopeArmed = false;
                predictedRaisePending = false;
                SelectMagicSlot(data.selectedMagicSlot);
                areaAimArmed = false;
                ClearLockTargetInternal();
                if (Object.HasStateAuthority)
                // BladeVolley survives returning to basic attack: the next clicks spend
                // BladeCharges. SelectMagicSlot still clears it when choosing another spell.
                { StopChannel(); CancelBladeRain(); pendingMagic = MagicType.None; channelNeedsRelease = false; }
            }
        }
        else
        {
            if (buttons.WasPressed(previousButtons, PlayerInputButton.MagicSlot1))
                SelectMagicSlot(1);

            if (buttons.WasPressed(previousButtons, PlayerInputButton.MagicSlot2))
                SelectMagicSlot(2);

            if (buttons.WasPressed(previousButtons, PlayerInputButton.MagicSlot3))
                SelectMagicSlot(3);
        }
    }

    private void SelectMagicSlot(int slot)
    {
        if (CurrentMagicSlot == slot)
            return;

        if (Object.HasStateAuthority)
        {
            if (slot != 0 && GetMagicInSlot(slot) != MagicType.Blade) ClearBladeAbility();
            CancelBladeRain();
        }
        CurrentMagicSlot = slot;
        instantScopeArmed = false;
        areaAimArmed = false;
        if (Object.HasStateAuthority)
        {
            StopChannel();
            pendingMagic = MagicType.None;
            channelNeedsRelease = previousButtons.IsSet(PlayerInputButton.Lock);
        }
        ClearLockTargetInternal();
    }

    private void UpdateSpeed()
    {
        if (IsGliding)
        {
            // Decrease from the actual entry speed; reach zero at the configured hold time.
            float glideSpeed = GlideStartSpeed * (1f - Mathf.Clamp01(GlideElapsed / Mathf.Max(.05f, glideStopSeconds)));
            Speed = Mathf.Min(Mathf.Max(0f, Speed), glideSpeed);
            return;
        }
        float targetSpeed = flightMaxSpeed * SpeedStage / 3f;
        targetSpeed *= GetMovementMultiplier() * GetFlagSpeedMultiplier() * GetItemSpeedMultiplier() * (IsFlareActive ? 1.1f : 1f) * TimeFieldSpeed * FestivalMovementMultiplier * EmpoweredMovementMultiplier * VisionPerkMovementMultiplier;

        if (IsBoosting)
            targetSpeed *= boostMultiplier;

        // Brake to zero before reversing direction; magnitude decides acceleration in reverse too.
        bool reversing = Speed * targetSpeed < 0f;
        if (reversing)
            targetSpeed = 0f;
        float rate = reversing || Mathf.Abs(targetSpeed) < Mathf.Abs(Speed)
            ? brakeSpeed : stageTransitionSpeed * GetMovementMultiplier();
        if (UsesAutomaticCruise && IsBoosting && targetSpeed > Speed) rate *= burstAccelerationMultiplier;
        Speed = Mathf.MoveTowards(Speed, targetSpeed, rate * Runner.DeltaTime);
    }

    private float GetMovementMultiplier()
    {
        float slow = TimerIsActive(SlowTimer) ? Mathf.Clamp(SlowMultiplier, 0.05f, 1f) : 1f;
        if (TimerIsActive(StormSlowTimer)) slow = Mathf.Min(slow, 1f - StormSlowAmount);
        return TimerIsActive(CurseSlowTimer) ? Mathf.Min(slow, CurseSpeedMultiplier) : slow;
    }

    private float GetFlagSpeedMultiplier()
    {
        return Object != null && Object.IsValid && BattleFlag.Instance != null &&
            BattleFlag.Instance.IsCarriedBy(Runner, ParticipantRef)
            ? Mathf.Clamp(Perks.flagCarrierSpeedMultiplier, 0.05f, 1f) : 1f;
    }

    private float GetTurnMultiplier()
    {
        return GetMovementMultiplier() * (1f + CommonAmount(PerkId.WindTurning));
    }

    private void UpdateHeldBoost(bool held)
    {
        if (!held) boostNeedsRelease = false;
        TickDashWindup();
        if (held && !boostNeedsRelease && !DashWindupTimer.IsRunning && !TimerIsActive(BurstBoostTimer) && !IsHitStunned && !IsBound)
        {
            if (TryConsumeDashCharge()) BeginDashWindup();
            boostNeedsRelease = true;
        }
        IsBoosting = TimerIsActive(BurstBoostTimer) && !IsHitStunned && !IsBound;
    }

    private void TryStartParry()
    {
        if (TimerIsActive(ParryCooldown) || IsHitStunned)
            return;

        float cost = magicStatTable != null ? magicStatTable.parryApCost : 16f;
        if (!TryConsumeAp(cost))
            return;
        if (IsMatchBot && Object.HasStateAuthority)
        {
            ResolveBotParryOutcome(false);
            botParryAwaitingOutcome = true;
            botParryActiveTrial = botParryPendingTrial;
            botParryPendingTrial = 0;
            BotParryTelemetry.Started(botParryActiveTrial);
        }
        ParryTimer = TickTimer.CreateFromSeconds(Runner,
            magicStatTable != null ? magicStatTable.parryWindowSeconds : parryWindowSeconds);
        ParryCooldown = TickTimer.CreateFromSeconds(Runner,
            magicStatTable != null ? magicStatTable.parryCooldownSeconds : parryCooldownSeconds);
        ParryStartSequence++;
    }

    private void UpdateLockCharge()
    {
        MagicStatEntry stats = GetMagicStats(GetSelectedMagic());
        if (!CanAcquireMagicTarget() || !stats.requiresTarget || !TryGetMagicTarget(LockTargetId, out var lockTarget, out _, out _))
        {
            ClearLockTargetInternal();
            return;
        }

        if (LockProgress <= 0f)
        {
            lockAudioCastSequence = CastSequence;
            lockAudioSlot = CurrentMagicSlot;
        }
        bool wasFullyLocked = IsFullyLocked;
        float chargeSeconds = Mathf.Max(0.01f, stats.lockChargeSeconds) * LockDurationMultiplierAgainst(lockTarget);
        LockProgress = Mathf.Clamp01(LockProgress + Runner.DeltaTime / chargeSeconds);
        IsFullyLocked = LockProgress >= 1f;
        // This method also runs in owner prediction. Only the host broadcasts completion.
        if (!wasFullyLocked && IsFullyLocked && Object.HasStateAuthority)
            RPC_PresentLockComplete(stats.magic);
    }

    private void SetInputLockTarget(NetworkId targetId)
    {
        if (!CanAcquireMagicTarget() || !SelectedMagicStats.UsesLockIndicator ||
            !TryGetMagicTarget(targetId, out _, out _, out _))
        {
            ClearLockTargetInternal();
            return;
        }
        if (!LockTargetId.Equals(targetId))
        {
            ClearLockTargetInternal();
            LockTargetId = targetId;
        }
    }

    private void UpdateHealingTarget(NetworkId targetId)
    {
        SetInputLockTarget(targetId);
        bool valid = CanAcquireMagicTarget() && TryGetMagicTarget(LockTargetId, out Player ally, out _, out _) && ally != null;
        LockProgress = valid ? 1f : 0f;
        IsFullyLocked = valid;
    }

    public bool IsHealingAlly(Player target)
    {
        return target != null && target != this && target.Object != null && target.Object.IsValid &&
            target.Runner == Runner && target.IsAlive && TeamIndex > 0 && target.TeamIndex == TeamIndex;
    }

    private void TryCastSelectedMagic()
    {
        if (IsHitStunned)
            return;

        if (CurrentMagicSlot == 3)
        {
            TryStartParry();
            return;
        }
        if (pendingMagic != MagicType.None)
            return;

        MagicType selectedMagic = GetSelectedMagic();
        if (selectedMagic == MagicType.None)
            return;
        int magicIndex = (int)selectedMagic;
        if (magicIndex <= 0 || magicIndex >= MagicCooldowns.Length || TimerIsActive(MagicCooldowns[magicIndex]))
            return;

        MagicStatEntry stats = GetMagicStats(selectedMagic);
        if (stats.magic == MagicType.None)
            return;
        if (!CanCreateSpecialMagic(stats)) return;

        Player target = null;
        MagicProjectile summon = null;
        if (stats.TargetsAllies)
        {
            // An invalid/missing ally falls back to self; enemy IDs can never receive healing.
            if (!TryGetMagicTarget(LockTargetId, out target, out _, out _)) target = null;
        }
        else if (stats.requiresTarget)
        {
            if (!TryGetMagicTarget(LockTargetId, out target, out summon, out _))
                return;

            if (stats.requiresFullLock && !IsFullyLocked)
                return;
        }

        if (stats.IsChanneled || (VisionHealthCost(stats) > 0f && NowHp <= VisionHealthCost(stats))) return;
        if (stats.TargetsAllies)
        {
            Player recipient = target != null ? target : this;
            if (stats.effect == MagicEffectKind.Healing && recipient.NowHp >= recipient.MaxHp && !recipient.CanCleanse(stats) && !(VisionReady && recipient.NowAp < recipient.MaxAp)) return;
        }
        if (stats.effect == MagicEffectKind.Smoke &&
            (!SmokeCloudState.ValidSettings(stats.radius, stats.effectDuration) ||
             !CombatSmoke.CanCreate(Runner))) return;
        if ((stats.projectileSpeed > 0f || stats.effect == MagicEffectKind.TimeField) && !magicProjectilePrefab.IsValid) return;

        if (!TryConsumeAp(stats.apCost))
            return;
        if (VisionHealthCost(stats) > 0f)
        {
            NowHp -= VisionHealthCost(stats); // A cost is not a hit and cannot be parried.
            SyncHealthToPlayerData();
        }

        MagicCooldowns.Set(magicIndex, TickTimer.CreateFromSeconds(Runner, Mathf.Max(0f, stats.cooldownSeconds)));
        LastCastMagic = selectedMagic;
        CastSequence++;
        if (stats.requiresFullLock && IsFullyLocked) CatTutorialDirector.NotifyPracticeLockedCast(this);
        stats.perkCast = CastSequence;
        stats.perkAttacker = ParticipantRef;
        stats.titleCastId=stats.effect == MagicEffectKind.BladeVolley ? 0 : PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordTitleCast(stats.magic,summon!=null)??0;
        float raised = stats.requiresTarget ? Mathf.Min(weaponRaiseHeldSeconds, LockProgress * Mathf.Max(0f, stats.lockChargeSeconds)) :
            stats.effect == MagicEffectKind.DelayedArea || stats.UsesInstantScope ? weaponRaiseHeldSeconds : 0f;
        float raiseRemaining = Mathf.Max(0f, broomAnimation.GetAttackRaiseSeconds(stats) - raised);
        if (stats.castSeconds > 0f || raiseRemaining > 0f)
        {
            pendingMagic = selectedMagic;
            pendingPerkStats = stats;
            pendingInputTick = castInputTick;
            pendingAimDirection = castAimDirection;
            pendingTargetId = stats.requiresTarget || stats.TargetsAllies ? LockTargetId : default;
            pendingAreaPoint = confirmedAreaPoint;
            pendingRaiseRemaining = raiseRemaining;
            castTimer = TickTimer.CreateFromSeconds(Runner, Mathf.Max(0f, stats.castSeconds));
        }
        else
        {
            CastMagic(stats, target, summon);
        }
    }

    public MagicType GetSelectedMagic()
    {
        return CurrentMagicSlot == 0 ? MagicType.BasicAttack : GetMagicInSlot(CurrentMagicSlot);
    }

    // Shared by local selection/HUD, rollback prediction and authoritative input/RPCs.
    // Unusable spells must not show candidates or charge a lock just to reject the release.
    public bool CanAcquireMagicTarget(int inputSlot = -1)
    {
        if (Object == null || !Object.IsValid || Runner == null || !Runner.IsRunning || !IsAlive ||
            BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive ||
            IsHitStunned || IsReturningToMap)
            return false;
        if (inputSlot == 0 || (inputSlot < 0 && CurrentMagicSlot == 0)) return false;
        bool switching = inputSlot >= 1 && inputSlot <= 2 && inputSlot != CurrentMagicSlot;
        if (!switching && pendingMagic != MagicType.None) return false;

        if ((!switching && BladeCharges > 0) || IsMagicStormActive) return false;
        MagicStatEntry stats = inputSlot >= 1 && inputSlot <= 2 ? GetMagicStats(GetMagicInSlot(inputSlot)) : SelectedMagicStats;
        int index = (int)stats.magic;
        if (index <= 0 || index >= MagicCooldowns.Length || TimerIsActive(MagicCooldowns[index]))
            return false;

        if (stats.magic == MagicType.None || !stats.UsesAutoTarget) return false;
        // Channels pay continuously, including a partial final tick, not their one-shot apCost.
        if (stats.IsChanneled)
            return (switching || !channelNeedsRelease) && (stats.ChannelManaPerSecond(MaxAp) <= 0f || NowAp > 0f);

        // Match the resource/configuration checks in TryCastSelectedMagic without spending anything.
        if (stats.magic == MagicType.BladeRain) return !RainFiring;
        if (NowAp < Mathf.Max(0f, stats.apCost) || (VisionHealthCost(stats) > 0f && NowHp <= VisionHealthCost(stats)))
            return false;
        if (stats.projectileSpeed > 0f && !magicProjectilePrefab.IsValid) return false;
        // Full self HP must not prevent targeting an injured ally.
        if (stats.effect == MagicEffectKind.Smoke &&
            (!SmokeCloudState.ValidSettings(stats.radius, stats.effectDuration) ||
             !CombatSmoke.CanCreate(Runner))) return false;
        return true;
    }

    public MagicType GetMagicInSlot(int slot)
    {
        return slot switch
        {
            1 => Magic1,
            2 => Magic2,
            _ => MagicType.None
        };
    }

    // Read-only UI access to authoritative replicated timers. Never start cooldowns in UI.
    public float GetMagicCooldownRemaining(int slot)
    {
        if (Object == null || !Object.IsValid || Runner == null || !Runner.IsRunning) return 0f;
        TickTimer timer;
        if (slot == 3) timer = ParryCooldown;
        else
        {
            if (GetMagicInSlot(slot) == MagicType.Blade && BladeCharges > 0) return 0f;
            int index = (int)GetMagicInSlot(slot);
            if (index <= 0 || index >= MagicCooldowns.Length) return 0f;
            timer = MagicCooldowns[index];
        }
        return Mathf.Max(0f, timer.RemainingTime(Runner) ?? 0f);
    }

    public float GetMagicCooldownDuration(int slot)
    {
        if (slot == 3) return Mathf.Max(0f, magicStatTable != null ? magicStatTable.parryCooldownSeconds : parryCooldownSeconds);
        MagicType magic = GetMagicInSlot(slot);
        return magic == MagicType.None ? 0f : Mathf.Max(0f, GetPerkMagicStats(magic, slot).cooldownSeconds);
    }

    private void UpdatePendingCast()
    {
        if (pendingMagic == MagicType.None)
            return;
        if (IsHitStunned)
        {
            pendingMagic = MagicType.None;
            return;
        }
        pendingRaiseRemaining = Mathf.Max(0, pendingRaiseRemaining - Runner.DeltaTime * TimeFieldSpeed);
        if (pendingRaiseRemaining > .00001f) return;
        if (!castTimer.Expired(Runner))
            return;

        MagicStatEntry stats = pendingPerkStats;
        pendingMagic = MagicType.None;
        Player target = null;
        MagicProjectile summon = null;
        if (stats.requiresTarget && !TryGetMagicTarget(pendingTargetId, out target, out summon, out _))
            return;
        if (stats.TargetsAllies) TryGetMagicTarget(pendingTargetId, out target, out _, out _);
        if (stats.effect == MagicEffectKind.DelayedArea) confirmedAreaPoint = pendingAreaPoint;
        castInputTick = pendingInputTick;
        castAimDirection = pendingAimDirection;
        CastMagic(stats, target, summon);
    }

    private void CastMagic(MagicStatEntry stats, Player target, MagicProjectile summon = null)
    {
        PrepareVisionBooks(ref stats);
        if (stats.effect == MagicEffectKind.TimeField)
        {
            var field = Runner.Spawn(magicProjectilePrefab, transform.position, Quaternion.identity, ParticipantRef);
            if (field != null) field.GetComponent<MagicProjectile>().InitializeTimeField(this, stats);
        }
        else if (stats.effect == MagicEffectKind.MagicStorm)
        {
            StartMagicStorm(stats);
        }
        else if (stats.effect == MagicEffectKind.BladeVolley)
        {
            bladeStats = stats;
            BladeCharges = Mathf.Max(1, stats.bladeCharges);
            BladeAbilityTimer = TickTimer.CreateFromSeconds(Runner, stats.bladeAbilityDuration > 0f ? stats.bladeAbilityDuration : 10f);
            BladeShotCooldown = TickTimer.None;
            PresentCast(stats.magic, MagicCastPosition, MagicCastPosition, stats.visionBooksEmpowered);
        }
        else if (stats.effect == MagicEffectKind.DelayedArea || stats.effect == MagicEffectKind.PursuitSummon)
        {
            CreateSpecialMagic(stats);
        }
        else if (stats.effect == MagicEffectKind.Flare)
        {
            StartPerkFlare(stats);
            PresentCast(stats.magic, LockAimPoint, -transform.forward, stats.visionBooksEmpowered);
        }
        else if (stats.effect == MagicEffectKind.Smoke)
        {
            // Persistent replicated area survives the caster's death/despawn.
            if (CombatSmoke.Create(this, stats))
                PresentCast(stats.magic, MagicCastPosition, MagicCastPosition, stats.visionBooksEmpowered);
        }
        else if (stats.effect == MagicEffectKind.MeowFestival)
        {
            Player recipient = IsHealingAlly(target) ? target : this;
            recipient.ApplyMeowFestival(this, stats);
        }
        else if (stats.effect == MagicEffectKind.Healing)
        {
            Player recipient = IsHealingAlly(target) ? target : this;
            recipient.ApplyPerkCleanse(stats);
            recipient.RestoreHealth(stats.healing,ParticipantRef);
            if (stats.visionBooksEmpowered) recipient.RestoreAp(50f);
            if (recipient != this) RPC_PlayBattleSound(BattleSound.HealOtherVoice);
            PresentCast(stats.magic, recipient.LockAimPoint, recipient.LockAimPoint, stats.visionBooksEmpowered);
        }
        else LaunchMagic(stats, target, summon);
    }

    private void LaunchMagic(MagicStatEntry stats, Player target, MagicProjectile summon = null)
    {
        Vector3 origin = MagicCastPosition;
        // Resolve the latest target position at execution time, including delayed casts.
        // Locked projectiles use their target; only Vision/Dark instant spells use the Dot.
        Vector3 direction = MagicProjectile.ResolveLaunchDirection(stats.requiresTarget,
            transform.forward, transform.forward, target != null ? target.LockAimPoint - origin :
                summon != null ? summon.transform.position - origin : Vector3.zero);
        direction = ResolveDotCastDirection(stats, castAimDirection, direction);
        PrepareVisionBooks(ref stats);
        if (stats.projectileSpeed > 0f)
        {
            if (!magicProjectilePrefab.IsValid)
            {
                Debug.LogError("ChPrefab has no MagicProjectile network prefab.", this);
                return;
            }
            NetworkObject shot = Runner.Spawn(magicProjectilePrefab, origin,
                Quaternion.LookRotation(direction), ParticipantRef);
            if (shot != null)
            {
                shot.GetComponent<MagicProjectile>().Initialize(this, target, stats, direction,
                    IsTestBot ? 0 : castInputTick, summon != null ? summon.Object.Id : default);
                PresentCast(stats.magic, origin, origin, stats.visionBooksEmpowered);
            }
            return;
        }

        bool empoweredVision = PrepareVisionBooks(ref stats);
        bool visionAccepted = false;
        Vector3 end = TraceMagicTargets(stats, origin, direction, out Player victim, out MagicProjectile summonHit);
        if (stats.magic == MagicType.Razier)
        {
            bool landed = false;
            if (summonHit != null)
            {
                summonHit.ReceiveSummonHit(stats, TeamIndex, Object.Id);
                landed = true;
            }
            else if (victim != null && victim.IsAlive && victim.Runner == Runner)
            {
                if (victim.IsEnemyOf(this))
                {
                    int hit = victim.HitSequence;
                    victim.ReceiveMagicHit(stats, ParticipantRef, Object.Id, direction, end);
                    landed = victim.HitSequence != hit;
                }
                else if (victim.TeamIndex == TeamIndex)
                {
                    victim.RestoreHealth(stats.healing, ParticipantRef);
                    landed = true;
                }
            }
            if (landed && stats.perkFirst?.id == PerkId.BeamWidth)
                RestoreAp(Mathf.Max(0f, stats.perkFirst.amount));
            if (!landed) NotifyFaceMiss();
        }
        else if (stats.effect == MagicEffectKind.AreaDamage)
        {
            bool contacted = MagicProjectile.DamageSummonsInArea(Runner, TeamIndex, end, stats.radius, stats, Object.Id);
            foreach (Player enemy in combatants)
            {
                if (enemy == null || enemy.Runner != Runner) continue;
                if (enemy != null && enemy.IsEnemyOf(this) &&
                    (enemy.LockAimPoint - end).sqrMagnitude <= stats.radius * stats.radius &&
                    MagicProjectile.HasBlastSight(end, enemy))
                {
                    contacted = true;
                    enemy.ReceiveMagicHit(PerkEffects.AreaHit(stats, Vector3.Distance(enemy.LockAimPoint, end)), ParticipantRef, Object.Id, enemy.LockAimPoint - end);
                }
            }
            if (!contacted) NotifyFaceMiss();
        }
        else if (summonHit != null)
        {
            summonHit.ReceiveSummonHit(stats, TeamIndex, Object.Id);
            ResetVisionMiss(stats);
        }
        else if (victim != null && victim.IsEnemyOf(this))
        {
            int hit = victim.HitSequence;
            victim.ReceiveMagicHit(victim.ResolveHeadHit(stats, origin, direction,
                Vector3.Distance(origin, end), stats.hitscanRadius), ParticipantRef, Object.Id, direction, end);
            visionAccepted = victim.HitSequence != hit;
            if (!visionAccepted) ResetVisionMiss(stats);
        }
        else { ResetVisionMiss(stats); NotifyFaceMiss(); }

        CompleteVisionBooks(stats, empoweredVision, visionAccepted);
        PresentCast(stats.magic, origin, end, stats.visionBooksEmpowered);
        PresentEnvironmentContact(victim, summonHit);
    }

    // Local input-only query: converge the physical cast root onto the point under the Dot.
    // Use a thin camera ray for picking, then let the host perform the configured SphereCast
    // from MagicCastPosition. This avoids shoulder-camera parallax and cannot bypass walls.
    public Vector3 GetDotAimDirection(Ray cameraRay)
    {
        if (!IsFiniteDirection(cameraRay.direction) || cameraRay.direction.sqrMagnitude < 0.0001f)
            return Vector3.zero;
        // Both slots are considered so switching slots and firing in the same input tick works.
        float range = Mathf.Max(0.1f, Mathf.Max(GetMagicStats(Magic1).CastRange, GetMagicStats(Magic2).CastRange));
        if (IsMagicStormActive) range = Mathf.Max(range, GetMagicStats(MagicType.MagicStorm).range);
        MagicStatEntry aimQuery = new MagicStatEntry { range = range, hitscanRadius = 0f };
        Vector3 point = TraceMagicTargets(aimQuery, cameraRay.origin, cameraRay.direction.normalized, out _, out _);
        Vector3 offset = point - MagicCastPosition;
        return offset.sqrMagnitude > 0.0001f ? offset.normalized : cameraRay.direction.normalized;
    }

    private static Vector3 ResolveDotCastDirection(MagicStatEntry stats, Vector3 dotDirection, Vector3 fallback)
    {
        if ((stats.magic == MagicType.Vision || stats.magic == MagicType.Dark || stats.magic == MagicType.Razier) && stats.projectileSpeed <= 0f &&
            IsFiniteDirection(dotDirection) && dotDirection.sqrMagnitude > 0.0001f)
            return dotDirection.normalized;
        return fallback;
    }

    // Shared authoritative sweep for hitscan and sustained straight beams.
    // Independent from projectileRadius: widening hitscan never changes flying spells.
    private float tracedMagicDistance;
    private Vector3 TraceMagic(MagicStatEntry stats, Vector3 origin, Vector3 direction, out Player victim)
    {
        Vector3 end = TraceMagicSweep(stats, origin, direction, false, out victim);
        if (stats.magic != MagicType.Razier || stats.allyHitscanRadius <= 0f) return end;
        // The wider healing sweep cannot reach past the first enemy or obstruction.
        stats.range = tracedMagicDistance;
        if (stats.range <= .001f) return end;
        stats.hitscanRadius = stats.allyHitscanRadius;
        float firstDistance = tracedMagicDistance;
        Vector3 allyEnd = TraceMagicSweep(stats, origin, direction, true, out Player ally);
        if (ally == null) { tracedMagicDistance = firstDistance; return end; }
        victim = ally;
        return allyEnd;
    }

    private Vector3 TraceMagicSweep(MagicStatEntry stats, Vector3 origin, Vector3 direction, bool alliesOnly, out Player victim)
    {
        victim = null;
        float range = Mathf.Max(0.1f, stats.range);
        float radius = Mathf.Max(0f, stats.hitscanRadius);
        // Walls use the aim line. Aim assistance widens character hits only.
        int count = Physics.RaycastNonAlloc(origin, direction, instantShotHits, range, lockObstructionMask, QueryTriggerInteraction.Ignore);
        RaycastHit[] hits = instantShotHits;
        while (count == hits.Length)
        {
            instantShotHits = hits = new RaycastHit[hits.Length * 2];
            count = Physics.RaycastNonAlloc(origin, direction, hits, range, lockObstructionMask, QueryTriggerInteraction.Ignore);
        }
        float nearest = range;
        Vector3 end = origin + direction * (float.IsPositiveInfinity(range) ? MagicStatEntry.EmptyBeamVisualDistance : range);
        for (int i = 0; i < count; i++)
        {
            var hit = hits[i];
            if (hit.collider == null || hit.transform.IsChildOf(transform) || hit.distance >= nearest ||
                hit.collider.GetComponentInParent<Player>() != null ||
                hit.collider.GetComponentInParent<MagicProjectile>() != null) continue;
            nearest = hit.distance;
            end = origin + direction * Mathf.Max(0f, hit.distance - .02f);
            if (!alliesOnly) environmentImpactHit = EnvironmentImpactVfx.IsEnvironment(hit.collider) ? hit : (RaycastHit?)null;
        }
        if (radius > 0f)
        {
            count = Physics.SphereCastNonAlloc(origin, radius, direction, hits, nearest, lockObstructionMask, QueryTriggerInteraction.Ignore);
            while (count == hits.Length)
            {
                instantShotHits = hits = new RaycastHit[hits.Length * 2];
                count = Physics.SphereCastNonAlloc(origin, radius, direction, hits, nearest, lockObstructionMask, QueryTriggerInteraction.Ignore);
            }
        }
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null || hit.transform.IsChildOf(transform) || hit.distance >= nearest ||
                hit.collider.GetComponentInParent<MagicProjectile>() != null) continue;
            Player candidate = hit.collider.GetComponentInParent<Player>();
            if (candidate == null) continue;
            // A broad sweep must not catch a character hidden behind the edge of a wall.
            if (radius > 0f && !MagicProjectile.HasSummonSight(origin, hit.point)) continue;
            bool ally = candidate != null && candidate.Runner == Runner && candidate.TeamIndex == TeamIndex;
            if (alliesOnly && (!ally || !candidate.IsAlive)) continue;
            if (!alliesOnly && stats.magic == MagicType.Razier && stats.allyHitscanRadius > 0f && ally) continue;
            nearest = hit.distance;
            victim = candidate;
            if (!alliesOnly)
                environmentImpactHit = EnvironmentImpactVfx.IsEnvironment(hit.collider) ? hit : (RaycastHit?)null;
            end = origin + direction * Mathf.Max(0f, hit.distance - 0.02f);
        }
        tracedMagicDistance = nearest;
        return end;
    }

    public void RestoreHealth(float amount,PlayerRef healer=default, bool applyFestivalBonus = true)
    {
        if (!Object.HasStateAuthority || !IsAlive || amount <= 0f) return;
        float before = NowHp;
        if (applyFestivalBonus) amount *= FestivalRecoveryBonus;
        if (TimerIsActive(WoundTimer)) amount *= Mathf.Clamp01(WoundHealingMultiplier);
        NowHp = Mathf.Min(MaxHp, NowHp + amount);
        if (NowHp > before)
        {
            if(healer!=PlayerRef.None)PlayerData.FindPerkData(Runner,healer)?.RecordTitleHealing(NowHp-before);
            HealingFeedbackTimer = TickTimer.CreateFromSeconds(Runner, Mathf.Max(.05f, healingFeedbackSeconds));
            RPC_PlayBattleSound(BattleSound.HealingReceived);
        }
        SyncHealthToPlayerData();
    }

    private void UpdateChannel(MagicStatEntry stats, NetworkId inputTarget, Vector3 aimDirection)
    {
        if (IsChanneling) stats = channelPerkStats;
        if (pendingMagic != MagicType.None || IsHitStunned || IsReturningToMap) { StopChannel(); return; }
        int index = (int)stats.magic;
        if (index <= 0 || index >= MagicCooldowns.Length) { StopChannel(); return; }
        if (!IsChanneling && TimerIsActive(MagicCooldowns[index])) return;

        Player target = null;
        MagicProjectile summon = null;
        Vector3 end;
        if (stats.effect == MagicEffectKind.GuidedChannel)
        {
            if (!TryGetMagicTarget(inputTarget, out target, out summon, out end) ||
                !IsFiniteDirection(aimDirection) || aimDirection.sqrMagnitude < 0.001f ||
                Vector3.Angle(aimDirection, end - LockAimPoint) > stats.autoAimHalfAngle)
            { StopChannel(); return; }
        }
        else end = TraceMagicTargets(stats, MagicCastPosition,
            IsMatchBot && IsFiniteDirection(aimDirection) && aimDirection.sqrMagnitude > .001f
                ? aimDirection.normalized : transform.forward, out target, out summon);

        if (!IsChanneling)
        {
            if (!channelRaising) { channelRaising = true; channelRaiseRemaining = broomAnimation.AttackRaiseSeconds; }
            channelRaiseRemaining = Mathf.Max(0, channelRaiseRemaining - Runner.DeltaTime * TimeFieldSpeed);
            if (channelRaiseRemaining > .00001f) return;
        }
        float perSecond = stats.ChannelManaPerSecond(MaxAp);
        float paidTime = perSecond > 0f ? Mathf.Min(Runner.DeltaTime, NowAp / perSecond) : Runner.DeltaTime;
        if (paidTime <= 0.000001f) { NotifyManaFailure(); StopChannel(); channelNeedsRelease = true; return; }
        if (!TryConsumeAp(perSecond * paidTime)) { StopChannel(); channelNeedsRelease = true; return; }
        if (!IsChanneling)
        {
            ChannelMagic = stats.magic;
            LastCastMagic = stats.magic;
            CastSequence++;
            stats.perkCast = CastSequence; stats.perkAttacker = ParticipantRef;
            stats.titleCastId=stats.effect == MagicEffectKind.BladeVolley ? 0 : PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordTitleCast(stats.magic,summon!=null)??0;
            PrepareVisionBooks(ref stats);
            channelPerkStats = stats;
            channelDamageTime = 0f;
        }
        else stats = channelPerkStats;
        if(summon!=null)PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordTitleCatTarget();
        // Do not carry damage time from an old victim across a wall or target change.
        NetworkId nextTarget = target != null && target.IsEnemyOf(this) ? target.Object.Id :
            summon != null ? summon.Object.Id : default;
        if (!ChannelTargetId.Equals(nextTarget)) channelDamageTime = 0f;
        ChannelTargetId = nextTarget;
        ChannelEnd = end;
        if (target == null && summon == null) NotifyFaceMiss();
        channelDamageTime += paidTime;
        bool exhausted = perSecond > 0f && NowAp <= 0.0001f;
        if (channelDamageTime + 0.00001f >= Mathf.Max(0.02f, stats.channelTickSeconds) || exhausted)
        {
            if (summon != null)
            {
                MagicStatEntry tick = stats;
                tick.channelContactSeconds = channelDamageTime;
                tick.damage = SummonChannelDamage(stats, summon.Object.Id, channelDamageTime);
                summon.ReceiveSummonHit(tick, TeamIndex, Object.Id);
            }
            if (target != null && target.IsEnemyOf(this))
            {
                MagicStatEntry tick = stats;
                tick.channelContactSeconds = channelDamageTime;
                tick.damage = Mathf.Max(0f, stats.damagePerSecond) * channelDamageTime;
                tick.hitStunSeconds = 0f; // A beam must not stun-lock every damage tick.
                tick.knockbackForce = 0f;
                int parries = target.ParrySequence;
                target.ReceiveMagicHit(tick, ParticipantRef, Object.Id, target.LockAimPoint - MagicCastPosition);
                if (target.ParrySequence != parries)
                {
                    StopChannel();
                    channelNeedsRelease = true;
                    return;
                }
            }
            if (stats.effect != MagicEffectKind.GuidedChannel)
                PresentEnvironmentContact(target, summon, channel: true);
            channelDamageTime = 0f;
        }
        if (exhausted) { NotifyManaFailure(); StopChannel(); channelNeedsRelease = true; }
    }

    private void StopChannel()
    {
        if (!Object.HasStateAuthority) return;
        channelRaising = false; channelRaiseRemaining = 0f;
        if (ChannelMagic != MagicType.None)
        {
            int index = (int)ChannelMagic;
            if (index > 0 && index < MagicCooldowns.Length)
                MagicCooldowns.Set(index, TickTimer.CreateFromSeconds(Runner, Mathf.Max(0f, channelPerkStats.cooldownSeconds)));
        }
        ChannelMagic = MagicType.None;
        ChannelTargetId = default;
        channelDamageTime = 0f;
        beamContact = 0f; beamVictim = default; beamLastContact = -100f;
    }

    // Called only by authoritative projectiles/rays; Ice's status cannot pass through a parry.
    public void ReceiveMagicHit(MagicStatEntry stats, PlayerRef attacker, NetworkId attackerId = default, Vector3 incomingDirection = default, Vector3? impactPoint = null)
    {
        if (Object == null || !Object.HasStateAuthority || !IsAlive ||
            BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive) return;
        if (IsDamageProtected) return;
        // Binding also counts as an incoming magic hit, despite its zero damage.
        if (IsParrying)
        {
            RegisterParry(incomingDirection, attacker, attackerId, impactPoint);
            return;
        }
        if (CatTutorialDirector.TrainingSessionActive && !IsTestBot) return;
        Player perkSource = null;
        if (Runner.TryFindObject(attackerId, out NetworkObject perkSourceObject) && perkSourceObject != null)
            perkSource = perkSourceObject.GetComponent<Player>();
        if (stats.effect == MagicEffectKind.Binding)
        {
            PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordTitleUnblockedHit(attacker);
            PlayerData.FindPerkData(Runner,attacker)?.RecordTitleCastHit(stats.titleCastId);
        PlayerData.FindPerkData(Runner,attacker)?.RecordMissionMagicHit(stats.magic);
            bool wasBound = IsBound;
            BindingDamageBonus = Mathf.Max(wasBound ? BindingDamageBonus : 0f,
                stats.perkFirst?.id == PerkId.BindingLock ? Mathf.Max(0f, stats.perkFirst.amount) : 0f);
            empoweredBinding = stats.visionBooksEmpowered;
            if(empoweredBinding)
            {
                empoweredBinding=true; empoweredBindingTick=TickTimer.CreateFromSeconds(Runner,1f);
                empoweredBindingAttacker=attacker; empoweredBindingId=attackerId;
            }
            BindingTimer = TickTimer.CreateFromSeconds(Runner, StatusPerkDuration(stats.effectDuration));
            if (!wasBound && IsBound) PlayerData.FindPerkData(Runner,attacker)?.AwardPerkBinding(this);
            Speed = 0f;
            KnockbackVelocity = Vector3.zero;
            NotifyDamageDirection(attacker, attackerId);
            NotifyConfirmedMagicHit(attacker, attackerId);
            OnAcceptedPerkHit(stats, perkSource, attackerId);
            return;
        }
        stats = IncomingPerkDamage(stats, perkSource, attackerId);
        int hitBefore = HitSequence;
        TakeDamage(stats.damage, attacker, stats.magic, false, stats.knockbackForce, stats.hitStunSeconds, attackerId);
        if (HitSequence == hitBefore) return;
        if (!IsAlive && stats.effect == MagicEffectKind.LifeSteal && stats.perkSecond?.id == PerkId.DarkHarvest &&
            perkSource != null && perkSource.Object != null && perkSource.Object.HasStateAuthority)
            perkSource.MagicCooldowns.Set((int)stats.magic, TickTimer.None);
        PlayerData.FindPerkData(Runner,attacker)?.RecordTitleCastHit(stats.titleCastId);
        PlayerData.FindPerkData(Runner,attacker)?.RecordMissionMagicHit(stats.magic);
        NotifyConfirmedMagicHit(attacker, attackerId);
        OnAcceptedPerkHit(stats, perkSource, attackerId);
        if(IsAlive && stats.visionBooksEmpowered && stats.magic==MagicType.Blade)
        {
            EmpoweredBladeSlowStacks=Mathf.Min(3,(TimerIsActive(EmpoweredBladeSlowTimer)?EmpoweredBladeSlowStacks:0)+1);
            EmpoweredBladeSlowTimer=TickTimer.CreateFromSeconds(Runner,2f);
        }
        if (IsAlive && stats.magic == MagicType.Curse) ApplyWound(stats);
        if (IsAlive && stats.effect == MagicEffectKind.MagicStorm) ApplyStormSlow(stats);
        if (IsAlive && stats.effect == MagicEffectKind.SlowDamage)
            ApplySlow(stats.movementMultiplier, stats.effectDuration);
        if (stats.effect == MagicEffectKind.LifeSteal && stats.healOnHit > 0f)
            FindPlayer(attacker)?.RestoreHealth(stats.healOnHit,attacker);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PresentLockComplete(MagicType magic)
    {
        presentation ??= GetComponent<CombatPresentation>();
        // None is the ordered cancellation event, including release and changing targets.
        if (magic == MagicType.None) presentation?.ClearLockCompleteVfx();
        else presentation?.ShowLockComplete(magic);
    }

    // Equal endpoints are common for projectile/channel casts. Preserve exact coordinates,
    // but do not serialize the same vector twice or the old unused float argument.
    private void PresentCast(MagicType magic, Vector3 origin, Vector3 end, bool empowered = false)
    {
        if (origin.Equals(end)) RPC_PresentCastAt(magic, origin, empowered);
        else RPC_PresentCastBeam(magic, origin, end, empowered);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PresentCastAt(MagicType magic, Vector3 origin, bool empowered)
    {
        ApplyCastPresentation(magic, origin, origin, empowered);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PresentCastBeam(MagicType magic, Vector3 origin, Vector3 end, bool empowered)
    {
        ApplyCastPresentation(magic, origin, end, empowered);
    }

    private void ApplyCastPresentation(MagicType magic, Vector3 origin, Vector3 end, bool empowered)
    {
        presentation ??= GetComponent<CombatPresentation>();
        presentation?.ShowCast(magic, origin, end, empowered);
    }

    private void ApplySlow(float multiplier, float duration)
    {
        if (!Object.HasStateAuthority)
            return;

        SlowMultiplier = Mathf.Clamp(multiplier, 0.05f, 1f);
        SlowTimer = TickTimer.CreateFromSeconds(Runner, StatusPerkDuration(duration));
    }

    private void ApplyHitStun(float duration)
    {
        if (!Object.HasStateAuthority || duration <= 0f)
            return;

        HitStunTimer = TickTimer.CreateFromSeconds(Runner, duration);
    }

    public void TakeDamage(
        float damage,
        PlayerRef attacker,
        MagicType sourceMagic = MagicType.None,
        bool canBeParried = true,
        float knockbackForce = 0f,
        float hitStunSeconds = -1f,
        NetworkId attackerId = default)
    {
        if (!Object.HasStateAuthority || !IsAlive || damage <= 0f ||
            (BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive))
            return;
        if (IsDamageProtected) return;

        if (canBeParried && attacker != PlayerRef.None && IsParrying)
        {
            RegisterParry(Vector3.zero, attacker, attackerId);
            return;
        }

        if (CatTutorialDirector.TrainingSessionActive && !IsTestBot) return;

        if (TryBlockFestivalDamage()) return;

        if (IsBound) damage *= 1f + BindingDamageBonus;

        LastAttacker = attacker;
        LastDamageMagic = sourceMagic;
        LastReceivedDamage = damage;
        HitSequence++;
        NotifyDamageDirection(attacker, attackerId);
        float hpBefore = NowHp;
        NowHp = Mathf.Max(NowHp - damage, (testBot != null && testBot.Immortal) || HasFestivalClimaxProtection() ? 1f : 0f);
        if (testBot == null)
            PlayerData.FindPerkData(Runner, ParticipantRef)?.RecordBattleDamage(attacker, hpBefore - NowHp);
        PlayerData.FindPerkData(Runner,attacker)?.AwardPerkDamage(this, hpBefore-NowHp, lifeStartMaxHp > 0f ? lifeStartMaxHp : MaxHp);
        ApplyHitStun(hitStunSeconds >= 0f ? hitStunSeconds : defaultHitStunSeconds);
        ApplyKnockbackFrom(attacker, knockbackForce);
        SyncHealthToPlayerData();

        if (NowHp <= 0f)
            Die();
    }

    private void NotifyDamageDirection(PlayerRef attacker, NetworkId attackerId)
    {
        if (!Object.HasStateAuthority || testBot != null || IsMatchBot || ParticipantRef == PlayerRef.None) return;
        Player source = null;
        if (!attackerId.Equals(default(NetworkId)))
        {
            // NetworkId also identifies bots, which do not have a PlayerRef.
            // Never substitute a respawned character if this exact shooter has disappeared.
            if (Runner.TryFindObject(attackerId, out NetworkObject sourceObject) && sourceObject != null && sourceObject.IsValid)
                source = sourceObject.GetComponent<Player>();
        }
        else if (attacker != PlayerRef.None) source = FindPlayer(attacker);
        if (source == null || source == this || source.Object == null || !source.Object.IsValid || source.TeamIndex == TeamIndex)
            return;
        // Snapshot on the authority at impact time, not at cast time or RPC reception time.
        RPC_ReceivedDamageDirection(source.LockAimPoint);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority, Channel = RpcChannel.Reliable)]
    private void RPC_ReceivedDamageDirection(Vector3 attackerPositionAtHit)
    {
        if (Object == null || !Object.IsValid || !Object.HasInputAuthority) return;
        BattleHud.ShowReceivedDamage(this, attackerPositionAtHit);
    }

    // Runs after an accepted damage/status hit, including lethal hits and immortal dummies.
    // Do not use IsEnemyOf here: it excludes a victim that just died from this hit.
    private void NotifyConfirmedMagicHit(PlayerRef attacker, NetworkId attackerId, bool lethal = false)
    {
        if (Object == null || !Object.HasStateAuthority) return;
        if (!lethal && !IsAlive) return; // Die already sent the stronger kill confirmation.
        Player source = null;
        if (!attackerId.Equals(default(NetworkId)))
        {
            if (Runner.TryFindObject(attackerId, out NetworkObject sourceObject) && sourceObject != null && sourceObject.IsValid)
                source = sourceObject.GetComponent<Player>();
        }
        else if (attacker != PlayerRef.None) source = FindPlayer(attacker);
        if (source == null || source == this || source.Object == null || !source.Object.IsValid ||
            !source.Object.HasStateAuthority || source.ParticipantRef == PlayerRef.None) return;
        bool enemy = TeamIndex > 0 && source.TeamIndex > 0
            ? TeamIndex != source.TeamIndex : ParticipantRef != source.ParticipantRef;
        if (!enemy || (!lethal && source.TimerIsActive(source.nextHitMarkerFeedback))) return;
        source.NotifyAllyHitVoice();
        if (source.IsMatchBot) return;
        // Coalesce same-tick AOE / very fast beam hits. No per-frame polling or broadcasts.
        source.nextHitMarkerFeedback = TickTimer.CreateFromSeconds(Runner, 0.05f);
        source.RecordCatAttack(lethal);
        source.RPC_ConfirmedMagicHit(lethal);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority, Channel = RpcChannel.Reliable)]
    private void RPC_ConfirmedMagicHit(bool lethal)
    {
        if (Object == null || !Object.IsValid || !Object.HasInputAuthority) return;
        // Confirmed by authority, played only on the killer's client. Independent
        // of HUD visibility/alive state so a delayed projectile kill still rings.
        if (lethal) BattleAudio.Play(BattleSound.KillConfirmed, local: true);
        BattleHud.ShowHitMarker(this, lethal);
        BattleFacePortrait.ConfirmedHit(this, lethal);
    }

    private void ApplyKnockbackFrom(PlayerRef attacker, float knockbackForce)
    {
        if (knockbackForce <= 0f)
            return;

        Player attackerPlayer = FindPlayer(attacker);
        if (attackerPlayer == null)
            return;

        Vector3 direction = transform.position - attackerPlayer.transform.position;
        if (direction.sqrMagnitude < 0.001f)
            direction = transform.forward;

        KnockbackVelocity = direction.normalized * knockbackForce;
    }

    private void ApplyKnockback()
    {
        // GoForward can kill this player through a wall-hit callback or counter-ram
        // in the same input tick. Die disables the controller before we get here.
        if (!IsAlive || !gameObject.activeInHierarchy ||
            (characterController != null && (!characterController.enabled || !characterController.gameObject.activeInHierarchy)) ||
            KnockbackVelocity.sqrMagnitude <= 0.001f)
            return;

        Vector3 delta = ConstrainMapMovement(KnockbackVelocity * Runner.DeltaTime);
        if (characterController != null)
            characterController.Move(delta);
        else
            transform.position += delta;

        KnockbackVelocity = Vector3.MoveTowards(
            KnockbackVelocity,
            Vector3.zero,
            knockbackDamping * Runner.DeltaTime
        );
    }

    private void RegisterParry(Vector3 incomingDirection, PlayerRef attacker, NetworkId attackerId, Vector3? impactPoint = null)
    {
        ResolveBotParryOutcome(true);
        PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordTitleBlock(attacker);
        PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordMission(MissionObjective.ParrySuccess);
        // A confirmed block lets the next input restart parry immediately; missed attempts retain their cooldown.
        ParryCooldown = TickTimer.None;
        // Reverse the actual travel vector, not the shooter's current location (homing shots can curve).
        Vector3 facing = -incomingDirection.normalized;
        if (!IsFiniteDirection(facing) || facing.sqrMagnitude < .0001f)
        {
            Player source = Runner.TryFindObject(attackerId, out NetworkObject obj) && obj != null
                ? obj.GetComponent<Player>() : FindPlayer(attacker);
            facing = source != null ? (source.LockAimPoint - LockAimPoint).normalized : transform.forward;
        }
        ParryFacingDirection = IsFiniteDirection(facing) && facing.sqrMagnitude > .0001f ? facing.normalized : transform.forward;
        Vector3 offset = impactPoint.HasValue ? impactPoint.Value - LockAimPoint : Vector3.zero;
        ParryHitOffset = IsFiniteDirection(offset) && offset.sqrMagnitude > .0001f ? offset : ParryFacingDirection;
        ParrySequence++;
        RPC_ParryShieldHit(ParryFacingDirection, ParryHitOffset);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.Reliable)]
    private void RPC_ParryShieldHit(Vector3 facing, Vector3 hitOffset)
    {
        if (presentation == null) presentation = GetComponent<CombatPresentation>();
        if (presentation != null) presentation.ShowParryImpact(facing, hitOffset);
    }

    private Player FindPlayer(PlayerRef playerRef)
    {
        return FindInRunner(Runner, playerRef);
    }

    // Battle spawning registers exactly one current character with SetPlayerObject.
    // Avoid allocating scene-wide arrays, including for area damage and mine ticks.
    public static Player FindInRunner(NetworkRunner runner, PlayerRef playerRef)
    {
        return runner != null && runner.IsRunning &&
            BattleParticipants.TryGetPlayerObject(runner, playerRef, out NetworkObject playerObject) &&
            playerObject != null && playerObject.IsValid
            ? playerObject.GetComponent<Player>() : null;
    }


    private void InitializeTestBot()
    {
        MaxHp = Mathf.Max(1f, testBot.MaximumHealth);
        NowHp = MaxHp;
        MaxAp = NowAp = 100f;
        TeamIndex = testBot.Team;
        IsAlive = true;
        Magic1 = testBot.AttackMagic;
        Magic2 = MagicType.None;
        CurrentMagicSlot = 1;
        SlowMultiplier = 1f;
        Speed = 0f;
        SpeedStage = 0;
        LoadoutVersion = 1;
    }

    // Publish bot aiming through the same replicated target/progress used by player threat UI.
    public bool UpdateTestBotAim(MagicType magic, Player target, float progress)
    {
        if (testBot == null || Object == null || !Object.IsValid || !Object.HasStateAuthority) return false;
        if (!IsAlive || IsHitStunned || BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive ||
            target == null || target.Object == null || !target.Object.IsValid || target.Runner != Runner ||
            !target.IsTargetableBy(this))
        { ClearLockTargetInternal(); return false; }
        MagicStatEntry stats = GetMagicStats(magic);
        if (!stats.requiresTarget || stats.TargetsAllies || stats.projectileSpeed <= 0f || !magicProjectilePrefab.IsValid ||
            (target.LockAimPoint - LockAimPoint).sqrMagnitude > stats.range * stats.range * LockRangeMultiplier * LockRangeMultiplier || !HasLineOfSight(target))
        { ClearLockTargetInternal(); return false; }
        if (!LockTargetId.Equals(target.Object.Id)) ClearLockTargetInternal();
        Magic1 = magic;
        LockTargetId = target.Object.Id;
        LockProgress = Mathf.Clamp01(progress);
        IsFullyLocked = LockProgress >= 1f;
        Vector3 direction = target.LockAimPoint - LockAimPoint;
        if (direction.sqrMagnitude > .001f) transform.rotation = Quaternion.LookRotation(direction);
        return true;
    }

    // Called only by the host-driven test bot. No user input/PlayerData or match slot is required.
    public bool FireTestBotMagic(MagicType magic, Player target)
    {
        if (testBot == null || !Object.HasStateAuthority || !IsAlive || IsHitStunned ||
            BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive ||
            target == null || target.Runner != Runner || !target.IsTargetableBy(this)) return false;
        MagicStatEntry stats = GetMagicStats(magic);
        // Value-type copy: existing player/table balance and already launched shots are untouched.
        stats.damage = testBot.ResolveMagicDamage(stats.damage);
        if (!stats.requiresTarget || stats.projectileSpeed <= 0f || !magicProjectilePrefab.IsValid ||
            (target.LockAimPoint - LockAimPoint).sqrMagnitude > stats.range * stats.range * LockRangeMultiplier * LockRangeMultiplier ||
            !HasLineOfSight(target)) return false;
        Vector3 direction = target.LockAimPoint - LockAimPoint;
        if (direction.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(direction);
        LastCastMagic = magic;
        CastSequence++;
        LaunchMagic(stats, target);
        return true;
    }

    private void Die()
    {
        if (!IsAlive)
            return;

        StopChannel();
        IsAlive = false;
        KnockbackVelocity = Vector3.zero;
        CobraActive = false;
        ResetItemBoost();
        FlareProtection = TickTimer.None;
        ResetBladeState();
        ResetBasicAttack();
        CancelBladeRain();
        ResetMeowFestival();
        ResetVisionEffects();
        timeFieldHealing = timeFieldHealElapsed = 0f;
        StopMagicStorm();
        RespawnTimer = testBot == null && BattleManager.Instance != null
            ? TickTimer.CreateFromSeconds(Runner, BattleManager.Instance.RespawnDelaySeconds)
            : TickTimer.None;
        IsReturningToMap = false;
        IsBoosting = false;
        if (characterController != null)
            characterController.enabled = false;
        Speed = 0f;
        SpeedStage = 0;
        pendingMagic = MagicType.None;
        DeathSequence++;
        ClearLockTargetInternal();
        NotifyConfirmedMagicHit(LastAttacker, default, true);
        if (testBot == null) BattleManager.Instance?.PlayerKilled(ParticipantRef, LastAttacker);
    }

    private void SyncHealthToPlayerData()
    {
        NotifyHealthChanged(); // Host UI is event-driven too, including training dummies.
        if (testBot != null) return;
        PlayerData data = NetworkGameManager.Instance?.GetPlayerData(ParticipantRef);
        data?.SetBattleHealth(MaxHp, NowHp);
    }

    private void SyncApToPlayerData()
    {
        if (!Object.HasStateAuthority || testBot != null) return;
        PlayerData data = NetworkGameManager.Instance?.GetPlayerData(ParticipantRef);
        if (data == null) return;
        bool changed = data.BattleCurrentAp != NowAp || data.BattleMaxAp != MaxAp ||
            data.BattleApRecoveryPerSecond != ApRecoveryPerSecond;
        if (!changed) return;
        bool endpoint = NowAp <= 0f || NowAp >= MaxAp || data.BattleMaxAp != MaxAp;
        if (!endpoint && !nextInfoApSync.ExpiredOrNotRunning(Runner)) return;
        nextInfoApSync = TickTimer.CreateFromSeconds(Runner, Mathf.Max(0.05f, infoApSyncInterval));
        data.SetBattleAp(MaxAp, NowAp, ApRecoveryPerSecond);
    }

    private void NotifyManaFailure()
    {
        if (Object != null && Object.HasStateAuthority && !IsMatchBot && ParticipantRef != PlayerRef.None)
            RPC_InsufficientMana();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority, Channel = RpcChannel.Reliable)]
    private void RPC_InsufficientMana()
    {
        BattleHud.ShowInsufficientMana(this);
    }

    public bool TryConsumeAp(float amount)
    {
        if (!Object.HasStateAuthority)
            return false;

        amount = Mathf.Max(0f, amount);
        if (NowAp < amount)
        {
            NotifyManaFailure();
            return false;
        }

        NowAp -= amount;
        SyncApToPlayerData();
        return true;
    }

    private bool TryConsumeMovementAp(float amount)
    {
        // Only boost uses predicted spending. Magic costs and damage stay on the host.
        // NowAp is networked, so each rollback starts from authoritative mana again.
        if (!SimulatesMovement) return false;
        amount = Mathf.Max(0f, amount);
        if (NowAp < amount) return false;
        NowAp -= amount;
        return true;
    }

    public void RestoreAp(float amount)
    {
        if (!Object.HasStateAuthority || amount <= 0f)
            return;

        NowAp = Mathf.Min(MaxAp, NowAp + amount * FestivalRecoveryBonus);
        SyncApToPlayerData();
    }

    private void RegenerateAp()
    {
        if (RainCharging || IsChanneling || (SelectedMagicStats.IsChanneled && previousButtons.IsSet(PlayerInputButton.Lock)) ||
            MaxAp <= 0f || NowAp >= MaxAp)
            return;

        NowAp = Mathf.Min(MaxAp, NowAp + Mathf.Max(0f, EffectiveManaRecoveryPerSecond) * Runner.DeltaTime);
    }

    public void ReportBattleSceneReady()
    {
        if (Object != null && Object.IsValid && Object.HasInputAuthority && IsPresentationReady)
            RPC_ReportBattleSceneReady();
    }

    public void RequestBattleStart()
    {
        if (Object != null && Object.IsValid && Object.HasInputAuthority)
            RPC_RequestBattleStart();
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_ReportBattleSceneReady()
    {
        BattleFlag.Instance?.MarkPlayerReady(ParticipantRef);
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_RequestBattleStart()
    {
        BattleFlag.Instance?.RequestStart();
    }

    public void SetLockTarget(NetworkObject target)
    {
        enemyLockOn targeting = GetComponent<enemyLockOn>();
        if (Object.HasInputAuthority && target != null && targeting != null &&
            targeting.CanLockTarget(target.GetComponent<Player>()) &&
            targeting.TryGetAlignedAim(out Vector3 direction))
            RPC_SetLockTarget(target.Id, direction);
    }

    public void ClearLockTarget()
    {
        if (Object.HasInputAuthority)
            RPC_ClearLockTarget();
    }

    public bool HasLockTarget(NetworkObject target)
    {
        return target != null && LockTargetId.Equals(target.Id);
    }

    // HUD lookup uses Fusion's registry, not a scene-wide allocating search.
    public Player GetDisplayedLockTarget()
    {
        if (!CanAcquireMagicTarget() ||
            !Runner.TryFindObject(LockTargetId, out NetworkObject target) || target == null)
            return null;
        return target.GetComponent<Player>();
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_SetLockTarget(NetworkId targetId, Vector3 desiredDirection)
    {
        if (BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive ||
            !CanAcquireMagicTarget() || !SelectedMagicStats.UsesLockIndicator || !IsFiniteDirection(desiredDirection))
        {
            ClearLockTargetInternal();
            return;
        }
        if (!Runner.TryFindObject(targetId, out NetworkObject targetObject) || targetObject == null)
        {
            ClearLockTargetInternal();
            return;
        }

        if (!TryGetMagicTarget(targetId, out _, out _, out _))
        {
            ClearLockTargetInternal();
            return;
        }

        if (!LockTargetId.Equals(targetId))
        {
            ClearLockTargetInternal();
            LockTargetId = targetId;
        }
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_ClearLockTarget()
    {
        ClearLockTargetInternal();
    }

    private bool TryGetValidLockTarget(out Player target)
    {
        target = null;
        if (!Runner.TryFindObject(LockTargetId, out NetworkObject targetObject) || targetObject == null)
            return false;

        target = targetObject.GetComponent<Player>();
        if (!IsValidLockTarget(target))
        {
            target = null;
            return false;
        }

        return true;
    }

    private bool IsValidLockTarget(Player target) => IsValidLockTarget(target, SelectedMagicStats);

    private bool IsValidLockTarget(Player target, MagicStatEntry stats)
    {
        Vector3 forward = stats.TargetsAllies && IsFiniteDirection(castAimDirection) && castAimDirection.sqrMagnitude > .0001f
            ? castAimDirection : transform.forward;
        if (target == null || !(stats.TargetsAllies ? IsHealingAlly(target) : target.IsTargetableBy(this)) ||
            Vector3.Dot(forward, target.LockAimPoint - LockAimPoint) < 0f)
            return false;

        float range = stats.range > 0f
            ? Mathf.Min(maxLockDistance, stats.range) : maxLockDistance;
        range *= LockRangeMultiplier;
        if (Vector3.SqrMagnitude(target.transform.position - transform.position) > range * range)
            return false;

        return HasLineOfSight(target);
    }

    private bool HasLineOfSight(Player target)
    {
        Vector3 origin = MagicCastPosition;
        Vector3 destination = target.LockAimPoint;
        Vector3 direction = destination - origin;
        float distance = direction.magnitude;
        if (distance <= 0.01f)
            return true;

        int count = Physics.RaycastNonAlloc(origin, direction / distance, lockHits,
            distance, lockObstructionMask, QueryTriggerInteraction.Ignore);
        RaycastHit[] hits = lockHits;
        // A full buffer may omit the nearest wall: preserve correct occlusion in
        // unusually dense geometry, rather than allowing a shot through a wall.
        while (count == hits.Length)
        {
            lockHits = hits = new RaycastHit[hits.Length * 2];
            count = Physics.RaycastNonAlloc(origin, direction / distance, hits, distance,
                lockObstructionMask, QueryTriggerInteraction.Ignore);
        }

        float nearestDistance = float.PositiveInfinity;
        Player nearestPlayer = null;
        bool nearestIsObstacle = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null || hit.collider.transform.IsChildOf(transform))
                continue;

            if (hit.distance >= nearestDistance)
                continue;

            nearestDistance = hit.distance;
            nearestPlayer = hit.collider.GetComponentInParent<Player>();
            nearestIsObstacle = nearestPlayer == null;
        }

        return !nearestIsObstacle && (nearestPlayer == null || nearestPlayer == target);
    }

    private void ClearLockTargetInternal(bool notifyAudioFailure = true)
    {
        // Includes loss of target/sight/range, not only an early button release.
        // Successful casts and slot changes deliberately clear the lock without failure.
        if (notifyAudioFailure && Object != null && Object.IsValid && Object.HasStateAuthority &&
            IsAlive && LockProgress > 0f && CastSequence == lockAudioCastSequence && CurrentMagicSlot == lockAudioSlot &&
            SelectedMagicStats.requiresTarget && !SelectedMagicStats.TargetsAllies &&
            BattleManager.Instance != null && BattleManager.Instance.IsGameplayActive)
            LockFailureSequence++;
        bool wasFullyLocked = IsFullyLocked;
        LockTargetId = default;
        LockProgress = 0f;
        IsFullyLocked = false;
        if (wasFullyLocked && Object != null && Object.IsValid && Object.HasStateAuthority)
            RPC_PresentLockComplete(MagicType.None);
    }

    public void InterruptLock()
    {
        if (!Object.HasStateAuthority)
            return;

        ClearLockTargetInternal();
    }

    private void ClearAllLocksTargetingMe()
    {
        foreach (Player candidate in combatants)
        {
            if (candidate == null || candidate.Runner != Runner) continue;
            if (candidate == null || candidate == this || !candidate.Object.HasStateAuthority)
                continue;

            if (candidate.LockTargetId.Equals(Object.Id))
                candidate.ClearLockTargetInternal();
        }
    }

    public bool IsEnemyOf(Player other)
    {
        if (other == null || other == this || !IsAlive || !other.IsAlive ||
            (NetworkGameManager.Instance != null && NetworkGameManager.Instance.IsDeathMatch &&
             (ParticipantRef == PlayerRef.None || other.ParticipantRef == PlayerRef.None)))
            return false;

        if (TeamIndex > 0 && other.TeamIndex > 0)
            return TeamIndex != other.TeamIndex;

        return Object != null && other.Object != null &&
               ParticipantRef != other.ParticipantRef;
    }

    public bool IsTargetableBy(Player requester)
    {
        return requester != null && requester != this && IsAlive &&
               !IsStealthed && IsEnemyOf(requester);
    }


    private void PlayerTurn(NetworkInputData data, NetworkButtons buttons)
    {
        // In-flight packets still contain the pre-portal camera direction. Wait until
        // the owner has observed the exit and reset its camera, including during replay.
        if (data.portalExitSequence != PortalExitSequence) return;
        if (data.freeLook)
        {
            currentAimTurnSpeed = currentTurnSpeed = 0f;
            return;
        }
        if (data.steerToAim && IsFiniteDirection(data.aimDirection) && data.aimDirection.sqrMagnitude > 0.0001f)
        {
            Vector3 forward = data.aimDirection.normalized;
            Vector3 up = IsFiniteDirection(data.aimUp) ? data.aimUp : transform.up;
            up = Vector3.ProjectOnPlane(up, forward);
            if (up.sqrMagnitude < 0.0001f)
                up = Vector3.ProjectOnPlane(transform.up, forward);
            if (up.sqrMagnitude < 0.0001f)
                up = Vector3.ProjectOnPlane(transform.right, forward);
            Quaternion desired = Quaternion.LookRotation(forward, up.normalized);
            float angle = Quaternion.Angle(transform.rotation, desired);
            float targetRate = angle > 0.01f ? SteeringTurnRate : 0f;
            float response = targetRate > currentAimTurnSpeed ? turnAccel : returnSpeed;
            currentAimTurnSpeed = Mathf.Lerp(currentAimTurnSpeed, targetRate,
                1f - Mathf.Exp(-Mathf.Max(0.01f, response) * Runner.DeltaTime));
            transform.rotation = Quaternion.RotateTowards(transform.rotation, desired,
                Mathf.Max(0f, currentAimTurnSpeed) * Runner.DeltaTime);
            // Only needed if the user switches back to legacy control mode.
            currentPitch = NormalizePitch(transform.eulerAngles.x);
            currentYaw = transform.eulerAngles.y;
            currentTurnSpeed = 0f;
            return;
        }
        currentAimTurnSpeed = 0f;
        currentPitch -= data.look.y * mousePitchSensitivity * GetTurnMultiplier();
        currentPitch = Mathf.Clamp(currentPitch, -maxPitch, maxPitch);

        float effectiveTurnSpeed = turnSpeed * GetTurnMultiplier();
        if (buttons.IsSet(PlayerInputButton.TurnLeft))
            currentTurnSpeed = Mathf.Lerp(currentTurnSpeed, -effectiveTurnSpeed, turnAccel * Runner.DeltaTime);
        else if (buttons.IsSet(PlayerInputButton.TurnRight))
            currentTurnSpeed = Mathf.Lerp(currentTurnSpeed, effectiveTurnSpeed, turnAccel * Runner.DeltaTime);
        else
            currentTurnSpeed = Mathf.Lerp(currentTurnSpeed, 0f, returnSpeed * Runner.DeltaTime);

        currentYaw += currentTurnSpeed * Runner.DeltaTime;
        transform.rotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
    }

    private static bool IsFiniteDirection(Vector3 value)
    {
        return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
               !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
               !float.IsNaN(value.z) && !float.IsInfinity(value.z) && value.sqrMagnitude <= 4f;
    }

    private static float NormalizePitch(float eulerPitch)
    {
        return eulerPitch > 180f ? eulerPitch - 360f : eulerPitch;
    }

    private void GoForward(Vector3? flightDirection = null)
    {
        if (!IsAlive || !gameObject.activeInHierarchy ||
            (characterController != null && (!characterController.enabled || !characterController.gameObject.activeInHierarchy))) return;
        Vector3 start = transform.position;
        Vector3 velocity = (flightDirection ?? transform.forward) * Speed;
        Vector3 movement = ConstrainMapMovement(velocity * Runner.DeltaTime);
        if (characterController != null)
            characterController.Move(movement);
        else
            transform.position += movement;
        // CharacterController.Move invokes collision callbacks synchronously.
        if (!IsAlive) return;
        TryRam(start, transform.position, velocity);
        LastFlightVelocity = (transform.position - start) / Mathf.Max(.001f, Runner.DeltaTime);
    }

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (Object == null || !Object.IsValid || !SimulatesMovement || !IsAlive || IsReturningToMap ||
            BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive || hit.collider == null)
            return;

        // Keep floor/ceiling contacts and other players/projectiles out of wall-impact handling.
        if (Mathf.Abs(hit.normal.y) > 0.5f || Vector3.Dot(hit.moveDirection, hit.normal) >= -0.01f ||
            hit.collider.GetComponentInParent<Player>() != null || hit.collider.GetComponentInParent<MagicProjectile>() != null)
            return;

        // CharacterController.Move already resolves the solid wall and slides along
        // it. A side graze must not turn that slide into a stage reset/damage event.
        // Do not disable collision or issue another Move from this callback.
        if (IsSideWallGraze(hit)) return;

        bool continuingContact = TimerIsActive(WallContactTimer);
        WallContactTimer = TickTimer.CreateFromSeconds(Runner, .25f);
        var flightTable = FlightCombatTable.Default;
        float impactSpeed = Vector3.Dot(LastFlightVelocity, -hit.normal);
        bool freshImpact = !continuingContact && impactSpeed >=
            (flightTable != null ? flightTable.minimumWallImpactSpeed : 3f);
        if(Object.HasStateAuthority&&freshImpact)
            PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordTitleObstacleContact();

        // Stage, not absolute speed: slower brooms, flag carriers and slowed players
        // follow the same rule. Boosting a lower stage does not make it a crash.
        if (Mathf.Abs(SpeedStage) != 3) return;

        // Stop on BOTH the host and predicting owner. Subsequent contacts see stage 0.
        SpeedStage = 0;
        Speed = 0f;
        IsBoosting = false;
        DashWindupTimer = TickTimer.None;
        BurstBoostTimer = TickTimer.None;
        boostNeedsRelease = true; // Release Shift before another burst after hitting a wall.
        if (Vector3.Dot(KnockbackVelocity, hit.normal) < 0f)
            KnockbackVelocity = Vector3.ProjectOnPlane(KnockbackVelocity, hit.normal);

        // Health remains host-authoritative. Multiple contacts in one Move cannot apply repeated damage.
        if (!Object.HasStateAuthority || !freshImpact || TimerIsActive(WallDamageTimer) || IsDamageProtected)
            return;

        WallDamageTimer = TickTimer.CreateFromSeconds(Runner, Mathf.Max(wallDamageCooldown,
            flightTable != null ? flightTable.wallCrashGraceSeconds : 3f));
        if (FlightCombatTable.Default != null && FlightCombatTable.Default.dropFlagOnWallCrash) DropCarriedFlag();
        RPC_PlayBattleSound(BattleSound.WallCrash);
        PlayerData.FindPerkData(Runner, ParticipantRef)?.RecordWallCrash();
        TakeDamage(wallDamage, PlayerRef.None);
    }

    private bool IsSideWallGraze(ControllerColliderHit hit)
    {
        if (wallSlideSideRatio <= 0f || characterController == null) return false;
        Vector3 scale = transform.lossyScale;
        float radius = characterController.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        if (radius <= .0001f) return false;
        // Each half of the body has width radius. Ignore the outer half of each
        // half at the default 0.5 ratio, independent of model/world scale.
        float toleratedWidth = radius * Mathf.Clamp(wallSlideSideRatio, 0f, .8f);
        Vector3 center = transform.TransformPoint(characterController.center);
        float lateralContact = Mathf.Abs(Vector3.Dot(hit.point - center, transform.right));
        if (lateralContact < radius - toleratedWidth) return false;
        // A front-facing wall remains a crash, even if its first contact is a mesh seam
        // near the side of the capsule. Only actual oblique/side contacts qualify.
        float headOn = -Vector3.Dot(hit.moveDirection.normalized, hit.normal);
        float sideNormal = Mathf.Abs(Vector3.Dot(hit.normal, transform.right));
        return headOn < .85f && sideNormal >= .5f;
    }

    public override void Render()
    {
        if (!diagnosticFirstRender) { diagnosticFirstRender = true; RespawnWorkTimer.Mark("Player.FirstRender", this); }
        if (!IsAlive && !diagnosticDeath) { diagnosticDeath = true; RespawnWorkTimer.Mark("Player.DeathObserved", this); }
        UpdatePredictedWandRelease();
        if (!IsAlive && DeathSequence > 0 && characterController != null)
            characterController.enabled = false;
        ApplyReplicatedLoadout();
        ApplyEquipmentSlot();
        ApplyCombatAnimation();
        RenderMeowFestival();
        RenderBladeRain();
        RenderThunderSlowAura();
    }

    private void Update()
    {
        // Remove only last frame's cosmetic offset before Animator evaluates the new pose.
        // This also prevents drift if animation is disabled or culled.
        headLook.RestorePose();
        bladeSwing.RestorePose();
    }

    private void LateUpdate()
    {
        if (!networkSpawned || Object == null || !Object.IsValid) return;
        UpdateAreaAimPreview();
        bool canLook = Object != null && Object.IsValid && IsAlive && !IsTestBot &&
            BattleManager.Instance != null && BattleManager.Instance.IsGameplayActive &&
            !IsReturningToMap && !IsHitStunned;
        Vector2 angles = canLook ? HeadLookAngles : Vector2.zero;
        if (canLook && Object.HasInputAuthority)
        {
            // Local head responds at display rate, independently of tick / network latency.
            angles = !CombatPresentation.MenuOpen && localCameraFollow != null &&
                !localCameraFollow.IsBoundaryPresentationActive &&
                localCameraFollow.TryGetSteeringInput(out Vector3 aim, out _)
                ? headLook.GetAngles(transform, aim) : Vector2.zero;
        }
        bladeSwing.Apply(transform, animator, Object != null && Object.IsValid ? BladeSwingSequence : 0,
            Object != null && Object.IsValid ? BladeSwingStep : 0,
            canLook && !IsParrying && CurrentMagicSlot != 3 && LastCastMagic == MagicType.Blade && (CurrentMagicSlot == 0 || GetSelectedMagic() == MagicType.Blade), Time.deltaTime * TimeFieldSpeed, MagicCastAnchor);
        headLook.Apply(transform, animator, angles, canLook, Time.deltaTime);
        presentation?.UpdateBladeWeaponVfx();
    }

    private void OnDisable()
    {
        CancelBotParryTelemetry("disabled");
        ClearThunderSlowAura();
        manaBuffContacts.Clear();
        ClearAreaAimPreview();
        if (festivalVisual != null) festivalVisual.Hide();
        if (rainVisual != null) rainVisual.Hide();
        headLook.Reset();
        bladeSwing.Reset();
        broomAnimation.Reset();
        equipment?.SetWeaponVisible(true);
    }

    private void ApplyReplicatedLoadout()
    {
        if (LoadoutVersion <= 0 || renderedLoadoutVersion == LoadoutVersion)
            return;

        if (testBot != null) { renderedLoadoutVersion = LoadoutVersion; return; }
        equipment ??= GetComponent<PlayerEquipment>();
        if (equipment == null)
        {
            Debug.LogError("ChPrefab has no PlayerEquipment.", this);
            return;
        }

        equipment.ApplyLoadout(Hat, Broom, Magic1, Magic2);

        appearance ??= GetComponent<PlayerAppearance>();
        appearance?.ApplyPlayerConfig(AppearanceConfig);
        renderedLoadoutVersion = LoadoutVersion;
    }

    private void ApplyEquipmentSlot()
    {
        if (lastMagicSlot == CurrentMagicSlot)
            return;

        lastMagicSlot = CurrentMagicSlot;
        equipment ??= GetComponent<PlayerEquipment>();
        equipment?.ChangeMagic(CurrentMagicSlot);
    }

    private void ApplyCombatAnimation()
    {
        if (Object == null || !Object.IsValid || LoadoutVersion <= 0) return;
        BattleManager battle = BattleManager.Instance;
        BroomAnimationSnapshot snapshot = new BroomAnimationSnapshot
        {
            AttackRaiseSeconds = broomAnimation.GetAttackRaiseSeconds(predictedRaisePending ? predictedRaiseStats :
                GetMagicStats(pendingMagic != MagicType.None ? pendingMagic : CurrentMagicSlot == 0 ? LastCastMagic : GetSelectedMagic())),
            Alive = IsAlive,
            Intro = battle != null && battle.UsesVersusPresentation && battle.Phase == BattleStartPhase.Intro,
            Playing = battle != null && battle.IsGameplayActive,
            TopSpeed = broomAnimation.UseFastPose(SpeedStage, Mathf.Abs(Speed) / Mathf.Max(1f, flightMaxSpeed)),
            Disarmed = CurrentMagicSlot == 3,
            Attacking = instantScopeArmed || predictedRaisePending || pendingMagic != MagicType.None || channelRaising || RainCharging || RainFiring || LockProgress > 0f || IsChanneling || areaAimArmed || bladeSwing.IsActive || IsMagicStormActive,
            Parrying = IsParrying,
            Respawning = TimerIsActive(RespawnAnimationTimer),
            WeaponKey = CurrentMagicSlot * 100 + (int)GetSelectedMagic(),
            CastSequence = CastSequence,
            HitSequence = HitSequence,
            DeathSequence = DeathSequence,
            ParryStartSequence = ParryStartSequence
        };
        // Render only: never replay animation triggers during Fusion resimulation.
        if (timeAnimationClock == null && animator != null)
            timeAnimationClock = TimeVfxSpeed.Bind(animator.gameObject, Runner, TeamIndex, false);
        broomAnimation.Render(animator, snapshot, Time.deltaTime * TimeFieldSpeed, hitReactionState, deathAnimationState);
        equipment?.SetWeaponVisible(broomAnimation.StaffVisible || bladeSwing.IsActive || IsBladeArmed);
    }

    private bool TimerIsActive(TickTimer timer)
    {
        return Runner != null && timer.IsRunning && !timer.Expired(Runner);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        CancelBotParryTelemetry("despawned");
        ClearThunderSlowAura();
        manaBuffContacts.Clear();
        networkSpawned = false;
        ClearAreaAimPreview();
        if (festivalVisual != null) festivalVisual.Hide();
        if (rainVisual != null) rainVisual.Hide();
        headLook.Reset();
        bladeSwing.Reset();
        broomAnimation.Reset();
        equipment?.SetWeaponVisible(true);
        combatants.Remove(this);
        if (LocalPlayer == this)
            LocalPlayer = null;
    }

    private void OnDestroy()
    {
        combatants.Remove(this);
        if (LocalPlayer == this) LocalPlayer = null;
    }
}
