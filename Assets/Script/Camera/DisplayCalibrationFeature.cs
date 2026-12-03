using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

// Display correction is independent of artistic post-processing and is applied once
// after the final camera in a stack. Offscreen portraits/capture textures are excluded.
public sealed class DisplayCalibrationFeature : ScriptableRendererFeature
{
    [SerializeField] private Shader calibrationShader;
    private Material material;
    private CalibrationPass pass;
    public override void Create()
    {
        pass?.Dispose(); CoreUtils.Destroy(material);
        if (calibrationShader == null) calibrationShader = Resources.Load<Shader>("DisplayCalibration");
        if (calibrationShader != null) material = CoreUtils.CreateEngineMaterial(calibrationShader);
        pass = new CalibrationPass { renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPostProcessing + 2) };
    }
    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        if (material == null || !DisplayCalibration.Active || data.cameraData.camera.cameraType != CameraType.Game ||
            data.cameraData.camera.targetTexture != null || !data.cameraData.resolveFinalTarget) return;
        pass.Setup(material); renderer.EnqueuePass(pass);
    }
    protected override void Dispose(bool disposing) { pass?.Dispose(); CoreUtils.Destroy(material); }
    private sealed class CalibrationPass : ScriptableRenderPass
    {
        private Material material;
        private RTHandle temporary;
        private sealed class Data { public TextureHandle source; public Material material; public Vector4 values; }
        public void Setup(Material m) { material=m; requiresIntermediateTexture=true; }
        private static Vector4 Values => new Vector4(DisplayCalibration.Brightness,DisplayCalibration.Saturation,DisplayCalibration.Contrast,0);
        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var resources=frame.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;
            var desc=graph.GetTextureDesc(resources.activeColorTexture); desc.name="Display calibration"; desc.clearBuffer=false;
            var output=graph.CreateTexture(desc);
            using (var builder=graph.AddRasterRenderPass<Data>("Display calibration",out var data))
            {
                data.source=resources.activeColorTexture; data.material=material; data.values=Values;
                builder.UseTexture(data.source); builder.SetRenderAttachment(output,0);
                builder.SetRenderFunc((Data d,RasterGraphContext ctx)=> {
                    d.material.SetVector("_DisplayCalibration",d.values);
                    Blitter.BlitTexture(ctx.cmd,d.source,new Vector4(1,1,0,0),d.material,0);
                });
            }
            resources.cameraColor=output;
        }
#pragma warning disable 618,672
        public override void OnCameraSetup(CommandBuffer cmd,ref RenderingData data)
        {
            var desc=data.cameraData.cameraTargetDescriptor;desc.depthBufferBits=0;desc.msaaSamples=1;
            RenderingUtils.ReAllocateHandleIfNeeded(ref temporary,desc,FilterMode.Bilinear,TextureWrapMode.Clamp,name:"Display calibration");
        }
        public override void Execute(ScriptableRenderContext context,ref RenderingData data)
        {
            var cmd=CommandBufferPool.Get("Display calibration");material.SetVector("_DisplayCalibration",Values);
            var source=data.cameraData.renderer.cameraColorTargetHandle;
            Blitter.BlitCameraTexture(cmd,source,temporary,material,0);Blitter.BlitCameraTexture(cmd,temporary,source);
            context.ExecuteCommandBuffer(cmd);CommandBufferPool.Release(cmd);
        }
#pragma warning restore 618,672
        public void Dispose() { temporary?.Release(); }
    }
}
