using UnityEngine;

// Standalone visual test. Uses the same DisplayCalibration value as login and battle.
public sealed class BrightnessCalibrationPreview : MonoBehaviour
{
    public Camera previewCamera;
    public Texture2D referenceImage;
    public float moveSpeed = 25f;
    private Texture2D gradedImage;
    private Color[] sourcePixels;
    private float original, selected, lastApplied = float.NaN;
    private bool showOriginal;
    private float imageIntensity, sceneBaseline;
    private Vector2 lastBaseline = new Vector2(float.NaN, float.NaN);
    private string status = "";
    private Font font;
    private Vector3 initialPosition;
    private Quaternion initialRotation;

    private void Start()
    {
        original = DisplayCalibration.UserBrightness;
        selected = 0f;
        imageIntensity = DisplayCalibration.ReferenceIntensity;
        sceneBaseline = DisplayCalibration.SceneBaseline;
        if (previewCamera == null) previewCamera = Camera.main;
        initialPosition = previewCamera.transform.position;
        initialRotation = previewCamera.transform.rotation;
        referenceImage = referenceImage != null ? referenceImage : Resources.Load<Texture2D>("BrightnessCalibrationPreview");
        if (referenceImage != null)
        {
            sourcePixels = referenceImage.GetPixels();
            gradedImage = new Texture2D(referenceImage.width, referenceImage.height, TextureFormat.RGBA32, false);
        }
        font = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 16);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Apply();
    }

    private void Apply()
    {
        float value = showOriginal ? 0f : selected;
        var baseline = new Vector2(imageIntensity, sceneBaseline);
        if (Mathf.Approximately(lastApplied, value) && baseline == lastBaseline) return;
        lastBaseline = baseline;
        DisplayCalibration.PreviewBaseline(imageIntensity, sceneBaseline);
        lastApplied = value;
        DisplayCalibration.Preview(value, 1f);
        if (sourcePixels == null) return;
        var pixels = new Color[sourcePixels.Length];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = DisplayCalibration.GradeReferenceSample(sourcePixels[i]);
        gradedImage.SetPixels(pixels);
        gradedImage.Apply(false);
    }

    private void Update()
    {
        // Unity Scene-view style: hold RMB to look and use WASD/QE to fly.
        if (!Input.GetMouseButton(1)) return;
        var t = previewCamera.transform;
        Vector3 angles = t.eulerAngles;
        float pitch = Mathf.DeltaAngle(0, angles.x) - Input.GetAxisRaw("Mouse Y") * 2f;
        t.rotation = Quaternion.Euler(Mathf.Clamp(pitch, -85, 85), angles.y + Input.GetAxisRaw("Mouse X") * 2f, 0);
        Vector3 delta = new Vector3(
            (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0),
            (Input.GetKey(KeyCode.E) ? 1 : 0) - (Input.GetKey(KeyCode.Q) ? 1 : 0),
            (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0));
        t.Translate(delta * (moveSpeed * (Input.GetKey(KeyCode.LeftShift) ? 3 : 1) * Time.unscaledDeltaTime));
    }

    private void OnGUI()
    {
        if (font != null) GUI.skin.font = font;
        float scale = Mathf.Min(Screen.width / 1280f, Screen.height / 720f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
        GUILayout.BeginArea(new Rect(16, 16, 440, 660), GUI.skin.box);
        GUILayout.Label("밝기 비교 테스트", new GUIStyle(GUI.skin.label) { fontSize = 24 });
        GUILayout.Label("가운데 고양이가 희미하게 보이도록 조절하세요.");
        Rect imageRect = GUILayoutUtility.GetRect(420, 236);
        GUI.DrawTexture(imageRect, Texture2D.blackTexture);
        if (gradedImage != null) GUI.DrawTexture(imageRect, gradedImage, ScaleMode.ScaleToFit);
        GUILayout.Label($"1. 이미지 색 조절: {imageIntensity:0.00}");
        imageIntensity = GUILayout.HorizontalSlider(imageIntensity, .1f, 3f);
        GUILayout.Label($"2. 실제 밝기 조절 (영점): {sceneBaseline:+0.00;-0.00;0.00}");
        sceneBaseline = GUILayout.HorizontalSlider(sceneBaseline, -.5f, .5f);
        GUILayout.Label($"3. 동적 조절 (사용자 값): {selected:+0.00;-0.00;0.00}");
        selected = GUILayout.HorizontalSlider(selected, -.5f, .5f);
        showOriginal = GUILayout.Toggle(showOriginal, "동적 값 0으로 비교");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("동적 값 0")) { selected = 0; showOriginal = false; }
        if (GUILayout.Button("영점 저장")) SaveBaseline();
        if (GUILayout.Button("카메라 초기화"))
            previewCamera.transform.SetPositionAndRotation(initialPosition, initialRotation);
        GUILayout.EndHorizontal();
        GUILayout.Label("1·2번으로 기준을 맞추고 영점을 저장하세요.\nUI 글자와 패널은 비교를 위해 밝기를 유지합니다.\n우클릭 + 마우스: 회전 / WASD·QE: 이동 / Shift: 빠르게\n3번은 저장되는 영점에 포함되지 않는 사용자 조절 시험값입니다.");
        GUILayout.Label(status);
        GUILayout.EndArea();
        Apply();
    }

    private void SaveBaseline()
    {
#if UNITY_EDITOR
        var asset = DisplayCalibration.Defaults;
        if (asset == null) { status = "기준 설정 에셋을 찾지 못했습니다."; return; }
        UnityEditor.Undo.RecordObject(asset, "Save brightness calibration baseline");
        asset.referenceIntensity = imageIntensity;
        asset.sceneBrightness = sceneBaseline;
        UnityEditor.EditorUtility.SetDirty(asset);
        UnityEditor.AssetDatabase.SaveAssetIfDirty(asset);
        status = "영점 저장 완료: 회원가입 · 로그인 · 인게임에 공통 적용";
#else
        status = "공통 영점 저장은 Unity 에디터에서 진행해 주세요.";
#endif
    }

    private void OnDestroy()
    {
        DisplayCalibration.ClearBaselinePreview();
        DisplayCalibration.Preview(original, 1f);
        if (gradedImage != null) Destroy(gradedImage);
        if (font != null) Destroy(font);
    }
}
