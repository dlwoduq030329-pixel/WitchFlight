using System.Collections.Generic;
using UnityEngine;

public sealed partial class LobbyCharacterClickInteraction
{
    [Header("Lobby 3D elastic interaction")]
    [SerializeField] bool elasticInteraction = true;
    [SerializeField] bool elasticDiagnostics = true;
    [Tooltip("캐릭터 기준 클릭 판정 반경")]
    [SerializeField, Range(.01f, .25f)] float elasticHitRadius = .09f;
    [Tooltip("캐릭터 기준 최대 이동 거리")]
    [SerializeField, Range(.001f, .1f)] float elasticMaxDistance = .0175f;
    [SerializeField, Range(.001f, .05f)] float elasticClickDistance = .009f;
    [SerializeField, Range(1f, 8f)] float elasticFrequency = 3f;
    [SerializeField, Range(.05f, 1f)] float elasticDamping = .24f;

    sealed class ElasticBone
    {
        public Transform bone;
        public int side;
        public Vector3 original, applied;
        public bool hasApplied;
    }
    readonly List<ElasticBone> elasticBones = new List<ElasticBone>();
    readonly Vector3[] elasticOffsets = new Vector3[2];
    readonly Vector3[] elasticVelocities = new Vector3[2];
    int elasticHeld = -1;
    Plane elasticDragPlane;
    Vector3 elasticGrabPoint, elasticTarget;

    void CacheElasticBones()
    {
        elasticBones.Clear();
        if (character == null) return;
        // Include matching clothing rig roots, but never their child/end bones.
        foreach (Transform bone in character.GetComponentsInChildren<Transform>(true))
            if ((bone.name == "Breast_L" || bone.name == "Breast_R") &&
                (bone.parent == null || !bone.parent.name.StartsWith("Breast_")))
                elasticBones.Add(new ElasticBone { bone = bone, side = bone.name == "Breast_L" ? 0 : 1 });
    }
    void OnEnable()
    {
        ConfigurePreviewDecorationInput();
    }
    void ElasticLog(string message)
    {
        if (elasticDiagnostics && (Application.isEditor || Debug.isDebugBuild))
            Debug.Log("[LobbyElastic] " + message, this);
    }
    void RestoreElasticPose()
    {
        foreach (var entry in elasticBones)
        {
            if (!entry.hasApplied || entry.bone == null) continue;
            // Do not overwrite a pose already replaced by an Animator/other bone driver.
            if ((entry.bone.localPosition-entry.applied).sqrMagnitude < 1e-10f)
                entry.bone.localPosition = entry.original;
            entry.hasApplied = false;
        }
    }
    void ResetElasticInteraction()
    {
        RestoreElasticPose();
        elasticHeld = -1;
        for (int i=0;i<2;i++) elasticOffsets[i] = elasticVelocities[i] = Vector3.zero;
    }
    bool UpdateElasticInteraction()
    {
        if (!elasticInteraction || !Ready || !Application.isFocused || Cursor.lockState == CursorLockMode.Locked)
        {
            if (Input.GetMouseButtonDown(0)) ElasticLog($"Blocked: enabled={elasticInteraction}, ready={Ready}, focused={Application.isFocused}, cursor={Cursor.lockState}, customizationOpen={customizationPanel != null && customizationPanel.activeInHierarchy}");
            ResetElasticInteraction(); return false;
        }
        if (elasticBones.Count == 0) CacheElasticBones();
        bool consumed = elasticHeld >= 0;
        float worldScale = Mathf.Max(.001f, Mathf.Abs(character.transform.lossyScale.x));
        bool clicked = !reacting && Input.GetMouseButtonDown(0);
        if (clicked && TryPointerRay(out Ray ray))
        {
            float nearest = float.PositiveInfinity;
            Transform selected = null;
            foreach (var entry in elasticBones)
            {
                if (entry.bone == null || !entry.bone.gameObject.activeInHierarchy) continue;
                if (RaySphereDistance(ray, entry.bone.position, elasticHitRadius*worldScale, out float distance) && distance < nearest)
                { nearest=distance; selected=entry.bone; elasticHeld=entry.side; }
            }
            if (selected != null)
            {
                ElasticLog($"Hit {selected.name}: elastic interaction started.");
                elasticDragPlane = new Plane(previewCamera.transform.forward, selected.position);
                if (elasticDragPlane.Raycast(ray,out float distance)) elasticGrabPoint=ray.GetPoint(distance);
                else elasticGrabPoint=selected.position;
                elasticTarget = character.transform.InverseTransformVector(-previewCamera.transform.up * elasticClickDistance * worldScale);
                elasticOffsets[elasticHeld] = elasticTarget;
                elasticVelocities[elasticHeld] = Vector3.zero;
                consumed = true;
            }
        }
        if (elasticHeld >= 0)
        {
            if (!Input.GetMouseButton(0)) elasticHeld=-1;
            else if (TryPointerRay(out Ray dragRay) && elasticDragPlane.Raycast(dragRay,out float distance))
                elasticTarget=Vector3.ClampMagnitude(character.transform.InverseTransformVector(dragRay.GetPoint(distance)-elasticGrabPoint)
                    + character.transform.InverseTransformVector(-previewCamera.transform.up*elasticClickDistance*worldScale),elasticMaxDistance);
            else elasticHeld=-1;
        }
        float dt=Mathf.Min(Time.unscaledDeltaTime,.05f);
        int steps=Mathf.Max(1,Mathf.CeilToInt(dt/.005f));
        float h=dt/steps, omega=2*Mathf.PI*elasticFrequency;
        for(int i=0;i<2;i++)
        {
            Vector3 target=i==elasticHeld ? elasticTarget : Vector3.zero;
            for(int s=0;s<steps;s++)
            {
                elasticVelocities[i]+=((target-elasticOffsets[i])*omega*omega - 2*(i==elasticHeld ? 1 : elasticDamping)*omega*elasticVelocities[i])*h;
                elasticOffsets[i]=Vector3.ClampMagnitude(elasticOffsets[i]+elasticVelocities[i]*h,elasticMaxDistance);
            }
            if(i!=elasticHeld && elasticOffsets[i].sqrMagnitude<1e-10f && elasticVelocities[i].sqrMagnitude<1e-10f)
                elasticOffsets[i]=elasticVelocities[i]=Vector3.zero;
        }
        return consumed;
    }
    void ApplyElasticPose()
    {
        if (!elasticInteraction || !Ready) return;
        foreach(var entry in elasticBones)
        {
            if(entry.bone==null || entry.bone.parent==null || elasticOffsets[entry.side].sqrMagnitude<1e-12f) continue;
            entry.original=entry.bone.localPosition;
            Vector3 worldOffset=character.transform.TransformVector(elasticOffsets[entry.side]);
            entry.applied=entry.original+entry.bone.parent.InverseTransformVector(worldOffset);
            entry.bone.localPosition=entry.applied;
            entry.hasApplied=true;
        }
    }
}
