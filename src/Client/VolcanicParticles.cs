using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Cataclysm;

internal sealed class VolcanicParticles
{
    readonly ICoreClientAPI api;
    readonly AdvancedParticleProperties smoke,steam,spatter,flame,brushFlame,ash,ground,mud;
    readonly Random rng=new();
    int remaining;
    public VolcanicParticles(ICoreClientAPI api,Block fire,Block lava)
    {
        this.api=api;
        smoke=fire.ParticleProperties![2].Clone();
        smoke.TerrainCollision=false;
        smoke.WindAffectednes=.45f;
        smoke.LifeLength=NatFloat.createGauss(1.65f,.48f);
        smoke.OpacityEvolve=EvolvingNatFloat.create(EnumTransformFunction.QUADRATIC,-14);
        smoke.SizeEvolve=EvolvingNatFloat.create(EnumTransformFunction.LINEAR,6);
        steam=smoke.Clone();
        steam.HsvaColor[2]=NatFloat.createGauss(198,38);
        steam.HsvaColor[3]=NatFloat.createGauss(112,24);
        steam.OpacityEvolve=EvolvingNatFloat.create(EnumTransformFunction.QUADRATIC,-11);
        spatter=lava.ParticleProperties![0].Clone();
        spatter.SecondaryParticles=null;
        spatter.SizeEvolve=EvolvingNatFloat.create(EnumTransformFunction.LINEAR,-.8f);
        spatter.LifeLength=NatFloat.createGauss(1.0f,.25f);
        spatter.GravityEffect=NatFloat.createUniform(.60f,.08f);
        flame=fire.ParticleProperties[1].Clone();
        flame.LifeLength=NatFloat.createGauss(.28f,.05f);
        brushFlame=fire.ParticleProperties[1].Clone();
        brushFlame.LifeLength=NatFloat.createGauss(.57f,.10f);
        brushFlame.WindAffectednes=.3f;
        ground=smoke.Clone();
        ground.TerrainCollision=true;
        ground.SizeEvolve=EvolvingNatFloat.create(EnumTransformFunction.LINEAR,8);
        ground.LifeLength=NatFloat.createGauss(.85f,.22f);
        mud=ground.Clone();
        mud.HsvaColor=[NatFloat.createUniform(17,3),NatFloat.createUniform(96,16),NatFloat.createUniform(83,16),NatFloat.createUniform(200,16)];
        ash=smoke.Clone();
        ash.ParticleModel=EnumParticleModel.Cube;
        ash.HsvaColor[2]=NatFloat.createUniform(97,45);
        ash.HsvaColor[3]=NatFloat.createUniform(215,25);
        ash.SizeEvolve=EvolvingNatFloat.createIdentical(0);
        ash.DieOnRainHeightmap=true;
        ash.DieInLiquid=true;
        ash.WindAffectednes=.7f;
        ash.LifeLength=NatFloat.createUniform(1.15f,.3f);
    }
    public void Begin(bool low)=>remaining=low ? 44 : 144;
    // The native main-thread pool samples every property during SpawnParticles.
    void Puff(AdvancedParticleProperties p,double x,double y,double z,double vx,double vy,double vz,double size,int count=1)
    {
        count=Math.Min(count,remaining);
        if (count<=0) return;
        remaining-=count;
        p.Quantity.avg=count;
        p.Quantity.var=0;
        p.Size.avg=(float)size;
        p.Size.var=(float)(size*.24);
        p.baseVelocity.Set((float)vx,(float)vy,(float)vz);
        p.basePos.Set(x,y,z);
        p.WindAffectednesAtPos=1;
        api.World.SpawnParticles(p);
    }
    double Signed()=>rng.NextDouble()*2-1;
    public void Vent(DisasterView v,EruptionProfile s,double distance,bool low,int ticks)
    {
        if (s.Emission<.012 || distance>EruptionProfile.SightRange(v.Radius)) return;
        double x=v.SourceX+.5,y=v.Y+1.2,z=v.SourceZ+.5;
        if (s.Stage==EruptionStage.Unrest)
        {
            if (ticks%3==0) Vapor(x+Signed()*2,y,z+Signed()*2,1);
            return;
        }
        double cos=Math.Cos(v.Heading),sin=Math.Sin(v.Heading);
        bool venting=s.Stage==EruptionStage.Venting;
        int levels=low ? 3 : distance>180 ? 4 : 7;
        for (int i=0;i<levels;i++)
        {
            double t=(i+.12+.76*rng.NextDouble())/levels;
            double width=1+t*t*s.Breadth*.39;
            double angle=t*7+ticks*.10+v.Id+i*2.40;
            double bend=s.Height*.20*t*t, roll=width*(.28+.57*rng.NextDouble());
            var material=(venting && i%2==1 || (i+ticks)%13==0) ? steam : smoke;
            // The vanilla quad is half a block wide at scale one.
            double size=2+s.Height*(.025+.09*t)*(.8+.35*rng.NextDouble());
            Puff(material,x+cos*bend+Math.Cos(angle)*roll,y+t*s.Height,z+sin*bend+Math.Sin(angle)*roll,
                cos*(1+3*t),3+5*(1-t),sin*(1+3*t),size,low ? 1 : 2);
        }
        if (!venting)
        {
            int lobes=low ? 2 : 4;
            for (int i=0;i<lobes;i++)
            {
                double angle=(i+rng.NextDouble())*Math.Tau/lobes;
                double r=s.Breadth*Math.Sqrt(rng.NextDouble());
                double dx=Math.Cos(angle)*r,dz=Math.Sin(angle)*r;
                double down=s.Height*.20+s.Breadth*.45;
                Puff(smoke,x+cos*down+dx,y+s.Height*(.91+.06*Signed())-.10*r,z+sin*down+dz,
                    3*cos+dx*.055,.6+Signed()*.35,3*sin+dz*.055,4+s.Breadth*.23);
            }
        }
        if (distance>340 || s.Stage==EruptionStage.Waning) return;
        int jets=venting ? 1 : low ? 2 : 5;
        for (int j=0;j<jets;j++)
        {
            // Successive slices of a lava jet use the tangent of the same arc. A ridge
            // still sees the fountain when vanilla culls small particles at its source.
            double angle=v.Seed%61+j*2.40+.30*Math.Sin(ticks*.045+j);
            double surge=.74+.26*Math.Sin(ticks*.19+j*1.8);
            double height=(venting ? 3 : 10+40*s.Power)*s.Emission*surge;
            double reach=height*(.25+.09*j);
            int slices=venting || low ? 3 : 7;
            for (int k=0;k<slices;k++)
            {
                double t=(k+rng.NextDouble())/slices;
                double drift=t*reach, h=4*height*t*(1-t);
                Puff(spatter,x+Math.Cos(angle)*drift+Signed()*.8,y+.8+h,z+Math.Sin(angle)*drift+Signed()*.8,
                    Math.Cos(angle)*3,(1-2*t)*8,Math.Sin(angle)*3,(1.2+2.8*s.Emission)*(1-.42*t));
            }
        }
        Puff(flame,x+Signed(),y+.8,z+Signed(),0,2+s.Power*2,0,2.7+s.Power*3,3);
        if (ticks%4==0) Vapor(x+Signed()*3,y+.6,z+Signed()*3,venting ? 2 : 1);
    }
    public void BurningFuel(BlockPos fire,BlockPos fuel,bool low)
    {
        // Place flames on the face of the fuel even when the fire block floats above short grass.
        double x=fuel.X+.5+(fire.X-fuel.X)*.45, z=fuel.Z+.5+(fire.Z-fuel.Z)*.45;
        double y=fuel.Y+.38+Math.Max(0,fire.Y-fuel.Y)*.25;
        for (int i=0;i<(low ? 2 : 4);i++)
            Puff(brushFlame,x+Signed()*.4,y+rng.NextDouble()*.55,z+Signed()*.4,Signed()*.3,1.6+rng.NextDouble(),Signed()*.3,1.0+.6*rng.NextDouble());
        Puff(smoke,x,y+1,z,Signed()*.3,1.8,Signed()*.3,1.4);
    }
    public void Embers(Vec3d at,bool low)
    {
        for (int i=0;i<(low ? 2 : 5);i++)
            Puff(spatter,at.X+Signed()*.6,at.Y-.3,at.Z+Signed()*.6,Signed()*2,1.4+rng.NextDouble()*2,Signed()*2,.8);
        Puff(smoke,at.X,at.Y,at.Z,0,1.4,0,1.8,low ? 1 : 3);
    }
    public void Vapor(double x,double y,double z,double strength)
    {
        Puff(steam,x,y+.3,z,Signed()*.5,1.5+strength,Signed()*.5,2.5*strength,2);
    }
    public void Current(EffectMark m,DisasterView v,bool dirty)
    {
        double dx=m.X-v.SourceX,dz=m.Z-v.SourceZ,length=Math.Max(1,Math.Sqrt(dx*dx+dz*dz));
        var cloud=dirty ? mud : ground;
        for (int i=0;i<3;i++)
        {
            double spread=1+i;
            Puff(cloud,m.X+.5+Signed()*spread,m.Y+.3+i*(dirty ? .5 : 1.5),m.Z+.5+Signed()*spread,
                dx/length*2,1+i*.65,dz/length*2,(dirty ? 3 : 7)+i*4,2);
        }
        if (!dirty) Puff(spatter,m.X+.5,m.Y+.6,m.Z+.5,dx/length*2,2.2,dz/length*2,.9,2);
    }
    public void Burst(EffectMark m,bool low)
    {
        int n=low ? 8 : 16;
        for (int i=0;i<n;i++)
        {
            double a=Math.Tau*(i+.25*rng.NextDouble())/n;
            double dx=Math.Cos(a), dz=Math.Sin(a);
            Puff(ground,m.X+.5+dx*3,m.Y+.3,m.Z+.5+dz*3,dx*8,.9,dz*8,6,2);
        }
    }
    public void Fallout(VolcanicAir field,BlockPos eye,float density,bool low)
    {
        int samples=(int)Math.Ceiling((low ? 8 : 22)*density);
        for (int i=0;i<samples;i++)
        {
            double x=eye.X+Signed()*11,z=eye.Z+Signed()*11;
            double y=eye.Y+2+rng.NextDouble()*9;
            if (field.At(x,z).Fallout<.02f || api.World.BlockAccessor.GetRainMapHeightAt((int)x,(int)z)>=y) continue;
            Puff(ash,x,y,z,Math.Cos(field.View.Heading)*1.6,-1.4-rng.NextDouble(),Math.Sin(field.View.Heading)*1.6,.22+rng.NextDouble()*.27,2);
        }
    }
    public void Trail(Vec3d p,int size)=>Puff(spatter,p.X,p.Y+.2,p.Z,0,.2,0,1+size*.5,2);
    public void SurfaceAsh(EffectMark m)=>Puff(ash,m.X+.5,m.Y+.1,m.Z+.5,Signed(),-.15,Signed(),.7,5);
}
