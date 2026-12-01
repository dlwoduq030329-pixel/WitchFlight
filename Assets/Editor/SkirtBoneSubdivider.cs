using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EZhex1991.EZSoftBone;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

// 치마 본 체인(001..005_end)의 각 마디 사이에 중간 본을 넣어 5마디 → 10마디로 만든다.
// 원본 FBX 메쉬는 건드리지 않고, 웨이트를 나눈 복사본 메쉬(.asset)를 만들어 연결한다.
// 원래 본은 이름·순서 그대로 남기므로 다른 렌더러(sharktail 등)의 웨이트는 영향이 없다.
internal static class SkirtBoneSubdivider
{
    private const string MeshOutputPath = "Assets/Ch/Generated/Skirt_rurune_Subdivided.asset";
    private static readonly string[] PrefabPaths = { "Assets/Ch/ChPrefab.prefab", "Assets/ChPrefabForRobby.prefab" };
    private const string SkirtRendererName = "Skirt_rurune";
    // 중간 본으로 웨이트가 넘어가는 구간(마디 길이 비율). 0.25~0.75 사이에서 선형으로 넘긴다.
    private const float BlendStart = .25f, BlendEnd = .75f;
    private const int MaxBonesPerVertex = 4;

    private struct Insert { public Transform parent, child, mid; public int parentIndex; public Vector3 half; }

