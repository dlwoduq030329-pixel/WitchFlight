using Fusion;
using UnityEngine;
using System.Collections.Generic;

// Random 3v3: when the queue does not fill in time, the HOST closes the session and
// fills the remaining seats with match bots that look like ordinary players.
public partial class NetworkGameManager
{
    [Header("Random match bot fill")]
    [Tooltip("랜덤 매칭에서 방장이 이 시간(초) 동안 정원을 채우지 못하면 방을 닫고 남은 자리를 봇으로 채워 시작합니다. 0 이하이면 봇으로 채우지 않습니다.")]
    [SerializeField, Min(0f)] private float randomMatchBotFillSeconds = 30f;
    [Tooltip("봇 채우기를 시도했지만 아직 자리가 비어 있을 때 다시 시도하는 간격(초)입니다.")]
    [SerializeField, Min(0.1f)] private float randomMatchBotFillRetrySeconds = 1f;
    [Tooltip("랜덤 매칭 봇에게 무작위로 붙일 이름 목록입니다. 같은 경기 안에서는 겹치지 않게 고릅니다. 모두 사용 중이면 뒤에 번호를 붙입니다.")]
    [SerializeField] private string[] randomMatchBotNames =
    {
        "별빛마녀", "달토끼", "은하수", "소나기", "구름빵", "새벽별", "고양이손", "마법사탕",
        "하늘여우", "초승달", "벚꽃비", "밤하늘", "솜사탕", "무지개", "반딧불", "눈송이"
    };

    private NetworkRunner randomBotFillRunner;
    private float randomMatchWaitStartedAt = -1f;
    private float nextRandomBotFillAttempt;
    private bool randomBotFillLocked;

    // Host-only: true after the wait timed out for THIS session. Clients see the bots via PlayerData.
    private bool IsRandomBotFillLocked => IsRandomMatch && randomBotFillLocked && _runner != null &&
        ReferenceEquals(randomBotFillRunner, _runner);

    // Seconds left before bot fill (host only). Negative when unknown/disabled.
    public float RandomBotFillRemainingSeconds => IsRandomMatch && IsRoomHost && !randomBotFillLocked &&
        randomMatchBotFillSeconds > 0f && ReferenceEquals(randomBotFillRunner, _runner) && randomMatchWaitStartedAt >= 0f
        ? Mathf.Max(0f, randomMatchBotFillSeconds - (Time.unscaledTime - randomMatchWaitStartedAt)) : -1f;

    private int RandomMatchBotCount
    {
        get
        {
            // PerkPlayers instead of the host-only dictionary so clients count the fill bots too.
            int bots = 0;
            if (_runner == null || !_runner.IsRunning) return 0;
            foreach (var data in PlayerData.PerkPlayers)
                if (data != null && data.Object != null && data.Object.IsValid && data.Runner == _runner && data.IsMatchBot) bots++;
            return bots;
        }
    }

    private void TickRandomBotFill()
    {
        if (!IsRandomMatch || !IsRoomHost) return;
        if (!ReferenceEquals(randomBotFillRunner, _runner))
        {
            randomBotFillRunner = _runner;
            randomMatchWaitStartedAt = Time.unscaledTime;
            nextRandomBotFillAttempt = 0f;
            randomBotFillLocked = false;
        }
        // Fill bots only exist after a timeout. Keeps a migrated host treating this as a bot match.
        if (!randomBotFillLocked && RandomMatchBotCount > 0) randomBotFillLocked = true;
        if (startInProgress || stopInProgress || cancelRequested || isGameStarting || IsBattleSceneLoaded) return;
        if (!randomBotFillLocked)
        {
            if (randomMatchBotFillSeconds <= 0f || ConnectedPlayerCount >= RequiredPlayerCount ||
                Time.unscaledTime - randomMatchWaitStartedAt < randomMatchBotFillSeconds) return;
            randomBotFillLocked = true;
            // No more humans: the remaining seats belong to bots from here on.
            _runner.SessionInfo.IsOpen = false;
            _runner.SessionInfo.IsVisible = false;
            Debug.Log($"[MatchConnection] Random match timed out after {randomMatchBotFillSeconds:0.#}s: " +
                $"humans={ConnectedPlayerCount}/{RequiredPlayerCount}, filling with bots.", this);
        }
        if (Time.unscaledTime < nextRandomBotFillAttempt) return;
        if (ConnectedPlayerCount + RandomMatchBotCount >= RequiredPlayerCount) return;
        // Wait until every connected human has an initialized PlayerData and a team.
        if (!AreBattlePlayerDatasReady()) return;
        nextRandomBotFillAttempt = Time.unscaledTime + randomMatchBotFillRetrySeconds;
        if (FillBotSeats()) UpdateWaitingStatus();
    }

    // A human that slipped in after the timeout is rejected; the seats were given to bots.
    private bool RejectJoinAfterRandomBotFill(NetworkRunner runner, PlayerRef player)
    {
        if (!IsRandomBotFillLocked || assignedTeamIndexes.ContainsKey(player)) return false;
        runner.Disconnect(player);
        return true;
    }

    // Called on the host right after InitializeMatchBot. No-op outside a timed-out random match.
    private void ApplyRandomMatchBotIdentity(PlayerData bot)
    {
        if (!IsRandomBotFillLocked || bot == null || !bot.IsMatchBot) return;
        var usedNames = new HashSet<string>();
        var usedProfiles = new HashSet<int>();
        var usedTitles = new HashSet<int>();
        foreach (var data in playerDatas.Values)
        {
            if (data == null || data == bot || data.Object == null || !data.Object.IsValid) continue;
            usedNames.Add(data.playerName.ToString());
            usedProfiles.Add(data.playerprofile);
            usedTitles.Add(data.EquippedTitleId);
        }
        bot.ApplyRandomMatchIdentity(ChooseRandomBotName(usedNames), ChooseRandomBotProfile(usedProfiles),
            ChooseRandomBotTitle(usedTitles));
    }

    private string ChooseRandomBotName(HashSet<string> used)
    {
        var candidates = new List<string>();
        if (randomMatchBotNames != null)
            foreach (string name in randomMatchBotNames)
                if (!string.IsNullOrWhiteSpace(name) && !used.Contains(name.Trim())) candidates.Add(name.Trim());
        if (candidates.Count > 0) return candidates[Random.Range(0, candidates.Count)];
        string baseName = randomMatchBotNames != null && randomMatchBotNames.Length > 0 &&
            !string.IsNullOrWhiteSpace(randomMatchBotNames[0]) ? randomMatchBotNames[0].Trim() : "마녀";
        for (int i = 2; ; i++)
            if (!used.Contains(baseName + i)) return baseName + i;
    }

    private static int ChooseRandomBotProfile(HashSet<int> used)
    {
        ProfileImageTable table = ProfileImageTable.Default;
        var all = new List<int>();
        if (table != null)
            for (int i = 0; i < table.Count; i++)
                if (table.TryGetSprite(i, out _)) all.Add(i);
        if (all.Count == 0) return 0;
        var unused = all.FindAll(i => !used.Contains(i));
        var pool = unused.Count > 0 ? unused : all;
        return pool[Random.Range(0, pool.Count)];
    }

    private static int ChooseRandomBotTitle(HashSet<int> used)
    {
        var all = new List<int>();
        foreach (var title in TitleCatalog.All)
            if (title != null && !title.hidden && title.id > 0) all.Add(title.id);
        if (all.Count == 0) return 0;
        var unused = all.FindAll(id => !used.Contains(id));
        var pool = unused.Count > 0 ? unused : all;
        return pool[Random.Range(0, pool.Count)];
    }
}
