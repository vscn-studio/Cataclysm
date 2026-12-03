using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace Cataclysm;

internal sealed class FallingTrunks : IRenderer
{
    readonly ICoreClientAPI api;
    readonly Matrixf model=new();
    readonly List<(int EventId, EffectMark Root, Column Direction, long StartMs)> falls=[];
    const int DurationMs=950;
    public double RenderOrder=>.51;
    public int RenderRange=>150;

    public FallingTrunks(ICoreClientAPI api)
    {
        this.api=api;
        api.Event.RegisterRenderer(this,EnumRenderStage.Opaque,"cataclysm-falling-trunks");
    }

    public void Add(DisasterView storm, EffectMark root, long serverTime)
    {
        long age=serverTime-root.EmittedAtMs;
        if (age>=DurationMs || root.TrunkLength<=0 || root.BlockId<=0) return;
        if (falls.Count>=8) falls.RemoveAt(0);
        falls.Add((storm.Id,root,Tornado.FallDirection(storm.Heading),api.World.ElapsedMilliseconds-age));
    }

    public void Retain(IReadOnlyList<DisasterView> events) =>
        falls.RemoveAll(f=>!events.Any(v=>v.Id==f.EventId));

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
        if (falls.Count==0 || api.World.Player?.Entity is not {} player || player.Pos.Dimension!=0) return;
        var render=api.Render;
        var previous=render.CurrentActiveShader;
        var eye=player.CameraPos;
        long now=api.World.ElapsedMilliseconds;
        for (int i=falls.Count-1;i>=0;i--)
        {
            var (_,root,step,start)=falls[i];
            float t=(now-start)/(float)DurationMs;
            if (t>=1) { falls.RemoveAt(i); continue; }
            if (eye.SquareDistanceTo(root.X,root.Y,root.Z)>RenderRange*RenderRange) continue;
            var block=api.World.GetBlock(root.BlockId);
            var mesh=api.TesselatorManager.GetDefaultBlockMeshRef(block);
            if (mesh==null || mesh.Disposed) continue;
            var shader=render.PreparedStandardShader(root.X,root.Y,root.Z);
            shader.ViewMatrix=render.CameraMatrixOriginf;
            shader.ProjectionMatrix=render.CurrentProjectionMatrix;
            float angle=MathF.PI*.5f*t*t;
            model.Identity().Translate(root.X+.5-eye.X+step.X*t*t,root.Y+.5-eye.Y,root.Z+.5-eye.Z+step.Z*t*t)
                .RotateX(step.Z*angle).RotateZ(-step.X*angle).Translate(-.5f,-.5f,-.5f);
            for (int h=0;h<Math.Min(32,root.TrunkLength);h++)
            {
                shader.ModelMatrix=model.Values;
                render.RenderMultiTextureMesh(mesh,"tex");
                model.Translate(0,1,0);
            }
            shader.Stop();
        }
        previous?.Use();
    }

    public void Dispose() => api.Event.UnregisterRenderer(this,EnumRenderStage.Opaque);
}
