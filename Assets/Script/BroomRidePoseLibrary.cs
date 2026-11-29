using System;
using System.Collections.Generic;
using UnityEngine;

// One explicit, persistent pose per equipment enum. No runtime auto-save.
public sealed class BroomRidePoseLibrary : ScriptableObject
{
    [Serializable] public struct LocalPose
    {
        public Vector3 position, scale;
        public Quaternion rotation;
        public LocalPose(Transform t) { position=t.localPosition; rotation=t.localRotation; scale=t.localScale; }
        public void Apply(Transform t) { t.SetLocalPositionAndRotation(position,rotation); t.localScale=scale; }
    }
    [Serializable] public sealed class Pose
    {
        public int broomIndex;
        public LocalPose mount, seat, grip, broom, handContact;
        public float handWeight = 1f;
        public bool alignPelvis = true;
    }
    public List<Pose> poses = new List<Pose>();
    public Pose Find(int index) => poses.Find(p => p.broomIndex == index);
    public void Store(Pose pose) { poses.RemoveAll(p => p.broomIndex == pose.broomIndex); poses.Add(pose); }
}
