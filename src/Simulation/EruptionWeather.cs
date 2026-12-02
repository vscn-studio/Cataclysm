namespace Cataclysm;

internal enum EruptionStage { Unrest, Venting, Blast, Sustained, Waning }

// Weather sampling, exposure checks and the cloud-tile renderer use the same wind coordinates.
internal readonly struct AshFootprint(Column source,int radius,double heading,double progress)
{
    public readonly double Cos=Math.Cos(heading), Sin=Math.Sin(heading);
    public readonly double Length=Math.Max(1,radius*(.10+.86*Math.Clamp(progress,0,1)));
    public readonly double BaseWidth=Math.Min(24,4+radius*.06);
    public double HalfWidth(double along)=>BaseWidth+.36*Math.Max(0,along);
    public double Density(double x,double z)
    {
        double dx=x-source.X, dz=z-source.Z;
        if (Math.Abs(dx)>radius || Math.Abs(dz)>radius || dx*dx+dz*dz>(double)radius*radius) return 0;
        double along=dx*Cos+dz*Sin, across=Math.Abs(dz*Cos-dx*Sin);
        double tail=Math.Clamp((along+BaseWidth)/BaseWidth,0,1);
        double front=Math.Clamp((Length-along)/Math.Max(2,Length*.18),0,1);
        return tail*front*Math.Clamp((1-across/HalfWidth(along))*2,0,1);
    }
}

internal readonly record struct EruptionProfile(EruptionStage Stage,double Power,double Height,double Breadth,double Emission,double Weather,double Progress)
{
    public const double VentingAt=.52, SustainedAt=.34;
    static double Fraction(double day,double from,double to)=>Math.Clamp((day-from)/Math.Max(.0000001,to-from),0,1);
    public static EruptionProfile At(DisasterView v,double day)
    {
        double p=Fraction(day,v.Onset,v.Recede), warning=Fraction(day,v.Start,v.Onset);
        double recovery=1-Fraction(day,v.Recede,v.End);
        double power=Math.Clamp(((v.Pressure>0 ? v.Pressure : v.Tier>=4 ? 1.9 : 1.15)-.65)/1.35,0,1);
        var stage=day<v.Onset ? (warning<VentingAt ? EruptionStage.Unrest : EruptionStage.Venting)
                 : day<v.Recede ? (p<SustainedAt ? EruptionStage.Blast : EruptionStage.Sustained) : EruptionStage.Waning;
        double emission=stage switch {
            EruptionStage.Unrest=>.055+.11*warning,
            EruptionStage.Venting=>.22+.30*Fraction(warning,VentingAt,1),
            EruptionStage.Blast=>.84+.16*Math.Sin(Math.PI*p/SustainedAt),
            EruptionStage.Sustained=>.80-.30*Fraction(p,SustainedAt,1),
            _=>.48*recovery*recovery
        };
        double weather=stage switch {
            EruptionStage.Unrest=>.08*warning, EruptionStage.Venting=>.16+.24*Fraction(warning,VentingAt,1),
            EruptionStage.Blast=>.84+.16*Fraction(p,0,.08), EruptionStage.Sustained=>1-.20*Fraction(p,SustainedAt,1),
            _=>.80*recovery
        };
        return new(stage,power,(54+152*power)*Math.Sqrt(emission),(16+72*power)*emission,
            emission,weather*(.64+.36*power),p);
    }
    public static int SightRange(int radius)=>(int)Math.Clamp(280+radius*1.5,320,1200);
    public static double VentHeat(DisasterView v,Column at,int y,double day)
    {
        if (day<v.Start || day>=v.End) return 0;
        var shape=At(v,day);
        double distance=Math.Sqrt(new Column(v.SourceX,v.SourceZ).DistanceSq(at.X,at.Z));
        return (5+19*shape.Power)*Math.Sqrt(shape.Emission)*Math.Max(0,1-distance/(18+32*shape.Power))*Math.Max(0,1-Math.Abs(y-v.Y)/48.0);
    }
}

internal readonly record struct AshExposure(float Sky,float Haze,float Fallout)
{
    public AshExposure Union(AshExposure other)=>new(Math.Max(Sky,other.Sky),Math.Max(Haze,other.Haze),Math.Max(Fallout,other.Fallout));
}

// Immutable snapshot, also read on the game's cloud meshing thread.
internal sealed class VolcanicAir
{
    public readonly DisasterView View;
    readonly AshFootprint footprint;
    readonly double intensity,coreRadius;
    public VolcanicAir(DisasterView v,double day)
    {
        View=v;
        var eruption=(Hazard)v.Kind==Hazard.Eruption;
        var shape=EruptionProfile.At(v,day);
        double progress=shape.Progress;
        double decay=day<v.Recede ? 1 : Math.Clamp((v.End-day)/Math.Max(.0000001,v.End-v.Recede),0,1);
        intensity=day>=v.End || day<v.Start ? 0 : eruption ? shape.Weather :
            day<v.Onset ? 0 : (.74+.22*progress)*decay;
        coreRadius=eruption ? v.Radius*(.40+.36*shape.Emission) : Math.Min(22,v.Radius*.25);
        footprint=new(new(v.SourceX,v.SourceZ),Math.Max(v.Radius,v.AshRadius),v.Heading,progress);
    }
    public float CloudAt(double x,double z)
    {
        // The rising column and umbrella render at the vent. The weather deck starts
        // farther along the wind and represents ash advected away from that column.
        double along=(x-View.SourceX)*footprint.Cos+(z-View.SourceZ)*footprint.Sin;
        double spread=Math.Clamp((along-32)/120,0,1);
        return (float)(intensity*footprint.Density(x,z)*spread);
    }
    public AshExposure At(double x,double z)
    {
        if (intensity<=0) return default;
        double dx=x-View.SourceX,dz=z-View.SourceZ;
        double local=0;
        if (Math.Abs(dx)<coreRadius && Math.Abs(dz)<coreRadius)
            local=Math.Max(0,1-Math.Sqrt(dx*dx+dz*dz)/coreRadius);
        double ash=footprint.Density(x,z);
        return new((float)(intensity*Math.Max(Math.Sqrt(local),ash)),
            (float)(intensity*Math.Max(local*.66,ash)),(float)(intensity*ash));
    }
}
