using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
[CustomEditor(typeof(AnimatedElasticImage))]
public sealed class AnimatedElasticImageEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var effect = (AnimatedElasticImage)target;
        var image = effect.GetComponent<Image>();
        if (!image.raycastTarget)
        {
            EditorGUILayout.HelpBox("Image의 Raycast Target이 꺼져 있어 클릭/드래그 반응을 받을 수 없습니다.", MessageType.Warning);
            if (GUILayout.Button("클릭·드래그 입력 켜기"))
            {
                Undo.RecordObject(image, "Enable elastic image input");
                image.raycastTarget = true;
                EditorUtility.SetDirty(image);
                PrefabUtility.RecordPrefabInstancePropertyModifications(image);
            }
        }
        if (image.type != Image.Type.Simple || image.useSpriteMesh)
        {
            EditorGUILayout.HelpBox("탄성 효과는 Image Type Simple / Use Sprite Mesh 꺼짐이 필요합니다.", MessageType.Warning);
            if (GUILayout.Button("탄성 효과용 Image 설정 적용"))
            {
                Undo.RecordObject(image,"Configure animated elastic image");
                image.type=Image.Type.Simple; image.useSpriteMesh=false;
                EditorUtility.SetDirty(image);
                PrefabUtility.RecordPrefabInstancePropertyModifications(image);
            }
        }
        if (GUILayout.Button("이미지 위에 반응 영역 칠하기",GUILayout.Height(32))) ElasticImagePainter.Open(effect);
        DrawDefaultInspector();
        EditorGUILayout.HelpBox("기존 Image와 Animator를 그대로 사용합니다. 반응 영역은 프레임마다 동일한 이미지 좌표에 적용됩니다. 부위가 크게 움직이는 애니메이션의 자동 추적은 하지 않습니다.",MessageType.Info);
    }
}
