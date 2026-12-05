using System;
using UnityEngine;
using UnityEngine.Audio;

public enum BattleSound
{
    ParryReady, ParryStart, ParrySuccess, DamageReceived, HitConfirmed, Death, Respawn,
    HealingReceived, MagicSlotChanged, BoostStart, BoostLoop, Portal, HealthPotion,
    ManaPotion, BoosterPickup, Updraft, InsufficientMana, PerkAvailable, PerkSelected,
    Emote, KillNotice, FlagPickup, FlagDrop, MatchIntro, Countdown, RoundStart,
    RoundWin, RoundLose, MatchVictory, MatchDefeat, Binding, Slow, HitStun, Burn,
    WallCrash, UIClick, UIConfirm, UICancel, BodyRam, Cobra, HurtVoice, WaterEnter, WaterExit,
    CatPetPurr, CatVictory, CatDefeat, CatAnnoyed, CatYawn, DrowningWarning,
    KillConfirmed,
    AttackVoice, DeathVoice, HealVoice, GreetingVoice, VSVoice, HealOtherVoice, ParryVoice, LowHealthVoice, VictoryVoice, DefeatVoice, AllyHitVoice, CatAttackVoice, CatKillVoice, UIImportant, MatchFound, UIPopup, AttendanceSuccess, UITab, MagicSelected, MagicCast, LockCharging, LockFailed, ThunderExplosion, UITyping, IncomingMagic,
    EnvironmentHit, ManaBuffZone, WaitingRoomDrink, WaitingRoomFootsteps, WaitingRoomKick
}

public enum MagicSound { LockComplete, Cast, ProjectileLoop, Impact, ChannelLoop, ChannelEnd, FollowUp, AreaWarning, SummonAttack, EffectLoop, SwordSummon }

[Serializable]
public sealed class BattleSoundCue
{
    public GameAudioCategory category = GameAudioCategory.SFX;
    public AudioClip clip;
    [Tooltip("Optional variants, including the default clip if desired. One is chosen per playback.")]
    public AudioClip[] variations = Array.Empty<AudioClip>();
    public AudioClip ChooseClip()
    {
        if (variations == null || variations.Length == 0) return clip;
        int start = UnityEngine.Random.Range(0, variations.Length);
        for (int i = 0; i < variations.Length; i++)
        {
            AudioClip candidate = variations[(start + i) % variations.Length];
            if (candidate != null) return candidate;
        }
        return clip;
    }
    [Range(0f, 1f)] public float volume = 1f;
    [Range(.25f, 3f)] public float pitch = 1f;
    [Tooltip("같은 소리의 최소 재생 간격. 패링 타이밍 알림은 여러 발이 동시에 들어와도 겹치지 않습니다.")]
    [Min(0f)] public float minimumInterval = .06f;
    [Range(0f, 1f)] public float spatialBlend = 1f;
    [Min(.1f)] public float minDistance = 4f;
    [Min(1f)] public float maxDistance = 80f;
}

[Serializable]
public sealed class BattleSoundEntry
{
    public string label;
    public BattleSound sound;
    public BattleSoundCue audio = new();
}

[Serializable]
public sealed class MagicSoundEntry
{
    public string label;
    public MagicType magic;
    public BattleSoundCue lockComplete = new();
    public BattleSoundCue cast = new();
    public BattleSoundCue projectileLoop = new();
    public BattleSoundCue impact = new();
    public BattleSoundCue channelLoop = new();
    public BattleSoundCue channelEnd = new();
    public BattleSoundCue followUp = new();
    public BattleSoundCue areaWarning = new();
    public BattleSoundCue summonAttack = new();
    public BattleSoundCue effectLoop = new();
    [Tooltip("칼날비 칼날 집중: 검이 하나 소환될 때마다 재생됩니다.")]
    public BattleSoundCue swordSummon = new();

    public BattleSoundCue Get(MagicSound sound) => sound switch
    {
        MagicSound.LockComplete => lockComplete, MagicSound.Cast => cast,
        MagicSound.ProjectileLoop => projectileLoop, MagicSound.Impact => impact,
        MagicSound.ChannelLoop => channelLoop, MagicSound.ChannelEnd => channelEnd,
        MagicSound.FollowUp => followUp, MagicSound.AreaWarning => areaWarning,
        MagicSound.SummonAttack => summonAttack, MagicSound.EffectLoop => effectLoop,
        MagicSound.SwordSummon => swordSummon, _ => null
    };
}

public enum GameMusic { None, Intro, Lobby, Store, Customization, MagicSelection, WaitingRoom, BattleStart, Matching }

[Serializable]
public sealed class GameMusicEntry
{
    public GameMusic music;
    public AudioClip clip;
    [Range(0f, 1f)] public float volume = .45f;
    public bool loop = true;
}

