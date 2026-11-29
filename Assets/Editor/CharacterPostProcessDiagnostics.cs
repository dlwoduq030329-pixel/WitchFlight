using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using System.Text;
using System.IO;
internal static class CharacterPostProcessDiagnostics
{
    [MenuItem("Tools/WitchFlight/Character Post Process Diagnostics")]
    static void Dump()
    {
        var s = new StringBuilder();
        s.AppendLine($"Playing={Application.isPlaying}; ActiveScene={SceneManager.GetActiveScene().name}; Pipeline={GraphicsSettings.currentRenderPipeline}");
        for(int i=0;i<SceneManager.sceneCount;i++) s.AppendLine($"Scene: {SceneManager.GetSceneAt(i).path}");
        foreach(var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[]{"Assets/Settings"}))
        {
            var rd=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
            foreach(var f in rd.rendererFeatures) s.AppendLine($"Feature {rd.name}: {f?.GetType().Name} active={f?.isActive} data={EditorJsonUtility.ToJson(f)}");
        }
        var field=typeof(CharacterPostProcessExclusion).GetField("Active",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        s.AppendLine($"Registered={((System.Collections.Generic.HashSet<CharacterPostProcessExclusion>)field.GetValue(null)).Count}");
        foreach(var c in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            c.TryGetComponent<UniversalAdditionalCameraData>(out var d);
            s.AppendLine($"Camera={c.name} enabled={c.isActiveAndEnabled} scene={c.gameObject.scene.name} pp={d?.renderPostProcessing} type={d?.renderType} renderer={d?.scriptableRenderer}");
        }
        foreach(var m in Object.FindObjectsByType<CharacterPostProcessExclusion>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            s.AppendLine($"Marker={m.name}; enabled={m.isActiveAndEnabled}; scene={m.gameObject.scene.name}; renderers={m.GetComponentsInChildren<Renderer>().Length}");
        var shader=Shader.Find("Hidden/WitchFlight/CharacterPostProcessRestore");
        if(shader!=null) foreach(var msg in ShaderUtil.GetShaderMessages(shader)) s.AppendLine(msg.message);
        File.WriteAllText("Library/CharacterPostProcessDiagnostics.txt",s.ToString());

    }
    [MenuItem("Tools/WitchFlight/Test Character Post Process Exposure")]
    static void TestRender()
    {
        if (Application.isPlaying || SceneManager.GetActiveScene().name != "Battle") return;
        var camera = Camera.main;
        var profile=AssetDatabase.LoadAssetAtPath<CharacterPostProcessProfile>("Assets/Scenes/Battle/Battle_CharacterPostProcess.asset");
        if(camera == null || profile == null) return;
        var field=typeof(CharacterPostProcessExclusion).GetField("Active",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        var set=(System.Collections.Generic.HashSet<CharacterPostProcessExclusion>)field.GetValue(null);
        var added=new System.Collections.Generic.List<CharacterPostProcessExclusion>();
        foreach(var marker in Object.FindObjectsByType<CharacterPostProcessExclusion>(FindObjectsSortMode.None)) if(set.Add(marker)) added.Add(marker);
        var markers=Object.FindObjectsByType<CharacterPostProcessExclusion>(FindObjectsSortMode.None);
        if(markers.Length==0) return;
        var renderers=markers[0].GetComponentsInChildren<Renderer>();
        var layers=new System.Collections.Generic.Dictionary<GameObject,int>();
        foreach(var r in renderers) if(!layers.ContainsKey(r.gameObject)) { layers.Add(r.gameObject,r.gameObject.layer); r.gameObject.layer=31; }
        var pos=camera.transform.position; var rot=camera.transform.rotation; int cull=camera.cullingMask;
        var center=markers[0].transform.position+Vector3.up;
        camera.transform.position=center-markers[0].transform.forward*3.5f;
        camera.transform.LookAt(center);
        camera.cullingMask=1<<31;
        float old=profile.exposure;
        bool enabled=profile.enableColorGrading;
        var rt=new RenderTexture(640,360,24,RenderTextureFormat.ARGB32); rt.Create();
        var tex=new Texture2D(640,360,TextureFormat.RGB24,false);
        var previous=RenderTexture.active;
        try
        {
            var request=new RenderPipeline.StandardRequest { destination=rt };
            profile.enableColorGrading=true;
            profile.exposure=-2;
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active=rt; tex.ReadPixels(new Rect(0,0,640,360),0,0); tex.Apply();
            var a=tex.GetPixels32();
            File.WriteAllBytes("Library/CharacterPostProcessLow.png",tex.EncodeToPNG());
            profile.exposure=2;
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active=rt; tex.ReadPixels(new Rect(0,0,640,360),0,0); tex.Apply();
            var b=tex.GetPixels32(); int changed=0;
            for(int i=0;i<a.Length;i++) if(Mathf.Abs(a[i].r-b[i].r)+Mathf.Abs(a[i].g-b[i].g)+Mathf.Abs(a[i].b-b[i].b)>15) changed++;
            File.WriteAllBytes("Library/CharacterPostProcessHigh.png",tex.EncodeToPNG());
            File.AppendAllText("Library/CharacterPostProcessDiagnostics.txt",$"\nExposure test changed pixels={changed} / {a.Length}\n");
        }
        finally
        {
            camera.transform.SetPositionAndRotation(pos,rot); camera.cullingMask=cull;
            foreach(var pair in layers) pair.Key.layer=pair.Value;
            profile.exposure=old; profile.enableColorGrading=enabled;
            RenderTexture.active=previous; rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
            foreach(var marker in added) set.Remove(marker);
        }
    }
}
