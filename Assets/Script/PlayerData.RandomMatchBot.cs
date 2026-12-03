using UnityEngine;

public partial class PlayerData
{
    // Host-only: random-match fill bots look like ordinary players (name, profile image, title).
    public void ApplyRandomMatchIdentity(string botName, int profile, int titleId)
    {
        if (!IsMatchBot || Object == null) return; // Host spawn path only (onBeforeSpawned).
        if (!string.IsNullOrWhiteSpace(botName)) playerName = NormalizePlayerName(botName);
        playerprofile = Mathf.Max(0, profile);
        if (TitleCatalog.Find(titleId) != null) EquippedTitleId = titleId;
    }
}
