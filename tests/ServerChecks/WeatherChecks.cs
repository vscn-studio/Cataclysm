using Cataclysm;
using ProtoBuf;

namespace CataclysmChecks;

public sealed partial class ServerChecks
{
    void CheckWeather(Column vent,int y,string pos)
    {
        var server=api.ModLoader.GetModSystem<CataclysmMod>()!.Server!;
        var normal=server.Instance(Id(Command("erupt normal"+pos)))!;
        var major=server.Instance(Id(Command("erupt major"+pos)))!;
        var n=server.View(normal); var v=server.View(major);
        var shape=EruptionProfile.At(v,v.Onset);
        Check(v.Pressure>n.Pressure && v.Tier>n.Tier && v.Seed!=n.Seed,"Severity and world-event seed reach the observer");
        using var wire=new MemoryStream();
        Serializer.Serialize(wire,new DisasterSnapshot{Events=[v],ServerDay=v.Onset});
        wire.Position=0;
        var packet=Serializer.Deserialize<DisasterSnapshot>(wire);
        var decoded=packet.Events.Single();
        Check(packet.ServerDay==v.Onset,"Client and flash marks use the same authoritative event clock");
        Check(decoded.Pressure==v.Pressure && decoded.Start==v.Start && decoded.AshRadius==v.AshRadius && decoded.Seed==v.Seed,"Release protobuf weather round trip");
        Check(shape.Height>165 && shape.Height>EruptionProfile.At(n,n.Onset).Height*1.45,"Major column is taller than the normal eruption");
        Check(EruptionProfile.SightRange(v.Radius)>448 && server.ViewRange(major)>=v.AshRadius && v.AshRadius>=2048,"Distant ridge and downwind settlements subscribed");
        Check(new VolcanicAir(v,v.Onset).At(vent.X,vent.Z).Sky>.7f,"Regional weather starts immediately on erupt major");
        v.Heading=0;
        double mid=(v.Onset+v.Recede)/2;
        var field=new VolcanicAir(v,mid);
        var down=field.At(vent.X+480,vent.Z);
        Check(field.CloudAt(vent.X,vent.Z)==0 && field.CloudAt(vent.X+480,vent.Z)>.7f,"Advected weather deck leaves room for the vertical vent column");
        Check(down.Fallout>.7f && field.At(vent.X-480,vent.Z)==default && field.At(vent.X+480,vent.Z+480)==default,"Downwind valley, upwind ridge and crosswind flank");
        Check(field.At(vent.X+v.AshRadius+10,vent.Z)==default && down.Union(down)==down,"Limited extent and overlapping events do not stack");
        var residual=new VolcanicAir(v,(v.Recede+v.End)/2).At(vent.X,vent.Z);
        Check(residual.Sky>0 && residual.Sky<field.At(vent.X,vent.Z).Sky && new VolcanicAir(v,v.End).At(vent.X,vent.Z)==default,"Waning ash and end cleanup");
        Check(EruptionProfile.VentHeat(v,vent,y,mid)>12 && EruptionProfile.VentHeat(v,vent.Offset(160,0),y,mid)==0,"Local thermal anomaly");
        foreach (int stage in Enumerable.Range(1,5))
        {
            var result=Command($"stage {major.Id} {stage}");
            Check(result.Contains("#"+major.Id) && (int)EruptionProfile.At(server.View(major),api.World.Calendar.TotalDays).Stage+1==stage,result);
        }
        Command($"stage {major.Id} 3");
        var effects=new DisasterEffects(api,new Landscape(api),new());
        effects.Begin([vent]);
        effects.Pulse(major,shape,api.World.Calendar.TotalDays); effects.Commit();
        Check(major.Marks.Any(m=>m.Kind==TraceKind.Lightning && m.Y>major.GroundY+90) && major.Marks.Any(m=>m.Kind==TraceKind.Burst),"Server locates the flash in the ash column and shock at the vent");
        long cursor=major.LastMarkSequence;
        Check(major.Marks.All(m=>m.Sequence>0) && major.Marks.Select(m=>m.Sequence).Distinct().Count()==major.Marks.Count,
            "Server assigns distinct mark sequences");
        Command($"stage {major.Id} 3");
        Check(major.Marks.Count==0 && major.LastMarkSequence==cursor,"Changing stages clears history and preserves the observer cursor");
        effects.Begin([vent]); effects.Pulse(major,shape,major.Onset); effects.Commit();
        wire.SetLength(0);
        Serializer.Serialize(wire,new DisasterSnapshot{Events=[server.View(major)],ServerDay=major.Onset,ServerTimeMs=api.World.ElapsedMilliseconds});
        wire.Position=0;
        var batch=Serializer.Deserialize<DisasterSnapshot>(wire);
        var marks=batch.Events.Single().Marks;
        var burst=marks.Single(m=>m.Kind==TraceKind.Burst);
        var lightning=marks.Single(m=>m.Kind==TraceKind.Lightning);
        Check(burst.Day==lightning.Day && burst.Sequence>cursor && lightning.IsNew(burst.Sequence,batch.ServerTimeMs,5000),
            "A later packet at the same calendar instant delivers the cloud flash after its vent pulse");
        Check(!lightning.IsNew(lightning.Sequence,batch.ServerTimeMs,5000) && !lightning.IsNew(cursor,batch.ServerTimeMs+5001,5000),
            "Repeated snapshots and expired pulses do not replay one-shots");
        var saveOptions=new System.Text.Json.JsonSerializerOptions { IncludeFields=true };
        var restored=System.Text.Json.JsonSerializer.Deserialize<Episode>(System.Text.Json.JsonSerializer.Serialize(major,saveOptions),saveOptions)!;
        Check(restored.LastMarkSequence==marks.Max(m=>m.Sequence) &&
            restored.Marks.Select(m=>m.Sequence).SequenceEqual(marks.Select(m=>m.Sequence)) &&
            restored.Marks.All(m=>m.EmittedAtMs==0 && !m.IsNew(0,1000,5000)),
            "A restart retains front positions and sequence but discards the old session's sound and flash times");
        var branches=EruptionFlashes.Branches(475,80);
        Check(branches.Length>15*6 && branches.SequenceEqual(EruptionFlashes.Branches(475,80)) && !branches.SequenceEqual(EruptionFlashes.Branches(476,80)),"Seeded, branched lightning geometry");
        Check(Command($"stage {major.Id} 7").Contains("1–5"),"Invalid field stage rejected");
        Command("stop "+major.Id); Command("stop "+normal.Id);
        Check(major.End<=api.World.Calendar.TotalDays && new VolcanicAir(server.View(major),major.End).At(vent.X,vent.Z)==default,"Stopping a cascade clears its atmospheric footprint");
    }
}
