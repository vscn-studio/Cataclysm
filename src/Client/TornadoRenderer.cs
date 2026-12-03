using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Cataclysm;

internal sealed class TornadoRenderer : IDisposable
{
    readonly ICoreClientAPI api;
    readonly MeshRef screen, fragment;
    readonly Matrixf inverse=new();
    LoadedTexture? noise;
    DisasterView[] storms=[];
    public bool Active => storms.Length>0;

    public TornadoRenderer(ICoreClientAPI api)
    {
        this.api=api;
        var quad=new MeshData(4,6,false,true,false,false);
        quad.AddVertex(-1,-1,0,0,0); quad.AddVertex(1,-1,0,1,0);
        quad.AddVertex(1,1,0,1,1); quad.AddVertex(-1,1,0,0,1);
        quad.AddIndices(0,1,2,0,2,3);
        screen=api.Render.UploadMesh(quad);
        var cube=CubeMeshUtil.GetCube(.5f,.5f,.5f,new Vec3f());
        fragment=api.Render.UploadMesh(cube);
    }
    void LoadNoise()
    {
        const int size=256;
        int Value(int x,int y)=>Dynamics.Hash(13781,x&255,y&255)&255;
        var pixels=new int[size*size];
        for (int y=0;y<size;y++) for (int x=0;x<size;x++)
            pixels[y*size+x]=ColorUtil.ColorFromRgba(Value(x,y),Value(x+37,y+17),0,255);
        noise=new LoadedTexture(api){Width=size,Height=size};
        api.Render.LoadOrUpdateTextureFromRgba(pixels,true,0,ref noise);
    }

    public void Update(IReadOnlyList<DisasterView> events) =>
        storms=events.Where(v=>(Hazard)v.Kind==Hazard.ViolentTornado).ToArray();

