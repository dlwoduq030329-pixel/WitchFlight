using UnityEditor;
using UnityEngine;
using System.Text;
using System.IO;
using EZhex1991.EZSoftBone;
public static class SkirtContactDiagnostics {
[MenuItem("Tools/Skirt/Capture live pose %&F9")]
public static void Capture() { Object.FindFirstObjectByType<EunseoCharacterPhotoStudio>()?.Capture(); }
[MenuItem("Tools/Skirt/Inspect live pose %&F8")]
public static void Dump() {
var studio=Object.FindFirstObjectByType<EunseoCharacterPhotoStudio>();
if(studio==null)return;
var root=studio.character; var sb=new StringBuilder();
sb.AppendLine("Root "+root.name+" scale "+root.lossyScale);
foreach(var bone in root.GetComponentsInChildren<Transform>()) if(bone.name.StartsWith("Skirt_") || bone.name.Contains("Upperleg") || bone.name.Contains("Lowerleg")) sb.AppendLine(bone.name+" local="+root.InverseTransformPoint(bone.position).ToString("F4")+" parent="+bone.parent.name);
foreach(var sm in root.GetComponentsInChildren<SkinnedMeshRenderer>()) {sb.AppendLine("MESH "+sm.name+" "+sm.sharedMesh.name+" vertices "+sm.sharedMesh.vertexCount);}
foreach(var soft in root.GetComponentsInChildren<EZSoftBone>()) {sb.AppendLine("SOLVER "+soft.name+" enabled="+soft.enabled); foreach(var b in soft.rootBones)sb.AppendLine(" ROOT "+b.name);}
File.WriteAllText("Library/SkirtLive.txt",sb.ToString());
}
}
