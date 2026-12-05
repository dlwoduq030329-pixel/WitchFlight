using Fusion;
using UnityEngine;

public partial class Player
{
    public const int RainTargetCapacity = 4;
    [Networked] private bool RainCharging { get; set; }
    [Networked] private bool RainFiring { get; set; }
    [Networked] public float RainManaSpent { get; private set; }
    [Networked] public bool RainFocused { get; private set; }
    [Networked] public float RainChargeBudget { get; private set; }
    [Networked] public bool RainEmpowered { get; private set; }
    [Networked] public int RainTargetCount { get; private set; }
    [Networked] public int RainTargetRevision { get; private set; }
    [Networked, Capacity(RainTargetCapacity)] private NetworkArray<NetworkId> RainTargets => default;
    [Networked] private int RainVolleyCircles { get; set; }
    [Networked] public int RainVolleyStep { get; private set; }
    [Networked] private float RainCircleMana { get; set; }
    [Networked] private int RainCircleLimit { get; set; }
    private MagicStatEntry rainStats;
    private TickTimer rainNextWave;
    private bool rainNeedsRelease;
    private BladeRainVisual rainVisual;
    private FocusedBladeVisual focusVisual;
    // Blade focus (second perk) reuses RainCircleMana/RainCircleLimit as mana per summoned sword and sword cap.
    public int FocusBladeCount => !networkSpawned || !RainFocused || !RainCharging ? 0
        : Mathf.Clamp(Mathf.FloorToInt((RainManaSpent + .0001f) / Mathf.Max(1f, RainCircleMana)), 0, Mathf.Max(1, RainCircleLimit));
    public int FocusBladeCapacity => networkSpawned && RainFocused ? Mathf.Max(1, RainCircleLimit) : 0;
    public Vector3 FocusBladePosition(int index, int capacity)
    {
        float t = capacity <= 1 ? 0f : index / (capacity - 1f) * 2f - 1f;
        return MagicCastPosition + transform.rotation * new Vector3(t * 1.3f, .5f + (1f - Mathf.Abs(t)) * .4f, -.5f);
    }
    public bool IsRainCharging => networkSpawned && RainCharging;
    public int RainCircleCount => !networkSpawned || RainFocused ? 0 : RainFiring ? RainVolleyCircles : RainCharging
        ? Mathf.Clamp(Mathf.FloorToInt((RainManaSpent + .0001f) / Mathf.Max(1f, RainCircleMana)), 0, Mathf.Clamp(RainCircleLimit,2,16)) : 0;
    public NetworkId GetRainTarget(int index) => networkSpawned && index >= 0 && index < RainTargetCount ? RainTargets[index] : default;
    public bool HasRainTarget(NetworkId id)
    {
        for (int i=0;i<RainTargetCount;i++) if (RainTargets[i].Equals(id)) return true;
        return false;
    }
    private void ProcessBladeRain(NetworkInputData input, bool held, bool released)
    {
        if (!held) rainNeedsRelease = false;
        if (rainNeedsRelease) return;
        if (RainCharging ? RainFocused : SelectedMagicStats.focusedBlade)
        { ProcessFocusedBlade(input, held, released); return; }
        if (!RainCharging)
        {
            if (!held || TimerIsActive(MagicCooldowns[(int)MagicType.BladeRain])) return;
            SetInputLockTarget(input.lockTarget); UpdateLockCharge();
            if (!IsFullyLocked) return;
            rainStats = SelectedMagicStats;
            if (NowAp < rainStats.apCost) { NotifyManaFailure(); rainNeedsRelease=true; ClearLockTargetInternal(false); return; }
            RainCircleMana=rainStats.rainManaPerCircle; RainCircleLimit=rainStats.rainMaxCircles;
            RainCharging = true; RainManaSpent = 0; RainTargetCount = 1; RainVolleyStep = 0;
            RainTargets.Set(0,LockTargetId); RainTargetRevision++;
        }
        else PruneRainTargets(input);
        if (RainTargetCount == 0) { CancelBladeRain(); return; }
        if (released) { FireBladeRain(false); return; }
        if (!held) return;
        float reserve = Mathf.Max(0f,rainStats.apCost);
        float maximum = Mathf.Clamp(rainStats.rainMaxCircles,2,16) * Mathf.Max(1f,rainStats.rainManaPerCircle);
        float charge = Mathf.Min(Mathf.Max(0f,rainStats.rainManaPerSecond)*Runner.DeltaTime,
            Mathf.Max(0f,NowAp-reserve), Mathf.Max(0f,maximum-reserve-RainManaSpent));
        NowAp -= charge; RainManaSpent += charge;
        int slots = Mathf.Min(RainTargetCapacity,1+Mathf.FloorToInt((RainManaSpent+.0001f)/Mathf.Max(1f,rainStats.rainManaPerTarget)));
        if (RainTargetCount < slots && !HasRainTarget(input.rainCandidate) &&
            TryGetMagicTarget(input.rainCandidate,out _,out _,out _))
        {
            RainTargets.Set(RainTargetCount++,input.rainCandidate); RainTargetRevision++;
            RPC_PresentLockComplete(MagicType.BladeRain);
        }
        LockTargetId = RainTargets[0]; LockProgress = 1; IsFullyLocked = true;
        if (NowAp <= reserve+.0001f) FireBladeRain(true);
        else if (RainManaSpent+reserve >= maximum-.0001f) FireBladeRain(false);
    }
    // Second perk: lock on, then every perk-defined MP chunk spent while held summons one sword (up to the cap).
    // Release sends every sword homing at the locked target; MP that never became a sword is refunded.
    private void ProcessFocusedBlade(NetworkInputData input, bool held, bool released)
    {
        if (!RainCharging)
        {
            if (!held || TimerIsActive(MagicCooldowns[(int)MagicType.BladeRain]) || !magicProjectilePrefab.IsValid) return;
            SetInputLockTarget(input.lockTarget); UpdateLockCharge();
            if (!IsFullyLocked) return;
            rainStats = SelectedMagicStats;
            RainFocused = RainCharging = true;
            RainManaSpent = 0f; RainVolleyStep = 0;
            RainTargetCount = 1; RainTargets.Set(0, LockTargetId); RainTargetRevision++;
            RainCircleMana = Mathf.Max(1f, rainStats.perkSecond?.secondaryAmount ?? 30f);
            RainCircleLimit = Mathf.Clamp(Mathf.RoundToInt(rainStats.perkSecond?.condition ?? 3f), 1, 8);
            RainChargeBudget = RainCircleMana * RainCircleLimit;
        }
        else PruneRainTargets(input);
        if (RainTargetCount == 0) { RefundFocusedBlade(RainManaSpent); CancelBladeRain(); return; }
        LockTargetId = RainTargets[0]; IsFullyLocked = true;
        if (released) { FireFocusedBlade(); return; }
        if (!held) return;
        float charge = Mathf.Min(Mathf.Max(0f, rainStats.rainManaPerSecond) * Runner.DeltaTime,
            Mathf.Max(0f, NowAp), Mathf.Max(0f, RainChargeBudget - RainManaSpent));
        NowAp -= charge; RainManaSpent += charge;
        LockProgress = RainChargeBudget > 0f ? Mathf.Clamp01(RainManaSpent / RainChargeBudget) : 0f;
        // Each summoned sword plays its own "ching" in FocusedBladeVisual. Full charge or empty MP stays held until release.
    }
    private void RefundFocusedBlade(float amount)
    {
        if (amount > 0f) NowAp = Mathf.Min(Mathf.Max(0f, MaxAp), NowAp + amount);
    }
    private void FireFocusedBlade()
    {
        int swords = FocusBladeCount, capacity = FocusBladeCapacity;
        float swordMana = Mathf.Max(1f, RainCircleMana);
        RefundFocusedBlade(RainManaSpent - swords * swordMana);
        NetworkId id = RainTargets[0];
        Player victim = null; MagicProjectile summon = null;
        if (Runner.TryFindObject(id, out var obj) && obj != null && obj.IsValid)
        { victim = obj.GetComponent<Player>(); summon = obj.GetComponent<MagicProjectile>(); }
        bool valid = victim != null ? victim.IsTargetableBy(this) : summon != null && summon.IsSummonEnemyOf(this);
        if (swords <= 0 || !valid)
        {
            if (swords > 0) RefundFocusedBlade(swords * swordMana);
            CancelBladeRain(); rainNeedsRelease = true; return;
        }
        MagicStatEntry shotStats = PerkEffects.FocusBladeShot(rainStats, swordMana, 0f);
        PrepareVisionBooks(ref shotStats);
        LastCastMagic = MagicType.BladeRain; CastSequence++;
        shotStats.perkCast = CastSequence; shotStats.perkAttacker = ParticipantRef;
        shotStats.titleCastId = PlayerData.FindPerkData(Runner, ParticipantRef)?.RecordTitleCast(MagicType.BladeRain, false) ?? 0;
        Vector3 targetPoint = victim != null ? victim.LockAimPoint : summon.transform.position;
        for (int i = 0; i < swords; i++)
        {
            Vector3 origin = FocusBladePosition(i, capacity);
            Vector3 aim = targetPoint - origin;
            aim = aim.sqrMagnitude < .001f ? transform.forward : aim.normalized;
            var shot = Runner.Spawn(magicProjectilePrefab, origin, Quaternion.LookRotation(aim), ParticipantRef);
            if (shot != null) shot.GetComponent<MagicProjectile>().Initialize(this, victim, shotStats, aim, 0, victim == null ? id : default);
        }
        MagicCooldowns.Set((int)MagicType.BladeRain, TickTimer.CreateFromSeconds(Runner, Mathf.Max(0f, rainStats.cooldownSeconds)));
        PresentCast(MagicType.BladeRain, MagicCastPosition, targetPoint, shotStats.visionBooksEmpowered);
        CancelBladeRain();
        rainNeedsRelease = true;
    }
    private void PruneRainTargets(NetworkInputData input)
    {
        bool matching = input.rainTargetRevision == RainTargetRevision;
        bool changed = false;
        for (int i=RainTargetCount-1;i>=0;i--)
        {
            NetworkId id=RainTargets[i];
            bool visible = !matching || id.Equals(input.rainVisible0) || id.Equals(input.rainVisible1) ||
                id.Equals(input.rainVisible2) || id.Equals(input.rainVisible3);
            if (visible && TryGetMagicTarget(id,out _,out _,out _)) continue;
            for(int j=i;j<RainTargetCount-1;j++) RainTargets.Set(j,RainTargets[j+1]);
            RainTargets.Set(--RainTargetCount,default); changed=true;
        }
        if(changed) RainTargetRevision++;
    }
    private void FireBladeRain(bool lowMana)
    {
        if (!RainCharging || RainTargetCount <= 0 || !magicProjectilePrefab.IsValid) { CancelBladeRain(); return; }
        // Preserve a real-cost damage budget even if another action drained the reserved mana.
        float cost=Mathf.Min(NowAp,Mathf.Max(0f,rainStats.apCost));
        NowAp-=cost; RainManaSpent+=cost;
        if(lowMana) NotifyManaFailure();
        RainCharging=false; rainNeedsRelease=true;
        ClearLockTargetInternal(false);
        if(RainManaSpent<=0f) { CancelBladeRain(); return; }
        RainVolleyCircles=Mathf.Clamp(Mathf.FloorToInt((RainManaSpent+.0001f)/Mathf.Max(1f,rainStats.rainManaPerCircle)),1,16);
        rainStats.damage = RainManaSpent * rainStats.rainDamagePerMana;
        PrepareVisionBooks(ref rainStats);
        RainEmpowered=rainStats.visionBooksEmpowered;
        RainFiring=true; RainVolleyStep=0;
        MagicCooldowns.Set((int)MagicType.BladeRain,TickTimer.CreateFromSeconds(Runner,Mathf.Max(0,rainStats.cooldownSeconds)));
        LastCastMagic=MagicType.BladeRain; CastSequence++;
        rainStats.perkCast=CastSequence; rainStats.perkAttacker=ParticipantRef;
        rainStats.titleCastId=PlayerData.FindPerkData(Runner,ParticipantRef)?.RecordTitleCast(MagicType.BladeRain,false)??0;
        rainNextWave=TickTimer.CreateFromSeconds(Runner,.12f);
        PresentCast(MagicType.BladeRain,MagicCastPosition,MagicCastPosition,rainStats.visionBooksEmpowered);
        TickBladeRainVolley();
    }
    private void TickBladeRainVolley()
    {
        if(!Object.HasStateAuthority || !RainFiring) return;
        if(!IsAlive || IsHitStunned || BattleManager.Instance==null || !BattleManager.Instance.IsGameplayActive)
        { CancelBladeRain(); return; }
        if(!rainNextWave.ExpiredOrNotRunning(Runner)) return;
        if(RainVolleyStep>=10) { CancelBladeRain(); return; }
        for(int circle=0;circle<RainVolleyCircles;circle++)
        {
            int targetIndex=circle%RainTargetCount;
            NetworkId id=RainTargets[targetIndex];
            if(!Runner.TryFindObject(id,out var obj) || obj==null || !obj.IsValid) continue;
            Player victim=obj.GetComponent<Player>(); MagicProjectile summon=obj.GetComponent<MagicProjectile>();
            if(victim!=null ? !victim.IsTargetableBy(this) : summon==null || !summon.IsSummonEnemyOf(this)) continue;
            MagicStatEntry shotStats=rainStats;
            // All circles emit ten blades. Split the actual mana damage budget evenly per blade.
            shotStats.damage=rainStats.damage/(RainVolleyCircles*10);
            Vector3 origin=RainCirclePosition(circle);
            Vector3 aim=(victim!=null?victim.LockAimPoint:summon.transform.position)-origin;
            if (aim.sqrMagnitude < .001f) aim = transform.forward;
            var shot=Runner.Spawn(magicProjectilePrefab,origin,Quaternion.LookRotation(aim.normalized),ParticipantRef);
            if(shot!=null) shot.GetComponent<MagicProjectile>().Initialize(this,victim,shotStats,aim.normalized,0,victim==null?id:default);
        }
        RainVolleyStep++;
        rainNextWave=TickTimer.CreateFromSeconds(Runner,Mathf.Max(.01f,rainStats.rainBladeInterval));
    }
    public Vector3 RainCirclePosition(int index)
    {
        float spread=1f+index/4*.65f;
        Vector3 local=(index%4) switch
        {
            0=>new Vector3(-1.2f,.4f,-1f), 1=>new Vector3(1.2f,.4f,-1f),
            2=>new Vector3(-.85f,1.6f,-1.2f), _=>new Vector3(.85f,-.5f,-1.2f)
        };
        return LockAimPoint+transform.rotation*(local*spread);
    }
    private void CancelBladeRain()
    {
        if(Object==null || !Object.IsValid || !Object.HasStateAuthority) return;
        if (!RainCharging && !RainFiring && RainTargetCount==0 && RainManaSpent==0) return;
        ClearLockTargetInternal(false);
        RainCharging=RainFiring=false; RainTargetCount=0; RainManaSpent=0; RainVolleyCircles=0;
        RainEmpowered=false;
        RainFocused=false; RainChargeBudget=0f;
        RainTargetRevision++; rainNeedsRelease=previousButtons.IsSet(PlayerInputButton.Lock);
    }
    private void RenderBladeRain()
    {
        if(RainCircleCount>0 && rainVisual==null)
        {
            rainVisual=new GameObject("Blade Rain circles").AddComponent<BladeRainVisual>();
            rainVisual.transform.SetParent(transform,false); rainVisual.Initialize(this);
        }
        if(rainVisual!=null) rainVisual.Refresh();
        if(FocusBladeCount>0 && focusVisual==null)
        {
            focusVisual=new GameObject("Blade focus swords").AddComponent<FocusedBladeVisual>();
            focusVisual.transform.SetParent(transform,false); focusVisual.Initialize(this);
        }
        if(focusVisual!=null) focusVisual.Refresh();
    }
}
