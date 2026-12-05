using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Preserve visible model pixels before grading, then restore them after the Volume pass.
// Scene depth and source alpha are respected by PlayerDirectionalBlur's silhouette.
public sealed class CharacterPostProcessExclusionFeature : ScriptableRendererFeature
{
    [SerializeField] private Shader restoreShader;
    [SerializeField] private CharacterPostProcessProfile characterProfile;
    private Material material;
    private CapturePass capture;
    private RestorePass restore;
    public override void Create()
    {
        capture?.Dispose();
        restore?.Dispose();
        CoreUtils.Destroy(material);
        if (restoreShader == null) restoreShader = Resources.Load<Shader>("CharacterPostProcessRestore");
        material = restoreShader != null ? CoreUtils.CreateEngineMaterial(restoreShader) : null;
        capture = new CapturePass { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing };
        restore = new RestorePass(capture, material) { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing };
    }
    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        var camera = data.cameraData.camera;
        if (material == null || !data.cameraData.postProcessEnabled ||
            data.cameraData.renderType != CameraRenderType.Base || camera.cameraType != CameraType.Game ||
            (SceneManager.GetActiveScene().name != "Battle" && !BattleChangeMaterialScene.IsScene(SceneManager.GetActiveScene().name)) ||
            CharacterPostProcessExclusion.Active.Count == 0) return;
        foreach (var character in CharacterPostProcessExclusion.Active)
            if (character != null) character.Prepare();
        restore.profile = characterProfile;
        renderer.EnqueuePass(capture);
        renderer.EnqueuePass(restore);
    }
    protected override void Dispose(bool disposing)
    {
        capture?.Dispose(); restore?.Dispose(); CoreUtils.Destroy(material);
    }
    private sealed class CapturePass : ScriptableRenderPass
    {
        internal RTHandle original, mask;
        internal TextureHandle graphOriginal, graphMask;
        private sealed class CopyData { public TextureHandle source; }
        private sealed class MaskData { public TextureHandle depth; public Camera camera; }
        public CapturePass()
        {
            requiresIntermediateTexture = true;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }
        private static void Draw(RasterCommandBuffer cmd, Camera camera, Texture depth)
        {
            foreach (var character in CharacterPostProcessExclusion.Active)
                if (character != null && character.isActiveAndEnabled) character.Draw(cmd, camera, depth);
        }
        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            graphOriginal = graphMask = default;
            var res = frame.Get<UniversalResourceData>();
            if (res.isActiveTargetBackBuffer || !res.cameraDepthTexture.IsValid()) return;
            var desc = graph.GetTextureDesc(res.activeColorTexture);
            desc.name = "Character ungraded color";
            desc.msaaSamples = MSAASamples.None;
            desc.depthBufferBits = DepthBits.None;
            graphOriginal = graph.CreateTexture(desc);
            using (var builder = graph.AddRasterRenderPass<CopyData>("Save ungraded character color", out var d))
            {
                d.source = res.activeColorTexture;
                builder.UseTexture(d.source);
                builder.SetRenderAttachment(graphOriginal, 0);
                builder.SetRenderFunc((CopyData p, RasterGraphContext ctx) =>
                    Blitter.BlitTexture(ctx.cmd, p.source, new Vector4(1, 1, 0, 0), 0, false));
            }
            desc.name = "Character exclusion mask";
            desc.colorFormat = GraphicsFormat.R16G16_SFloat;
            desc.clearBuffer = true;
            desc.clearColor = Color.clear;
            graphMask = graph.CreateTexture(desc);
            using (var builder = graph.AddRasterRenderPass<MaskData>("Character exclusion mask", out var d))
            {
                d.depth = res.cameraDepthTexture;
                d.camera = frame.Get<UniversalCameraData>().camera;
                builder.UseTexture(d.depth);
                builder.SetRenderAttachment(graphMask, 0);
                builder.SetRenderFunc((MaskData p, RasterGraphContext ctx) => Draw(ctx.cmd, p.camera, (RTHandle)p.depth));
            }
        }