// Resources/BattleAudioTable is the single sound assignment point; empty clips stay silent.
[CreateAssetMenu(menuName = "WitchFlight/Battle Audio Table")]
public sealed class BattleAudioTable : ScriptableObject
{
    [Range(0f, 1f)] public float masterVolume = 1f;
    public AudioMixerGroup outputMixer;
    [Header("다가오는 마법 경고 (로컬 SFX)")]
    public BattleSoundCue incomingMagic = new() { category = GameAudioCategory.SFX, spatialBlend = 0f, volume = 1f, minimumInterval = .02f };
    [Min(.05f)] public float incomingFarInterval = .55f;
    [Min(.05f)] public float incomingNearInterval = .14f;
    [Tooltip("실제 패링 가능 구간에 진입했을 때의 경고음 간격(초).")]
    [Min(.02f)] public float incomingParryInterval = .045f;
    [Header("처치 확정 SFX (처치한 본인에게만 재생)")]
    [Tooltip("처치 시 띵! 효과음입니다. Clip을 교체하여 변경하고, 비우면 재생하지 않습니다.")]
    public BattleSoundCue killConfirmed = new() { category = GameAudioCategory.SFX, spatialBlend = 0f, volume = .7f, minimumInterval = 0f };
    [Header("고양이 Voice (쓰다듬기 / 승리 인사 / 패배 인사)")]
    public BattleSoundCue catPetPurr = new() { category = GameAudioCategory.Voice, spatialBlend = 0f, volume = .6f };
    public BattleSoundCue catVictory = new() { category = GameAudioCategory.Voice, spatialBlend = 0f };
    public BattleSoundCue catDefeat = new() { category = GameAudioCategory.Voice, spatialBlend = 0f };
    public BattleSoundCue catAnnoyed = new() { category = GameAudioCategory.Voice, spatialBlend = 0f };
    public BattleSoundCue catYawn = new() { category = GameAudioCategory.Voice, spatialBlend = 0f };
    [Header("잠수 5초 경고 (수면 위에서는 중지)")]
    public BattleSoundCue drowningWarning = new() { category = GameAudioCategory.SFX, spatialBlend = 0f, volume = .65f };
    [Range(8, 128)] public int maxVoices = 48;
    [Header("Local flight speed sounds")]
    public AudioClip flightWindClip;
    [Range(0f, 1f)] public float flightWindVolume = .3f;
    [Range(.25f, 3f)] public float flightWindMinPitch = .7f;
    [Range(.25f, 3f)] public float flightWindMaxPitch = 1.5f;
    [Header("Water skimming (local pilot, speed and surface proximity)")]
    public AudioClip waterSkimClip;
    [Range(0f, 1f)] public float waterSkimVolume = .7f;
    [Range(.25f, 3f)] public float waterSkimMinPitch = .75f;
    [Range(.25f, 3f)] public float waterSkimMaxPitch = 1.45f;
    [Tooltip("비워두면 비행 바람을 짧게 부풀렸다 줄이는 소리로 사용합니다.")]
    public AudioClip flightPassClip;
    [Range(0f, 1f)] public float flightPassVolume = .3f;
    public BattleSoundEntry[] commonSounds = Array.Empty<BattleSoundEntry>();
    public MagicSoundEntry[] magicSounds = Array.Empty<MagicSoundEntry>();
    [Header("Scene / UI background music (BGM mixer)")]
    public GameMusicEntry[] music = Array.Empty<GameMusicEntry>();
    public GameMusicEntry GetMusic(GameMusic context)
    {
        foreach (var entry in music)
            if (entry != null && entry.music == context) return entry;
        return null;
    }

    public BattleSoundCue Get(BattleSound sound)
    {
        if (sound == BattleSound.IncomingMagic) return incomingMagic;
        if (sound == BattleSound.KillConfirmed) return killConfirmed;
        if (sound == BattleSound.CatPetPurr) return catPetPurr;
        if (sound == BattleSound.CatVictory) return catVictory;
        if (sound == BattleSound.CatDefeat) return catDefeat;
        if (sound == BattleSound.CatAnnoyed) return catAnnoyed;
        if (sound == BattleSound.CatYawn) return catYawn;
        if (sound == BattleSound.DrowningWarning) return drowningWarning;
        foreach (var entry in commonSounds)
            if (entry != null && entry.sound == sound) return entry.audio;
        return null;
    }
    public BattleSoundCue Get(MagicType magic, MagicSound sound)
    {
        foreach (var entry in magicSounds)
            if (entry != null && entry.magic == magic) return entry.Get(sound);
        return null;
    }
}
