using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Presentation only. Reuse on any magic detail panel; never equips or changes a loadout.
// Panel visibility stays with the owning screen / designer-authored Button.OnClick events.
[DisallowMultipleComponent]
public sealed class MagicDescriptionUI : MonoBehaviour
{
    [Header("Shared data (empty = Resources/MagicStatTable)")]
    [SerializeField] private MagicStatTable magicTable;

    [Header("Optional icon / name / description")]
    [SerializeField] private Image magicIcon;
    [SerializeField] private TMP_Text magicNameText;
    [SerializeField] private TMP_Text descriptionText;
    [SerializeField] private TMP_Text categoryText;
    [SerializeField] private TMP_Text castTypeText;
    [SerializeField] private TMP_Text featuresText;
    [Tooltip("마법 설명 한 줄의 최대 글자 수입니다. 넘으면 띄어쓰기 위치에서 줄을 바꿉니다. 0 이하이면 줄을 바꾸지 않습니다.")]
    [SerializeField, Min(0)] private int descriptionLineLength = 28;

    [Header("Read-only Sliders (0..1 display values map to each Slider's range)")]
    [SerializeField] private Slider damageSlider;
    [SerializeField] private Slider aimTimeSlider;
    [SerializeField] private Slider rangeSlider;
    [SerializeField] private Slider manaCostSlider;

    [Header("Optional ratings beside Sliders")]
    [SerializeField] private TMP_Text damageLabel;
    [SerializeField] private TMP_Text aimTimeLabel;
    [SerializeField] private TMP_Text rangeLabel;
    [SerializeField] private TMP_Text manaCostLabel;

    [Header("Optional fixed-stage perks (empty table = Resources/PerkStatTable)")]
    [SerializeField] private PerkStatTable perkTable;
    [Tooltip("선택한 마법의 1단계 특전 설명. 실제 획득 여부와 관계없이 강화 효과를 미리 보여줍니다.")]
    [SerializeField] private TMP_Text perk1DescriptionText;
    [Tooltip("선택한 마법의 2단계 특전 설명. 수치 치환은 특전 선택/Tab UI와 동일합니다.")]
    [SerializeField] private TMP_Text perk2DescriptionText;
    [Tooltip("특전 설명 한 줄의 최대 글자 수입니다. 넘으면 띄어쓰기 위치에서 줄을 바꿉니다. 0 이하이면 줄을 바꾸지 않습니다.")]
    [SerializeField, Min(0)] private int perkDescriptionLineLength = 32;
    [Tooltip("1단계 특전 설명이 여러 줄이 되면 2단계 특전 설명을 그만큼 아래로 내립니다.")]
    [SerializeField] private bool stackPerkDescriptions = true;

    [Header("Slider rating text")]
    [Tooltip("슬라이더 값(0~1)이 이 값보다 작으면 '낮음'으로 표시합니다.")]
    [SerializeField, Range(0f, 1f)] private float ratingMediumFrom = 1f / 3f;
    [Tooltip("슬라이더 값(0~1)이 이 값 이상이면 '높음'으로 표시합니다. 그 사이는 '중간'입니다.")]
    [SerializeField, Range(0f, 1f)] private float ratingHighFrom = 2f / 3f;

    private MagicType currentMagic = MagicType.None;

    private string RatingLabel(float value) => value >= ratingHighFrom ? "높음" : value >= ratingMediumFrom ? "중간" : "낮음";
    private MagicStatTable currentTable;
    private PerkStatTable currentPerkTable;

    // Can be called from Button.OnClick using a MagicType ID, not a table array index.
    // A prefab-local button may follow its screen's SelectMagic callback. Keep that
    // screen's table override instead of switching back to a different serialized table.
    public void ShowMagic(int magicId) => ShowMagic((MagicType)magicId, currentTable != null ? currentTable : magicTable, currentPerkTable);

    // Screens can supply their configured table so all previews use the same data as their icons.
    public void ShowMagic(MagicType magic, MagicStatTable sourceTable, PerkStatTable sourcePerkTable = null)
    {
        currentMagic = magic;
        currentTable = sourceTable != null ? sourceTable : magicTable != null ? magicTable : MagicStatTable.Default;
        bool valid = currentTable != null && magic >= MagicType.Fire && magic <= MagicType.BladeRain;
        MagicStatEntry stats = valid ? currentTable.GetStats(magic) : default;

        if (magicIcon != null)
        {
            Sprite icon = valid ? currentTable.GetIcon(magic) : null;
            if (magicIcon.sprite != icon) magicIcon.sprite = icon;
            magicIcon.enabled = icon != null;
        }
        SetText(magicNameText, valid ? stats.displayName : null);
        SetText(descriptionText, valid ? WrapPerkDescription(stats.description, descriptionLineLength) : null);
        SetText(categoryText, valid ? stats.displayCategory : null);
        SetText(castTypeText, valid ? stats.displayCastType : null);
        SetText(featuresText, valid ? stats.displayFeatures : null);
        SetSlider(damageSlider, stats.displayDamage);
        SetSlider(aimTimeSlider, stats.displayAimTime);
        SetSlider(rangeSlider, stats.displayRange);
        SetSlider(manaCostSlider, stats.displayManaCost);
        // Ratings follow the Slider value so the bar and its text can never disagree.
        SetText(damageLabel, valid ? RatingLabel(stats.displayDamage) : null);
        SetText(aimTimeLabel, valid ? RatingLabel(stats.displayAimTime) : null);
        SetText(rangeLabel, valid ? RatingLabel(stats.displayRange) : null);
        SetText(manaCostLabel, valid ? RatingLabel(stats.displayManaCost) : null);
        ShowPerks(valid ? magic : MagicType.None, sourcePerkTable);
    }

