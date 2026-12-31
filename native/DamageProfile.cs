using System;
using System.Linq;

namespace TorchBuild {
enum DamageType { Physical, Lightning, Cold, Fire, Erosion, Untyped }

class DamageRange {
    public double min,max;
}
class DamageConversion {
    public int from,to;
    public double percent;
}
class DamageModifier {
    public string name="";
    public bool more;
    public int group, types;
    public int condition=1; // 1 active, 0 inactive, -1 unresolved.
    public double percent;

    internal static DamageModifier External(){
        return new DamageModifier{name="Внешний обычный бонус · укажите источник",condition=-1};
    }
}
class DamageProfile {
    public DamageSs14 ss14;
    public bool weapon=true, buildBonuses=true, weaponCrit=true;
    public bool autoCritMultiplier;
    public double factor=100, rate=1, crit, critMultiplier=150, speed, speedMore;
    public DamageRange[] damage={new DamageRange(),new DamageRange(),new DamageRange(),new DamageRange(),new DamageRange()};
    public double?[] resistance=new double?[5];
    public double[] penetration=new double[5];
    public DamageConversion[] conversions=new DamageConversion[0];
    public DamageModifier[] modifiers=new DamageModifier[0];

    internal static bool Between(double n,double min,double max){return n>=min&&n<=max;}
    public bool Valid(){
        if(ss14!=null&&!ss14.Valid())return false;
        if(!Between(factor,0,100000)||!Between(rate,0,1000)||!Between(crit,0,100)||
            !Between(critMultiplier,100,10000)||!Between(speed,-100,10000)||!Between(speedMore,-100,10000))return false;
        if(damage==null||damage.Length!=5||damage.Any(x=>x==null||!Between(x.min,0,1e12)||!Between(x.max,x.min,1e12)))return false;
        if(resistance==null||resistance.Length!=5||resistance.Any(x=>x.HasValue&&!Between(x.Value,-400,100))||
            penetration==null||penetration.Length!=5||penetration.Any(x=>!Between(x,0,400))||penetration[0]!=0)return false;
        if(conversions==null||conversions.Length>10||conversions.Any(x=>x==null||x.from<0||x.from>=x.to||
            x.to>4||!Between(x.percent,0,100))||conversions.GroupBy(x=>5*x.from+x.to).Any(g=>g.Count()>1))return false;
        return modifiers!=null&&modifiers.Length<=32&&modifiers.All(x=>x!=null&&Rules.Text(x.name,100)&&
            x.group>=0&&x.group<=1000&&x.types>=0&&x.types<=31&&x.condition>=-1&&x.condition<=1&&Between(x.percent,-10000,10000));
    }
}
class DamageSs14 {
    public int skillId;
    public int? projectileBonus, unfired, frostbite, hits, directHits, extraPierces, resonanceTier;
    public int? shadowHits, shadowBladeHits1, shadowBladeHits2;
    public bool? shadowSimultaneous;
    public double? hitWeight, directWeight, resonanceChance;
    public int? iceExtraHits, moonSecondaryHits, beamChannelStacks;
    public double? iceExtraWeight, beamExplosionsPerSecond, beamExplosionsPerAction, moonSecondaryWeight;
    public bool? beamExplosionOverlap;
    public DamageRange[] added=Enumerable.Range(0,5).Select(i=>new DamageRange()).ToArray();

    public bool Valid(){
        return DamageSkills.Supported(skillId)&&
            (!iceExtraHits.HasValue||DamageProfile.Between(iceExtraHits.Value,0,1000))&&
            (!moonSecondaryHits.HasValue||DamageProfile.Between(moonSecondaryHits.Value,0,7))&&
            (!beamChannelStacks.HasValue||(beamChannelStacks==3||beamChannelStacks==5)&&
                !beamExplosionsPerSecond.HasValue&&!beamExplosionsPerAction.HasValue)&&
            !(beamExplosionsPerSecond.HasValue&&beamExplosionsPerAction.HasValue)&&
            new[]{beamExplosionsPerSecond,beamExplosionsPerAction}
                .All(value=>!value.HasValue||DamageProfile.Between(value.Value,0,1000))&&
            new[]{projectileBonus,unfired,frostbite,hits,directHits,extraPierces}
                .All(value=>!value.HasValue||DamageProfile.Between(value.Value,0,1000))&&
            new[]{hitWeight,directWeight,resonanceChance,iceExtraWeight,moonSecondaryWeight}.All(value=>!value.HasValue||DamageProfile.Between(value.Value,0,100))&&
            (!shadowHits.HasValue||DamageProfile.Between(shadowHits.Value,0,2))&&
            new[]{shadowBladeHits1,shadowBladeHits2}
                .All(value=>!value.HasValue||DamageProfile.Between(value.Value,0,3))&&
            (!resonanceTier.HasValue||DamageProfile.Between(resonanceTier.Value,0,2))&&
            added!=null&&added.Length==5&&added.All(x=>x!=null&&DamageProfile.Between(x.min,0,1e12)&&DamageProfile.Between(x.max,x.min,1e12));
    }

    internal int BladeLimit{get{return frostbite>=60?3:2;}}
}
}
