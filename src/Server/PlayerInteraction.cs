using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Cataclysm;

public sealed partial class DisasterServer
{
    static string DirectionKey(double dx,double dz)=>"dir-"+(((int)Math.Round(Math.Atan2(dx,-dz)*8/Math.Tau)+8)%8);
    internal int AshRange(Episode e)=>e.AshRadius>0 ? e.AshRadius : e.Kind==Hazard.Eruption
        ? Math.Max(e.Radius,config.MajorAshRadius/(e.Severity()>=4 ? 1 : 4)) : e.Radius;
    internal DisasterView View(Episode e)=>new(){Id=e.Id,Kind=(int)e.Kind,Y=e.TornadoGroundY ?? e.GroundY,SourceX=e.Origin.X,SourceZ=e.Origin.Z,
        Radius=e.Radius,Heading=e.Heading,Start=e.Start,Onset=e.Onset,Recede=e.Recede,End=e.End,Pressure=e.EruptionPressure,
        Seed=e.Seed,Tier=e.Severity(),AshRadius=AshRange(e),Marks=e.Marks,Bombs=e.Bombs,BombSizes=e.BombSizes};
    internal int ViewRange(Episode e)=>e.Kind==Hazard.ViolentTornado ? Tornado.SightRange+Math.Min(1024,e.Radius) : Math.Max(e.Radius+180,e.Kind==Hazard.Eruption
        ? Math.Max(EruptionProfile.SightRange(e.Radius),AshRange(e)+180) : 0);
    void Sync(IServerPlayer p)
    {
        if (!ready || p.Entity==null) return;
        var packet=new DisasterSnapshot{ProtectClaims=config.ProtectClaims,ServerDay=Day,ServerTimeMs=api.World.ElapsedMilliseconds};
        var c=Location(p);
        if (p.Entity.Pos.Dimension==0)
        foreach (var e in state.Events)
        {
            if (e.End<=Day || e.Origin.DistanceSq(c.X,c.Z)>Math.Pow(ViewRange(e),2)) continue;
            packet.Events.Add(View(e));
        }
        channel.SendPacket(packet,p);
    }
    void PlayerEntered(IServerPlayer player)
    {
        ClearLegacyExposure(player.Entity);
        Sync(player);
    }

    // Old saves can contain a fractional dose even when irritation never reached its threshold.
    static readonly string[] legacyExposureKeys=["cataclysm-last-inhaled","cataclysm-air-dose","cataclysm-inhaled-fraction","cataclysm-irritation"];
    internal static void ClearLegacyExposure(EntityPlayer player)
    {
        foreach (var key in legacyExposureKeys)
            if (player.WatchedAttributes.HasAttribute(key)) player.WatchedAttributes.RemoveAttribute(key);
        if (player.Stats.Any(stat=>stat.Key=="walkspeed" && stat.Value.ValuesByKey.ContainsKey("cataclysm-irritation")))
            player.Stats.Remove("walkspeed","cataclysm-irritation");
    }
}
