using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Cataclysm;

internal readonly record struct Tornado(double X, double Z, double WindRadius)
{
    public Column Center => new((int)Math.Floor(X), (int)Math.Floor(Z));
    public const int SightRange = 1400;

    public static Column FallDirection(double heading)
    {
        double dx=Math.Cos(heading), dz=Math.Sin(heading);
        return Math.Abs(dx)>=Math.Abs(dz) ? new(Math.Sign(dx),0) : new(0,Math.Sign(dz));
    }

    public static Tornado At(Episode e, double day) =>
        Track(e.Origin, e.Radius, e.Heading, e.Seed, e.Progress(day));

    public static Tornado At(DisasterView v, double day) =>
        Track(new(v.SourceX, v.SourceZ), v.Radius, v.Heading, v.Seed,
            Math.Clamp((day-v.Onset)/Math.Max(.00001, v.Recede-v.Onset), 0, 1));

    static Tornado Track(Column origin, int radius, double heading, int seed, double progress)
    {
        double width = Math.Clamp(radius*.20,Math.Min(5,radius*.31),110);
        double length = Math.Min(1024, radius-width-1);
        double along = length*progress;
        double side=Math.Sin(Math.PI*progress);
        double bend = .27*length*side*side*(Math.Sin(progress*Math.Tau+seed%19)+.30*Math.Sin(11*progress+seed%7));
        double dx = Math.Cos(heading), dz = Math.Sin(heading);
        return new(origin.X+.5 + along*dx - bend*dz, origin.Z+.5 + along*dz + bend*dx, width);
    }

    public static int CloudY(ICoreAPI api, int floor)
    {
        float level = api.ModLoader.GetModSystem<WeatherSystemBase>()?.CloudLevelRel ?? 1;
        return Math.Max(floor+32, (int)(level*api.World.BlockAccessor.MapSizeY));
    }

    public static float CloudStrength(DisasterView v, double day) => (float)(day < v.Onset
        ? Math.Clamp((day-v.Start)/Math.Max(.00001,v.Onset-v.Start),0,1)
        : Math.Clamp((v.End-day)/Math.Max(.00001,v.End-v.Recede),0,1));

    public void Lift(IWorldAccessor world, EntityPos pos, int floor, VortexForm form, long id, double massFactor, bool protectClaims, float dt)
    {
        double height = (pos.Y-floor)/form.Height;
        double t=Math.Clamp(height,0,1), bow=4*t*(1-t);
        double dx = pos.X-X-form.BendX*bow-form.LeanX*t*t, dz = pos.Z-Z-form.BendZ*bow-form.LeanZ*t*t;
        double distance=Math.Sqrt(dx*dx+dz*dz);
        double radius=WindRadius*form.Expansion*(1-.38*form.Pinch*Math.Exp(-40*(t-.46)*(t-.46)));
        if (pos.Dimension!=0 || distance>=radius || height is < -.20 or >= .99 ||
            pos.Y>=world.BlockAccessor.MapSizeY-2) return;
        var at = pos.AsBlockPos;
        if (pos.Y+.1 < world.BlockAccessor.GetRainMapHeightAt(at) ||
            protectClaims && world.Claims.Get(at) is {Length: >0}) return;

        double range=distance/radius, strength = 1-range;
        double phase=(id%347)*.53;
        double eddy=Math.Sin(form.Seconds*1.27+phase+t*8)*Math.Cos(form.Seconds*.49-phase);
        double tangent = (.13+.43*strength)*(1-.32*t)*massFactor*form.Spin;
        // Only part of a load is caught in an outward gust. Larger pieces decouple sooner.
        double release=Math.Max(0,Math.Sin(phase+form.Seconds*.63)-.38)*Math.Clamp((t-.18)*3,0,1);
        double radial = (.14-range)*.43 + .085*eddy + Math.Max(0,t-.54)*2.1 + release*(1.22-.50*massFactor);
        double ux = distance>.001 ? dx/distance : 1, uz = distance>.001 ? dz/distance : 0;
        double up = (.12+.36*strength+.055*eddy)*massFactor*(1-Math.Max(0,t-.65)*2.6)-.20*release;
        double blend = 1-Math.Exp(-8*Math.Clamp(dt,0,.25)*Math.Min(1,3*strength));
        var motion = pos.Motion;
        motion.X += ((radial*ux-tangent*uz)-motion.X)*blend;
        motion.Z += ((radial*uz+tangent*ux)-motion.Z)*blend;
        motion.Y += (up-motion.Y)*blend;
    }
}

internal readonly record struct VortexForm(double Height,double BendX,double BendZ,double LeanX,double LeanZ,
    double Expansion,double Pinch,double DustRadius,int Spin,double Seconds)
{
    public static VortexForm At(Tornado wind,int height,int seed,double heading,double seconds)
    {
        double a=seed%31, w=wind.WindRadius, dx=Math.Cos(heading), dz=Math.Sin(heading);
        double swell=Math.Max(0,Math.Sin(seconds*.19+a)*.67+Math.Sin(seconds*.37-a)*.33);
        double pinch=Math.Clamp((Math.Sin(seconds*.31+a)+.48*Math.Sin(seconds*.59-a)-.40)*1.45,0,1);
        double bend=w*(.30*Math.Sin(seconds*.13+a)+.20*Math.Sin(seconds*.29-a));
        double lean=Math.Min(height*.38,w*1.05)*(.78+.18*Math.Sin(seconds*.077+a));
        return new(height,bend*dz+w*.10*Math.Sin(seconds*.17),-bend*dx+w*.12*Math.Cos(seconds*.16),
            lean*dx,lean*dz,.93+.37*swell,pinch,.82+.31*swell+.075*Math.Sin(seconds*.61+a),
            (seed&1)==0 ? 1 : -1,seconds);
    }
}
