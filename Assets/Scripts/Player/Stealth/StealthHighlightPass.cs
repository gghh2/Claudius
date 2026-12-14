using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// URP pass of the stealth mode: redraws the renderers of the nearby fauna with
/// <c>Hidden/Claudius/FaunaStealthHighlight</c> after the transparents — a soft rim on their
/// visible parts, a translucent silhouette where the scenery hides them. Before that, the nearby
/// footprints glow softly (<c>Hidden/Claudius/FootprintStealthHighlight</c>, one quad each,
/// at most <see cref="StealthMode.MaxPrintsHighlighted"/>).
/// Enqueued by <see cref="StealthMode"/> from <c>RenderPipelineManager.beginCameraRendering</c>
/// (no renderer feature to add to the URP asset). Cost: 2 draws per submesh of at most
/// <see cref="StealthMode.MaxHighlighted"/> creatures, no extra render target.
/// </summary>
public class StealthHighlightPass : ScriptableRenderPass
{
    public struct DrawItem
    {
        public Renderer renderer;
        public int subMeshCount;
        public Material material;
    }

    public struct PrintDraw
    {
        public Matrix4x4 matrix;
        public Texture texture;
        /// <summary>rgb = species colour, a = freshness.</summary>
        public Color color;
    }

    class PassData
    {
        public List<DrawItem> items;
        public List<PrintDraw> prints;
        public Material printMaterial;
        public Mesh printMesh;
        public MaterialPropertyBlock block;
    }

    const int RimPass = 0;
    const int OccludedPass = 1;

    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    readonly List<DrawItem> items;
    readonly List<PrintDraw> prints;
    readonly Material printMaterial;
    readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

    /// <param name="items">List owned and refreshed by StealthMode (read at render time).</param>
    /// <param name="prints">Footprints to highlight, owned and refreshed by StealthMode.</param>
    public StealthHighlightPass(List<DrawItem> items, List<PrintDraw> prints, Material printMaterial)
    {
        this.items = items;
        this.prints = prints;
        this.printMaterial = printMaterial;
        renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        profilingSampler = new ProfilingSampler("Fauna Stealth Highlight");
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        if (items.Count == 0 && prints.Count == 0) return;
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        if (!resources.activeColorTexture.IsValid() || !resources.activeDepthTexture.IsValid()) return;

        using (var builder = renderGraph.AddRasterRenderPass<PassData>("Fauna Stealth Highlight", out var data, profilingSampler))
        {
            data.items = items;
            data.prints = prints;
            data.printMaterial = printMaterial;
            data.printMesh = QuadFootprintVisual.SharedQuad;
            data.block = block;
            builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
            // Depth test against the scene + stencil marks (rim pass) read by the silhouette pass.
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc((PassData d, RasterGraphContext ctx) =>
            {
                // Ground first: the prints never cover the creatures' rims.
                DrawPrints(ctx.cmd, d);
                // All rims first: every visible creature pixel is marked before any silhouette.
                Draw(ctx.cmd, d.items, RimPass);
                Draw(ctx.cmd, d.items, OccludedPass);
            });
        }
    }

    static void DrawPrints(RasterCommandBuffer cmd, PassData d)
    {
        if (d.printMaterial == null || d.printMesh == null) return;
        for (int i = 0; i < d.prints.Count; i++)
        {
            PrintDraw p = d.prints[i];
            if (p.texture == null) continue;
            // Values are copied when the draw is recorded: one block reused for all prints.
            d.block.SetTexture(MainTexId, p.texture);
            d.block.SetColor(ColorId, p.color);
            cmd.DrawMesh(d.printMesh, p.matrix, d.printMaterial, 0, 0, d.block);
        }
    }

    static void Draw(RasterCommandBuffer cmd, List<DrawItem> items, int pass)
    {
        for (int i = 0; i < items.Count; i++)
        {
            DrawItem item = items[i];
            Renderer r = item.renderer;
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || item.material == null) continue;
            for (int sub = 0; sub < item.subMeshCount; sub++)
                cmd.DrawRenderer(r, item.material, sub, pass);
        }
    }
}
