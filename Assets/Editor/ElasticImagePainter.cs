using UnityEditor;
using UnityEngine;

public sealed class ElasticImagePainter : EditorWindow
{
    [SerializeField] Component targetImage;
    IElasticImageSurface Surface => targetImage as IElasticImageSurface;
    int selected;
    float brush = 35, softness = .6f;
    bool eraser, showOverlay = true, painting;
    Vector2 lastPoint;
    Texture2D overlay;
    int undoGroup;

    public static void Open(Component image)
    {
        var window = GetWindow<ElasticImagePainter>("반응 영역 칠하기");
        window.targetImage = image;
        window.minSize = new Vector2(450, 480);
        window.RefreshOverlay();
        window.Show();
    }
    void OnEnable() { Undo.undoRedoPerformed += RefreshOverlay; }
    void OnDisable()
    {
        EndStroke();
        Undo.undoRedoPerformed -= RefreshOverlay;
        if (overlay != null) DestroyImmediate(overlay);
    }
    ElasticImage.Region Current => Surface != null && Surface.Regions != null &&
        selected >= 0 && selected < Surface.Regions.Length ? Surface.Regions[selected] : null;

    void OnGUI()
    {
        EditorGUI.BeginChangeCheck();
        targetImage = (Component)EditorGUILayout.ObjectField("대상 이미지", targetImage, typeof(Component), true);
        if (EditorGUI.EndChangeCheck()) { selected = 0; RefreshOverlay(); }
        if (Surface == null) { EditorGUILayout.HelpBox("ElasticImage를 지정하세요.", MessageType.Info); return; }
        if (Application.isPlaying) { EditorGUILayout.HelpBox("영역 저장은 Play 모드를 종료한 뒤 해주세요.", MessageType.Info); return; }
        var regions = Surface.Regions;
        if (regions != null && regions.Length > 0)
        {
            string[] names = new string[regions.Length];
            for (int i = 0; i < names.Length; i++) names[i] = $"{i+1}. {regions[i]?.name}";
            EditorGUI.BeginChangeCheck();
            selected = EditorGUILayout.Popup("반응 영역", Mathf.Clamp(selected, 0, names.Length-1), names);
            if (EditorGUI.EndChangeCheck()) RefreshOverlay();
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("새 영역"))
            {
                var so = new SerializedObject(targetImage);
                var list = so.FindProperty("regions");
                selected = list.arraySize;
                list.InsertArrayElementAtIndex(selected);
                var entry = list.GetArrayElementAtIndex(selected);
                entry.FindPropertyRelative("name").stringValue = "칠한 영역 " + (selected + 1);
                entry.FindPropertyRelative("paintedMask").arraySize = ElasticImage.Region.MaskSize * ElasticImage.Region.MaskSize;
                so.ApplyModifiedProperties();
                // Inserting an array element duplicates its predecessor: explicitly clear its mask.
                Undo.RecordObject(targetImage, "New painted region");
                Current.paintedMask = new byte[ElasticImage.Region.MaskSize * ElasticImage.Region.MaskSize];
                Save();
            }
            GUI.enabled = Current != null;
            if (GUILayout.Button("칠한 영역 비우기"))
            {
                Undo.RecordObject(targetImage, "Clear painted region");
                Current.paintedMask = new byte[ElasticImage.Region.MaskSize * ElasticImage.Region.MaskSize];
                Save();
            }
            if (GUILayout.Button("되돌리기")) Undo.PerformUndo();
            GUI.enabled = true;
        }
        eraser = GUILayout.Toolbar(eraser ? 1 : 0, new[] { "브러시", "지우개 (Shift)" }) == 1;
        brush = EditorGUILayout.Slider("브러시 크기", brush, 3, 150);
        softness = EditorGUILayout.Slider("가장자리 부드러움", softness, .05f, 1);
        showOverlay = EditorGUILayout.Toggle("칠한 영역 표시", showOverlay);
        EditorGUILayout.HelpBox("드래그해서 칠하기 · Shift+드래그로 지우기 · Ctrl+Z 실행 취소\n초록색 부분만 반응합니다. 원본 이미지는 변경하지 않으며, 씬/프리팹 저장으로 영역도 저장됩니다.", MessageType.None);
        Texture texture = Surface.PreviewTexture;
        Rect textureUV = new Rect(0, 0, 1, 1);
        if (Surface.PreviewSprite != null)
        {
            Vector4 uv = UnityEngine.Sprites.DataUtility.GetOuterUV(Surface.PreviewSprite);
            textureUV = Rect.MinMaxRect(uv.x, uv.y, uv.z, uv.w);
        }
        Rect available = GUILayoutUtility.GetRect(100, 10000, 100, 10000, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        float aspect = texture != null ? (texture.width * textureUV.width) / Mathf.Max(1, texture.height * textureUV.height) : 1;
        Vector2 size = available.size;
        if (size.x / size.y > aspect) size.x = size.y * aspect; else size.y = size.x / aspect;
        Rect display = new Rect(available.center - size*.5f, size);
        EditorGUI.DrawRect(display, new Color(.18f,.18f,.18f));
        if (texture != null) GUI.DrawTextureWithTexCoords(display, texture, textureUV, true);
        if (showOverlay && overlay != null) GUI.DrawTexture(display, overlay, ScaleMode.StretchToFill, true);
        Event e = Event.current;
        int control = GUIUtility.GetControlID(FocusType.Passive);
        if (Current != null && e.type == EventType.MouseDown && e.button == 0 && display.Contains(e.mousePosition))
        {
            GUIUtility.hotControl = control;
            Undo.IncrementCurrentGroup(); undoGroup = Undo.GetCurrentGroup();
            Undo.RegisterCompleteObjectUndo(targetImage, "Paint image reaction region");
            painting = true;
            if (!Current.HasPaintedMask) Current.paintedMask = new byte[ElasticImage.Region.MaskSize * ElasticImage.Region.MaskSize];
            lastPoint = e.mousePosition;
            Paint(lastPoint, display, eraser || e.shift);
            e.Use();
        }
        if (painting && e.type == EventType.MouseDrag)
        {
            Vector2 next = e.mousePosition;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(lastPoint, next) / Mathf.Max(1, brush*.2f)));
            for (int i = 1; i <= steps; i++) Paint(Vector2.Lerp(lastPoint, next, (float)i/steps), display, eraser || e.shift);
            lastPoint = next;
            e.Use();
        }
        if (painting && (e.rawType == EventType.MouseUp || e.type == EventType.Ignore))
        {
            EndStroke(); GUIUtility.hotControl = 0; e.Use();
        }
        if (display.Contains(e.mousePosition))
        {
            Handles.BeginGUI();
            Handles.color = eraser || e.shift ? Color.red : Color.green;
            Handles.DrawWireDisc(e.mousePosition, Vector3.forward, brush);
            Handles.EndGUI();
            Repaint();
        }
    }
    void EndStroke()
    {
        if (!painting) return;
        painting = false;
        Undo.CollapseUndoOperations(undoGroup);
        if (targetImage != null) Save();
    }
    void Paint(Vector2 point, Rect rect, bool erase)
    {
        const int n = ElasticImage.Region.MaskSize;
        var mask = Current.paintedMask;
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            Vector2 pixel = new Vector2(rect.x + x*rect.width/(n-1), rect.yMax - y*rect.height/(n-1));
            float distance = Vector2.Distance(pixel, point) / brush;
            if (distance >= 1) continue;
            float strength = 1-Mathf.SmoothStep(0, 1, Mathf.InverseLerp(1-softness, 1, distance));
            int index = y*n+x;
            // Max/min coverage makes the stroke independent of the editor's event frequency.
            mask[index] = (byte)(erase ? Mathf.Min(mask[index], Mathf.RoundToInt(255*(1-strength))) : Mathf.Max(mask[index], Mathf.RoundToInt(255*strength)));
        }
        RefreshOverlay();
        Surface.RefreshGeometry();
    }
    void Save()
    {
        EditorUtility.SetDirty(targetImage);
        PrefabUtility.RecordPrefabInstancePropertyModifications(targetImage);
        Surface.RefreshGeometry();
        RefreshOverlay();
    }
    void RefreshOverlay()
    {
        const int n = ElasticImage.Region.MaskSize;
        if (overlay == null) overlay = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        var colors = new Color32[n*n];
        var region = Current;
        if (region != null)
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++) colors[y*n+x] = new Color(0, 1, .5f, .5f*region.Weight(new Vector2((float)x/(n-1), (float)y/(n-1))));
        overlay.SetPixels32(colors); overlay.Apply(false);
        if (Surface != null) Surface.RefreshGeometry();
        Repaint();
    }
}
