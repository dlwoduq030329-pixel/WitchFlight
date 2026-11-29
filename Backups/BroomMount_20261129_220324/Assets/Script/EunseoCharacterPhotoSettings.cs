using UnityEngine;
[CreateAssetMenu(menuName="WitchFlight/Eunseo Character Photo Settings")]
public sealed class EunseoCharacterPhotoSettings : ScriptableObject
{
    public Vector3 characterPosition = new Vector3(-.144f,0,0);
    public Vector3 characterEuler;
    public Vector3 cameraPosition = new Vector3(-.144f,1.0f,3f);
    public Vector3 cameraEuler = new Vector3(0,180,0);
    [Range(10,100)] public float fieldOfView = 35;
    public AnimationClip animation;
    [Min(0)] public float animationTime;
    public bool playAnimation;
    [Range(0,2)] public float animationSpeed = 1;
    public AnimationClip[] additionalAnimations;
    [Range(256,8192)] public int width = 3840;
    [Range(256,8192)] public int height = 2160;
    public bool postProcessing = true;
    public Color background = new Color(.18f,.22f,.28f,1);
    [Min(.01f)] public float moveSpeed = 1;
    [Range(.05f,1)] public float mouseSensitivity = .2f;
}
