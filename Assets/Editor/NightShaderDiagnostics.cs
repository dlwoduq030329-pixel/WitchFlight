using UnityEditor;
using UnityEngine;
[InitializeOnLoad]
public static class NightShaderDiagnostics
{
    static NightShaderDiagnostics() { EditorApplication.delayCall += Inspect; }
    private static void Inspect()
    {
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/TFFReactiveWind/NightVegetation.shader");
        var report = new System.Text.StringBuilder();
        report.AppendLine("Shader=" + shader + " supported=" + (shader != null && shader.isSupported));
        if (shader != null) foreach (var m in ShaderUtil.GetShaderMessages(shader)) report.AppendLine(m.severity + " " + m.message + " " + m.file + ":" + m.line);
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (r.gameObject.scene.name == "Battle_Night") foreach(var mat in r.sharedMaterials)
                if(mat == null || mat.shader == null || !mat.shader.isSupported || mat.shader.name.Contains("NightVegetation"))
                    report.AppendLine(r.name + " material=" + mat + " shader=" + (mat != null ? mat.shader : null));
        System.IO.File.WriteAllText("Library/NightShaderDiagnostics.txt",report.ToString());
    }
}
