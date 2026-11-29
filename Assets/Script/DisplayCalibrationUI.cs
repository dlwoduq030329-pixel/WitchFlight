using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class DisplayCalibrationUI : MonoBehaviour
{
    private static DisplayCalibrationUI current;
    public static bool IsOpen => current != null;
    private float originalBrightness, originalSaturation;
    private Slider brightness;
    private bool required;
    private TMP_Text values;
    private Action complete;
    private bool closed;
    private readonly List<Image> patches=new();
    private readonly List<Color> colors=new();
    private TMP_FontAsset font;
    private RawImage reference;
    private Texture2D referenceTexture;
    private Color[] referencePixels;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { current=null; }
    public static void Show(Action onComplete=null, bool required=false)
    {
        if (current != null) { current.complete += onComplete; return; }
        var go=new GameObject("Display calibration",typeof(RectTransform));
        DontDestroyOnLoad(go);current=go.AddComponent<DisplayCalibrationUI>();current.complete=onComplete;current.required=required;current.Build();
    }
    private RectTransform Rect(string name,Transform parent,float x,float y,float w,float h)
    {
        var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();r.SetParent(parent,false);
        r.anchorMin=r.anchorMax=new Vector2(.5f,.5f);r.sizeDelta=new Vector2(w,h);r.anchoredPosition=new Vector2(x,y);return r;
    }
    private TMP_Text Label(string text,Transform parent,float x,float y,float w,float h,int size=22)
    {
        var t=Rect("Label",parent,x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();t.font=font;
        t.text=text;t.fontSize=size;t.alignment=TextAlignmentOptions.Center;t.color=Color.white;t.raycastTarget=false;return t;
    }
    private Button Button(string title,Transform parent,float x,float y,Action action)
    {
        var r=Rect(title,parent,x,y,220,46);var image=r.gameObject.AddComponent<Image>();image.color=new Color(.17f,.23f,.32f);
        var button=r.gameObject.AddComponent<Button>();button.targetGraphic=image;button.onClick.AddListener(()=>action());
        Label(title,r,0,0,210,40,20);return button;
    }
    private Slider Slider(string title,Transform parent,float y,float min,float max,float value)
    {
        Label(title,parent,-290,y,160,40);
        var r=Rect(title,parent,90,y,460,28);var slider=r.gameObject.AddComponent<Slider>();slider.minValue=min;slider.maxValue=max;
        var bg=r.gameObject.AddComponent<Image>();bg.color=new Color(.19f,.21f,.26f);
        var handle=Rect("Handle",r,0,0,22,36);var image=handle.gameObject.AddComponent<Image>();image.color=new Color(.45f,.8f,1);
        slider.handleRect=handle;slider.targetGraphic=image;slider.direction=UnityEngine.UI.Slider.Direction.LeftToRight;
        slider.SetValueWithoutNotify(value);slider.onValueChanged.AddListener(_=>Refresh());return slider;
    }
    private void Build()
    {
        originalBrightness=DisplayCalibration.UserBrightness;originalSaturation=DisplayCalibration.Saturation;
        font=TMP_Settings.defaultFontAsset;
        foreach(var text in FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
            if(text.font!=null) { font=text.font;break; }
        var canvas=gameObject.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=32760;
        var scaler=gameObject.AddComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1280,720);scaler.matchWidthOrHeight=.5f;gameObject.AddComponent<GraphicRaycaster>();
        var backdrop=Rect("Input blocker",transform,0,0,0,0);backdrop.anchorMin=Vector2.zero;backdrop.anchorMax=Vector2.one;backdrop.offsetMin=backdrop.offsetMax=Vector2.zero;
        backdrop.gameObject.AddComponent<Image>().color=new Color(.025f,.035f,.055f,.98f);
        var panel=Rect("Calibration",transform,0,0,1000,680);
        Label("화면 밝기 맞추기",panel,0,285,920,48,32);
        Label("가운데 고양이가 희미하게 보이도록 밝기를 맞춰 주세요.",panel,0,218,920,70,21);
        var source = Resources.Load<Texture2D>("BrightnessCalibrationPreview");
        if(source != null)
        {
            referencePixels = source.GetPixels();
            referenceTexture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            reference = Rect("Brightness reference",panel,0,70,560,315).gameObject.AddComponent<RawImage>();
            reference.texture = referenceTexture; reference.raycastTarget = false;
        }
        brightness=Slider("밝기",panel,-115,-.5f,.5f,originalBrightness);

        values=Label("",panel,0,-175,900,35,19);
        Label("이 PC에 저장됩니다. 그래픽 설정에서 언제든 다시 조절할 수 있어요.",panel,0,-220,950,35,18);
        Button("기본값",panel,-250,-280,()=>{brightness.SetValueWithoutNotify(0);Refresh();});
        if(!required) Button("취소",panel,0,-280,()=>Close(false));
        var save=Button("저장하고 계속",panel,250,-280,()=>Close(true));
        Refresh();if(EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(save.gameObject);
    }
    private void AddPatch(Transform panel,float x,float y,Color color)
    {
        var image=Rect("Reference patch",panel,x,y,66,64).gameObject.AddComponent<Image>();image.raycastTarget=false;
        patches.Add(image);colors.Add(color);
    }
    private void Refresh()
    {
        if(brightness==null)return;
        DisplayCalibration.Preview(brightness.value,1f);
        for(int i=0;i<patches.Count;i++)patches[i].color=DisplayCalibration.GradeReferenceSample(colors[i]);
        if(referencePixels != null)
        {
            var pixels = new Color[referencePixels.Length];
            for(int i=0;i<pixels.Length;i++) pixels[i]=DisplayCalibration.GradeReferenceSample(referencePixels[i]);
            referenceTexture.SetPixels(pixels); referenceTexture.Apply(false);
        }
        if(values!=null)values.text=$"밝기 {brightness.value:+0.00;-0.00;0.00}";
    }
    private void Close(bool save)
    {
        if(closed)return;closed=true;
        if(save)DisplayCalibration.Save();else DisplayCalibration.Preview(originalBrightness,originalSaturation);
        current=null;if(EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(null);
        Destroy(gameObject);complete?.Invoke();
    }
    private void OnDestroy() { if(referenceTexture != null) Destroy(referenceTexture); if(!closed)DisplayCalibration.Preview(originalBrightness,originalSaturation);if(current==this)current=null; }
    public static void AddSettingsButton(Transform parent)
    {
        var r=new GameObject("DisplayCalibrationButton",typeof(RectTransform)).GetComponent<RectTransform>();r.SetParent(parent,false);
        r.anchorMin=r.anchorMax=new Vector2(.5f,0);r.pivot=new Vector2(.5f,0);r.anchoredPosition=new Vector2(0,20);r.sizeDelta=new Vector2(360,44);
        var image=r.gameObject.AddComponent<Image>();image.color=new Color(.17f,.23f,.32f);
        var button=r.gameObject.AddComponent<Button>();button.targetGraphic=image;button.onClick.AddListener(()=>Show());
        var t=new GameObject("Label",typeof(RectTransform)).AddComponent<TextMeshProUGUI>();t.transform.SetParent(r,false);
        t.rectTransform.anchorMin=Vector2.zero;t.rectTransform.anchorMax=Vector2.one;t.rectTransform.offsetMin=t.rectTransform.offsetMax=Vector2.zero;
        t.font=parent.GetComponentInChildren<TMP_Text>(true)?.font??TMP_Settings.defaultFontAsset;
        t.text="화면 밝기 조절";t.fontSize=22;t.alignment=TextAlignmentOptions.Center;t.raycastTarget=false;
    }
}