#pragma warning disable 618, 672
        public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData data)
        {
            var desc = data.cameraData.cameraTargetDescriptor;
            desc.depthBufferBits = 0;
            desc.msaaSamples = 1;
            RenderingUtils.ReAllocateHandleIfNeeded(ref original, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Character ungraded color");
            desc.graphicsFormat = GraphicsFormat.R16G16_SFloat;
            RenderingUtils.ReAllocateHandleIfNeeded(ref mask, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Character exclusion mask");
        }
        public override void Execute(ScriptableRenderContext context, ref RenderingData data)
        {
            var cmd = CommandBufferPool.Get("Save ungraded characters");
            Blitter.BlitCameraTexture(cmd, data.cameraData.renderer.cameraColorTargetHandle, original);
            CoreUtils.SetRenderTarget(cmd, mask, ClearFlag.Color, Color.clear);
            Draw(CommandBufferHelpers.GetRasterCommandBuffer(cmd), data.cameraData.camera, Shader.GetGlobalTexture("_CameraDepthTexture"));
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
#pragma warning restore 618, 672
        public void Dispose() { original?.Release(); mask?.Release(); }
    }
    private sealed class RestorePass : ScriptableRenderPass
    {
        private readonly CapturePass capture;
        private readonly Material material;
        private RTHandle temporary, bloomA, bloomB;
        internal CharacterPostProcessProfile profile;
        private sealed class Data { public TextureHandle source, original, mask, glow; public Material material; public CharacterPostProcessProfile profile; public int height, pass; }
        public RestorePass(CapturePass capture, Material material)
        {
            this.capture = capture; this.material = material;
            requiresIntermediateTexture = true;
        }
        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var res = frame.Get<UniversalResourceData>();
            if (!capture.graphOriginal.IsValid() || !capture.graphMask.IsValid() || res.isActiveTargetBackBuffer) return;
            var desc = graph.GetTextureDesc(res.activeColorTexture);
            var bloomDesc = desc;
            bloomDesc.width = Mathf.Max(1, desc.width / 2);
            bloomDesc.height = Mathf.Max(1, desc.height / 2);
            bloomDesc.colorFormat = GraphicsFormat.R16G16B16A16_SFloat;
            bloomDesc.msaaSamples = MSAASamples.None;
            bloomDesc.depthBufferBits = DepthBits.None;
            bloomDesc.name = "Character bloom extract";
            var extract = graph.CreateTexture(bloomDesc);
            bloomDesc.name = "Character bloom horizontal";
            var horizontal = graph.CreateTexture(bloomDesc);
            bloomDesc.name = "Character bloom vertical";
            var glow = graph.CreateTexture(bloomDesc);
            AddBloomPass(graph, capture.graphOriginal, capture.graphMask, extract, 1, desc.height);
            AddBloomPass(graph, extract, capture.graphMask, horizontal, 2, desc.height);
            AddBloomPass(graph, horizontal, capture.graphMask, glow, 3, desc.height);
            desc.name = "Character post processing";
            var result = graph.CreateTexture(desc);
            using (var builder = graph.AddRasterRenderPass<Data>("Restore ungraded characters", out var d))
            {
                d.source = res.activeColorTexture; d.original = capture.graphOriginal; d.mask = capture.graphMask; d.material = material;
                d.glow = glow; d.profile = profile; d.height = desc.height;
                builder.UseTexture(d.source); builder.UseTexture(d.original); builder.UseTexture(d.mask); builder.UseTexture(d.glow);
                builder.SetRenderAttachment(result, 0);
                builder.SetRenderFunc((Data p, RasterGraphContext ctx) =>
                {
                    ApplyProfile(p.material, p.profile, p.height);
                    p.material.SetTexture("_CharacterGlow", (RTHandle)p.glow);
                    p.material.SetTexture("_CharacterOriginal", (RTHandle)p.original);
                    p.material.SetTexture("_CharacterMask", (RTHandle)p.mask);
                    Blitter.BlitTexture(ctx.cmd, p.source, new Vector4(1, 1, 0, 0), p.material, 0);
                });
            }
            // Overlay cameras continue on the imported stack color target. Merely replacing
            // cameraColor with a transient texture loses this result when the next camera begins.
            using (var builder = graph.AddRasterRenderPass<Data>("Commit character grading to camera stack", out var d))
            {
                d.source = result;
                builder.UseTexture(result);
                builder.SetRenderAttachment(res.activeColorTexture, 0);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((Data p, RasterGraphContext ctx) =>
                    Blitter.BlitTexture(ctx.cmd, p.source, new Vector4(1, 1, 0, 0), 0, false));
            }
        }
        private static void ApplyProfile(Material material, CharacterPostProcessProfile profile, int height)
        {
            if (profile != null) { profile.Apply(material, height); return; }
            material.SetVector("_CharacterGrade", new Vector4(1, 1, 1, 0));
            material.SetColor("_CharacterFilter", Color.white);
            material.SetVector("_CharacterBloom", new Vector4(0, 1, 0.5f, 1));
            material.SetColor("_CharacterBloomTint", Color.white);
            material.SetFloat("_CharacterTonemapping", 0);
        }
        private void AddBloomPass(RenderGraph graph, TextureHandle source, TextureHandle mask, TextureHandle destination, int pass, int height)
        {
            using (var builder = graph.AddRasterRenderPass<Data>("Character bloom", out var d))
            {
                d.source = source; d.mask = mask; d.material = material; d.pass = pass; d.profile = profile; d.height = height;
                builder.UseTexture(source); builder.UseTexture(mask);
                builder.SetRenderAttachment(destination, 0);
                builder.SetRenderFunc((Data p, RasterGraphContext ctx) =>
                {
                    ApplyProfile(p.material, p.profile, p.height);
                    p.material.SetTexture("_CharacterMask", (RTHandle)p.mask);
                    Blitter.BlitTexture(ctx.cmd, p.source, new Vector4(1, 1, 0, 0), p.material, p.pass);
                });
            }
        }
#pragma warning disable 618, 672
        public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData data)
        {
            var desc = data.cameraData.cameraTargetDescriptor;
            desc.depthBufferBits = 0; desc.msaaSamples = 1;
            RenderingUtils.ReAllocateHandleIfNeeded(ref temporary, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Character restore temporary");
            desc.width = Mathf.Max(1, desc.width / 2); desc.height = Mathf.Max(1, desc.height / 2);
            desc.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
            RenderingUtils.ReAllocateHandleIfNeeded(ref bloomA, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Character bloom A");
            RenderingUtils.ReAllocateHandleIfNeeded(ref bloomB, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Character bloom B");
        }
        public override void Execute(ScriptableRenderContext context, ref RenderingData data)
        {
            var source = data.cameraData.renderer.cameraColorTargetHandle;
            var cmd = CommandBufferPool.Get("Restore ungraded characters");
            material.SetTexture("_CharacterOriginal", capture.original);
            material.SetTexture("_CharacterMask", capture.mask);
            ApplyProfile(material, profile, data.cameraData.cameraTargetDescriptor.height);
            Blitter.BlitCameraTexture(cmd, capture.original, bloomA, material, 1);
            Blitter.BlitCameraTexture(cmd, bloomA, bloomB, material, 2);
            Blitter.BlitCameraTexture(cmd, bloomB, bloomA, material, 3);
            material.SetTexture("_CharacterGlow", bloomA);
            Blitter.BlitCameraTexture(cmd, source, temporary, material, 0);
            Blitter.BlitCameraTexture(cmd, temporary, source);
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }
#pragma warning restore 618, 672
        public void Dispose() { temporary?.Release(); bloomA?.Release(); bloomB?.Release(); }
    }
}