    // Refresh after editing a table during Play Mode, without selecting/equipping again.
    public void Refresh() => ShowMagic(currentMagic, currentTable, currentPerkTable);
    public void Clear() => ShowMagic(MagicType.None, currentTable, currentPerkTable);

    private void ShowPerks(MagicType magic, PerkStatTable sourceTable)
    {
        // Main/custom panels do not need to assign these optional fields.
        if (perk1DescriptionText == null && perk2DescriptionText == null) return;
        currentPerkTable = sourceTable != null ? sourceTable : perkTable != null ? perkTable : PerkStatTable.Default;
        SetPerkDescription(perk1DescriptionText, PerkRules.Spell(magic, 1));
        SetPerkDescription(perk2DescriptionText, PerkRules.Spell(magic, 2));
        StackPerkDescriptions();
    }

    private bool perkLayoutCaptured;
    private float perk1BaseY, perk2BaseY;

    // Keeps each perk's top edge where the designer placed it and pushes perk 2 below
    // the extra lines of perk 1, so wrapped descriptions never overlap each other.
    private void StackPerkDescriptions()
    {
        if (!stackPerkDescriptions || perk1DescriptionText == null || perk2DescriptionText == null) return;
        RectTransform first = perk1DescriptionText.rectTransform, second = perk2DescriptionText.rectTransform;
        if (!perkLayoutCaptured)
        {
            perk1BaseY = first.anchoredPosition.y;
            perk2BaseY = second.anchoredPosition.y;
            perkLayoutCaptured = true;
        }
        float extra1 = ExtraLineHeight(perk1DescriptionText), extra2 = ExtraLineHeight(perk2DescriptionText);
        first.anchoredPosition = new Vector2(first.anchoredPosition.x, perk1BaseY - extra1 * (1f - first.pivot.y));
        second.anchoredPosition = new Vector2(second.anchoredPosition.x, perk2BaseY - extra1 - extra2 * (1f - second.pivot.y));
    }

    private static float ExtraLineHeight(TMP_Text text)
    {
        if (string.IsNullOrEmpty(text.text)) return 0f;
        float single = text.GetPreferredValues("가", Mathf.Infinity, Mathf.Infinity).y;
        float full = text.GetPreferredValues(text.text, Mathf.Infinity, Mathf.Infinity).y;
        return Mathf.Max(0f, full - single);
    }

    // Inserts line breaks at the last space before each line exceeds maxChars.
    // A single word longer than the limit is broken at the limit.
    public static string WrapPerkDescription(string text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return text;
        var output = new System.Text.StringBuilder(text.Length + 8);
        foreach (string paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (output.Length > 0) output.Append('\n');
            string rest = paragraph.Trim();
            while (rest.Length > maxChars)
            {
                int cut = rest.LastIndexOf(' ', maxChars);
                if (cut <= 0) cut = maxChars;
                output.Append(rest, 0, cut).Append('\n');
                rest = rest.Substring(cut).TrimStart();
            }
            output.Append(rest);
        }
        return output.ToString();
    }

    private void SetPerkDescription(TMP_Text target, PerkId id)
    {
        if (target == null) return;
        PerkDefinition perk = id != PerkId.None && currentPerkTable != null ? currentPerkTable.Get(id) : null;
        // Reuse the live perk UI's formatter; do not leak {percent}/{seconds} tokens
        // or retain another spell's description when a definition is missing.
        SetText(target, perk != null ? WrapPerkDescription(BattlePerkUI.Description(perk), perkDescriptionLineLength) : null);
    }

    private static void SetSlider(Slider slider, float value)
    {
        if (slider == null) return;
        slider.interactable = false;
        slider.wholeNumbers = false;
        // Never invoke user OnValueChanged handlers while displaying a spell's information.
        float fill = float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);
        slider.SetValueWithoutNotify(slider.minValue + (slider.maxValue - slider.minValue) * fill);
    }

    private static void SetText(TMP_Text target, string value)
    {
        value ??= string.Empty;
        if (target != null && target.text != value) target.text = value;
    }
}
