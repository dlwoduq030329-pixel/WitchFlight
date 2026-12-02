using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class FlagClothMotion : MonoBehaviour
{
    public MeshFilter cloth;
    public AudioClip flutterClip;
    [Min(1f)] public float fullWindSpeed=60f;
    [Min(0f)] public float airDrag=1.2f;
    [Min(0f)] public float shapeStiffness=25f;
    [Header("Carried flutter exaggeration")]
    [Tooltip("이동 바람에 의한 펄럭임의 힘. 1은 기존 강도입니다.")]
    [Min(0f)] public float carriedFlutterStrength=3f;
    [Tooltip("이동할 때 천이 원래 모양을 유지하려는 힘의 배율. 낮을수록 더 크게 휘어집니다. 1은 기존 값입니다.")]
    [Range(.1f,1f)] public float carriedShapeRetention=.65f;
    private const int Columns=13, Rows=9;
    private Mesh mesh, sourceMesh;
    private Vector3[] rest, vertices, gridRest, points, previous, anchors;
    private Vector2[] uv;
    private AudioSource sound;
    private float phase, wind;
    private Vector3 lastPosition,lastScale;
    private Quaternion lastRotation;
    private bool sampled;
    private Transform torso;
    private readonly List<Link> links=new();
    private struct Link { public int a,b; public Link(int a,int b){this.a=a;this.b=b;} }
    // Per-frame caches: rest lengths and pin reach do not change between substeps of one frame.
    private Link[] linkArray;
    private float[] linkRest, linkWeightA, linkWeightB, pinReach;
    private int[] vertexCell;
    private float[] vertexFx, vertexFy;
    public Vector3 MeanWorldOffset { get; private set; }
    public float MeasuredSpeed { get; private set; }

    private void Awake()=>Initialize();
    public void Initialize()
    {
        if(mesh!=null || cloth==null || cloth.sharedMesh==null)return;
        sourceMesh=cloth.sharedMesh;mesh=Instantiate(sourceMesh);mesh.name="Flag inertial cloth";mesh.MarkDynamic();
        cloth.sharedMesh=mesh;rest=mesh.vertices;vertices=new Vector3[rest.Length];uv=mesh.uv;
        gridRest=new Vector3[Columns*Rows];points=new Vector3[gridRest.Length];previous=new Vector3[gridRest.Length];anchors=new Vector3[gridRest.Length];
        for(int y=0;y<Rows;y++)for(int x=0;x<Columns;x++)
        {
            int index=y*Columns+x;Vector2 target=new Vector2(x/(float)(Columns-1),y/(float)(Rows-1));
            float best=float.PositiveInfinity;
            for(int v=0;v<uv.Length;v++){float d=(uv[v]-target).sqrMagnitude;if(d<best){best=d;gridRest[index]=rest[v];}}
            if(x>0)links.Add(new Link(index,index-1));if(y>0)links.Add(new Link(index,index-Columns));
            if(x>0 && y>0){links.Add(new Link(index,index-Columns-1));links.Add(new Link(index-1,index-Columns));}
            // Two-point bending links stop the fabric collapsing into a rope.
            if(x>1)links.Add(new Link(index,index-2));if(y>1)links.Add(new Link(index,index-2*Columns));
        }
        linkArray=links.ToArray();linkRest=new float[linkArray.Length];
        linkWeightA=new float[linkArray.Length];linkWeightB=new float[linkArray.Length];
        for(int i=0;i<linkArray.Length;i++)
        {
            linkWeightA[i]=linkArray[i].a%Columns==0?0:1;linkWeightB[i]=linkArray[i].b%Columns==0?0:1;
        }
        pinReach=new float[gridRest.Length];
        vertexCell=new int[rest.Length];vertexFx=new float[rest.Length];vertexFy=new float[rest.Length];
        for(int i=0;i<rest.Length;i++)
        {
            float gx=Mathf.Clamp01(uv[i].x)*(Columns-1),gy=Mathf.Clamp01(uv[i].y)*(Rows-1);
            int x=Mathf.Min(Columns-2,Mathf.FloorToInt(gx)),y=Mathf.Min(Rows-2,Mathf.FloorToInt(gy));
            vertexCell[i]=y*Columns+x;vertexFx[i]=gx-x;vertexFy[i]=gy-y;
        }
        sound=GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();
        sound.playOnAwake=false;sound.loop=true;sound.clip=flutterClip;sound.spatialBlend=1;sound.dopplerLevel=0;
        sound.minDistance=2;sound.maxDistance=22;sound.rolloffMode=AudioRolloffMode.Logarithmic;
        sound.outputAudioMixerGroup=GameAudioSettings.Group(GameAudioCategory.SFX);
        ResetMotion();
    }
    public void SetTorso(Transform bone)=>torso=bone;
    public void ResetMotion()
    {
        sampled=false;wind=0;MeasuredSpeed=0;MeanWorldOffset=Vector3.zero;
        if(sound!=null)sound.Stop();
    }
    // Compatibility for the original asset check; runtime uses the measured attachment trajectory.
    public void Animate(float unusedSpeed,bool carried,bool audible,float dt)=>AnimateMotion(carried,audible,dt);
    public void AnimateMotion(bool carried,bool audible,float dt)
    {
        Initialize();if(mesh==null || dt<=0 || float.IsNaN(dt) || float.IsInfinity(dt))return;
        Vector3 pos=cloth.transform.position,scale=cloth.transform.lossyScale;Quaternion rot=cloth.transform.rotation;
        bool discontinuity=!sampled || dt>.1f || (pos-lastPosition).magnitude>Mathf.Max(5f,fullWindSpeed*dt*3f) || (scale-lastScale).sqrMagnitude>.001f;
        if(discontinuity)
        {
            for(int i=0;i<points.Length;i++)points[i]=previous[i]=cloth.transform.TransformPoint(gridRest[i]);
            lastPosition=pos;lastRotation=rot;lastScale=scale;sampled=true;MeasuredSpeed=0;
        }
        float frameTime=Mathf.Min(dt,.0667f);
        MeasuredSpeed=(pos-lastPosition).magnitude/dt;
        wind=Mathf.Lerp(wind,carried?Mathf.Clamp01(MeasuredSpeed/Mathf.Max(1,fullWindSpeed)):0,1-Mathf.Exp(-8*frameTime));
        float stiffness=shapeStiffness*Mathf.Lerp(1f,carried?carriedShapeRetention:1f,wind);
        float flutterForce=1f+25f*wind*(carried?carriedFlutterStrength:1f);
        int steps=Mathf.Clamp(Mathf.CeilToInt(frameTime*120),1,8);float h=frameTime/steps;
        // Substep frames differ only by position/rotation, so distances between anchors are the same for all of them.
        Matrix4x4 shape=Matrix4x4.TRS(Vector3.zero,rot,scale);
        for(int l=0;l<linkArray.Length;l++)linkRest[l]=shape.MultiplyVector(gridRest[linkArray[l].b]-gridRest[linkArray[l].a]).magnitude;
        for(int i=0;i<gridRest.Length;i++){int pin=i/Columns*Columns;pinReach[i]=shape.MultiplyVector(gridRest[i]-gridRest[pin]).magnitude*1.02f;}
        // The torso and gravity do not change during this call; read them once instead of per point per pass.
        bool hasTorso=torso!=null;Vector3 torsoPosition=hasTorso?torso.position:Vector3.zero;
        Vector3 gravity=Physics.gravity;
        // Fixed-size substeps with velocity rescaling avoid render-frame-rate dependence.
        for(int step=0;step<steps;step++)
        {
            float t=(step+1f)/steps;
            Matrix4x4 frame=Matrix4x4.TRS(Vector3.Lerp(lastPosition,pos,t),Quaternion.Slerp(lastRotation,rot,t),scale);
            for(int i=0;i<points.Length;i++)anchors[i]=frame.MultiplyPoint3x4(gridRest[i]);
            phase+=h*(2+12*wind);
            Vector3 normal=frame.MultiplyVector(Vector3.Cross(gridRest[Columns-1]-gridRest[0],gridRest[(Rows-1)*Columns]-gridRest[0])).normalized;
            for(int i=0;i<points.Length;i++)
            {
                if(i%Columns==0){points[i]=previous[i]=anchors[i];continue;}
                Vector3 velocity=(points[i]-previous[i])/Mathf.Max(lastStep,.0001f);
                velocity=Vector3.ClampMagnitude(velocity,180);
                Vector3 air=Vector3.right*.35f-velocity;
                float u=(i%Columns)/(float)(Columns-1);
                Vector3 acceleration=gravity+air*airDrag+(anchors[i]-points[i])*stiffness;
                acceleration+=normal*(Mathf.Sin(phase-u*8+i*.13f)*flutterForce*u);
                Vector3 old=points[i];points[i]+=velocity*h+Vector3.ClampMagnitude(acceleration,200)*h*h;previous[i]=old;
            }
            // Same math as before, written per component: Vector3 operators are not inlined by Mono and this loop
            // runs up to 8 substeps x 10 passes x ~600 links per frame.
            for(int pass=0;pass<10;pass++)
            {
                for(int l=0;l<linkArray.Length;l++)
                {
                    float wa=linkWeightA[l],wb=linkWeightB[l];
                    float weightSum=wa+wb;
                    if(weightSum==0)continue;
                    int a=linkArray[l].a,b=linkArray[l].b;
                    float dx=points[b].x-points[a].x,dy=points[b].y-points[a].y,dz=points[b].z-points[a].z;
                    float length=Mathf.Sqrt(dx*dx+dy*dy+dz*dz);
                    if(length<.000001f)continue;
                    float k=(length-linkRest[l])/length/weightSum;
                    float cx=dx*k,cy=dy*k,cz=dz*k;
                    points[a].x+=cx*wa;points[a].y+=cy*wa;points[a].z+=cz*wa;
                    points[b].x-=cx*wb;points[b].y-=cy*wb;points[b].z-=cz*wb;
                }
                for(int i=0;i<points.Length;i++)
                {
                    int pin=i/Columns*Columns;
                    if(i==pin){points[i]=anchors[i];continue;}
                    float ox=points[i].x-anchors[pin].x,oy=points[i].y-anchors[pin].y,oz=points[i].z-anchors[pin].z;
                    float reach=pinReach[i];float distanceSquared=ox*ox+oy*oy+oz*oz;
                    if(distanceSquared>reach*reach){float s=reach/Mathf.Sqrt(distanceSquared);ox*=s;oy*=s;oz*=s;}
                    points[i].x=anchors[pin].x+ox;points[i].y=anchors[pin].y+oy;points[i].z=anchors[pin].z+oz;
                    // A small torso exclusion keeps loose cloth out of the character's chest.
                    if(hasTorso)
                    {
                        float ax=points[i].x-torsoPosition.x,ay=points[i].y-torsoPosition.y,az=points[i].z-torsoPosition.z;
                        float awaySquared=ax*ax+ay*ay+az*az;
                        if(awaySquared<.0324f && awaySquared>.000001f)
                        {
                            float s=.18f/Mathf.Sqrt(awaySquared);
                            points[i].x=torsoPosition.x+ax*s;points[i].y=torsoPosition.y+ay*s;points[i].z=torsoPosition.z+az*s;
                        }
                    }
                }
            }
            lastStep=h;
        }
        lastPosition=pos;lastRotation=rot;lastScale=scale;
        MeanWorldOffset=Vector3.zero;
        for(int i=0;i<points.Length;i++)MeanWorldOffset+=points[i]-anchors[i];
        MeanWorldOffset/=points.Length;
        Matrix4x4 toLocal=cloth.transform.worldToLocalMatrix;
        for(int i=0;i<vertices.Length;i++)
        {
            int a=vertexCell[i];float fx=vertexFx[i];
            Vector3 world=Vector3.Lerp(Vector3.Lerp(points[a],points[a+1],fx),Vector3.Lerp(points[a+Columns],points[a+Columns+1],fx),vertexFy[i]);
            vertices[i]=toLocal.MultiplyPoint3x4(world);
        }
        mesh.vertices=vertices;mesh.RecalculateNormals();mesh.RecalculateBounds();
        sound.volume=audible && carried?wind*.28f:0;sound.pitch=Mathf.Lerp(.75f,1.8f,wind);
        if(sound.volume>.005f && sound.clip!=null){if(!sound.isPlaying)sound.Play();}else if(sound.isPlaying)sound.Stop();
    }
    private float lastStep=1f/120f;
    private void OnDisable(){ResetMotion();}
    private void OnDestroy()
    {
        if(mesh==null)return;if(cloth!=null)cloth.sharedMesh=sourceMesh;
        if(Application.isPlaying)Destroy(mesh);else DestroyImmediate(mesh);
    }
}
