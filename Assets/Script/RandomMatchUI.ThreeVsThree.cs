using TMPro;
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

// Random 3v3 (6 participants incl. fill bots). The authored MatchingWaitingUI has 4 cards;
// the missing cards are cloned at runtime only (the scene asset is not modified).
public sealed partial class RandomMatchUI
{
    [Header("3v3: additional portraits (empty = cloned from the authored cards)")]
    [SerializeField] private Image secondTeammateProfileImage;
    [SerializeField] private TMP_Text secondTeammateNameText;
    [SerializeField] private Image thirdOpponentProfileImage;
    [SerializeField] private TMP_Text thirdOpponentNameText;
    [Header("3v3: authored card layout")]
    [Tooltip("기존 4장 카드 패널을 6장으로 늘릴 때 화면 중앙에서 각 팀 카드까지의 X 거리(안쪽 → 바깥쪽 순)입니다.")]
    [SerializeField] private float[] threeVsThreeCardDistances = { 340f, 580f, 820f };
    [Tooltip("6장 배치 시 카드 크기 배율입니다. 화면 폭에 맞도록 기존 카드보다 작게 표시합니다.")]
    [SerializeField, Range(0.3f, 1f)] private float threeVsThreeCardScale = 0.78f;

    private PlayerData secondTeammateData, thirdOpponentData;
    private const int RandomCardCount = 6;

    // Fill bots are not Fusion ActivePlayers but are valid roster members of this runner.
    private bool IsCurrentBotParticipant(PlayerData data) => data != null && data.IsMatchBot &&
        manager.Runner != null && manager.Runner.IsRunning && data.Object != null && data.Object.IsValid &&
        data.Runner == manager.Runner && data.IsLoadoutInitialized;

    private bool IsRosterComplete()
    {
        int bots = 0;
        foreach (PlayerData data in participants) if (data.IsMatchBot) bots++;
        return manager.ConnectedPlayerCount + bots == manager.RequiredPlayerCount;
    }

    // Auto-bound panel (cards with direct Profile/Text children): local, teammate | opponent, opponent.
    private void EnsureRandomCardCount(Transform panel, List<Transform> cards)
    {
        if (cards.Count != 4) return; // Only the authored 2v2 layout is expanded.
        Transform teammateClone = CloneCard(cards[1], panel, "Card05 (3v3)");
        Transform opponentClone = CloneCard(cards[3], panel, "Card06 (3v3)");
        // Visual order left → right: local, teammate, teammate(new) | opponent, opponent, opponent(new).
        LayoutTeam(new[] { teammateClone, cards[1], cards[0] }, -1f);
        LayoutTeam(new[] { cards[2], cards[3], opponentClone }, 1f);
        var ordered = new List<Transform> { cards[0], cards[1], teammateClone, cards[2], cards[3], opponentClone };
        cards.Clear();
        cards.AddRange(ordered);
    }

    // Inspector-bound panel (Main.unity): clone the teammate/opponent card roots under the panel.
    private void EnsureInspectorBoundThreeVsThreeCards()
    {
        if (matchingPanel == null || (generatedCanvas != null && matchingPanel.transform.IsChildOf(generatedCanvas.transform)) ||
            secondTeammateProfileImage != null || thirdOpponentProfileImage != null) return;
        Transform panel = matchingPanel.transform;
        Transform localCard = CardRoot(panel, localProfileImage), teammateCard = CardRoot(panel, teammateProfileImage);
        Transform opponentCard = CardRoot(panel, opponentProfileImage), secondOpponentCard = CardRoot(panel, secondOpponentProfileImage);
        if (localCard == null || teammateCard == null || opponentCard == null || secondOpponentCard == null ||
            teammateNameText == null || secondOpponentNameText == null ||
            !teammateNameText.transform.IsChildOf(teammateCard) || !secondOpponentNameText.transform.IsChildOf(secondOpponentCard)) return;

        Transform teammateClone = CloneCard(teammateCard, panel, "Card05 (3v3)");
        Transform opponentClone = CloneCard(secondOpponentCard, panel, "Card06 (3v3)");
        secondTeammateProfileImage = Counterpart(teammateCard, teammateProfileImage.transform, teammateClone)?.GetComponent<Image>();
        secondTeammateNameText = Counterpart(teammateCard, teammateNameText.transform, teammateClone)?.GetComponent<TMP_Text>();
        thirdOpponentProfileImage = Counterpart(secondOpponentCard, secondOpponentProfileImage.transform, opponentClone)?.GetComponent<Image>();
        thirdOpponentNameText = Counterpart(secondOpponentCard, secondOpponentNameText.transform, opponentClone)?.GetComponent<TMP_Text>();

        // Keep each side where the scene put it; order cards inner → outer by their authored distance.
        float localSide = Mathf.Sign(localCard.localPosition.x == 0f ? -1f : localCard.localPosition.x);
        LayoutTeam(InnerToOuter(localCard, teammateCard, teammateClone), localSide);
        LayoutTeam(InnerToOuter(opponentCard, secondOpponentCard, opponentClone), -localSide);
    }

    private static Transform[] InnerToOuter(Transform first, Transform second, Transform clone)
    {
        // Authored cards keep their relative order; the clone always goes on the outside.
        return Mathf.Abs(first.localPosition.x) <= Mathf.Abs(second.localPosition.x)
            ? new[] { first, second, clone } : new[] { second, first, clone };
    }

    private void LayoutTeam(Transform[] innerToOuter, float side)
    {
        for (int i = 0; i < innerToOuter.Length && i < threeVsThreeCardDistances.Length; i++)
        {
            Vector3 position = innerToOuter[i].localPosition;
            innerToOuter[i].localPosition = new Vector3(side * threeVsThreeCardDistances[i], position.y, position.z);
            innerToOuter[i].localScale = Vector3.one * threeVsThreeCardScale;
        }
    }

    private static Transform CardRoot(Transform panel, Component part)
    {
        if (part == null || !part.transform.IsChildOf(panel) || part.transform == panel) return null;
        Transform card = part.transform;
        while (card.parent != panel) card = card.parent;
        return card;
    }

    private static Transform Counterpart(Transform sourceRoot, Transform sourcePart, Transform cloneRoot)
    {
        string path = sourcePart.name;
        for (Transform t = sourcePart.parent; t != null && t != sourceRoot; t = t.parent) path = t.name + "/" + path;
        return sourcePart == sourceRoot ? cloneRoot : cloneRoot.Find(path);
    }

    private static Transform CloneCard(Transform source, Transform panel, string name)
    {
        Transform clone = Instantiate(source.gameObject, panel, false).transform;
        clone.name = name;
        return clone;
    }
}
