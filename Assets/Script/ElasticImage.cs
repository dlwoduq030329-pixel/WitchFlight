using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Deforms a UI texture locally; the source image is never modified.</summary>
[AddComponentMenu("UI/Elastic Image")]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class ElasticImage : MaskableGraphic, IElasticImageSurface, IPointerDownHandler, IPointerUpHandler, IDragHandler, IInitializePotentialDragHandler
{
    [Serializable]
    public sealed class Region
    {
        public string name = "Reaction area";
        [Tooltip("Image coordinates: bottom-left (0,0), top-right (1,1).")]
        public Vector2 center = new Vector2(.5f, .5f);
        public Vector2 radius = new Vector2(.18f, .18f);
        [Tooltip("Click displacement as a fraction of the smaller image dimension.")]
        public Vector2 clickDisplacement = new Vector2(0, -.045f);
        public const int MaskSize = 128;
        [HideInInspector] public byte[] paintedMask;
        public bool HasPaintedMask => paintedMask != null && paintedMask.Length == MaskSize * MaskSize;
        public float Weight(Vector2 uv)
        {
            if (!HasPaintedMask)
            {
                float d = EllipseDistance(uv, this);
                float w = Mathf.Max(0, 1 - d * d);
                return w * w;
            }
            float x = Mathf.Clamp01(uv.x) * (MaskSize - 1);
            float y = Mathf.Clamp01(uv.y) * (MaskSize - 1);
            int ix = (int)x, iy = (int)y;
            int nx = Mathf.Min(ix + 1, MaskSize - 1), ny = Mathf.Min(iy + 1, MaskSize - 1);
            return Mathf.Lerp(Mathf.Lerp(paintedMask[iy*MaskSize+ix], paintedMask[iy*MaskSize+nx], x-ix),
                Mathf.Lerp(paintedMask[ny*MaskSize+ix], paintedMask[ny*MaskSize+nx], x-ix), y-iy) / 255f;
        }
        [NonSerialized] public Vector2 offset;
        [NonSerialized] public Vector2 velocity;
    }

    [SerializeField] Texture2D image;
    [SerializeField] bool preserveAspect = true;
    [SerializeField, Range(8, 128)] int subdivisions = 64;
    [SerializeField] Region[] regions = { new Region() };
    [SerializeField, Range(1, 8)] float frequency = 3;
    [SerializeField, Range(.05f, 1)] float damping = .2f;
    [SerializeField, Range(.01f, .3f)] float maxDisplacement = .12f;
    public override Texture mainTexture => image != null ? image : Texture2D.whiteTexture;
    public Region[] Regions => regions;
    public Texture PreviewTexture => mainTexture;
    public Sprite PreviewSprite => null;
    public void RefreshGeometry() => SetVerticesDirty();
    int pressedRegion = -1;
    int pointerId;
    Vector2 pressPosition;
    Vector2 dragTarget;

    public Rect ImageRect
    {
        get
        {
            Rect r = GetPixelAdjustedRect();
            if (preserveAspect && image != null && r.width > 0 && r.height > 0)
            {
                float aspect = (float)image.width / image.height;
                Vector2 size = r.size;
                if (size.x / size.y > aspect) size.x = size.y * aspect;
                else size.y = size.x / aspect;
                r = new Rect(r.center - size * .5f, size);
            }
            return r;
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = ImageRect;
        int n = Mathf.Clamp(subdivisions, 8, 128);
        float scale = Mathf.Min(r.width, r.height);
        for (int y = 0; y <= n; y++)
        for (int x = 0; x <= n; x++)
        {
            Vector2 uv = new Vector2((float)x / n, (float)y / n);
            Vector2 displacement = Vector2.zero;
            if (regions != null)
                foreach (Region region in regions)
                {
                    if (region == null) continue;
                    displacement += region.offset * region.Weight(uv);
                }
            // Pin the outside border so the image never leaves a gap in its frame.
            float edge = Mathf.Clamp01(Mathf.Min(Mathf.Min(uv.x, 1-uv.x), Mathf.Min(uv.y, 1-uv.y)) * 30);
            Vector2 p = r.min + Vector2.Scale(uv, r.size) + displacement * (scale * edge);
            vh.AddVert(p, color, uv);
        }
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            int i = y * (n + 1) + x;
            vh.AddTriangle(i, i + n + 1, i + 1);
            vh.AddTriangle(i + 1, i + n + 1, i + n + 2);
        }
    }

    static float EllipseDistance(Vector2 uv, Region region)
    {
        Vector2 d = uv - region.center;
        d.x /= Mathf.Max(.001f, region.radius.x);
        d.y /= Mathf.Max(.001f, region.radius.y);
        return d.magnitude;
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

    public override bool Raycast(Vector2 sp, Camera eventCamera) =>
        base.Raycast(sp, eventCamera) && LocalPoint(sp, eventCamera, out var point) && FindRegion(point) >= 0;

    public void OnInitializePotentialDrag(PointerEventData e) { e.useDragThreshold = false; }
    public void OnPointerDown(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left || pressedRegion >= 0 || !LocalPoint(e.position, e.pressEventCamera, out pressPosition)) return;
        pressedRegion = FindRegion(pressPosition);
        if (pressedRegion < 0) return;
        pointerId = e.pointerId;
        Region region = regions[pressedRegion];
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
            Region region = regions[i];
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
        if (regions != null) foreach (Region region in regions)
            if (region != null) region.offset = region.velocity = Vector2.zero;
        base.OnDisable();
    }
}
