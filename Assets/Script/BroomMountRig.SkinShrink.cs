using System.Collections.Generic;
using UnityEngine;

// While mounted, shrink the shoulder skin under the puff sleeve (blend shapes listed in the pose library).
// Original weights are captured on the first mounted frame and restored on release.
public sealed partial class BroomMountRig
{
    private readonly List<SkinnedMeshRenderer> shrinkRenderers = new List<SkinnedMeshRenderer>();
    private readonly List<int> shrinkShapes = new List<int>();
    private readonly List<float> shrinkWeights = new List<float>();
    private readonly List<float> shrinkOriginal = new List<float>();
    private bool skinShrinkActive;

    private void ApplyRidingSkinShrink()
    {
        if (!skinShrinkActive)
        {
            skinShrinkActive = true;
            shrinkRenderers.Clear(); shrinkShapes.Clear(); shrinkWeights.Clear(); shrinkOriginal.Clear();
            var entries = poses != null ? poses.ridingSkinShrink : null;
            if (entries == null || entries.Count == 0 || animator == null) return;
            foreach (var skin in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = skin.sharedMesh;
                if (mesh == null || mesh.blendShapeCount == 0) continue;
                foreach (var entry in entries)
                {
                    if (string.IsNullOrEmpty(entry.shape)) continue;
                    int index = mesh.GetBlendShapeIndex(entry.shape);
                    if (index < 0) continue;
                    shrinkRenderers.Add(skin); shrinkShapes.Add(index);
                    shrinkWeights.Add(entry.weight); shrinkOriginal.Add(skin.GetBlendShapeWeight(index));
                }
            }
        }
        // Re-applied every frame so other blend shape writers (lobby reactions) cannot drop it while riding.
        for (int i = 0; i < shrinkRenderers.Count; i++)
            if (shrinkRenderers[i] != null) shrinkRenderers[i].SetBlendShapeWeight(shrinkShapes[i], shrinkWeights[i]);
    }

    private void RestoreRidingSkinShrink()
    {
        if (!skinShrinkActive) return;
        for (int i = 0; i < shrinkRenderers.Count; i++)
            if (shrinkRenderers[i] != null) shrinkRenderers[i].SetBlendShapeWeight(shrinkShapes[i], shrinkOriginal[i]);
        shrinkRenderers.Clear(); shrinkShapes.Clear(); shrinkWeights.Clear(); shrinkOriginal.Clear();
        skinShrinkActive = false;
    }
}
