using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Settings > 조작: zoom sensitivity row (ZoomGamdo) and reset-button placement.
public sealed partial class ControlSettingsUI
{
    [Header("줌 감도")]
    [Tooltip("비우면 ZoomGamdo/Slider를 자동으로 찾습니다.")]
    [SerializeField] private Slider zoomSensitivitySlider;
    [Tooltip("비우면 ZoomGamdo/SliderText를 자동으로 찾습니다.")]
    [SerializeField] private TMP_Text zoomSensitivityText;
    [Tooltip("ZoomGamdo 행의 이름 텍스트에 표시할 문구입니다.")]
    [SerializeField] private string zoomSensitivityLabel = "줌 감도";
    [Header("키 설정 초기화 버튼 위치")]
    [Tooltip("이 문구를 가진 제목 텍스트와 같은 높이에 키 설정 초기화 버튼을 맞춥니다. 비우면 위치를 바꾸지 않습니다.")]
    [SerializeField] private string resetButtonAlignHeader = "키보드";
    [Header("줌 감도 행 자동 생성 (ZoomGamdo가 없는 설정창: 전투씬 SettingUI 프리팹)")]
    [Tooltip("Gamdo 행을 복제해 바로 아래에 둘 때의 간격입니다. 아래 행들도 이만큼 내려갑니다.")]
    [SerializeField, Min(0f)] private float generatedZoomRowSpacing = 70f;
    [Tooltip("행을 추가한 뒤 마지막 행이 탭 아래로 넘치면 전체를 올립니다. 탭 아래 끝에서 남길 여백입니다.")]
    [SerializeField, Min(0f)] private float generatedZoomBottomPadding = 8f;

    private void BindZoomSensitivity()
    {
        EnsureZoomSensitivityRow();
        if (zoomSensitivitySlider == null) zoomSensitivitySlider = transform.Find("ZoomGamdo/Slider")?.GetComponent<Slider>();
        if (zoomSensitivityText == null) zoomSensitivityText = transform.Find("ZoomGamdo/SliderText")?.GetComponent<TMP_Text>();
        TMP_Text label = transform.Find("ZoomGamdo/ThemeText")?.GetComponent<TMP_Text>();
        if (label != null && !string.IsNullOrEmpty(zoomSensitivityLabel)) label.text = zoomSensitivityLabel;
        if (zoomSensitivitySlider == null) return;
        // Same normalized 0.01~1 slider convention as the base sensitivity row.
        zoomSensitivitySlider.minValue = .01f;
        zoomSensitivitySlider.maxValue = 1f;
        zoomSensitivitySlider.wholeNumbers = false;
        zoomSensitivitySlider.navigation = new Navigation { mode = Navigation.Mode.None };
        zoomSensitivitySlider.onValueChanged.AddListener(ChangeZoomSensitivity);
    }

    private void ChangeZoomSensitivity(float value) => ControlSettings.SetZoomSensitivity(value * 100f);

    private void RefreshZoomSensitivity()
    {
        float value = ControlSettings.ZoomSensitivity;
        if (zoomSensitivitySlider != null) zoomSensitivitySlider.SetValueWithoutNotify(value / 100f);
        if (zoomSensitivityText != null) zoomSensitivityText.text = Mathf.RoundToInt(value).ToString();
    }

    // The battle SettingUI prefab has no ZoomGamdo row. Clone the authored Gamdo row at runtime
    // (scene/prefab assets stay untouched) and push the rows below it down.
    private void EnsureZoomSensitivityRow()
    {
        if (zoomSensitivitySlider != null || transform.Find("ZoomGamdo") != null) return;
        var source = transform.Find("Gamdo") as RectTransform;
        if (source == null) return;
        float sourceY = source.anchoredPosition.y;
        var row = Instantiate(source.gameObject, transform, false).GetComponent<RectTransform>();
        row.name = "ZoomGamdo";
        row.SetSiblingIndex(source.GetSiblingIndex() + 1);
        row.anchoredPosition = source.anchoredPosition - new Vector2(0f, generatedZoomRowSpacing);
        var reset = resetButton != null ? resetButton.transform : null;
        foreach (Transform child in transform)
            if (child != row && child != reset && child is RectTransform rect && rect.anchoredPosition.y < sourceY)
                rect.anchoredPosition -= new Vector2(0f, generatedZoomRowSpacing);

        // Keep the last visible row inside the tab by moving the whole list up if needed.
        var tab = (RectTransform)transform;
        float lowest = float.MaxValue;
        foreach (Transform child in transform)
        {
            if (child == reset || !child.gameObject.activeSelf || !(child is RectTransform rect)) continue;
            Vector3[] corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            lowest = Mathf.Min(lowest, tab.InverseTransformPoint(corners[0]).y);
        }
        float overflow = tab.rect.yMin + generatedZoomBottomPadding - lowest;
        if (lowest == float.MaxValue || overflow <= 0f) return;
        foreach (Transform child in transform)
            if (child != reset && child is RectTransform rect)
                rect.anchoredPosition += new Vector2(0f, overflow);
    }

    // Keeps the reset button on the "키보드" header line instead of over the sensitivity rows.
    private void AlignResetButtonToKeyboardHeader()
    {
        if (resetButton == null || string.IsNullOrEmpty(resetButtonAlignHeader)) return;
        var button = resetButton.transform as RectTransform;
        var parent = button != null ? button.parent as RectTransform : null;
        if (parent == null) return;
        TMP_Text header = null;
        foreach (Transform child in transform)
        {
            TMP_Text text = child.GetComponent<TMP_Text>();
            if (text != null && text.text.Trim() == resetButtonAlignHeader) { header = text; break; }
        }
        if (header == null) return;
        Canvas.ForceUpdateCanvases();
        Vector3 headerCenter = header.rectTransform.TransformPoint(header.rectTransform.rect.center);
        Vector3 buttonCenter = button.TransformPoint(button.rect.center);
        float dy = parent.InverseTransformPoint(headerCenter).y - parent.InverseTransformPoint(buttonCenter).y;
        button.anchoredPosition += new Vector2(0f, dy);
    }
}
