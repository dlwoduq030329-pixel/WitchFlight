using UnityEngine;
using EZhex1991.EZSoftBone;

[DefaultExecutionOrder(15300)]
public sealed class FlightSkirtShapeLimit : MonoBehaviour
{
    public EZSoftBone solver;
    public Transform[] chainRoots;
    [Range(0f, 40f)] public float maxJointBend = 32f;
    [Range(0f, .2f)] public float maxModelDisplacement = .13f;
    [Range(0f, 30f)] public float flutterDegrees = 18f;
    [Range(0f, 16f)] public float baseFlutterDegrees = 5f;
    [Tooltip("Minimum moving flutter strength, reached smoothly at low speed so normal cruise is visibly animated.")]
    [Range(0f, 1f)] public float cruiseFlutterFloor = .65f;
    [Range(1f, 2f)] public float boostFlutterMultiplier = 1.5f;
    private LobbySkirtSoftBone wind;
    private struct Joint
    {
        public Transform bone, anchor;
        public Vector3 position, anchorPosition;
        public Quaternion rotation;
        public Vector3 flutterAxis;
        public float phase;
        // 관절 수가 늘어도 전체 펄럭임 각도가 같도록 관절당 각도를 나눈다.
        public float flutterScale;
    }
    private Joint[] joints;
    private void Awake()
    {
        var list = new System.Collections.Generic.List<Joint>();
        wind = GetComponent<LobbySkirtSoftBone>();
        if (chainRoots != null)
            foreach (var root in chainRoots)
            {
                if (root == null) continue;
                // Only the configured 001..004 chain, never ribbon branches.
                // 10마디(중간 본) 체인이면 같은 높이 구간(003..004_mid)을 쓴다.
                int subdivision = SkirtSurfaceContact.ChainSubdivision(root);
                Transform current = root;
                for (int depth = 0; depth < 4 * subdivision && current != null; depth++)
                {
                    if (depth >= 2 * subdivision) list.Add(new Joint { bone = current, anchor = root,
                        position = current.localPosition, rotation = current.localRotation,
                        anchorPosition = root.InverseTransformPoint(current.position),
                        flutterAxis = current.parent.InverseTransformDirection(root.right).normalized,
                        phase = list.Count * .7f, flutterScale = 1f / subdivision });
                    current = SkirtSurfaceContact.NextChainBone(current);
                }
            }
        joints = list.ToArray();
    }
    private void LateUpdate()
    {
        if (solver == null || !solver.enabled) return;
        float boost = wind != null ? wind.FlightBoostAmount : 0f;
        float amplitude = Mathf.Lerp(1f, boostFlutterMultiplier, boost);
        float bendLimit = Mathf.Min(40f, maxJointBend * Mathf.Lerp(1f, 1.25f, boost));
        float displacementLimit = maxModelDisplacement * Mathf.Lerp(1f, 1.15f, boost);
        foreach (var j in joints)
        {
            float wave = Mathf.Sin(Time.time * 11f + j.phase) * .7f + Mathf.Sin(Time.time * 17f + j.phase) * .3f;
            float speed = wind != null ? wind.FlightFlutterAmount : 0f;
            float movingFlutter = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(speed / .15f)) * Mathf.Lerp(cruiseFlutterFloor, 1f, speed);
            float angle = wave * (baseFlutterDegrees + flutterDegrees * movingFlutter) * amplitude * j.flutterScale;
            Quaternion pose = Quaternion.AngleAxis(angle, j.flutterAxis) * j.bone.localRotation;
            j.bone.localRotation = Quaternion.RotateTowards(j.rotation, pose, bendLimit);
            j.bone.localPosition = j.position;
            // Preserve authored segment lengths; final contact rotates the front chain.
        }
    }
}

