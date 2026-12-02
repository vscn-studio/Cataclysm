using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Cataclysm;

// A short, rolling wake along the ground positions reached by the server.
// A single bounded mesh carries the gas, dust and mud billows of nearby flows.
internal sealed class GroundCurrentRenderer
{
    const int Slices = 8;
    const int MaxMarks = 96;
    readonly List<(EffectMark Mark, DisasterView Event, float Age)> marks = new(MaxMarks);
    readonly ICoreClientAPI api;
    readonly MeshRef mesh;
    public bool Active => marks.Count > 0;

    public GroundCurrentRenderer(ICoreClientAPI api)
    {
        this.api = api;
        var points = new MeshData(Slices * 4, Slices * 6, false, true, false, false);
        for (int i = 0; i < Slices; i++)
        {
            int start = points.VerticesCount;
            points.AddVertex(-.5f, -.5f, i, 0, 0);
            points.AddVertex( .5f, -.5f, i, 1, 0);
            points.AddVertex( .5f,  .5f, i, 1, 1);
            points.AddVertex(-.5f,  .5f, i, 0, 1);
            points.AddIndices(start, start + 1, start + 2, start, start + 2, start + 3);
        }
        mesh = api.Render.UploadMesh(points);
    }

    public void Update(IReadOnlyList<DisasterView> events, bool sparse, double day, long serverTimeMs)
    {
        marks.Clear();
        var eye = api.World.Player?.Entity?.CameraPos;
        if (eye == null) return;
        // Thin dense neighbouring samples rather than drawing the same volume many times.
        double spacingSq = sparse ? 64 : 28;
        foreach (var flow in events)
        {
            if ((Hazard)flow.Kind is not (Hazard.PyroclasticFlow or Hazard.Lahar or Hazard.GasLeak) ||
                day < flow.Onset || day >= flow.Recede) continue;
            int start = marks.Count;
            for (int i = flow.Marks.Count - 1; i >= 0 && marks.Count - start < (sparse ? 4 : 10) && marks.Count < MaxMarks; i--)
            {
                var m = flow.Marks[i];
                if (m.Kind is not (TraceKind.GroundCloud or TraceKind.Mud or TraceKind.Gas) ||
                    !m.IsNew(0,serverTimeMs,6500) || eye.SquareDistanceTo(m.X,m.Y,m.Z) > 480 * 480) continue;
                bool close = false;
                for (int j = start; j < marks.Count; j++)
                {
                    var previous = marks[j].Mark;
                    if (new Column(m.X,m.Z).DistanceSq(previous.X,previous.Z) >= spacingSq) continue;
                    close = true;
                    break;
                }
                if (!close) marks.Add((m, flow, (serverTimeMs - m.EmittedAtMs) / 1000f));
            }
        }
    }

    public void Draw(IShaderProgram shader, int texture, float daylight, float secondsSinceUpdate)
    {
        if (marks.Count == 0 || shader.LoadError) return;
        var render = api.Render;
        var eye = api.World.Player.Entity.CameraPos;
        shader.Use();
        shader.UniformMatrix("projection", render.CurrentProjectionMatrix);
        shader.UniformMatrix("view", render.CameraMatrixOriginf);
        shader.BindTexture2D("smokeTex", texture, 0);
        shader.Uniform("daylight", Math.Clamp(daylight,.08f,1));
        shader.Uniform("fogColor", api.Ambient.BlendedFogColor);
        shader.Uniform("fogDensity", api.Ambient.BlendedFogDensity);
        foreach (var (m, flow, age) in marks)
        {
            var heading = Math.Atan2(m.Z-flow.SourceZ, m.X-flow.SourceX);
            shader.Uniform("origin", (float)(m.X+.5-eye.X), (float)(m.Y-eye.Y), (float)(m.Z+.5-eye.Z));
            shader.Uniform("heading", (float)Math.Cos(heading), (float)Math.Sin(heading));
            shader.Uniform("age", age + secondsSinceUpdate);
            shader.Uniform("seed", (float)(Dynamics.Hash(flow.Seed,m.X,m.Z) % 4093));
            shader.Uniform("material", m.Kind == TraceKind.Mud ? 1f : m.Kind == TraceKind.Gas ? 2f : 0f);
            render.RenderMesh(mesh);
        }
        shader.Stop();
    }

    public void Dispose() => mesh.Dispose();
}
