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
        // Straighten the left-hand fingers toward the avatar rest pose (0 = animated grip, 1 = open) so the palm can rest on a thick bar.
        public float openHand;
        // Share of the wrist twist the forearm takes over (0 = all at the wrist), so the wrist skin does not pinch.
        public float forearmTwist;
    }
    [Serializable] public struct SkinShrink
    {
        [Tooltip("몸 메쉬의 블렌드셰이프 이름입니다(예: sholder_肩_L). 이 이름을 가진 캐릭터의 모든 스킨 메쉬에 적용됩니다.")]
        public string shape;
        [Tooltip("탑승 중 적용할 값(0~100)입니다.")]
        [Range(0f, 100f)] public float weight;
    }
    public List<Pose> poses = new List<Pose>();
    [Tooltip("빗자루에 탑승해 있는 동안에만 켜는 피부 축소 블렌드셰이프입니다. 빗자루를 잡으려 팔을 들 때 어깨 피부가 퍼프 소매 밖으로 보이지 않게 합니다. 모든 빗자루에 공통이고, 내리면 원래 값으로 돌아갑니다.")]
    public List<SkinShrink> ridingSkinShrink = new List<SkinShrink>();
    public Pose Find(int index) => poses.Find(p => p.broomIndex == index);
    public void Store(Pose pose) { poses.RemoveAll(p => p.broomIndex == pose.broomIndex); poses.Add(pose); }
}
