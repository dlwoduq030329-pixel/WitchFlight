using UnityEditor;
using UnityEngine;
using System.Text;
using System.IO;
using EZhex1991.EZSoftBone;
public static class SkirtContactDiagnostics {

[MenuItem("Tools/Skirt/Inspect hand grip %&F7")]
public static void DumpGrip() {
var studio=Object.FindFirstObjectByType<EunseoCharacterPhotoStudio>();
if(studio==null)return;
var a=studio.characterAnimator; var root=studio.character;
var rig=root.GetComponent<BroomMountRig>();
var broom=root.GetComponentInChildren<PlayerEquipment>(true).VisibleBroomForCloth.transform;
var sb=new StringBuilder();
foreach(HumanBodyBones id in new[]{HumanBodyBones.LeftUpperArm,HumanBodyBones.LeftLowerArm,HumanBodyBones.LeftHand,HumanBodyBones.LeftThumbProximal,HumanBodyBones.LeftThumbIntermediate,HumanBodyBones.LeftThumbDistal,HumanBodyBones.LeftIndexProximal,HumanBodyBones.LeftIndexIntermediate,HumanBodyBones.LeftIndexDistal,HumanBodyBones.LeftMiddleProximal,HumanBodyBones.LeftMiddleIntermediate,HumanBodyBones.LeftMiddleDistal}) {
var t=a.GetBoneTransform(id); if(t!=null)sb.AppendLine(id+" broomLocal="+broom.InverseTransformPoint(t.position).ToString("F6")+" world="+t.position.ToString("F6"));
}
sb.AppendLine("broom="+broom.name+" scale="+broom.lossyScale.ToString("F6"));
if(rig!=null&&rig.LeftGripPoint!=null)sb.AppendLine("target="+broom.InverseTransformPoint(rig.LeftGripPoint.position).ToString("F6"));
foreach(var mf in broom.GetComponentsInChildren<MeshFilter>()) {
using(var data=UnityEditor.MeshUtility.AcquireReadOnlyMeshData(mf.sharedMesh)) {
var v=new Unity.Collections.NativeArray<Vector3>(data[0].vertexCount,Unity.Collections.Allocator.Temp);
data[0].GetVertices(v);
foreach(var p in v) sb.AppendLine("v "+broom.InverseTransformPoint(mf.transform.TransformPoint(p)).ToString("F6"));
v.Dispose();
}}
File.WriteAllText("Library/HandGripLive.txt",sb.ToString());
}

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
