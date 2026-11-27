using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>Deforms the existing Image mesh after Animator applies its current Sprite.</summary>
[AddComponentMenu("UI/Animated Elastic Image")]
[RequireComponent(typeof(Image))]
[DisallowMultipleComponent]
public sealed class AnimatedElasticImage : BaseMeshEffect, IElasticImageSurface, ICanvasRaycastFilter,
    IPointerDownHandler, IPointerUpHandler, IDragHandler, IInitializePotentialDragHandler
{
    [SerializeField, Range(8,128)] int subdivisions = 64;
    [SerializeField] ElasticImage.Region[] regions = { new ElasticImage.Region() };
    [SerializeField, Range(1,8)] float frequency = 3;
    [SerializeField, Range(.05f,1)] float damping = .2f;
    [SerializeField, Range(.01f,.3f)] float maxDisplacement = .12f;
    public ElasticImage.Region[] Regions => regions;
    Image source;
    Image Source => source != null ? source : (source = GetComponent<Image>());
    RectTransform rectTransform => Source.rectTransform;
    public Texture PreviewTexture => Source.mainTexture;
    public Sprite PreviewSprite => Source.overrideSprite;
    public void RefreshGeometry() => SetVerticesDirty();
    void SetVerticesDirty() { if (graphic != null) graphic.SetVerticesDirty(); }
    int pressedRegion = -1, pointerId;
    Vector2 pressPosition, dragTarget;
    Rect meshRect;
    public Rect ImageRect => meshRect.width > 0 && meshRect.height > 0 ? meshRect : Source.GetPixelAdjustedRect();

    public override void ModifyMesh(VertexHelper vh)
    {
        // Simple Image's four original vertices carry the current sprite's atlas UVs,
        // padding, aspect ratio and animated color. Never replace or disable the Image.
        if (!IsActive() || vh.currentVertCount != 4 || Source.type != Image.Type.Simple || Source.useSpriteMesh) return;
        UIVertex bl = default, tl = default, tr = default, br = default;
        vh.PopulateUIVertex(ref bl,0); vh.PopulateUIVertex(ref tl,1);
        vh.PopulateUIVertex(ref tr,2); vh.PopulateUIVertex(ref br,3);
        meshRect = Rect.MinMaxRect(bl.position.x, bl.position.y, tr.position.x, tr.position.y);
        vh.Clear();
        int n = Mathf.Clamp(subdivisions,8,128);
        float scale = Mathf.Min(meshRect.width,meshRect.height);
        for (int y=0; y<=n; y++) for (int x=0; x<=n; x++)
        {
            Vector2 uv = new Vector2((float)x/n,(float)y/n);
            Vector2 shift = Vector2.zero;
            if (regions != null) foreach(var region in regions)
                if (region != null) shift += region.offset * region.Weight(uv);
            float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(uv.x,1-uv.x),Mathf.Min(uv.y,1-uv.y))*30);
            UIVertex v = bl;
            v.position = Vector3.Lerp(Vector3.Lerp(bl.position,br.position,uv.x),Vector3.Lerp(tl.position,tr.position,uv.x),uv.y)
                + (Vector3)(shift*(scale*edge));
            v.uv0 = Vector4.Lerp(Vector4.Lerp(bl.uv0,br.uv0,uv.x),Vector4.Lerp(tl.uv0,tr.uv0,uv.x),uv.y);
            vh.AddVert(v);
        }
        for(int y=0;y<n;y++) for(int x=0;x<n;x++)
        {
            int i=y*(n+1)+x;
            vh.AddTriangle(i,i+n+1,i+1); vh.AddTriangle(i+1,i+n+1,i+n+2);
        }
    }
    bool LocalPoint(Vector2 screen, Camera camera, out Vector2 point) =>
        RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, camera, out point);

    int FindRegion(Vector2 point)
    {
        Rect r = ImageRect;
        if (!r.Contains(point) || r.width <= 0 || r.height <= 0 || regions == null) return -1;
        Vector2 uv = new Vector2((point.x-r.x)/r.width, (point.y-r.y)/r.height);
        int result = -1;
        float strongest = .02f;
        for (int i = 0; i < regions.Length; i++)
        {
            if (regions[i] == null) continue;
            float weight = regions[i].Weight(uv);
            if (weight > strongest) { strongest = weight; result = i; }
        }
        return result;
    }

    public bool IsRaycastLocationValid(Vector2 sp, Camera eventCamera) =>
        !isActiveAndEnabled || (LocalPoint(sp, eventCamera, out var point) && FindRegion(point) >= 0);

    public void OnInitializePotentialDrag(PointerEventData e) { e.useDragThreshold = false; }
    public void OnPointerDown(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left || pressedRegion >= 0 || !LocalPoint(e.position, e.pressEventCamera, out pressPosition)) return;
        pressedRegion = FindRegion(pressPosition);
        if (pressedRegion < 0) return;
        pointerId = e.pointerId;
        ElasticImage.Region region = regions[pressedRegion];
        dragTarget = Vector2.ClampMagnitude(region.clickDisplacement, maxDisplacement);
        region.offset = dragTarget;
        region.velocity = Vector2.zero;
        SetVerticesDirty();
    }
    public void OnDrag(PointerEventData e)
    {
        if (pressedRegion < 0 || e.pointerId != pointerId || !LocalPoint(e.position, e.pressEventCamera, out var point)) return;
        float scale = Mathf.Max(1, Mathf.Min(ImageRect.width, ImageRect.height));
        dragTarget = Vector2.ClampMagnitude(regions[pressedRegion].clickDisplacement + (point - pressPosition) / scale, maxDisplacement);
    }
    public void OnPointerUp(PointerEventData e) { if (e.pointerId == pointerId) pressedRegion = -1; }
    void OnApplicationFocus(bool focus) { if (!focus) pressedRegion = -1; }

    void Update()
    {
        if (regions == null) return;
        bool dirty = false;
        float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
        int steps = Mathf.Max(1, Mathf.CeilToInt(dt / .005f));
        float h = dt / steps;
        float omega = 2 * Mathf.PI * frequency;
        for (int i = 0; i < regions.Length; i++)
        {
            ElasticImage.Region region = regions[i];
            if (region == null) continue;
            bool held = i == pressedRegion;
            if (!held && region.offset.sqrMagnitude < 1e-9f && region.velocity.sqrMagnitude < 1e-9f) continue;
            for (int s = 0; s < steps; s++)
            {
                Vector2 target = held ? dragTarget : Vector2.zero;
                region.velocity += ((target-region.offset)*omega*omega - 2*(held ? 1 : damping)*omega*region.velocity)*h;
                region.offset += region.velocity*h;
            }
            if (!held && region.offset.sqrMagnitude < 1e-9f && region.velocity.sqrMagnitude < 1e-9f)
                region.offset = region.velocity = Vector2.zero;
            dirty = true;
        }
        if (dirty) SetVerticesDirty();
    }
    protected override void OnDisable()
    {
        pressedRegion = -1;
        if (regions != null) foreach (ElasticImage.Region region in regions)
            if (region != null) region.offset = region.velocity = Vector2.zero;
        base.OnDisable();
    }
}
