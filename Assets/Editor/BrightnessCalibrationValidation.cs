using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BrightnessCalibrationValidation
{
    [MenuItem("Tools/WitchFlight/Validate Brightness Calibration")]
    public static void Run()
    {
        var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/BrightnessCalibrationTest.unity");
        try
        {
            BrightnessCalibrationPreview preview = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == "battlemanager" || root.name == "BattleUI")
                    throw new Exception("Combat root retained: " + root.name);
                var found = root.GetComponentInChildren<BrightnessCalibrationPreview>(true);
                if (found != null) preview = found;
            }
            if (preview == null || preview.previewCamera == null) throw new Exception("Missing preview camera.");
            var texture = Resources.Load<Texture2D>("BrightnessCalibrationPreview");
            if (texture == null || !texture.isReadable || texture.GetPixels().Length == 0)
                throw new Exception("Reference image is not readable.");
            if (DisplayCalibration.Defaults == null) throw new Exception("Missing defaults.");
            var shader = Resources.Load<Shader>("DisplayCalibration");
            if (shader == null || ShaderUtil.ShaderHasError(shader)) throw new Exception("Brightness shader error.");
            float original = DisplayCalibration.UserBrightness;
            DisplayCalibration.PreviewBaseline(1f, .2f);
            DisplayCalibration.Preview(.1f, 1f);
            if (Mathf.Abs(DisplayCalibration.Brightness - .3f) > .00001f)
                throw new Exception("Baseline and user adjustment are not composed correctly.");
            DisplayCalibration.ClearBaselinePreview();
            DisplayCalibration.Preview(original, 1f);
            File.WriteAllText("Library/BrightnessCalibrationValidation.txt",
                "PASS: scene loads; camera, readable reference, defaults, shader and baseline composition verified.");
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }
}