    [MenuItem("Tools/Witch Flight/Subdivide Skirt Bones (5 -> 10)")]
    private static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[SkirtBoneSubdivider] Play 모드에서는 실행할 수 없습니다."); return; }
        Mesh generated = null;
        foreach (var path in PrefabPaths)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (Subdivide(root, path, ref generated)) PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssetDatabase.SaveAssets();
    }

    private static bool Subdivide(GameObject root, string path, ref Mesh generated)
    {
        var solver = root.GetComponentsInChildren<EZSoftBone>(true).FirstOrDefault(x => x.name.Contains("Skirt"));
        var renderer = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(x => x.name == SkirtRendererName);
        if (solver == null || renderer == null || renderer.sharedMesh == null)
        { Debug.LogError($"[SkirtBoneSubdivider] {path}: 치마 EZSoftBone 또는 {SkirtRendererName} 렌더러가 없습니다."); return false; }
        var roots = solver.rootBones.Where(x => x != null).ToArray();
        if (roots.Any(r => SkirtSurfaceContact.ChainSubdivision(r) > 1))
        { Debug.Log($"[SkirtBoneSubdivider] {path}: 이미 나눠져 있어 건너뜁니다."); return false; }

        var bones = renderer.bones.ToList();
        var sourceMesh = renderer.sharedMesh;
        var bindposes = sourceMesh.bindposes.ToList();
        if (bindposes.Count != bones.Count)
        { Debug.LogError($"[SkirtBoneSubdivider] {path}: bindpose 수({bindposes.Count})와 본 수({bones.Count})가 다릅니다."); return false; }

        // 원본 본 순서 기준으로 정렬해 두 프리팹에서 같은 순서로 본이 추가되게 한다(메쉬 공유).
        var chainBones = new HashSet<Transform>();
        foreach (var r in roots)
            for (var c = r; c != null; c = SkirtSurfaceContact.NextChainBone(c)) chainBones.Add(c);
        var inserts = new List<Insert>();
        for (int i = 0; i < bones.Count; i++)
        {
            var bone = bones[i];
            var next = SkirtSurfaceContact.NextChainBone(bone);
            if (bone == null || !chainBones.Contains(bone) || next == null) continue;
            inserts.Add(new Insert { parent = bone, child = next, parentIndex = i, half = next.localPosition * .5f });
        }
        var ends = roots.Select(r => { var c = r; while (SkirtSurfaceContact.NextChainBone(c) != null) c = SkirtSurfaceContact.NextChainBone(c); return c; }).ToList();
        if (inserts.Count == 0) { Debug.LogError($"[SkirtBoneSubdivider] {path}: 나눌 마디가 없습니다."); return false; }

        // 계층 변경: parent → mid → child (월드 위치 유지, mid는 parent 기준 회전 0·스케일 1)
        for (int k = 0; k < inserts.Count; k++)
        {
            var ins = inserts[k];
            var mid = new GameObject(ins.parent.name + SkirtSurfaceContact.MidBoneSuffix).transform;
            mid.gameObject.layer = ins.parent.gameObject.layer;
            mid.SetParent(ins.parent, false);
            mid.localPosition = ins.half; mid.localRotation = Quaternion.identity; mid.localScale = Vector3.one;
            mid.SetSiblingIndex(ins.child.GetSiblingIndex());
            ins.child.SetParent(mid, true);
            ins.mid = mid; inserts[k] = ins;
        }

        if (generated == null) generated = BuildMesh(sourceMesh, bindposes, inserts);
        if (generated == null) return false;
        foreach (var ins in inserts) bones.Add(ins.mid);
        if (generated.bindposes.Length != bones.Count)
        { Debug.LogError($"[SkirtBoneSubdivider] {path}: 생성 메쉬의 본 수가 맞지 않습니다. 두 프리팹의 치마 본 구성이 다른지 확인하세요."); return false; }
        renderer.bones = bones.ToArray();
        renderer.sharedMesh = generated;

        // 끝 본을 맨 아래 마디까지 늘리고, 고정 구간(허리 쪽)은 기존과 같은 길이로 유지한다.
        solver.endBones.Clear();
        solver.endBones.AddRange(ends);
        solver.startDepth = solver.startDepth * 2;
        EditorUtility.SetDirty(solver);
        EditorUtility.SetDirty(renderer);
        Debug.Log($"[SkirtBoneSubdivider] {path}: 중간 본 {inserts.Count}개 추가, startDepth={solver.startDepth}");
        return true;
    }

    private static Mesh BuildMesh(Mesh source, List<Matrix4x4> bindposes, List<Insert> inserts)
    {
        var mesh = UnityEngine.Object.Instantiate(source);
        mesh.name = Path.GetFileNameWithoutExtension(MeshOutputPath);
        var vertices = source.vertices;
        var perVertex = source.GetBonesPerVertex();
        var weights = source.GetAllBoneWeights();

        // 원래 본 index → (중간 본 index, 마디 시작·끝 위치(메쉬 공간))
        int baseCount = bindposes.Count;
        var split = new Dictionary<int, (int mid, Vector3 head, Vector3 tail)>();
        var newBindposes = new List<Matrix4x4>(bindposes);
        for (int k = 0; k < inserts.Count; k++)
        {
            var ins = inserts[k];
            Matrix4x4 bind = bindposes[ins.parentIndex], boneToMesh = bind.inverse;
            split[ins.parentIndex] = (baseCount + k, boneToMesh.MultiplyPoint3x4(Vector3.zero), boneToMesh.MultiplyPoint3x4(ins.half * 2f));
            newBindposes.Add(Matrix4x4.Translate(-ins.half) * bind);
        }

        var outPerVertex = new byte[vertices.Length];
        var outWeights = new List<BoneWeight1>(weights.Length * 2);
        var scratch = new List<BoneWeight1>(8);
        int offset = 0;
        for (int v = 0; v < vertices.Length; v++)
        {
            scratch.Clear();
            for (int j = 0; j < perVertex[v]; j++)
            {
                var w = weights[offset + j];
                if (split.TryGetValue(w.boneIndex, out var s))
                {
                    Vector3 axis = s.tail - s.head;
                    float t = axis.sqrMagnitude > 1e-12f ? Vector3.Dot(vertices[v] - s.head, axis) / axis.sqrMagnitude : 0f;
                    float f = Mathf.Clamp01((t - BlendStart) / (BlendEnd - BlendStart));
                    if (1f - f > 0f) scratch.Add(new BoneWeight1 { boneIndex = w.boneIndex, weight = w.weight * (1f - f) });
                    if (f > 0f) scratch.Add(new BoneWeight1 { boneIndex = s.mid, weight = w.weight * f });
                }
                else scratch.Add(w);
            }
            offset += perVertex[v];
            scratch.Sort((a, b) => b.weight.CompareTo(a.weight));
            int count = Mathf.Min(MaxBonesPerVertex, scratch.Count);
            float sum = 0f;
            for (int j = 0; j < count; j++) sum += scratch[j].weight;
            for (int j = 0; j < count; j++)
                outWeights.Add(new BoneWeight1 { boneIndex = scratch[j].boneIndex, weight = sum > 0f ? scratch[j].weight / sum : 0f });
            outPerVertex[v] = (byte)count;
        }

        mesh.bindposes = newBindposes.ToArray();
        using (var nPer = new NativeArray<byte>(outPerVertex, Allocator.Temp))
        using (var nW = new NativeArray<BoneWeight1>(outWeights.ToArray(), Allocator.Temp))
            mesh.SetBoneWeights(nPer, nW);

        var folder = Path.GetDirectoryName(MeshOutputPath).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), Path.GetFileName(folder));
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshOutputPath);
        if (existing != null) { EditorUtility.CopySerialized(mesh, existing); UnityEngine.Object.DestroyImmediate(mesh); mesh = existing; }
        else AssetDatabase.CreateAsset(mesh, MeshOutputPath);
        Debug.Log($"[SkirtBoneSubdivider] 메쉬 생성: {MeshOutputPath} (본 {newBindposes.Count}개)");
        return mesh;
    }
}
