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
        // Extra forward lean of the spine (degrees) so the hand reaches the shaft with a bent elbow.
        public float spineLean;
        // Let the rig twist the hand around the grip bar so the wrist stays straight (two-bone IK with an elbow pole).
        public bool straightWrist;
        // Spread both thighs outward (degrees, 0..45) so the broom body passes between the legs.
        public float legSpread;
        // Lift the head (degrees) after the spine lean.
        public float headPitch;
        // Lobby preview only: tilt the broom and rider nose-up around the seat (degrees) so the rider faces the camera better.
        public float lobbyPitch;
        // Lobby preview only: turn the rider about the body's vertical axis (degrees) so the face shows to the camera.
        public float lobbyYaw;
    }
    public List<Pose> poses = new List<Pose>();
    public Pose Find(int index) => poses.Find(p => p.broomIndex == index);
    public void Store(Pose pose) { poses.RemoveAll(p => p.broomIndex == pose.broomIndex); poses.Add(pose); }
}
