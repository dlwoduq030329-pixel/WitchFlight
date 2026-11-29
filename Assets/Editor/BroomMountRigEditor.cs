using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(BroomMountRig))]
public sealed class BroomMountRigEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var rig = (BroomMountRig)target;
        EditorGUILayout.HelpBox("SeatPoint: 앉는 위치 / LeftGripPoint: 손잡이 목표 / HandContactPoint: 손 안쪽 중심 / BroomMount: 빗자루 위치·각도. 저장은 명시적으로 누를 때만 실행됩니다.", MessageType.Info);
        EditorGUILayout.LabelField("Grip distance (world)", rig.GripError.ToString("F4"));
        using (new EditorGUI.DisabledScope(!Application.isPlaying || rig.Mount == null))
        {
            if (GUILayout.Button("현재 탑승 자세 저장 — 촬영 / 전투 공통")) Save(rig);
        }
    }
    [MenuItem("Tools/Broom/Save selected live riding pose")]
    private static void SaveSelected()
    {
        var selected = Selection.activeGameObject;
        var rig = selected != null ? selected.GetComponentInParent<BroomMountRig>() : null;
        if (rig == null) { Debug.LogWarning("저장할 캐릭터 또는 BroomMount 하위 오브젝트를 선택하세요."); return; }
        Save(rig);
    }
    public static void Save(BroomMountRig rig)
    {
        if (!Application.isPlaying) return;
        var pose = rig.CapturePose();
        if (pose == null || pose.broomIndex < 0) return;
        const string path = "Assets/Resources/BroomRidePoses.asset";
        var library = AssetDatabase.LoadAssetAtPath<BroomRidePoseLibrary>(path);
        if (library == null) { library = ScriptableObject.CreateInstance<BroomRidePoseLibrary>(); AssetDatabase.CreateAsset(library,path); }
        Undo.RecordObject(library,"Save broom riding pose");
        library.Store(pose); EditorUtility.SetDirty(library); AssetDatabase.SaveAssetIfDirty(library);
        Debug.Log("탑승 자세 저장 완료: " + path + " / broom index " + pose.broomIndex, library);
    }
}
