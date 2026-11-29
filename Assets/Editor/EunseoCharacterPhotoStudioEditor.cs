using UnityEditor;
using UnityEngine;
[CustomEditor(typeof(EunseoCharacterPhotoStudio))]
public sealed class EunseoCharacterPhotoStudioEditor : Editor
{
    private Editor settingsEditor;
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var studio=(EunseoCharacterPhotoStudio)target;
        EditorGUILayout.HelpBox("Eunseo 전용. Settings에서 시작 위치/각도/Animation Clip/시간/출력 크기를 지정합니다. Play 후 Game 화면에서 구도를 조정하고 찍기를 누르세요. PNG는 프로젝트 Captures/Eunseo에 저장됩니다.",MessageType.Info);
        if(studio.settings==null) return;
        if(GUILayout.Button("현재 Scene 뷰 구도를 촬영 구도로 적용"))
        {
            var view=SceneView.lastActiveSceneView;
            if(view!=null && view.camera!=null)
            {
                Undo.RecordObject(studio.settings,"Set photo framing");
                studio.settings.cameraPosition=view.camera.transform.position;
                studio.settings.cameraEuler=view.camera.transform.eulerAngles;
                studio.settings.fieldOfView=view.camera.fieldOfView;
                EditorUtility.SetDirty(studio.settings);
                if(Application.isPlaying) studio.ApplySettings();
            }
        }
        if(Application.isPlaying)
        {
            if(GUILayout.Button("시작 설정 적용")) studio.ApplySettings();
            if(GUILayout.Button("현재 구도와 포즈 저장")) studio.RecordCurrentSettings();
            if(GUILayout.Button("찍기")) studio.Capture();
        }
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("촬영 설정",EditorStyles.boldLabel);
        CreateCachedEditor(studio.settings,null,ref settingsEditor);
        settingsEditor.OnInspectorGUI();
    }
    private void OnDisable() { if(settingsEditor!=null) DestroyImmediate(settingsEditor); }
}
