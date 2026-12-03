using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Cataclysm;

internal sealed class AshColumnRenderer : IRenderer
{
    readonly ICoreClientAPI api;
    readonly int[] textures=new int[3];
    readonly MeshRef mesh;
    readonly MeshRef heatQuad;
    readonly EruptionFlashes flashes;
    IShaderProgram shader=null!;
    IShaderProgram shimmer=null!;
    IShaderProgram currentShader=null!;
    readonly GroundCurrentRenderer currents;
    readonly TornadoRenderer tornadoes;
    IShaderProgram tornadoShader=null!;
    IShaderProgram debrisShader=null!;
    IShaderProgram coreShader=null!;
    double calendarAtSnapshot;
    long lastServerTime;
    float secondsSinceSnapshot;
    DisasterView[] vents=[];
    DisasterView[] hotSources=[];
    bool low;
    bool sheltered;
    float time;
    double snapshotDay;
    public double RenderOrder=>.59;
    public int RenderRange=>1200;
    public AshColumnRenderer(ICoreClientAPI api,EruptionFlashes flashes)
    {
        this.api=api;
        this.flashes=flashes;
        currents=new(api);
        tornadoes=new(api);
        const int billows=24;
        var quads=new MeshData(billows*4,billows*6,false,true,false,false);
        for (int i=0;i<billows;i++)
        {
            int start=4*i;
            // XY spans the camera-facing quad. Z carries its index unchanged to the shader.
            quads.AddVertex(-.5f,-.5f,i,0,0);
            quads.AddVertex(.5f,-.5f,i,1,0);
            quads.AddVertex(.5f,.5f,i,1,1);
            quads.AddVertex(-.5f,.5f,i,0,1);
            quads.AddIndices(start,start+1,start+2,start,start+2,start+3);
        }
        mesh=api.Render.UploadMesh(quads);
        var quad=new MeshData(4,6,false,true,false,false);
        quad.AddVertex(-.5f,-.5f,0,0,0);
        quad.AddVertex(.5f,-.5f,0,1,0);
        quad.AddVertex(.5f,.5f,0,1,1);
        quad.AddVertex(-.5f,.5f,0,0,1);
        quad.AddIndices(0,1,2,0,2,3);
        heatQuad=api.Render.UploadMesh(quad);
        api.Event.ReloadShader+=LoadShader;
        LoadShader();
        api.Event.RegisterRenderer(this,EnumRenderStage.OIT,"cataclysm-ash-column");
    }
    bool LoadShader()
    {
        IShaderProgram Load(string name)
        {
            var program=api.Shader.NewShaderProgram();
            program.AssetDomain="cataclysm"; program.Oit=true;
            program.VertexShader=api.Shader.NewShader(EnumShaderType.VertexShader);
            program.FragmentShader=api.Shader.NewShader(EnumShaderType.FragmentShader);
            api.Shader.RegisterFileShaderProgram(name,program);
            program.Compile();
            return program;
        }
        shader?.Dispose(); shimmer?.Dispose(); currentShader?.Dispose(); tornadoShader?.Dispose(); debrisShader?.Dispose(); coreShader?.Dispose();
        shader=Load("ashcolumn"); shimmer=Load("volcanicheat"); currentShader=Load("volcaniccurrent");
        tornadoShader=Load("tornado");
        debrisShader=Load("tornadodebris");
        coreShader=Load("tornadocore");
        return !shader.LoadError && !shimmer.LoadError && !currentShader.LoadError && !tornadoShader.LoadError && !debrisShader.LoadError && !coreShader.LoadError;
    }
    public void Update(IReadOnlyList<DisasterView> events,bool sparse,double day,long serverTimeMs)
    {
        vents=events.Where(v=>(Hazard)v.Kind==Hazard.Eruption).ToArray();
        hotSources=sparse ? [] : events.Where(v=>(Hazard)v.Kind is Hazard.Eruption or Hazard.LavaFlow or Hazard.PyroclasticFlow or Hazard.GasLeak).ToArray();
        low=sparse;
        snapshotDay=day;
        if (lastServerTime!=serverTimeMs)
        {
            lastServerTime=serverTimeMs; secondsSinceSnapshot=0;
            calendarAtSnapshot=api.World.Calendar?.TotalDays ?? day;
        }
        tornadoes.Update(events);
        if (tornadoes.Active && api.World.Player?.Entity is {} player)
        {
            var eye=player.CameraPos.AsBlockPos;
            sheltered=api.World.BlockAccessor.GetRainMapHeightAt(eye)>=eye.Y;
        }
        currents.Update(events,sparse,day,serverTimeMs);
    }
    public void OnRenderFrame(float dt,EnumRenderStage stage)
    {
        if (vents.Length+hotSources.Length==0 && !currents.Active && !tornadoes.Active || api.World.Player?.Entity is not {} player) return;
        secondsSinceSnapshot+=dt;
        if (textures[0]==0)
            for (int i=0;i<3;i++) textures[i]=api.Render.GetOrLoadTexture(new AssetLocation($"game:textures/particle/smoke-{i+1}.png"));
        time=(time+Math.Min(.2f,dt))%36000;
        var render=api.Render;
        var previous=render.CurrentActiveShader;
        var eye=player.CameraPos;
        double day=snapshotDay;
        if (!shimmer.LoadError) DrawHeat(eye,day);
        float daylight=api.World.Calendar.GetDayLightStrength(eye.X,eye.Z);
        tornadoes.Draw(tornadoShader,debrisShader,coreShader,textures[1],eye,daylight,day+Math.Clamp(api.World.Calendar.TotalDays-calendarAtSnapshot,0,.001),
            (float)((lastServerTime*.001+secondsSinceSnapshot)%86400),low,sheltered,flashes);
        currents.Draw(currentShader,textures[1],daylight,secondsSinceSnapshot);
        if (vents.Length==0 || shader.LoadError) { previous?.Use(); return; }
        shader.Use();
        shader.UniformMatrix("projection",render.CurrentProjectionMatrix);
        shader.UniformMatrix("view",render.CameraMatrixOriginf);
        shader.Uniform("time",time);
        shader.Uniform("daylight",Math.Clamp(daylight,.08f,1));
        shader.Uniform("fogColor",api.Ambient.BlendedFogColor);
        shader.Uniform("fogDensity",api.Ambient.BlendedFogDensity);
        foreach (var v in vents)
        {
            var s=EruptionProfile.At(v,day);
            if (s.Stage==EruptionStage.Unrest || s.Emission<.03 || day>=v.End ||
                new Column(v.SourceX,v.SourceZ).DistanceSq((int)eye.X,(int)eye.Z)>Math.Pow(EruptionProfile.SightRange(v.Radius),2)) continue;
            shader.Uniform("origin",(float)(v.SourceX+.5-eye.X),(float)(v.Y+1.5-eye.Y),(float)(v.SourceZ+.5-eye.Z));
            shader.Uniform("shape",(float)s.Height,(float)s.Breadth,(float)s.Emission);
            shader.Uniform("wind",(float)Math.Cos(v.Heading),(float)Math.Sin(v.Heading));
            shader.Uniform("seed",(float)(v.Seed%4093));
            shader.Uniform("steam",s.Stage==EruptionStage.Venting ? .72f : s.Stage==EruptionStage.Waning ? .26f : .06f);
            shader.Uniform("stormFlash",flashes.CloudLight(v.Id));
            shader.Uniform("ventGlow",(float)(s.Stage==EruptionStage.Waning ? 0 : s.Emission));
            // Each draw adds 16 rising puffs and eight spreading lobes. All share one mesh.
            for (int layer=0;layer<(low ? 1 : 3);layer++)
            {
                shader.BindTexture2D("smokeTex",textures[layer],0);
                shader.Uniform("layer",(float)layer);
                render.RenderMesh(mesh);
            }
        }
        shader.Stop(); previous?.Use();
    }
    void DrawHeat(Vec3d eye,double day)
    {
        var render=api.Render;
        var scene=render.FrameBuffers[(int)EnumFrameBuffer.Primary];
        bool active=false;
        foreach (var source in hotSources)
        {
            if (day>=source.Recede || (Hazard)source.Kind!=Hazard.Eruption && day<source.Onset) continue;
            var front=source.Marks.LastOrDefault(m=>m.Kind is TraceKind.GroundCloud or TraceKind.Steam or TraceKind.Gas or TraceKind.Melt);
            double x=(front?.X ?? source.SourceX)+.5, y=(front?.Y ?? source.Y)+3, z=(front?.Z ?? source.SourceZ)+.5;
            double distance=eye.DistanceTo(x,y,z);
            if (distance>75) continue;
            if (!active)
            {
                // OIT writes to Transparent. Primary is the completed opaque scene.
                active=true;
                shimmer.Use();
                shimmer.UniformMatrix("projection",render.CurrentProjectionMatrix);
                shimmer.UniformMatrix("view",render.CameraMatrixOriginf);
                shimmer.BindTexture2D("opaqueScene",scene.ColorTextureIds[0],0);
                shimmer.Uniform("time",time);
            }
            float scale=(Hazard)source.Kind==Hazard.PyroclasticFlow ? 2.2f : 1f;
            float strength=(float)(1-distance/75);
            if ((Hazard)source.Kind==Hazard.Eruption) strength*=(float)EruptionProfile.At(source,day).Emission;
            shimmer.Uniform("origin",(float)(x-eye.X),(float)(y-eye.Y),(float)(z-eye.Z));
            shimmer.Uniform("scale",scale);
            shimmer.Uniform("strength",strength);
            render.RenderMesh(heatQuad);
        }
        if (active) shimmer.Stop();
    }
    public void Dispose()
    {
        api.Event.UnregisterRenderer(this,EnumRenderStage.OIT);
        api.Event.ReloadShader-=LoadShader;
        mesh.Dispose(); heatQuad.Dispose(); currents.Dispose(); shader.Dispose(); shimmer.Dispose(); currentShader.Dispose();
        tornadoes.Dispose(); tornadoShader.Dispose(); debrisShader.Dispose(); coreShader.Dispose();
    }
}
