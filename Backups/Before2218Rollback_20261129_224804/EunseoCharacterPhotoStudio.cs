using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Only the Eunseo scene owns this tool. No changes to the shared character prefab.
[DefaultExecutionOrder(-20000)]
public sealed class EunseoCharacterPhotoStudio : MonoBehaviour
{
    public Transform character;
    public Animator characterAnimator;
    public Camera sourceCamera;
    public EunseoCharacterPhotoSettings settings;
    public GameObject[] hideDuringPhotography;
    [Header("Eunseo only — skirt gravity test")]
    [Range(0f, 3f)] public float skirtGravity = .98f;
    [Range(0f, 1f)] public float skirtHemFall = .65f;
    [Range(0f, 1f)] public float skirtStiffness = .08f;
    [Range(1f, 20f)] public float skirtDrapeResponse = 7f;
    private EZhex1991.EZSoftBone.EZSoftBone[] photoSkirts;
    private readonly List<EZhex1991.EZSoftBone.EZSoftBoneMaterial> photoClothMaterials = new();
    private readonly List<Action> restorePhotoCloth = new();
    public Camera PhotoCamera => photoCamera;
    public string LastCapture { get; private set; }
    private Camera photoCamera;
    private PlayableGraph graph;
    private AnimationClipPlayable clipPlayable;
    private AnimationClip clip;
    private readonly List<AnimationClip> clips = new();
    private readonly List<Behaviour> suspended = new();
    private readonly List<GameObject> hidden = new();
    private readonly List<Camera> cameras = new();
    private Vector3 initialPosition, initialScale, previousMouse;
    private Quaternion initialRotation;
    private bool originalRootMotion, originalAnimatorEnabled, playing, capturing, ready;
    private AnimatorCullingMode originalCulling;
    private float time;
    private Rect panel = new Rect(12,12,300,370);
    private bool showPanel=true;
    private Vector2 scroll;
    private string status="";

