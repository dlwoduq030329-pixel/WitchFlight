using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Local presentation only. Damage, stealth and projectile hits remain host-authoritative.
[DisallowMultipleComponent]
public sealed partial class CombatPresentation : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float deathFadeSeconds = 2f;
    [SerializeField, Min(0.01f)] private float hitFlashSeconds = 0.18f;
    [Header("Death magic readability (visual only)")]
    [SerializeField, Min(.01f)] private float darkBeamWidth = .95f;
    [SerializeField, Min(.05f)] private float darkBeamSeconds = .32f;
    [Header("Instant beam afterimage (visual only)")]
    [SerializeField, Min(0f)] private float instantBeamHoldSeconds = .15f;
    [SerializeField, Min(.01f)] private float instantBeamFadeSeconds = .25f;
    [SerializeField, Min(.01f)] private float darkCastScale = 1.35f;
    [Header("Mana potion pickup VFX")]
    [Tooltip("MP 포션 획득 시 재생할 외형 프리팹. NetworkObject 없이 제작하세요. 비우면 효과를 생성하지 않습니다.")]
    [SerializeField] private GameObject manaPotionVfxPrefab;
    [Tooltip("비우면 플레이어 루트에 부착합니다.")]
    [SerializeField] private Transform manaPotionVfxAnchor;
    [SerializeField] private Vector3 manaPotionVfxOffset = Vector3.up;
    [SerializeField] private Vector3 manaPotionVfxEuler;
    [SerializeField, Min(.01f)] private float manaPotionVfxScale = 1f;
    [SerializeField, Min(.05f)] private float manaPotionVfxDuration = 1.5f;
    private GameObject manaPotionVfx;
    private float manaPotionVfxUntil;

    [Header("ManaBuff area recovery VFX")]
    [Tooltip("ManaBuff 영역에 있는 동안 몸에 부착할 반복 재생 VFX. NetworkObject 없는 Loop 프리팹을 지정하세요. 비우면 생성하지 않습니다.")]
    [SerializeField] private GameObject manaBuffRecoveryVfxPrefab;
    [Tooltip("비우면 플레이어 루트에 부착합니다.")]
    [SerializeField] private Transform manaBuffRecoveryVfxAnchor;
    [SerializeField] private Vector3 manaBuffRecoveryVfxOffset = Vector3.up;
    [SerializeField] private Vector3 manaBuffRecoveryVfxEuler;
    [SerializeField, Min(.01f)] private float manaBuffRecoveryVfxScale = 1f;
    private GameObject manaBuffRecoveryVfx, manaBuffRecoverySource;
    private bool manaBuffRecoverySpawnAttempted;

    private void UpdateManaBuffRecoveryVfx()
    {
        if (owner == null || !owner.HasManaBuff || manaBuffRecoveryVfxPrefab == null)
        { ClearManaBuffRecoveryVfx(); return; }
        if (manaBuffRecoverySource != manaBuffRecoveryVfxPrefab) ClearManaBuffRecoveryVfx();
        if (manaBuffRecoveryVfx == null && !manaBuffRecoverySpawnAttempted)
        {
            manaBuffRecoverySource = manaBuffRecoveryVfxPrefab;
            manaBuffRecoverySpawnAttempted = true;
            Transform anchor = manaBuffRecoveryVfxAnchor != null ? manaBuffRecoveryVfxAnchor : transform;
            manaBuffRecoveryVfx = MagicVfxPool.Rent(manaBuffRecoveryVfxPrefab,
                anchor.TransformPoint(manaBuffRecoveryVfxOffset), anchor.rotation * Quaternion.Euler(manaBuffRecoveryVfxEuler), anchor);
            if (manaBuffRecoveryVfx != null)
            {
                manaBuffRecoveryVfx.transform.localScale *= manaBuffRecoveryVfxScale;
                RearThreatCamera.ExcludeLocalEffect(manaBuffRecoveryVfx, owner);
            }
        }
        if (manaBuffRecoveryVfx == null) return;
        bool visible = !owner.IsHiddenBySmokeFor(Player.LocalPlayer);
        if (manaBuffRecoveryVfx.activeSelf != visible) manaBuffRecoveryVfx.SetActive(visible);
    }

    private void ClearManaBuffRecoveryVfx()
    {
        if (manaBuffRecoveryVfx != null) MagicVfxPool.Release(manaBuffRecoveryVfx);
        manaBuffRecoveryVfx = manaBuffRecoverySource = null;
        manaBuffRecoverySpawnAttempted = false;
    }

    public void ShowManaPotionPickup()
    {
        if (!isActiveAndEnabled || manaPotionVfxPrefab == null || owner == null ||
            owner.Object == null || !owner.Object.IsValid || !owner.IsAlive) return;
        ClearManaPotionVfx();
        Transform anchor = manaPotionVfxAnchor != null ? manaPotionVfxAnchor : transform;
        manaPotionVfx = MagicVfxPool.Rent(manaPotionVfxPrefab, anchor.TransformPoint(manaPotionVfxOffset),
            anchor.rotation * Quaternion.Euler(manaPotionVfxEuler), anchor);
        if (manaPotionVfx == null) return;
        manaPotionVfx.transform.localScale *= manaPotionVfxScale;
        manaPotionVfxUntil = Time.time + Mathf.Max(.05f, manaPotionVfxDuration);
        RearThreatCamera.ExcludeLocalEffect(manaPotionVfx, owner);
        manaPotionVfx.SetActive(!owner.IsHiddenBySmokeFor(Player.LocalPlayer));
    }

    private void ClearManaPotionVfx()
    {
        if (manaPotionVfx != null) MagicVfxPool.Release(manaPotionVfx);
        manaPotionVfx = null;
    }

    private void UpdateManaPotionVfx()
    {
        if (manaPotionVfx == null) return;
        if (Time.time >= manaPotionVfxUntil || owner == null || owner.Object == null || !owner.Object.IsValid || !owner.IsAlive)
        { ClearManaPotionVfx(); return; }
        bool visible = !owner.IsHiddenBySmokeFor(Player.LocalPlayer);
        if (manaPotionVfx.activeSelf != visible) manaPotionVfx.SetActive(visible);
    }

    [Header("Status effect world VFX (visible to all viewers; concealed by smoke)")]
    [Tooltip("상태이상에 걸린 이 캐릭터에게 붙이는 외형 VFX입니다. 피해자의 화면 UI는 BattleHud > Status Effect Views에서 별도로 연결하세요.")]
    [SerializeField] private StatusEffectVfxBinding[] statusEffectVfxViews = {
        new StatusEffectVfxBinding { status = StatusEffectType.Binding },
        new StatusEffectVfxBinding { status = StatusEffectType.Slow },
        new StatusEffectVfxBinding { status = StatusEffectType.HitStun },
        new StatusEffectVfxBinding { status = StatusEffectType.Burn },
        new StatusEffectVfxBinding { status = StatusEffectType.Healing },
        new StatusEffectVfxBinding { status = StatusEffectType.Wound }
    };
    [Header("빙결(감속) 오라 등장 / 사라짐")]
    [Tooltip("빙결 오라가 처음 나타날 때 순간적으로 커지는 최대 배율. 이후 원래 크기로 돌아옵니다.")]
    [SerializeField, Min(1f)] private float slowAuraPopScale = 1.35f;
    [Tooltip("빙결 오라가 커졌다가 원래 크기로 돌아오는 시간(초).")]
    [SerializeField, Min(0f)] private float slowAuraPopSeconds = .16f;
    [Tooltip("감속이 끝난 뒤 빙결 오라가 희미해지며 작아지는 시간(초). 0이면 즉시 사라집니다.")]
    [SerializeField, Min(0f)] private float slowAuraFadeSeconds = .45f;
    [Tooltip("사라질 때 마지막 크기 배율.")]
    [SerializeField, Range(0f, 1f)] private float slowAuraFadeEndScale = .35f;

    [System.Serializable]
    private sealed class StatusEffectVfxBinding
    {
        public StatusEffectType status = StatusEffectType.Binding;
        [Tooltip("외형 연출 프리팹. NetworkObject를 포함하지 않아야 합니다. 지속되는 효과는 Loop로 제작하세요. 비우면 생성하지 않습니다.")]
        public GameObject vfxPrefab;
        [Tooltip("피격 캐릭터의 몸/머리 등 부착 위치. 비우면 이 캐릭터의 Transform을 사용합니다.")]
        public Transform anchor;
        public Vector3 localOffset = Vector3.up;
        public Vector3 localEulerAngles;
        [Min(0.01f)] public float scale = 1f;
        [System.NonSerialized] public GameObject instance;
        [System.NonSerialized] public bool spawnAttempted;
    }

    private sealed class Visual
    {
        public Renderer renderer;
        public bool authoredEnabled;
        public bool authoredForceRenderingOff;
        public ShadowCastingMode authoredShadows;
        public Material[] originals;
        public Material[] fading;
        public Color[] colors;
        public MaterialPropertyBlock[] originalBlocks;
    }

    private readonly List<Visual> visuals = new();
    private MaterialPropertyBlock block;
    private Player owner;
    private Outline enemyOutline;
    private bool initialized;
    private int lastHit;
    private int lastDeath;
    [Header("Parry directional VFX")]
    [Tooltip("직접 만든 반구 VFX. 볼록한 방향은 +Z. 패링 중 옅게 유지되고, 성공 시 투사체가 날아온 쪽을 향합니다. 비우면 선으로 반구를 생성합니다.")]
    [SerializeField] private GameObject parryShieldVfxPrefab;
    [Tooltip("패링에만 사용하는 ReactiveShield. 카운트다운/부활 보호막은 위의 기존 프리팹을 유지합니다.")]
    [SerializeField] private GameObject reactiveParryShieldVfxPrefab;
    [SerializeField, Min(0.05f)] private float parryShieldDuration = 0.35f;
    [Tooltip("Shield_03 머티리얼의 원래 불투명도에 곱합니다. 낮을수록 더 비쳐 보입니다.")]
    [SerializeField, Range(0f, 1f)] private float parryShieldOpacity = .75f;
    [Tooltip("몸 중심(LockAimPoint)에서 투사체가 날아온 방향으로 띄울 거리입니다.")]
    [SerializeField, Min(0f)] private float parryShieldForwardOffset;
    [Header("Active parry shield")]
    [SerializeField] private bool showActiveParryShield = true;
    [SerializeField, Range(0f, 1f)] private float parryActiveOpacityMultiplier = .4f;
    [SerializeField, Min(.01f)] private float parryEndDissolveSeconds = .12f;
    [SerializeField, Min(.1f)] private float parryRimRadius = 2.2f;
    [SerializeField, Min(.005f)] private float parryRimWidth = .035f;
    [SerializeField] private Color parryRimColor = new Color(.35f, .95f, 1f, .9f);
    private CombatMagicVisual activeParryShield;
    private readonly CombatMagicVisual[] spawnShields = new CombatMagicVisual[2];
    private int activeParryStartSequence;
    private CombatMagicVisual channelVisual;
    private GameObject lockCompleteVfx;
    private Material lockCompleteMaterial;
    private MagicType lockCompleteMagic;
    private float lockCompleteExpiresAt;
    private MagicType visualChannel;
    private static MagicStatTable cachedMagicTable;
    private float hitFlashUntil;
    private bool wasFlashing;
    private float deathStarted = -1f;
    private bool fallingDeath;
    private bool visibilityInitialized, lastSmokeHidden, lastFadeHidden;

    public static bool MenuOpen => BattleHud.MenuOpen;

    private void Awake()
    {
        // Unity native objects cannot be created from MonoBehaviour field initializers.
        block = new MaterialPropertyBlock();
        RegisterStatusVfxTemplate();
        owner = GetComponent<Player>();
        if (owner != null && GetComponent<CombatAudioFeedback>() == null)
            gameObject.AddComponent<CombatAudioFeedback>();
        if (owner != null && GetComponent<FlightSpellPresentation>() == null)
            gameObject.AddComponent<FlightSpellPresentation>();
        enemyOutline = GetComponent<Outline>();
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
        {
            if (renderer is not MeshRenderer && renderer is not SkinnedMeshRenderer)
                continue;
            Material[] materials = renderer.sharedMaterials;
            var visual = new Visual
            {
                renderer = renderer,
                authoredEnabled = renderer.enabled,
                authoredForceRenderingOff = renderer.forceRenderingOff,
                authoredShadows = renderer.shadowCastingMode,
                originals = materials,
                colors = new Color[materials.Length],
                originalBlocks = new MaterialPropertyBlock[materials.Length]
            };
            for (int i = 0; i < materials.Length; i++)
            {
                visual.colors[i] = ReadColor(materials[i]);
                visual.originalBlocks[i] = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(visual.originalBlocks[i], i);
                if (visual.originalBlocks[i].HasColor("_BaseColor"))
                    visual.colors[i] = visual.originalBlocks[i].GetColor("_BaseColor");
                else if (visual.originalBlocks[i].HasColor("_Color"))
                    visual.colors[i] = visual.originalBlocks[i].GetColor("_Color");
            }
            visuals.Add(visual);
        }
    }

    // Called after PlayerAppearance writes the per-material property block.
    public void SetAppearanceColor(Renderer renderer, int materialIndex, Color color)
    {
        foreach (Visual visual in visuals)
        {
            if (visual.renderer != renderer || materialIndex < 0 || materialIndex >= visual.colors.Length)
                continue;
            visual.colors[materialIndex] = color;
            renderer.GetPropertyBlock(visual.originalBlocks[materialIndex], materialIndex);
            return;
        }
    }

    // Layer tint (e.g. iris _Color2nd) is not the base color used for hit flashes.
    // Modify only this baseline property, never capture an in-progress flash as the base.
    public void SetAppearanceLayerColor(Renderer renderer, int materialIndex, string property, Color color)
    {
        foreach (Visual visual in visuals)
        {
            if (visual.renderer != renderer || materialIndex < 0 || materialIndex >= visual.colors.Length)
                continue;
            visual.originalBlocks[materialIndex].SetColor(property, color);
            return;
        }
    }

    // Preserve the selected eye texture when hit/death presentation restores the property block.
    public void SetAppearanceLayerTexture(Renderer renderer, int materialIndex, string property, Texture texture)
    {
        foreach (Visual visual in visuals)
        {
            if (visual.renderer != renderer || materialIndex < 0 || materialIndex >= visual.colors.Length)
                continue;
            visual.originalBlocks[materialIndex].SetTexture(property, texture);
            return;
        }
    }

    private void LateUpdate()
    {
        // This is viewer-local, never a replicated enable flag: each client sees only its enemy.
        UpdateEnemyOutline();
        UpdateLockCompleteVfx();
        UpdateStatusEffectVfx();
        UpdateManaPotionVfx();
        UpdateManaBuffRecoveryVfx();
        if (owner == null || owner.Object == null || !owner.Object.IsValid)
            return;

        if (!initialized)
        {
            var deathSettings = FlightCombatTable.Default;
            if (deathSettings != null) DefeatBurstVfx.Prewarm(deathSettings.deathBurstPrefab);
            lastHit = owner.HitSequence;
            lastDeath = owner.DeathSequence;
            initialized = true;
            if (!owner.IsAlive && owner.DeathSequence > 0)
                StartDeathFade();
        }

        if (lastHit != owner.HitSequence)
        {
            lastHit = owner.HitSequence;
            hitFlashUntil = Time.unscaledTime + hitFlashSeconds;
            if (!owner.IsHiddenBySmokeFor(Player.LocalPlayer))
                BattleHud.ShowDamage(owner.LockAimPoint, owner.LastReceivedDamage);

        }
        if (lastDeath != owner.DeathSequence)
        {
            lastDeath = owner.DeathSequence;
            StartDeathFade();
        }
        UpdateActiveParryShield();
        UpdateSpawnShields();
        UpdateChannelVisual();
        UpdateMaterials();
        UpdateSmokeVisibility();
    }

    private void UpdateSpawnShields()
    {
        bool show = owner.HasOrbitingShield && !owner.IsHiddenBySmokeFor(Player.LocalPlayer) &&
            BattleManager.Instance != null && (BattleManager.Instance.IsGameplayActive || owner.IsCountdownProtected);
        for (int i = 0; i < spawnShields.Length; i++)
        {
            if (!show)
            {
                if (spawnShields[i] != null) spawnShields[i].EndParry();
                spawnShields[i] = null;
            }
            else if (spawnShields[i] == null)
                spawnShields[i] = CombatMagicVisual.SpawnShield(owner, parryShieldVfxPrefab,
                    i * 180f, parryShieldOpacity * parryActiveOpacityMultiplier, parryRimRadius);
        }
    }

    private void UpdateActiveParryShield()
    {
        bool show = showActiveParryShield && owner.IsAlive && owner.IsParrying && !owner.IsReturningToMap &&
            !owner.IsHiddenBySmokeFor(Player.LocalPlayer) && BattleManager.Instance != null && BattleManager.Instance.IsGameplayActive;
        if (!show)
        {
            if (activeParryShield != null) activeParryShield.EndParry();
            activeParryShield = null;
            return;
        }
        if (activeParryShield == null)
        {
            activeParryShield = CreateParryShield();
            activeParryStartSequence = owner.ParryStartSequence - 1;
        }
        if (activeParryStartSequence != owner.ParryStartSequence)
        {
            activeParryStartSequence = owner.ParryStartSequence;
            if (activeParryShield != null) activeParryShield.RefreshParry();
            CombatTransientEffect.PlayPulse(owner.MagicCastAnchor.position, parryRimColor, .25f, .08f, owner);
        }
    }

    private CombatMagicVisual CreateParryShield()
    {
        return CombatMagicVisual.Shield(owner,
            reactiveParryShieldVfxPrefab != null ? reactiveParryShieldVfxPrefab : parryShieldVfxPrefab,
            parryEndDissolveSeconds, owner.transform.forward, parryShieldForwardOffset,
            parryShieldOpacity * parryActiveOpacityMultiplier, true, parryRimRadius, parryRimWidth, parryRimColor);
    }

    // Each confirmed block has its own reliable event, including multiple hits in one snapshot.
    public void ShowParryImpact(Vector3 facing, Vector3 hitOffset)
    {
        if (!isActiveAndEnabled || owner == null || owner.Object == null || !owner.Object.IsValid || !owner.IsAlive) return;
        if (activeParryShield == null) activeParryShield = CreateParryShield();
        if (activeParryShield != null) activeParryShield.ParrySuccess(facing, hitOffset);
    }

    private bool CanShowEnemyOutline()
    {
        if (BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive) return false;
        Player local = Player.LocalPlayer;
        return owner != null && owner.Object != null && owner.Object.IsValid && owner.IsAlive &&
            local != null && local.Object != null && local.Object.IsValid && local.IsAlive &&
            owner != local && !owner.Object.HasInputAuthority && owner.Runner == local.Runner &&
            ((owner.TeamIndex > 0 && local.TeamIndex > 0) || enemyLockOn.IsLocallyDesignated(owner)) &&
            !owner.IsHiddenBySmokeFor(local);
    }

    private void UpdateEnemyOutline()
    {
        if (enemyOutline == null) return;
        bool visible = CanShowEnemyOutline();
        if (visible)
            enemyOutline.OutlineColor = enemyLockOn.IsLocallyDesignated(owner)
                ? new Color(0f, 1f, 0f, 1f)
                : owner.TeamIndex == Player.LocalPlayer.TeamIndex
                    ? new Color(.1f, .4f, 1f, 1f) : new Color(1f, .08f, .12f, 1f);
        // QuickOutline changes materials on enable/disable; do that only on actual state changes.
        if (enemyOutline.enabled != visible) enemyOutline.enabled = visible;
    }

    private void UpdateSmokeVisibility()
    {
        bool hidden = owner.IsHiddenBySmokeFor(Player.LocalPlayer);
        bool faded = fallingDeath || (deathStarted >= 0f && Time.unscaledTime - deathStarted >= deathFadeSeconds);
        if (visibilityInitialized && hidden == lastSmokeHidden && faded == lastFadeHidden) return;
        visibilityInitialized = true;
        lastSmokeHidden = hidden;
        lastFadeHidden = faded;
        foreach (Visual visual in visuals)
        {
            if (visual.renderer == null) continue;
            // Never touch colliders/layers/GameObjects or shared customization materials.
            visual.renderer.forceRenderingOff = visual.authoredForceRenderingOff || hidden || faded;
            visual.renderer.shadowCastingMode = hidden ? ShadowCastingMode.Off : visual.authoredShadows;
        }
    }

    private void OnDisable()
    {
        initialized = false;
        deathStarted = -1f; fallingDeath = false;
        hitFlashUntil = 0f; wasFlashing = false;
        if (channelVisual != null) MagicVfxPool.Release(channelVisual.gameObject);
        channelVisual = null; visualChannel = MagicType.None;
        foreach (var visual in visuals)
        {
            if (visual.renderer == null) continue;
            if (visual.fading != null)
            {
                visual.renderer.sharedMaterials = visual.originals;
                foreach (var fading in visual.fading) if (fading != null) Destroy(fading);
                visual.fading = null;
            }
            for (int i=0;i<visual.originalBlocks.Length;i++) visual.renderer.SetPropertyBlock(visual.originalBlocks[i],i);
        }
        ClearManaBuffRecoveryVfx();
        ClearManaPotionVfx();
        for (int i = 0; i < spawnShields.Length; i++)
        {
            if (spawnShields[i] != null) MagicVfxPool.Release(spawnShields[i].gameObject);
            spawnShields[i] = null;
        }
        if (activeParryShield != null) MagicVfxPool.Release(activeParryShield.gameObject);
        activeParryShield = null;
        ClearLockCompleteVfx();
        ClearStatusEffectVfx();
        if (bladeWeaponVfx != null) MagicVfxPool.Release(bladeWeaponVfx);
        bladeWeaponVfx = null;
        if (enemyOutline != null && enemyOutline.enabled) enemyOutline.enabled = false;
        visibilityInitialized = false;
        foreach (Visual visual in visuals)
        {
            if (visual.renderer == null) continue;
            visual.renderer.forceRenderingOff = visual.authoredForceRenderingOff;
            visual.renderer.shadowCastingMode = visual.authoredShadows;
        }
    }

    private void StartDeathFade()
    {
        deathStarted = Time.unscaledTime;
        FlightCombatTable table = FlightCombatTable.Default;
        fallingDeath = table != null && table.fallingDeath;
        if (fallingDeath)
        {
            FallingDefeatVisual.Spawn(owner, table);
            return;
        }
        if (table != null) DefeatBurstVfx.Show(table.deathBurstPrefab, owner.LockAimPoint, null);
        foreach (Visual visual in visuals)
        {
            if (visual.renderer == null || visual.fading != null)
                continue;
            visual.fading = new Material[visual.originals.Length];
            for (int i = 0; i < visual.originals.Length; i++)
                visual.fading[i] = CreateFadeMaterial(visual.originals[i]);
            visual.renderer.sharedMaterials = visual.fading;
        }
    }

    private void UpdateMaterials()
    {
        bool dying = deathStarted >= 0f && !fallingDeath;
        float opacity = dying ? 1f - Mathf.Clamp01((Time.unscaledTime - deathStarted) / deathFadeSeconds) : 1f;
        float flash = Mathf.Clamp01((hitFlashUntil - Time.unscaledTime) / hitFlashSeconds);
        if (!dying && flash <= 0f && !wasFlashing)
            return;
        wasFlashing = flash > 0f;
        foreach (Visual visual in visuals)
        {
            if (visual.renderer == null)
                continue;
            if (dying && opacity <= 0f)
                visual.renderer.forceRenderingOff = true;
            for (int i = 0; i < visual.colors.Length; i++)
            {
                if (!dying && flash <= 0f)
                {
                    visual.renderer.SetPropertyBlock(visual.originalBlocks[i], i);
                    continue;
                }
                Color color = Color.Lerp(visual.colors[i], Color.red, flash * 0.9f);
                color.a *= opacity;
                visual.renderer.GetPropertyBlock(block, i);
                block.SetColor("_Color", color);
                block.SetColor("_BaseColor", color);
                visual.renderer.SetPropertyBlock(block, i);
            }
        }
    }

    public static MagicStatEntry Stats(MagicType magic)
    {
        if (cachedMagicTable == null) cachedMagicTable = Resources.Load<MagicStatTable>("MagicStatTable");
        return cachedMagicTable != null ? cachedMagicTable.GetStats(magic) : MagicStatTable.DefaultEntry(magic);
    }

    private MagicStatEntry OwnerStats(MagicType magic)
    {
        return owner != null && owner.MagicTable != null ? owner.MagicTable.GetStats(magic) : Stats(magic);
    }

    private GameObject bladeWeaponVfx;
    private Quaternion bladeWeaponRotationOffset;
    public void UpdateBladeWeaponVfx()
    {
        bool active = owner != null && owner.ShowBladeWeapon && BattleManager.Instance != null && BattleManager.Instance.IsGameplayActive;
        if (!active)
        {
            if (bladeWeaponVfx != null) MagicVfxPool.Release(bladeWeaponVfx);
            bladeWeaponVfx = null;
            return;
        }
        if (bladeWeaponVfx == null)
        {
            MagicStatEntry entry = OwnerStats(MagicType.Blade);
            Transform anchor = owner.MagicCastAnchor;
            bladeWeaponVfx = InstantiateVfx(entry.bladeWeaponVfxPrefab, anchor.position, anchor.rotation, anchor, owner);
            if (bladeWeaponVfx != null)
            {
                bladeWeaponVfx.transform.localPosition = entry.bladeWeaponOffset;
                bladeWeaponRotationOffset = Quaternion.Euler(entry.bladeWeaponEuler);
                bladeWeaponVfx.transform.localRotation = bladeWeaponRotationOffset;
                RearThreatCamera.ExcludeLocalEffect(bladeWeaponVfx, owner);
            }
        }
        if (bladeWeaponVfx != null)
        {
            if (owner.TryGetBladeWeaponRotation(out Quaternion rotation))
                bladeWeaponVfx.transform.rotation = rotation * bladeWeaponRotationOffset;
            else bladeWeaponVfx.transform.localRotation = bladeWeaponRotationOffset;
            bladeWeaponVfx.SetActive(!owner.IsHiddenBySmokeFor(Player.LocalPlayer));
        }
    }

    private void UpdateStatusEffectVfx()
    {
        if (!statusVfxAuthored) AdoptStatusVfxTemplate();
        if (statusEffectVfxViews == null) return;
        bool gameplay = owner != null && BattleManager.Instance != null && BattleManager.Instance.IsGameplayActive;
        foreach (StatusEffectVfxBinding view in statusEffectVfxViews)
        {
            if (view == null) continue;
            if (!gameplay || !owner.HasStatusEffect(view.status))
            {
                // The freeze aura fades and shrinks away instead of vanishing when the slow ends.
                if (gameplay && view.status == StatusEffectType.Slow && view.instance != null && view.instance.activeSelf)
                {
                    VfxLinger.FadeOut(view.instance, slowAuraFadeSeconds, slowAuraFadeEndScale);
                    view.instance = null;
                    view.spawnAttempted = false;
                }
                else ClearStatusEffectVfxView(view);
                continue;
            }
            if (!view.spawnAttempted && view.vfxPrefab != null)
            {
                view.spawnAttempted = true;
                Transform anchor = view.anchor != null ? view.anchor : transform;
                view.instance = InstantiateVfx(view.vfxPrefab, anchor.position, anchor.rotation, anchor, owner);
                if (view.instance != null)
                {
                    view.instance.transform.localPosition = view.localOffset;
                    view.instance.transform.localRotation = Quaternion.Euler(view.localEulerAngles);
                    view.instance.transform.localScale *= Mathf.Max(0.01f, view.scale);
                    RearThreatCamera.ExcludeLocalEffect(view.instance, owner);
                    // The freeze aura snaps open past its size, then settles.
                    if (view.status == StatusEffectType.Slow) VfxLinger.Pop(view.instance, slowAuraPopScale, slowAuraPopSeconds);
                }
            }
            if (view.instance == null) continue;
            bool visible = !owner.IsHiddenBySmokeFor(Player.LocalPlayer);
            if (view.instance.activeSelf != visible) view.instance.SetActive(visible);
        }
    }

    private static void ClearStatusEffectVfxView(StatusEffectVfxBinding view)
    {
        if (view.instance != null)
        {
            view.instance.SetActive(false);
            MagicVfxPool.Release(view.instance);
        }
        view.instance = null;
        view.spawnAttempted = false;
    }

    private void ClearStatusEffectVfx()
    {
        if (statusEffectVfxViews == null) return;
        foreach (StatusEffectVfxBinding view in statusEffectVfxViews)
            if (view != null) ClearStatusEffectVfxView(view);
    }

    public void ShowLockComplete(MagicType magic)
    {
        ClearLockCompleteVfx();
        if (!isActiveAndEnabled || owner == null || owner.Object == null || !owner.Object.IsValid || !owner.IsAlive)
            return;
        MagicStatEntry stats = OwnerStats(magic);
        if (!stats.requiresTarget && !stats.focusedBlade && stats.magic != MagicType.Blade) return;
        if (owner.Object.HasInputAuthority)
            BattleAudio.PlayMagic(magic, MagicSound.LockComplete, owner.MagicCastPosition, local: true);
        Transform anchor = owner.MagicCastAnchor;
        lockCompleteVfx = InstantiateVfx(stats.lockOnCompleteVfxPrefab, anchor.position, anchor.rotation, anchor, owner);
        if (lockCompleteVfx == null)
        {
            lockCompleteVfx = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Collider collider = lockCompleteVfx.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            lockCompleteVfx.transform.SetParent(anchor, false);
            lockCompleteVfx.transform.localScale = Vector3.one * 0.25f;
            lockCompleteMaterial = CreateEffectMaterial(MagicColor(magic));
            var renderer = lockCompleteVfx.GetComponent<Renderer>();
            renderer.sharedMaterial = lockCompleteMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        lockCompleteVfx.name = "Lock-on complete (wand)";
        RearThreatCamera.ExcludeLocalEffect(lockCompleteVfx, owner);
        lockCompleteMagic = magic;
        lockCompleteExpiresAt = Time.time + Mathf.Max(0.05f, stats.vfxLifetime);
        // RPCs can arrive before the lock snapshot. Do not gate this event on IsFullyLocked.
        lockCompleteVfx.SetActive(!owner.IsHiddenBySmokeFor(Player.LocalPlayer));
    }

    private void UpdateLockCompleteVfx()
    {
        if (lockCompleteVfx == null) return;
        if (owner == null || owner.Object == null || !owner.Object.IsValid || !owner.IsAlive ||
            owner.GetSelectedMagic() != lockCompleteMagic || Time.time >= lockCompleteExpiresAt ||
            BattleManager.Instance == null || !BattleManager.Instance.IsGameplayActive)
        {
            ClearLockCompleteVfx();
            return;
        }
        bool visible = !owner.IsHiddenBySmokeFor(Player.LocalPlayer);
        if (lockCompleteVfx.activeSelf != visible) lockCompleteVfx.SetActive(visible);
    }

    public void ClearLockCompleteVfx()
    {
        if (lockCompleteVfx != null)
        {
            lockCompleteVfx.SetActive(false);
            MagicVfxPool.Release(lockCompleteVfx);
        }
        if (lockCompleteMaterial != null) Destroy(lockCompleteMaterial);
        lockCompleteVfx = null;
        lockCompleteMaterial = null;
        lockCompleteMagic = MagicType.None;
    }

    // Author VFX here / in MagicStatTable. Prefabs must be visual-only, without NetworkObject.
    public static GameObject InstantiateVfx(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null, Player timeOwner = null, bool empoweredVariant = false)
    {
        GameObject view = MagicVfxPool.Rent(prefab, position, rotation, parent, empoweredVariant);
        if (timeOwner != null) TimeVfxSpeed.Bind(view, timeOwner.Runner, timeOwner.TeamIndex, false);
        return view;
    }

    public void ShowCast(MagicType magic, Vector3 origin, Vector3 end, bool empowered = false)
    {
        MagicStatEntry stats = OwnerStats(magic);
        if(empowered) VisionEmpowerment.Apply(ref stats);
        bool followMuzzle = ShouldFollowInstantMuzzle(stats);
        // RPC coordinates are simulation-time positions; the rendered caster may
        // already have advanced. Only re-anchor presentation, never the confirmed hit.
        if (followMuzzle) origin = owner.MagicCastPosition;
        BattleAudio.PlayMagic(magic, MagicSound.Cast, origin, transform);
        ClearLockCompleteVfx();
        // Utility effects have their own fallback; the optional cast effect is additive.
        bool utility = stats.effect == MagicEffectKind.Flare || stats.effect == MagicEffectKind.Smoke;
        if (!utility || stats.castVfxPrefab != null) ShowCastVfx(stats, origin);
        if (stats.effect == MagicEffectKind.Flare) return; // Replicated flare construct owns its three trails.
        if (stats.effect == MagicEffectKind.Smoke) return; // Persistent BattleFlag snapshot owns its VFX.
        if (magic == MagicType.Blade || stats.projectileSpeed > 0f || stats.IsChanneled || stats.effect == MagicEffectKind.Healing ||
            stats.effect == MagicEffectKind.DelayedArea || stats.effect == MagicEffectKind.PursuitSummon) return;
        if (stats.beamVfxPrefab == null && stats.beamMaterial == null)
            CombatTransientEffect.PlayBeam(origin, end, empowered ? VisionEmpowerment.Color : MagicColor(magic), owner, followMuzzle,
                instantBeamHoldSeconds, instantBeamFadeSeconds, empowered ? 1.5f : 1f);
        else
        {
            CombatMagicVisual beam = CombatMagicVisual.Beam(magic, stats.beamVfxPrefab, stats.beamMaterial);
            RearThreatCamera.ExcludeLocalEffect(beam.gameObject, owner);
            if (owner != null) TimeVfxSpeed.Bind(beam.gameObject, owner.Runner, owner.TeamIndex, false);
            beam.SetEndpoints(origin, end);
            if (followMuzzle) beam.FollowInstantMuzzle(owner, end);
            float beamSeconds = Mathf.Max(0f, instantBeamHoldSeconds) + Mathf.Max(.01f, instantBeamFadeSeconds);
            if (magic == MagicType.Dark) beam.SetReadability(darkBeamWidth, beamSeconds);
            if(empowered) { VisionEmpoweredVisual.Apply(beam.gameObject,1f); foreach(var line in beam.GetComponentsInChildren<LineRenderer>(true)) line.widthMultiplier*=1.5f; }
            beam.BeginInstantFade(instantBeamHoldSeconds, instantBeamFadeSeconds);
            MagicVfxPool.Release(beam.gameObject, beamSeconds);
        }
        ShowImpact(end, magic, owner, empowered);
    }

    private void ShowCastVfx(MagicStatEntry stats, Vector3 origin)
    {
        GameObject view = InstantiateVfx(stats.castVfxPrefab, origin, transform.rotation, null, owner, stats.visionBooksEmpowered);
        RearThreatCamera.ExcludeLocalEffect(view, owner);
        if(stats.visionBooksEmpowered) VisionEmpoweredVisual.Apply(view);
        if (view != null && ShouldFollowInstantMuzzle(stats)) InstantCastMuzzleFollow.Bind(view, owner);
        if (view != null && stats.magic == MagicType.Dark) view.transform.localScale *= darkCastScale;
        if (view != null) MagicVfxPool.Release(view, Mathf.Max(0.05f, stats.vfxLifetime));
        else SpawnPulse(origin, stats.visionBooksEmpowered ? VisionEmpowerment.Color : MagicColor(stats.magic), (stats.effect == MagicEffectKind.Healing ? 2f : 0.7f)*(stats.visionBooksEmpowered?1.5f:1f), 0.25f, owner);
    }

    private bool ShouldFollowInstantMuzzle(MagicStatEntry stats) =>
        owner != null && owner.Object != null && owner.Object.IsValid && owner.IsAlive &&
        stats.magic == MagicType.Dark &&
        stats.projectileSpeed <= 0f && !stats.IsChanneled;

    private void UpdateChannelVisual()
    {
        MagicType current = owner.IsAlive && BattleManager.Instance != null && BattleManager.Instance.IsGameplayActive
            ? owner.ChannelMagic : MagicType.None;
        if (visualChannel != current)
        {
            if (channelVisual != null) MagicVfxPool.Release(channelVisual.gameObject);
            visualChannel = current;
            channelVisual = null;
            if (current != MagicType.None)
            {
                ClearLockCompleteVfx();
                MagicStatEntry stats = OwnerStats(current);
                ShowCastVfx(stats, owner.MagicCastPosition);
                channelVisual = CombatMagicVisual.Beam(current, stats.beamVfxPrefab, stats.beamMaterial);
                RearThreatCamera.ExcludeLocalEffect(channelVisual.gameObject, owner);
                TimeVfxSpeed.Bind(channelVisual.gameObject, owner.Runner, owner.TeamIndex, false);
            }
        }
        if (channelVisual == null) return;
        Vector3 end = owner.ChannelEnd;
        if (current == MagicType.Curse && owner.Runner.TryFindObject(owner.ChannelTargetId, out Fusion.NetworkObject target) && target != null)
        {
            Player targetPlayer = target.GetComponent<Player>();
            if (targetPlayer != null && targetPlayer.IsAlive) end = targetPlayer.LockAimPoint;
            else if (target.TryGetComponent(out MagicProjectile summon) && summon.IsLiveSummon) end = summon.transform.position;
        }
        else if (current == MagicType.Razier)
        {
            // Preserve authoritative hit distance but anchor direction to the interpolated render pose.
            float distance = Vector3.Distance(owner.MagicCastPosition, end);
            end = owner.MagicCastPosition + owner.transform.forward * distance;
        }
        channelVisual.SetEndpoints(owner.MagicCastPosition, end);
    }

    public static void ShowImpact(Vector3 position, MagicType magic, Player owner = null, bool empowered = false)
    {
        BattleAudio.PlayMagic(magic, MagicSound.Impact, position);
        MagicStatEntry stats = Stats(magic);
        if(empowered) VisionEmpowerment.Apply(ref stats);
        if(empowered && magic==MagicType.Flare) stats.radius=10f;
        GameObject view = InstantiateVfx(stats.impactVfxPrefab, position, Quaternion.identity, null, owner, empowered);
        RearThreatCamera.ExcludeLocalEffect(view, owner);
        if(empowered) VisionEmpoweredVisual.Apply(view);
        // Tables may enlarge an impact and let it linger, fading out before it returns to the pool.
        if (view != null && stats.impactFadeSeconds > 0f)
            VfxLinger.Linger(view, stats.impactVfxScale > 0f ? stats.impactVfxScale : 1f, stats.impactHoldSeconds, stats.impactFadeSeconds,
                stats.impactFadePlaybackSpeed > 0f ? stats.impactFadePlaybackSpeed : 1f);
        else if (view != null)
        {
            if (stats.impactVfxScale > 0f) view.transform.localScale *= stats.impactVfxScale;
            MagicVfxPool.Release(view, Mathf.Max(0.05f, stats.vfxLifetime));
        }
        else SpawnPulse(position, empowered ? VisionEmpowerment.Color : MagicColor(magic), stats.radius > 0f ? stats.radius * 2f : 1.25f, 0.3f, owner);
    }

    private static void SpawnPulse(Vector3 position, Color color, float diameter, float duration, Player owner = null)
    {
        CombatTransientEffect.PlayPulse(position, color, diameter, duration, owner);
    }

    public static Material CreateEffectMaterial(Color color)
    {
        Shader shader = Resources.Load<Shader>("CombatFade");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        return new Material(shader) { color = color };
    }

    private static Material CreateFadeMaterial(Material source)
    {
        Material result = CreateEffectMaterial(ReadColor(source));
        if (source == null)
            return result;
        string textureName = source.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
        if (source.HasProperty(textureName))
        {
            result.mainTexture = source.GetTexture(textureName);
            result.mainTextureScale = source.GetTextureScale(textureName);
            result.mainTextureOffset = source.GetTextureOffset(textureName);
        }
        return result;
    }

    private static Color ReadColor(Material material)
    {
        if (material == null)
            return Color.white;
        if (material.HasProperty("_BaseColor"))
            return material.GetColor("_BaseColor");
        return material.HasProperty("_Color") ? material.GetColor("_Color") : Color.white;
    }

    public static Color MagicColor(MagicType magic)
    {
        return magic switch
        {
            MagicType.Fire => new Color(1f, 0.3f, 0.08f, 0.85f),
            MagicType.Ice => new Color(0.2f, 0.75f, 1f, 0.8f),
            MagicType.Vision => new Color(0.95f, 0.3f, 1f, 0.85f),
            MagicType.Dark => new Color(0.6f, 0.08f, 0.9f, 0.9f),
            MagicType.Binding => new Color(1f, 0.65f, 0.15f, 0.8f),
            MagicType.Curse => new Color(0.85f, 0.15f, 0.65f, 0.8f),
            MagicType.Razier => new Color(0.2f, 0.8f, 1f, 0.9f),
            MagicType.Mine => new Color(1f, 0.65f, 0.15f, 0.85f),
            MagicType.Thunder => new Color(1f, 0.9f, 0.25f, 0.85f),
            MagicType.Flare => new Color(1f, 0.65f, 0.18f, 1f),
            MagicType.Blade => new Color(.65f, .18f, 1f, 1f),
            MagicType.MagicStorm => new Color(.5f, .65f, 1f, 1f),
            MagicType.Smoke => new Color(0.52f, 0.56f, 0.64f, 0.2f),
            _ => new Color(0.4f, 1f, 0.8f, 0.6f)
        };
    }

    private void OnDestroy()
    {
        ClearLockCompleteVfx();
        ClearStatusEffectVfx();
        if (bladeWeaponVfx != null) MagicVfxPool.Release(bladeWeaponVfx);
        bladeWeaponVfx = null;
        if (channelVisual != null) MagicVfxPool.Release(channelVisual.gameObject);
        foreach (Visual visual in visuals)
        {
            if (visual.fading == null)
                continue;
            foreach (Material material in visual.fading)
                if (material != null)
                    Destroy(material);
        }
    }
}
