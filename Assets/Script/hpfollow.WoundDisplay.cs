using UnityEngine;
using UnityEngine.UI;

// Local view of a wound (healing reduction, e.g. curse) on the floating HP bar. The end of the remaining health
// turns purple in proportion to the blocked healing (50% -> half of the remaining bar, 100% -> all of it), and a
// skull like the curse icon floats above the bar while the wound lasts. Display only; reads replicated state.
public sealed partial class hpfollow
{
    [Header("회복 감소 표시")]
    [Tooltip("회복 감소 중 체력바에서 막힌 회복 비율만큼 덮는 보라색입니다.")]
    [SerializeField] private Color woundBarColor = new Color(.62f, .2f, 1f, 1f);
    [Tooltip("회복 감소 중 체력바 위에 띄우는 해골 크기(UI 픽셀)입니다.")]
    [SerializeField] private Vector2 woundSkullSize = new Vector2(30f, 30f);
    [Tooltip("해골 위치. 체력바 위쪽 가운데 기준이며 기본값은 닉네임 바로 위입니다.")]
    [SerializeField] private Vector2 woundSkullOffset = new Vector2(0f, 36f);

    private RectTransform woundFill;
    private Image woundSkull;
    private bool woundSkullFull;
    private static Sprite woundSkullSprite, woundSkullFullSprite;

    private void UpdateWoundDisplay()
    {
        float reduction = Mathf.Clamp01(owner.WoundHealingReduction);
        bool wounded = reduction > .001f;
        if (wounded && woundFill == null) CreateWoundViews();
        if (woundFill != null)
        {
            if (woundFill.gameObject.activeSelf != wounded) woundFill.gameObject.SetActive(wounded);
            if (wounded)
            {
                // The purple part is the blocked share of the health that is left, ending at the current HP.
                woundFill.anchorMin = new Vector2(healthFraction * (1f - reduction), 0f);
                woundFill.anchorMax = new Vector2(healthFraction, 1f);
            }
        }
        if (woundSkull != null)
        {
            if (woundSkull.gameObject.activeSelf != wounded) woundSkull.gameObject.SetActive(wounded);
            if (!wounded) return;
            bool full = reduction >= .999f;
            if (full != woundSkullFull) { woundSkullFull = full; woundSkull.sprite = SkullSprite(full); }
            float pulse = Mathf.Sin(Time.unscaledTime * 4f);
            woundSkull.rectTransform.localScale = Vector3.one * (1f + .06f * pulse);
            woundSkull.color = new Color(1f, 1f, 1f, .85f + .15f * pulse);
        }
    }

    private void CreateWoundViews()
    {
        if (viewRoot == null) return;
        // Generated bar: draw over the health fill inside the background. Custom prefab: over the whole bar.
        RectTransform bar = fallbackFill != null ? fallbackFill.parent as RectTransform :
            viewRoot.transform.childCount > 0 ? viewRoot.transform.GetChild(0) as RectTransform : null;
        if (bar == null) return;
        var fill = new GameObject("Wound (healing reduced)", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(bar, false);
        fill.transform.SetAsLastSibling();
        woundFill = (RectTransform)fill.transform;
        woundFill.offsetMin = woundFill.offsetMax = Vector2.zero;
        Image fillImage = fill.GetComponent<Image>();
        fillImage.color = woundBarColor;
        fillImage.raycastTarget = false;
        BattleWorldUI.ApplyLayer(fill);

        var skull = new GameObject("Wound skull", typeof(RectTransform), typeof(Image));
        skull.transform.SetParent(viewRoot.transform, false);
        woundSkull = skull.GetComponent<Image>();
        woundSkull.raycastTarget = false;
        woundSkull.preserveAspect = true;
        woundSkullFull = false;
        woundSkull.sprite = SkullSprite(false);
        RectTransform rect = woundSkull.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
        rect.pivot = new Vector2(.5f, 0f);
        rect.sizeDelta = woundSkullSize;
        rect.anchoredPosition = woundSkullOffset;
        BattleWorldUI.ApplyLayer(skull);
    }

    // Same drawing as the curse burst skulls: teal for a partial wound, violet when healing is fully blocked.
    private static Sprite SkullSprite(bool full)
    {
        ref Sprite cached = ref full ? ref woundSkullFullSprite : ref woundSkullSprite;
        if (cached != null) return cached;
        Texture2D texture = CurseSkullBurst.SkullTexture(full);
        cached = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        cached.name = full ? "Wound skull (full)" : "Wound skull";
        return cached;
    }
}