    private void Awake()
    {
        if(gameObject.scene.name!="Eunseo" || character==null || characterAnimator==null || settings==null)
        { enabled=false; return; }
        initialPosition=character.position; initialRotation=character.rotation; initialScale=character.localScale;
        foreach(var root in hideDuringPhotography)
            if(root!=null && root.activeSelf && !character.IsChildOf(root.transform)) { hidden.Add(root); root.SetActive(false); }
        // Prevent gameplay/IK drivers from overwriting the selected photo pose.
        foreach(var b in character.GetComponentsInChildren<MonoBehaviour>(true))
            if(b!=this && !(b is LobbySkirtSoftBone) && !(b is FlightSkirtShapeLimit) &&
                !(b is EZhex1991.EZSoftBone.EZSoftBone) && b.enabled) { suspended.Add(b); b.enabled=false; }
        foreach(var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
            if(camera.gameObject.scene==gameObject.scene && camera.enabled) { cameras.Add(camera); camera.enabled=false; }
        var go=new GameObject("Eunseo Photo Camera"); go.transform.SetParent(transform,false);
        photoCamera=go.AddComponent<Camera>();
        if(sourceCamera!=null) photoCamera.CopyFrom(sourceCamera);
        photoCamera.targetTexture=null; photoCamera.enabled=true; photoCamera.orthographic=false;
        photoCamera.clearFlags=CameraClearFlags.SolidColor; photoCamera.allowHDR=true;
        photoCamera.nearClipPlane=.01f; photoCamera.farClipPlane=1000;
        var data=photoCamera.GetUniversalAdditionalCameraData();
        data.renderPostProcessing=settings.postProcessing;
        if(sourceCamera!=null && sourceCamera.TryGetComponent<UniversalAdditionalCameraData>(out var sourceData))
            data.volumeLayerMask=sourceData.volumeLayerMask;
        data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        data.antialiasingQuality=AntialiasingQuality.High;
        originalRootMotion=characterAnimator.applyRootMotion; originalAnimatorEnabled=characterAnimator.enabled;
        originalCulling=characterAnimator.cullingMode;
        characterAnimator.enabled=true; characterAnimator.applyRootMotion=false;
        characterAnimator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        if(characterAnimator.runtimeAnimatorController!=null)
            foreach(var candidate in characterAnimator.runtimeAnimatorController.animationClips) AddClip(candidate);
        if(settings.additionalAnimations!=null) foreach(var candidate in settings.additionalAnimations) AddClip(candidate);
        AddClip(settings.animation);
        var skirtOwners = character.GetComponentsInChildren<LobbySkirtSoftBone>(true);
        var skirtSolvers = new List<EZhex1991.EZSoftBone.EZSoftBone>();
        foreach (var skirtOwner in skirtOwners)
        {
            var cloth = skirtOwner.GetComponent<EZhex1991.EZSoftBone.EZSoftBone>();
            if (cloth == null) continue;
            var originalMaterial = cloth.material;
            var originalGravity = cloth.gravity;
            bool originalSiblingRotation = cloth.siblingRotationConstraints;
            var originalLimiter = skirtOwner.GetComponent<FlightSkirtShapeLimit>();
            bool originalLimitEnabled = originalLimiter != null && originalLimiter.enabled;
            restorePhotoCloth.Add(() => {
                if (cloth != null) {
                    cloth.material = originalMaterial; cloth.gravity = originalGravity;
                    cloth.siblingRotationConstraints = originalSiblingRotation;
                    var surface = cloth.GetComponent<SkirtSurfaceContact>();
                    if (surface != null) surface.photoGravityDrape = 0f;
                }
                if (originalLimiter != null) originalLimiter.enabled = originalLimitEnabled;
            });
            var material = Instantiate(originalMaterial);
            material.name = "Eunseo skirt gravity trial";
            // Support near the waist, progressively softer toward the hem.
            material.stiffnessCurve.keys = AnimationCurve.EaseInOut(0f, 1f, 1f, .2f).keys;
            material.damping = .35f;
            material.resistance = .5f;
            cloth.material = material; photoClothMaterials.Add(material);
            cloth.siblingRotationConstraints = false;
            skirtSolvers.Add(cloth);
            // This limiter otherwise rotates gravity-driven tips back to the authored pose.
            var limiter = skirtOwner.GetComponent<FlightSkirtShapeLimit>();
            if (limiter != null) limiter.enabled = false;
        }
        photoSkirts = skirtSolvers.ToArray();
        ready=true; ApplySettings();
        // Isolated trial: no shared prefab/controller or battle animation changes.
        var mountRig = character.GetComponent<BroomMountRig>();
        if (mountRig == null) mountRig = character.gameObject.AddComponent<BroomMountRig>();
        mountRig.Initialize(characterAnimator, character.GetComponentInChildren<PlayerEquipment>(true));
        mountRig.enabled = true;
        previousMouse=Input.mousePosition;
    }
    private void AddClip(AnimationClip candidate) { if(candidate!=null && !clips.Contains(candidate)) clips.Add(candidate); }
    public void ApplySettings()
    {
        if(!ready || capturing) return;
        character.SetPositionAndRotation(settings.characterPosition,Quaternion.Euler(settings.characterEuler));
        photoCamera.transform.SetPositionAndRotation(settings.cameraPosition,Quaternion.Euler(settings.cameraEuler));
        photoCamera.fieldOfView=settings.fieldOfView;
        photoCamera.backgroundColor=settings.background;
        photoCamera.GetUniversalAdditionalCameraData().renderPostProcessing=settings.postProcessing;
        playing=settings.playAnimation;
        AnimationClip selected=settings.animation;
        if(selected==null) selected=clips.Find(c=>c.name.IndexOf("idle",StringComparison.OrdinalIgnoreCase)>=0);
        if(selected==null && clips.Count>0) selected=clips[0];
        SelectClip(selected); time=Mathf.Clamp(settings.animationTime,0,clip!=null?clip.length:0); EvaluatePose();
    }
    private void SelectClip(AnimationClip selected)
    {
        if(graph.IsValid()) graph.Destroy();
        clip=selected; time=0;
        if(clip==null) return;
        graph=PlayableGraph.Create("Eunseo photo animation"); graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        clipPlayable=AnimationClipPlayable.Create(graph,clip);
        clipPlayable.SetApplyFootIK(false); clipPlayable.SetApplyPlayableIK(false);
        var output=AnimationPlayableOutput.Create(graph,"Character pose",characterAnimator); output.SetSourcePlayable(clipPlayable);
        graph.Play(); EvaluatePose();
    }
    private void EvaluatePose()
    {
        if(!graph.IsValid()) return;
        clipPlayable.SetTime(time); clipPlayable.SetSpeed(0); graph.Evaluate(0);
    }
    private void LateUpdate()
    {
        if(!ready) return;
        if(playing && !capturing && clip!=null && clip.length>0) time=Mathf.Repeat(time+Time.unscaledDeltaTime*settings.animationSpeed,clip.length);
        EvaluatePose();
        if (photoSkirts != null) foreach (var cloth in photoSkirts)
        {
            if (cloth == null) continue;
            cloth.gravity = Vector3.down * skirtGravity;
            cloth.material.stiffness = skirtStiffness;
            var surface = cloth.GetComponent<SkirtSurfaceContact>();
            if (surface != null) {
                surface.photoGravityDrape = skirtHemFall;
                surface.photoDrapeResponse = skirtDrapeResponse;
            }
        }
        float aspect=(float)Mathf.Max(256,settings.width)/Mathf.Max(256,settings.height);
        float screenAspect=(float)Screen.width/Mathf.Max(1,Screen.height);
        photoCamera.rect=screenAspect>aspect?new Rect((1-aspect/screenAspect)*.5f,0,aspect/screenAspect,1):new Rect(0,(1-screenAspect/aspect)*.5f,1,screenAspect/aspect);
        photoCamera.aspect=aspect;
    }
    private void Update()
    {
        if(!ready) return;
        Vector3 mouse=Input.mousePosition; Vector3 delta=mouse-previousMouse; previousMouse=mouse;
        if(Input.GetKeyDown(KeyCode.F1)) showPanel=!showPanel;
        if(capturing || (showPanel && panel.Contains(new Vector2(mouse.x,Screen.height-mouse.y)))) return;
        var t=photoCamera.transform;
        bool alt=Input.GetKey(KeyCode.LeftAlt)||Input.GetKey(KeyCode.RightAlt);
        float sensitivity=settings.mouseSensitivity;
        if(alt && Input.GetMouseButton(0))
        {
            Vector3 pivot=character.position+character.up;
            t.RotateAround(pivot,Vector3.up,delta.x*sensitivity);
            t.RotateAround(pivot,t.right,-delta.y*sensitivity);
        }
        else if(Input.GetMouseButton(1))
        {
            t.rotation=Quaternion.AngleAxis(delta.x*sensitivity,Vector3.up)*t.rotation;
            t.rotation=t.rotation*Quaternion.AngleAxis(-delta.y*sensitivity,Vector3.right);
            Vector3 move=new Vector3((Input.GetKey(KeyCode.D)?1:0)-(Input.GetKey(KeyCode.A)?1:0),(Input.GetKey(KeyCode.E)?1:0)-(Input.GetKey(KeyCode.Q)?1:0),(Input.GetKey(KeyCode.W)?1:0)-(Input.GetKey(KeyCode.S)?1:0));
            t.position+=t.TransformDirection(move)*settings.moveSpeed*(Input.GetKey(KeyCode.LeftShift)?3:1)*Time.unscaledDeltaTime;
        }
        else if(Input.GetMouseButton(2))
            t.position+=(-t.right*delta.x-t.up*delta.y)*Mathf.Max(.1f,Vector3.Distance(t.position,character.position))*.0015f;
        t.position+=t.forward*Input.mouseScrollDelta.y*Mathf.Max(.1f,Vector3.Distance(t.position,character.position))*.1f;
    }
    public void RecordCurrentSettings()
    {
        if(!ready || capturing) return;
        settings.cameraPosition=photoCamera.transform.position; settings.cameraEuler=photoCamera.transform.eulerAngles;
        settings.fieldOfView=photoCamera.fieldOfView; settings.characterPosition=character.position; settings.characterEuler=character.eulerAngles;
        settings.animation=clip; settings.animationTime=time; settings.playAnimation=playing;
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(settings); UnityEditor.AssetDatabase.SaveAssetIfDirty(settings);
#endif
        status="현재 구도와 포즈를 설정에 저장했어요.";
    }
    public void Capture() { if(ready && !capturing) StartCoroutine(CaptureRoutine()); }
    private IEnumerator CaptureRoutine()
    {
        capturing=true;
        // Freeze the selected frame, then render after all other LateUpdate pose writers.
        yield return new WaitForEndOfFrame();
        RenderTexture rt=null; Texture2D image=null; var active=RenderTexture.active;
        Rect rect=photoCamera.rect; float aspect=photoCamera.aspect;
        var pipeline=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        float scale=pipeline!=null?pipeline.renderScale:1;
        try
        {
            // LateUpdate already evaluated the pose and resolved cloth contacts.
            // Evaluating again here would erase those corrections in the exported PNG.
            int w=Mathf.Clamp(settings.width,256,Mathf.Min(8192,SystemInfo.maxTextureSize));
            int h=Mathf.Clamp(settings.height,256,Mathf.Min(8192,SystemInfo.maxTextureSize));
            photoCamera.rect=new Rect(0,0,1,1); photoCamera.aspect=(float)w/h;
            if(pipeline!=null) pipeline.renderScale=1;
            rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);rt.Create();
            var request=new RenderPipeline.StandardRequest { destination=rt };
            if(!RenderPipeline.SupportsRenderRequest(photoCamera,request)) throw new InvalidOperationException("현재 렌더 파이프라인이 촬영 요청을 지원하지 않습니다.");
            RenderPipeline.SubmitRenderRequest(photoCamera,request);
            RenderTexture.active=rt;
            image=new Texture2D(w,h,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,w,h),0,0);image.Apply();
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../Captures/Eunseo"));Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"Eunseo_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,6)+".png");
            File.WriteAllBytes(path,image.EncodeToPNG()); LastCapture=path; status="촬영 완료: "+Path.GetFileName(path);
            Debug.Log("[EunseoPhoto] "+path,this);
        }
        catch(Exception ex) { status="촬영 실패: "+ex.Message; Debug.LogException(ex,this); }
        finally
        {
            if(pipeline!=null) pipeline.renderScale=scale;
            photoCamera.rect=rect; photoCamera.aspect=aspect; RenderTexture.active=active;
            if(rt!=null) {rt.Release();Destroy(rt);} if(image!=null) Destroy(image);
            capturing=false;
        }
    }
    private void OnGUI()
    {
        if(!ready || !showPanel) return;
        panel=GUILayout.Window(GetInstanceID(),panel,DrawPanel,"Eunseo 캐릭터 촬영");
    }
    private void DrawPanel(int id)
    {
        GUI.enabled=!capturing;
        GUILayout.Label("우클릭+WASD/QE · Shift: 빠르게\nAlt+좌클릭: 회전 · 가운데: 이동 · 휠: 확대");
        GUILayout.Label("F1: 패널 숨김 | "+settings.width+" × "+settings.height);
        if(GUILayout.Button(playing?"애니메이션 정지":"애니메이션 재생")) playing=!playing;
        GUILayout.Label(clip!=null?clip.name+" / "+time.ToString("F2")+"초":"설정에 Animation Clip을 지정해 주세요.");
        float next=GUILayout.HorizontalSlider(time,0,clip!=null?clip.length:0);
        if(Mathf.Abs(next-time)>.0001f) {time=next;playing=false;EvaluatePose();}
        scroll=GUILayout.BeginScrollView(scroll,GUILayout.Height(100));
        foreach(var candidate in clips) if(GUILayout.Button(candidate.name)) SelectClip(candidate);
        GUILayout.EndScrollView();
        if(GUILayout.Button("설정 적용 / 구도 초기화")) ApplySettings();
        if(GUILayout.Button("현재 구도·포즈를 시작 설정으로 저장")) RecordCurrentSettings();
        if(GUILayout.Button(capturing?"촬영 중…":"찍기 — 고해상도 PNG",GUILayout.Height(35))) Capture();
        GUILayout.Label(status); GUI.enabled=true; GUI.DragWindow(new Rect(0,0,300,22));
    }
    private void OnDisable()
    {
        if(!ready) return; StopAllCoroutines();capturing=false;
        foreach (var restore in restorePhotoCloth) restore();
        restorePhotoCloth.Clear();
        foreach (var material in photoClothMaterials) if (material != null) Destroy(material);
        photoClothMaterials.Clear();
        if(graph.IsValid()) graph.Destroy();
        if(character!=null) { character.SetPositionAndRotation(initialPosition,initialRotation);character.localScale=initialScale; }
        if(characterAnimator!=null) { characterAnimator.applyRootMotion=originalRootMotion;characterAnimator.cullingMode=originalCulling;characterAnimator.enabled=originalAnimatorEnabled; }
        if(photoCamera!=null) Destroy(photoCamera.gameObject);
        foreach(var b in suspended) if(b!=null) b.enabled=true;
        foreach(var c in cameras) if(c!=null) c.enabled=true;
        foreach(var go in hidden) if(go!=null) go.SetActive(true);
        ready=false;
    }
}
