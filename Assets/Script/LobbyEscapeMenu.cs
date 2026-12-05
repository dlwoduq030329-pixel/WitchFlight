using DG.Tweening;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Independent of the 3D camera: the same authored menu works in both lobby views.
[DefaultExecutionOrder(1000)]
public sealed class LobbyEscapeMenu : MonoBehaviour
{
    public static bool IsOpen { get; private set; }
    private GameObject menu, settings;
    private readonly System.Collections.Generic.List<GameObject> exitPopups = new System.Collections.Generic.List<GameObject>();
    // Tabs that open a panel outside LobbyMenuCanvas (AccountSetUI, DeveloperUI on robbyCanvas). That canvas is
    // camera-space, so the overlay menu always covers it: hide the menu while such a panel is shown instead.
    private readonly System.Collections.Generic.List<GameObject> sidePanels = new System.Collections.Generic.List<GameObject>();
    private CanvasGroup menuGroup;
    private DOTweenAnimation[] entrance = System.Array.Empty<DOTweenAnimation>();
    private bool needsBind = true, menuWasVisible;
    private CursorLockMode savedLock;
    private bool savedVisible;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        IsOpen = false;
        var host = new GameObject("Lobby menu controller");
        DontDestroyOnLoad(host);
        host.AddComponent<LobbyEscapeMenu>();
    }
    private void OnEnable() => SceneManager.sceneLoaded += SceneLoaded;
    private void OnDisable()
    {
        SceneManager.sceneLoaded -= SceneLoaded;
        IsOpen = false;
    }
    private void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        needsBind = true;
        menuWasVisible = false;
        IsOpen = false;
    }
    private void Bind()
    {
        needsBind = false;
        menu = settings = null;
        exitPopups.Clear();
        sidePanels.Clear();
        menuGroup = null;
        entrance = System.Array.Empty<DOTweenAnimation>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;
            bool battle = false;
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponentInChildren<BattleHud>(true) != null) { battle = true; break; }
            if (battle) continue;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var child in root.GetComponentsInChildren<Transform>(true))
                {
                    if (child.name == "MenuUI") menu = child.gameObject;
                    if (child.name == "SettingUI") settings = child.gameObject;
                }
        }
        if (menu == null) return;
        EnsureIndependentCanvas();
        // The quit confirmation opened from this menu must draw and click above it: it lives on a camera-space
        // canvas, which an overlay canvas always covers, so it moves next to the menu (like SettingUI).
        foreach (var button in menu.GetComponentsInChildren<Button>(true))
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                if (button.onClick.GetPersistentTarget(i) is GameObject popup && popup.name == "PopupUI_GameExit" &&
                    !exitPopups.Contains(popup))
                {
                    if (popup.transform.parent != menu.transform.parent) popup.transform.SetParent(menu.transform.parent, false);
                    exitPopups.Add(popup);
                }
        foreach (var button in menu.GetComponentsInChildren<Button>(true))
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                // Already-shown objects (e.g. RobbyUI hidden by a tab) are not panels the menu opens.
                if (button.onClick.GetPersistentTarget(i) is GameObject panel && panel != menu && !panel.activeSelf &&
                    !panel.transform.IsChildOf(menu.transform.parent) && !sidePanels.Contains(panel))
                    sidePanels.Add(panel);
        menuGroup = menu.GetComponent<CanvasGroup>();
        if (menuGroup == null) menuGroup = menu.AddComponent<CanvasGroup>();
        var background = menu.transform.Find("Background");
        if (background != null) entrance = background.GetComponents<DOTweenAnimation>();
        foreach (var animation in entrance)
        {
            animation.autoKill = false;
            animation.autoPlay = false;
            if (animation.tween != null && animation.tween.IsActive()) animation.tween.SetAutoKill(false).Pause();
        }
        var canvas = menu.GetComponent<Canvas>();
        if (canvas == null) canvas = menu.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 300;
        if (menu.GetComponent<GraphicRaycaster>() == null) menu.AddComponent<GraphicRaycaster>();
    }
    // A nested Canvas drops overrideSorting while its GameObject is inactive, so apply it while the popup is shown.
    private static void RaiseAboveMenu(GameObject popup)
    {
        if (popup == null || !popup.activeInHierarchy) return;
        var canvas = popup.GetComponent<Canvas>();
        if (canvas != null && canvas.overrideSorting && canvas.sortingOrder == 302) return;
        if (canvas == null) canvas = popup.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 302;
        if (popup.GetComponent<GraphicRaycaster>() == null) popup.AddComponent<GraphicRaycaster>();
    }
    private GameObject ActiveSidePanel()
    {
        foreach (var panel in sidePanels)
            if (panel != null && panel.activeInHierarchy) return panel;
        return null;
    }
    // ESC acts like the panel's own back button, so its extra close steps (transition, RobbyUI) still run.
    private static void CloseSidePanel(GameObject panel)
    {
        var back = panel.transform.Find("Theme/BackButton");
        var button = back != null ? back.GetComponent<Button>() : null;
        if (button != null && button.interactable) button.onClick.Invoke();
        if (panel.activeSelf) panel.SetActive(false);
    }
    private void EnsureIndependentCanvas()
    {
        // Robby is disabled in the 3D room. Reuse the authored panels outside that
        // hierarchy, without turning on the whole lobby or its camera.
        if (menu.transform.parent != null && menu.transform.parent.name == "LobbyMenuCanvas") return;
        Canvas originalCanvas = menu.GetComponentInParent<Canvas>(true);
        CanvasScaler originalScaler = originalCanvas != null
            ? originalCanvas.GetComponentInParent<CanvasScaler>(true) : null;
        var root = new GameObject("LobbyMenuCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        SceneManager.MoveGameObjectToScene(root, menu.scene);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        var scaler = root.GetComponent<CanvasScaler>();
        if (originalScaler != null)
        {
            scaler.uiScaleMode = originalScaler.uiScaleMode;
            scaler.referenceResolution = originalScaler.referenceResolution;
            scaler.screenMatchMode = originalScaler.screenMatchMode;
            scaler.matchWidthOrHeight = originalScaler.matchWidthOrHeight;
            scaler.scaleFactor = originalScaler.scaleFactor;
            scaler.referencePixelsPerUnit = originalScaler.referencePixelsPerUnit;
        }
        else
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
        }
        menu.transform.SetParent(root.transform, false);
        if (settings != null && !settings.transform.IsChildOf(menu.transform))
            settings.transform.SetParent(root.transform, false);
        if (settings != null)
        {
            var settingsCanvas = settings.GetComponent<Canvas>();
            if (settingsCanvas == null) settingsCanvas = settings.AddComponent<Canvas>();
            settingsCanvas.overrideSorting = true;
            settingsCanvas.sortingOrder = 301;
            if (settings.GetComponent<GraphicRaycaster>() == null) settings.AddComponent<GraphicRaycaster>();
        }
    }

    private void RestartEntrance()
    {
        foreach (var animation in entrance)
        {
            if (animation == null || !animation.isActiveAndEnabled || !animation.isActive || !animation.isValid) continue;
            animation.CreateTween(false, false);
            if (animation.tween != null && animation.tween.IsActive())
                animation.tween.SetAutoKill(false).SetUpdate(true).Restart();
        }
    }
    private void LateUpdate()
    {
        if (needsBind) Bind();
        if (NetworkGameManager.Instance != null && NetworkGameManager.Instance.IsBattleSceneLoaded)
        { IsOpen = false; return; }
        if (menu == null) return;
        foreach (var popup in exitPopups) RaiseAboveMenu(popup);
        RaiseAboveMenu(settings);
        GameObject sidePanel = ActiveSidePanel();
        // Before login the ESC menu (settings) must not open. Scenes without a LoginManager keep the old behaviour.
        bool loginBlocks = LoginManager.Instance != null && !LoginManager.Instance.IsLoggedIn;
        if (Input.GetKeyDown(KeyCode.Escape) && !MainRoomChatUI.BlocksLobbyInput && !loginBlocks)
        {
            if (settings != null && settings.activeInHierarchy)
            { settings.SetActive(false); menu.SetActive(true); }
            else if (sidePanel != null)
            { CloseSidePanel(sidePanel); menu.SetActive(true); sidePanel = ActiveSidePanel(); }
            else menu.SetActive(!menu.activeSelf);
        }
        bool visible = menu.activeInHierarchy;
        bool open = visible || (settings != null && settings.activeInHierarchy) || sidePanel != null;
        bool hideMenu = sidePanel != null;
        if (menuGroup != null && menuGroup.blocksRaycasts == hideMenu)
        {
            menuGroup.alpha = hideMenu ? 0f : 1f;
            menuGroup.interactable = !hideMenu;
            menuGroup.blocksRaycasts = !hideMenu;
        }
        if (open && !IsOpen) { savedLock = Cursor.lockState; savedVisible = Cursor.visible; }
        if (visible && !menuWasVisible) RestartEntrance();
        if (!visible && menuWasVisible)
            foreach (var animation in entrance)
                if (animation != null && animation.tween != null && animation.tween.IsActive()) animation.tween.Pause();
        if (open) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        else if (IsOpen) { Cursor.lockState = savedLock; Cursor.visible = savedVisible; }
        menuWasVisible = visible;
        IsOpen = open;
    }
}
