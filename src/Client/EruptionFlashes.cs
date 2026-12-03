using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Cataclysm;

internal sealed class EruptionFlashes : IRenderer
{
    sealed class Flash(int eventId,Vec3d pos,Vec3f color,MeshRef? mesh,int segments) : IPointLight
    {
        public Vec3d Pos { get; }=pos;
        public Vec3f Color { get; }=color;
        public readonly int EventId=eventId,Segments=segments;
        public readonly MeshRef? Mesh=mesh;
        public float Age;
        public bool LightsLandscape;
    }
    readonly ICoreClientAPI api;
    readonly List<Flash> live=[];
    readonly AmbientModifier lightning=new AmbientModifier().EnsurePopulated();
    const string LightningKey="cataclysm-storm-lightning";
    public double RenderOrder=>.36;
    public int RenderRange=>1400;
    public EruptionFlashes(ICoreClientAPI api)
    {
        this.api=api;
        lightning.SceneBrightness.Value=1.35f;
        lightning.FogBrightness.Value=1.3f;
        lightning.CloudBrightness.Value=1.4f;
        api.Event.RegisterRenderer(this,EnumRenderStage.AfterOIT,"cataclysm-lightning");
    }
    internal static float[] Branches(int seed,double span)
    {
        var rng=new Random(seed);
        var points=new List<float>(192);
        void Branch(Vec3d start,double angle,int count,double length)
        {
            var p=start;
            for (int i=0;i<count;i++)
            {
                var end=p.AddCopy((Math.Cos(angle)+(rng.NextDouble()-.5)*1.4)*length,
                    (rng.NextDouble()-.61)*length*1.7,(Math.Sin(angle)+(rng.NextDouble()-.5)*1.4)*length);
                points.AddRange([(float)p.X,(float)p.Y,(float)p.Z,(float)end.X,(float)end.Y,(float)end.Z]);
                if (count>5 && i%4==2) Branch(end,angle+(i%8==2 ? 1.1 : -1.1),4,length*.62);
                p=end;
            }
        }
        Branch(new(),rng.NextDouble()*Math.Tau,15,span/15);
        return points.ToArray();
    }
    public void Add(int eventId,EffectMark mark,int seed,double span,bool lightsLandscape=false)
    {
        MeshRef? mesh=null;
        int segments=0;
        bool lightning=mark.Kind==TraceKind.Lightning;
        if (lightning)
        {
            var data=Branches(seed,span);
            var cube=CubeMeshUtil.GetCube(.5f,.5f,.5f,new Vec3f(.5f,.5f,.5f));
            cube.Flags=null; cube.Rgba=null;
            cube.CustomFloats=new CustomMeshDataPartFloat { Instanced=true,StaticDraw=true,InterleaveOffsets=[0,12],
                InterleaveSizes=[3,3],InterleaveStride=24,Values=data,Count=data.Length };
            mesh=api.Render.UploadMesh(cube);
            segments=data.Length/6;
        }
        while (live.Count>=5) Remove(0);
        var flash=new Flash(eventId,new(mark.X+.5,mark.Y+.3,mark.Z+.5),lightning ? new(27,34,48) : new(34,12,3),mesh,segments);
        flash.LightsLandscape=lightsLandscape;
        live.Add(flash); api.Render.AddPointLight(flash);
    }
    public void Retain(IReadOnlyList<DisasterView> views)
    {
        for (int i=live.Count-1;i>=0;i--)
            if (!views.Any(v=>v.Id==live[i].EventId)) Remove(i);
    }
    internal float CloudLight(int eventId)
    {
        float light=0;
        foreach (var flash in live)
            if (flash.EventId==eventId && flash.Mesh!=null)
                light=Math.Max(light,flash.Age<.10f ? 1-flash.Age*3 : flash.Age>.16f ? Math.Max(0,1-(flash.Age-.16f)*7) : 0);
        return light;
    }
    void Remove(int i)
    {
        var flash=live[i];
        api.Render.RemovePointLight(flash); flash.Mesh?.Dispose(); live.RemoveAt(i);
    }
    public void OnRenderFrame(float dt,EnumRenderStage stage)
    {
        if (live.Count==0) { api.Ambient.CurrentModifiers.Remove(LightningKey); return; }
        var render=api.Render;
        var shader=render.GetEngineShader(EnumShaderProgram.Lines);
        var previous=render.CurrentActiveShader;
        var camera=api.World.Player.Entity.CameraPos;
        float exposure=0;
        shader.Use();
        shader.UniformMatrix("projection",render.CurrentProjectionMatrix);
        shader.UniformMatrix("view",render.CameraMatrixOriginf);
        for (int i=live.Count-1;i>=0;i--)
        {
            var f=live[i];
            f.Age+=Math.Min(dt,.08f);
            if (f.Age>.31f) { Remove(i); continue; }
            if (f.Mesh==null || f.Age is >.105f and <.16f) continue;
            if (f.LightsLandscape)
                exposure=Math.Max(exposure,CloudLight(f.EventId)*(float)Math.Clamp(1-camera.DistanceTo(f.Pos)/1100,0,1));
            shader.Uniform("lineWidth",f.Age<.10f ? 1.05f : .67f);
            shader.Uniform("color",new Vec4f(.76f,.82f,1f,1f));
            shader.Uniform("glowLevel",1f);
            shader.Uniform("origin",(float)(f.Pos.X-camera.X),(float)(f.Pos.Y-camera.Y),(float)(f.Pos.Z-camera.Z));
            render.RenderMeshInstanced(f.Mesh,f.Segments);
        }
        shader.Stop(); previous?.Use();
        lightning.SceneBrightness.Weight=lightning.FogBrightness.Weight=lightning.CloudBrightness.Weight=exposure;
        if (exposure>0 && !api.Ambient.CurrentModifiers.ContainsKey(LightningKey))
            api.Ambient.CurrentModifiers.InsertBefore("serverambient",LightningKey,lightning);
    }
    public void Dispose()
    {
        api.Event.UnregisterRenderer(this,EnumRenderStage.AfterOIT);
        while (live.Count>0) Remove(live.Count-1);
        api.Ambient.CurrentModifiers.Remove(LightningKey);
    }
}