    public void Draw(IShaderProgram volume,IShaderProgram chips,IShaderProgram shaft,int smokeTex,Vec3d eye,float daylight,double day,float seconds,bool low,bool sheltered,EruptionFlashes flashes)
    {
        if (!Active || volume.LoadError || chips.LoadError || shaft.LoadError) return;
        if (noise==null) LoadNoise();
        var render=api.Render;
        inverse.Set(render.PerspectiveProjectionMat).Mul(render.CameraMatrixOriginf).Invert();
        foreach (var v in storms)
        {
            var wind=Tornado.At(v,day);
            float strength=Tornado.CloudStrength(v,day);
            if (strength<.008f || wind.Center.DistanceSq((int)eye.X,(int)eye.Z)>Tornado.SightRange*Tornado.SightRange) continue;
            float contact=day<v.Onset ? strength*strength : day<v.Recede ? 1 : strength*strength*strength;
            var form=VortexForm.At(wind,Tornado.CloudY(api,v.Y)-v.Y,v.Seed,v.Heading,seconds);
            var pos=new BlockPos(wind.Center.X,v.Y,wind.Center.Z,0);
            var ground=api.World.BlockAccessor.GetBlock(pos);
            int tint=ground.Id==0 ? ColorUtil.ColorFromRgba(130,113,88,255) : ground.GetColorWithoutTint(api,pos);
            var sun=api.World.Calendar.SunPositionNormalized;
            float flash=flashes.CloudLight(v.Id);
            void Common(IShaderProgram p)
            {
                p.Use();
                p.Uniform("origin",(float)(wind.X-eye.X),(float)(v.Y+.5-eye.Y),(float)(wind.Z-eye.Z));
                p.Uniform("bends",new Vec4f((float)form.BendX,(float)form.BendZ,(float)form.LeanX,(float)form.LeanZ));
                p.Uniform("shape",(float)form.Expansion,(float)form.Pinch,(float)form.DustRadius);
                p.Uniform("width",(float)wind.WindRadius); p.Uniform("height",(float)form.Height);
                p.Uniform("seconds",seconds); p.Uniform("seed",(float)(v.Seed%197)); p.Uniform("spin",(float)form.Spin);
                p.Uniform("touchdown",contact); p.Uniform("strength",strength);
                p.Uniform("daylight",Math.Clamp(daylight,.08f,1)); p.Uniform("flash",flash);
                p.Uniform("fogDensity",api.Ambient.BlendedFogDensity); p.Uniform("fogColor",api.Ambient.BlendedFogColor);
            }
            Common(volume);
            volume.UniformMatrix("inverseViewProjection",inverse.Values);
            volume.BindTexture2D("opaqueDepth",render.FrameBuffers[(int)EnumFrameBuffer.Primary].DepthTextureId,0);
            volume.BindTexture2D("lattice",noise!.TextureId,1);
            volume.Uniform("samples",low ? 42 : 76);
            volume.Uniform("sunDirection",sun.X,Math.Max(.25f,sun.Y),sun.Z);
            volume.Uniform("soilColor",.14f+(tint&255)/410f,.115f+((tint>>8)&255)/455f,.09f+((tint>>16)&255)/510f);
            var bolt=v.Marks.LastOrDefault(m=>m.Kind==TraceKind.Lightning);
            volume.Uniform("bolt",(float)((bolt?.X ?? v.SourceX)-wind.X),(float)((bolt?.Y ?? v.Y)-v.Y),(float)((bolt?.Z ?? v.SourceZ)-wind.Z));
            render.RenderMesh(screen);
            volume.Stop();
            Common(shaft);
            shaft.UniformMatrix("projection",render.CurrentProjectionMatrix);
            shaft.UniformMatrix("view",render.CameraMatrixOriginf);
            shaft.BindTexture2D("lattice",noise.TextureId,0);
            shaft.BindTexture2D("smokeTex",smokeTex,1);
            shaft.Uniform("sunDirection",sun.X,Math.Max(.20f,sun.Y),sun.Z);
            render.RenderMeshInstanced(screen,low ? 330 : 650);
            shaft.Stop();
            if (wind.Center.DistanceSq((int)eye.X,(int)eye.Z)>650*650) continue;
            Common(chips);
            chips.UniformMatrix("projection",render.CurrentProjectionMatrix);
            chips.UniformMatrix("view",render.CameraMatrixOriginf);
            DrawFragments(chips,v,ground,low,sheltered);
            chips.Stop();
        }
    }

    void DrawFragments(IShaderProgram shader,DisasterView v,Block ground,bool low,bool sheltered)
    {
        // Keep the large pieces tied to materials actually stripped by this event.
        Block?[] materials=[api.World.GetBlock(new AssetLocation("game:leaves-placed-oak")),
            api.World.GetBlock(new AssetLocation("game:tallgrass-medium-free")),null,null,ground];
        foreach (var m in v.Marks)
        {
            if (m.Kind!=TraceKind.WindDebris || m.BlockId<=0) continue;
            var b=api.World.GetBlock(m.BlockId);
            int slot=b.BlockMaterial switch {EnumBlockMaterial.Leaves=>0,EnumBlockMaterial.Plant=>1,
                EnumBlockMaterial.Wood when b.Code.Path.StartsWith("log-")=>2,EnumBlockMaterial.Wood=>3,_=>4};
            materials[slot]=b;
        }
        for (int type=0;type<(sheltered ? 5 : 6);type++)
        {
            var b=type==5 ? materials[1] : materials[type];
            if (b==null || b.TextureSubIdForBlockColor<0) continue;
            var tex=api.BlockTextureAtlas.Positions[b.TextureSubIdForBlockColor];
            if (tex==null) continue;
            shader.BindTexture2D("atlas",tex.atlasTextureId,0);
            shader.Uniform("rect",new Vec4f(tex.x1,tex.y1,tex.x2,tex.y2));
            shader.Uniform("material",type);
            int count=type switch {0=>220,1=>240,2=>35,3=>16,4=>70,_=>380};
            api.Render.RenderMeshInstanced(fragment,low ? count/3 : count);
        }
    }

    public void Dispose() { screen.Dispose(); fragment.Dispose(); noise?.Dispose(); }
}
