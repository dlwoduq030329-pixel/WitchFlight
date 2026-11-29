using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

[CustomEditor(typeof(ElasticImage))]
public sealed class ElasticImageEditor : Editor
{
    bool editRegions = true;
    int selectedRegion;

    public override void OnInspectorGUI()
    {
        if (GUILayout.Button("이미지 위에 반응 영역 칠하기", GUILayout.Height(32)))
            ElasticImagePainter.Open((ElasticImage)target);
        DrawDefaultInspector();
        editRegions = EditorGUILayout.Toggle("마우스로 영역 편집", editRegions);
        var image = (ElasticImage)target;
        if (image.Regions != null && image.Regions.Length > 0)
        {
            var names = new string[image.Regions.Length];
            for (int i = 0; i < names.Length; i++) names[i] = $"{i + 1}. {image.Regions[i]?.name}";
            selectedRegion = EditorGUILayout.Popup("편집할 영역", Mathf.Clamp(selectedRegion, 0, names.Length - 1), names);
        }
        if (GUILayout.Button("Scene에서 이미지 보기"))
        {
            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.in2DMode = true;
                SceneView.lastActiveSceneView.FrameSelected();
            }
        }
        EditorGUILayout.HelpBox("Scene 화면에서 노란 원의 중심을 드래그하면 위치가 이동합니다. 선택한 영역의 좌·우 사각점을 드래그하면 너비, 위·아래 사각점을 드래그하면 높이가 바뀝니다. 다른 영역의 중심을 클릭하면 해당 영역이 선택됩니다. Ctrl+Z로 되돌릴 수 있습니다.", MessageType.Info);
        if (GUI.changed) SceneView.RepaintAll();
    }

    void OnSceneGUI()
    {
        var image = (ElasticImage)target;
        if (!editRegions || image.Regions == null) return;
        Rect rect = image.ImageRect;
        if (rect.width <= 0 || rect.height <= 0) return;
        using (new Handles.DrawingScope(image.rectTransform.localToWorldMatrix))
        {
            for (int i = 0; i < image.Regions.Length; i++)
            {
                var region = image.Regions[i];
                if (region == null || region.HasPaintedMask) continue;
                bool selected = i == selectedRegion;
                Handles.color = selected ? Color.yellow : new Color(0, 1, 1, .8f);
                Vector3 center = rect.min + Vector2.Scale(region.center, rect.size);
                Vector3 previous = center + Vector3.right * region.radius.x * rect.width;
                for (int j = 1; j <= 64; j++)
                {
                    float a = j * Mathf.PI * 2 / 64;
                    Vector3 next = center + new Vector3(Mathf.Cos(a)*region.radius.x*rect.width, Mathf.Sin(a)*region.radius.y*rect.height, 0);
                    Handles.DrawLine(previous, next);
                    previous = next;
                }
                Handles.Label(center + Vector3.up * 12, region.name);
                float size = HandleUtility.GetHandleSize(center) * .06f;
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.Slider2D(center, Vector3.forward, Vector3.right, Vector3.up,
                    size, Handles.DotHandleCap, Vector2.zero);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(image, "Move elastic image region");
                    selectedRegion = i;
                    region.center = new Vector2(Mathf.Clamp01((moved.x-rect.x)/rect.width), Mathf.Clamp01((moved.y-rect.y)/rect.height));
                    Save(image);
                    Repaint();
                }
                // Select by clicking the center, including a click without any dragging.
                Event e = Event.current;
                if (e.type == EventType.MouseUp && e.button == 0 &&
                    Vector2.Distance(HandleUtility.WorldToGUIPoint(center), e.mousePosition) < 12)
                {
                    selectedRegion = i;
                    Repaint();
                    SceneView.RepaintAll();
                }
                if (!selected) continue;
                Resize(image, region, center, Vector3.right, rect.width, true, size);
                Resize(image, region, center, Vector3.left, rect.width, true, size);
                Resize(image, region, center, Vector3.up, rect.height, false, size);
                Resize(image, region, center, Vector3.down, rect.height, false, size);
            }
        }
    }

    static void Resize(ElasticImage image, ElasticImage.Region region, Vector3 center,
        Vector3 axis, float dimension, bool horizontal, float size)
    {
        float radius = horizontal ? region.radius.x : region.radius.y;
        Vector3 point = center + axis * (radius * dimension);
        EditorGUI.BeginChangeCheck();
        Vector3 moved = Handles.Slider(point, axis, size, Handles.RectangleHandleCap, 0);
        if (!EditorGUI.EndChangeCheck()) return;
        Undo.RecordObject(image, "Resize elastic image region");
        float value = Mathf.Clamp(Vector3.Dot(moved - center, axis) / dimension, .005f, 1f);
        if (horizontal) region.radius.x = value;
        else region.radius.y = value;
        Save(image);
    }

    static void Save(ElasticImage image)
    {
        EditorUtility.SetDirty(image);
        PrefabUtility.RecordPrefabInstancePropertyModifications(image);
        image.SetVerticesDirty();
    }
    [MenuItem("GameObject/UI/Elastic Image", false, 2100)]
    static void Create(MenuCommand command)
    {
        GameObject parent = command.context as GameObject;
        Canvas canvas = parent != null ? parent.GetComponentInParent<Canvas>() : null;
        if (canvas == null) canvas = Object.FindFirstObjectByType<Canvas>();
        if (canvas == null)
        {
            var root = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Undo.RegisterCreatedObjectUndo(root, "Create Canvas");
        }
        var go = new GameObject("ElasticImage", typeof(RectTransform), typeof(CanvasRenderer), typeof(ElasticImage));
        GameObjectUtility.SetParentAndAlign(go, parent != null && parent.GetComponentInParent<Canvas>() != null ? parent : canvas.gameObject);
        go.GetComponent<RectTransform>().sizeDelta = new Vector2(600, 600);
        Undo.RegisterCreatedObjectUndo(go, "Create Elastic Image");
        Selection.activeGameObject = go;
    }
}
