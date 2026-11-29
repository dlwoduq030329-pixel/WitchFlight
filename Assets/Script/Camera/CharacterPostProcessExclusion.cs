using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Visual-only marker; does not change physics layers or network state.
[DisallowMultipleComponent]
public sealed class CharacterPostProcessExclusion : MonoBehaviour
{
    internal static readonly HashSet<CharacterPostProcessExclusion> Active = new();
    private PlayerDirectionalBlur silhouette;
    private void OnEnable() => Active.Add(this);
    private void OnDisable()
    {
        Active.Remove(this);
        silhouette?.Dispose();
        silhouette = null;
    }
    internal void Prepare()
    {
        silhouette ??= new PlayerDirectionalBlur();
        silhouette.PrepareSilhouette(transform);
    }
    internal void Draw(RasterCommandBuffer cmd, Camera camera, Texture depth)
        => silhouette?.DrawMask(cmd, camera, depth);
}
