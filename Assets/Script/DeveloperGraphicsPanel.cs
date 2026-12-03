using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Battle scenes only: bottom-left "그래픽 설정" button for developer accounts (isDeveloper).
// Brightness / saturation / contrast are saved per PC (DisplayCalibration.DeveloperGrading.cs).
// The button is clickable whenever the cursor is free (e.g. the ESC menu in battle).
public sealed class DeveloperGraphicsPanel : MonoBehaviour
{
    // Above every scene UI canvas (Unity's maximum is 32767).
    private const int SortingOrder = 32000;
    private TMP_FontAsset font;
    private GameObject root, panel;
    private Slider brightness, saturation, contrast;
    private TMP_Text brightnessValue, saturationValue, contrastValue;
    private float nextRefresh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => SceneManager.sceneLoaded -= SceneLoaded;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        SceneManager.sceneLoaded -= SceneLoaded;
        SceneManager.sceneLoaded += SceneLoaded;
        for (int i = 0; i < SceneManager.sceneCount; i++) Install(SceneManager.GetSceneAt(i));
    }

    private static void SceneLoaded(Scene scene, LoadSceneMode mode) => Install(scene);

    private static void Install(Scene scene)
    {
        if (!scene.isLoaded) return;
        var roots = scene.GetRootGameObjects();
        bool battle = false;
        foreach (var r in roots)
        {
            if (r.GetComponent<DeveloperGraphicsPanel>() != null) return;
            if (r.GetComponentInChildren<BattleManager>(true) != null) battle = true;
        }
        if (!battle) return;
        var owner = new GameObject("DeveloperGraphicsPanel");
        SceneManager.MoveGameObjectToScene(owner, scene);
        owner.AddComponent<DeveloperGraphicsPanel>().Build(roots);
    }

    private void Build(GameObject[] roots)
    {
        foreach (var r in roots)
        {
            foreach (var label in r.GetComponentsInChildren<TMP_Text>(true))
                if (label.font != null) { font = label.font; break; }
            if (font != null) break;
        }
        if (font == null) font = TMP_Settings.defaultFontAsset;

        var canvasObject = new GameObject("DeveloperGraphicsCanvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = true;
        canvas.sortingOrder = SortingOrder;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = .5f;

        var anchor = Rect("DeveloperGraphics", canvas.transform, Vector2.zero, new Vector2(220, 56));
        anchor.anchorMin = anchor.anchorMax = anchor.pivot = Vector2.zero;
        anchor.anchoredPosition = new Vector2(24, 24);
        root = anchor.gameObject;
        MakeButton("GraphicsButton", "그래픽 설정", anchor, new Vector2(110, 28), new Vector2(220, 56), () => panel.SetActive(!panel.activeSelf));

        var p = Rect("GraphicsPanel", anchor, Vector2.zero, new Vector2(560, 300));
        p.pivot = Vector2.zero;
        p.anchoredPosition = new Vector2(0, 68);
        p.gameObject.AddComponent<Image>().color = new Color(.06f, .09f, .14f, .96f);
        panel = p.gameObject;
        Text(p, "Title", "그래픽 설정 (이 PC에 저장)", new Vector2(280, 270), new Vector2(520, 40), 24, TextAlignmentOptions.Center, Color.white);
        Vector2 b = DisplayCalibration.DeveloperBrightnessRange, s = DisplayCalibration.DeveloperSaturationRange, c = DisplayCalibration.DeveloperContrastRange;
        brightness = Row(p, "밝기", 210, b, out brightnessValue);
        saturation = Row(p, "채도", 150, s, out saturationValue);
        contrast = Row(p, "대비", 90, c, out contrastValue);
        MakeButton("ResetButton", "초기화", p, new Vector2(280, 32), new Vector2(160, 44), () =>
        {
            DisplayCalibration.ResetDeveloperGrading();
            SyncSliders();
        });
        SyncSliders();
        foreach (var slider in new[] { brightness, saturation, contrast }) slider.onValueChanged.AddListener(_ => Apply());
        if (EventSystem.current == null && FindAnyObjectByType<EventSystem>() == null)
            new GameObject("DeveloperGraphicsEventSystem", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(transform, false);
        panel.SetActive(false);
        root.SetActive(false);
        Refresh();
    }

    private Slider Row(RectTransform parent, string label, float y, Vector2 range, out TMP_Text value)
    {
        Text(parent, label + "Label", label, new Vector2(60, y), new Vector2(90, 40), 24, TextAlignmentOptions.Left, Color.white);
        var go = DefaultControls.CreateSlider(new DefaultControls.Resources());
        go.name = label + "Slider";
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = new Vector2(300, y);
        rect.sizeDelta = new Vector2(320, 24);
        foreach (var image in go.GetComponentsInChildren<Image>(true))
            image.color = image.name == "Handle" ? new Color32(0x44, 0xDC, 0xCC, 255) :
                image.name == "Fill" ? new Color32(0x2B, 0x9E, 0x94, 255) : new Color(1f, 1f, 1f, .25f);
        var slider = go.GetComponent<Slider>();
        slider.minValue = range.x;
        slider.maxValue = range.y;
        slider.wholeNumbers = false;
        slider.navigation = new Navigation { mode = Navigation.Mode.None };
        value = Text(parent, label + "Value", "", new Vector2(510, y), new Vector2(80, 40), 22, TextAlignmentOptions.Right, Color.white);
        return slider;
    }

    private void Apply()
    {
        DisplayCalibration.SetDeveloperGrading(brightness.value, saturation.value, contrast.value, true);
        RefreshLabels();
    }

    private void SyncSliders()
    {
        brightness.SetValueWithoutNotify(DisplayCalibration.DeveloperBrightness);
        saturation.SetValueWithoutNotify(DisplayCalibration.DeveloperSaturation);
        contrast.SetValueWithoutNotify(DisplayCalibration.DeveloperContrast);
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        brightnessValue.text = DisplayCalibration.DeveloperBrightness.ToString("+0.00;-0.00;0.00");
        saturationValue.text = DisplayCalibration.DeveloperSaturation.ToString("0.00");
        contrastValue.text = DisplayCalibration.DeveloperContrast.ToString("0.00");
    }

    private void Update()
    {
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + .25f;
        Refresh();
    }

    private void Refresh()
    {
        if (root == null) return;
        bool visible = DeveloperAnalyticsMenu.HasAccess;
        if (root.activeSelf != visible) root.SetActive(visible);
        if (!visible && panel.activeSelf) panel.SetActive(false);
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 position, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        return rect;
    }

    private TMP_Text Text(Transform parent, string name, string value, Vector2 position, Vector2 size, float fontSize,
        TextAlignmentOptions alignment, Color color)
    {
        var label = Rect(name, parent, position, size).gameObject.AddComponent<TextMeshProUGUI>();
        label.font = font;
        label.text = value;
        label.fontSize = fontSize;
        label.alignment = alignment;
        label.color = color;
        label.raycastTarget = false;
        return label;
    }

    private void MakeButton(string name, string text, Transform parent, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction action)
    {
        var rect = Rect(name, parent, position, size);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = new Color32(0x44, 0xDC, 0xCC, 255);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(action);
        Text(rect, "Text", text, new Vector2(size.x * .5f, size.y * .5f), size, 22, TextAlignmentOptions.Center, new Color32(0x24, 0x24, 0x24, 255));
    }
}
