namespace Cataclysm;

// Immutable while the native cloud thread reads a tile.
internal sealed class TornadoSky(DisasterView view,double day,double seconds)
{
    public readonly DisasterView View=view;
    public readonly Tornado Wind=Tornado.At(view,day);
    public readonly float Strength=Tornado.CloudStrength(view,day);
    readonly double phase=((view.Seed&1)==0 ? 1 : -1)*seconds*.045+view.Seed%31;

    public float CloudAt(double x,double z)
    {
        double scale=Wind.WindRadius*9;
        double dx=(x-Wind.X)/scale, dz=(z-Wind.Z)/scale;
        double r=Math.Sqrt(dx*dx+dz*dz);
        if (r>=1.15 || Strength<=0) return 0;
        double a=Math.Atan2(dz,dx)-phase+2.9*r;
        double u=r*Math.Cos(a), v=r*Math.Sin(a);
        double banks=.50+.24*Math.Sin(8*u-2.6*v)+.16*Math.Cos(4*u+9*v)+.10*Math.Sin(16*v-3*u+seconds*.12);
        double edge=Math.Clamp((1.02-r+.19*(banks-.5))*3.6,0,1);
        double inflowGap=.56*Math.Clamp(1-Math.Abs(v+.28-.31*u)*4.1,0,1)*Math.Clamp((u+.32)*2.5,0,1);
        return Strength*(float)(edge*Math.Clamp(.12+.86*banks+.12*(1-r)-inflowGap,0,.92));
    }

    public void AddWind(double x,double z,ref Vintagestory.API.MathTools.Vec3d wind)
    {
        double dx=x-Wind.X, dz=z-Wind.Z, r=Math.Sqrt(dx*dx+dz*dz), width=Wind.WindRadius;
        if (r>=width*3 || r<.01) return;
        double gust=Strength*(1-r/(width*3))*(1.9+.53*Math.Sin(seconds*1.1+r*.06));
        int spin=(View.Seed&1)==0 ? 1 : -1;
        wind.X+=gust*(-dz*spin-.37*dx)/r;
        wind.Z+=gust*( dx*spin-.37*dz)/r;
    }
}
