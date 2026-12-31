using System;
using System.Collections.Generic;
using System.Linq;

namespace TorchBuild {
sealed class GearCoverageIssue {
    public string part,affixId,reason;
    public bool weaponInput;
    public bool historicalProjectile;
}

static class GearCoverage {
    internal static bool Valid(GearCoverageIssue[][] coverage){
        return coverage==null||coverage.Length==Rules.Slots.Length&&coverage.All(slot=>slot==null||
            slot.Length<=65&&slot.All(issue=>issue!=null&&Rules.Text(issue.part,40)&&Rules.Text(issue.reason,300)&&
                (issue.affixId==null||issue.affixId.Length>=1&&issue.affixId.Length<=10&&
                    issue.affixId.All(c=>c>='0'&&c<='9')))&&slot.Count(issue=>issue.historicalProjectile)<=1&&
            slot.Count(issue=>!issue.historicalProjectile)<=64);
    }

    internal static bool IsHand(int slot){return slot==4||slot==9;}
    static bool UsesHand(int slot,bool weapon,bool secondHand){return weapon&&(slot==4||slot==9&&secondHand);}
    internal static bool DependsOnCachedUnique(Build build,bool bonuses,bool weapon,bool secondHand){
        return build.gear.Where((item,slot)=>bonuses||UsesHand(slot,weapon,secondHand))
            .Any(item=>item!=null&&item.cachedUnique!=null);
    }
    internal static void RecordProjectileRisk(Build build,int slot,string reason){
        if(build.gearCoverage==null)build.gearCoverage=new GearCoverageIssue[Rules.Slots.Length][];
        var existing=build.gearCoverage[slot]??new GearCoverageIssue[0];
        build.gearCoverage[slot]=existing.Where(issue=>!issue.historicalProjectile).Concat(new[]{
            new GearCoverageIssue{part="Базовый аффикс снарядов",historicalProjectile=true,reason=reason}
        }).ToArray();
    }
    internal static string ProjectileIssue(Build build,Skill skill,Catalog catalog){
        if(skill==null||build.gearCoverage==null)return null;
        var definition=catalog.mechanics.Find(skill.name);
        if(definition==null||!definition.tags.Contains("Снаряд")&&!definition.tags.Contains("Projectile"))return null;
        for(int i=0;i<build.gearCoverage.Length;i++){
            var issue=(build.gearCoverage[i]??new GearCoverageIssue[0]).FirstOrDefault(row=>row.historicalProjectile);
            if(issue!=null)return Describe(i,issue);
        }
        return null;
    }

    internal static string Describe(int slot,GearCoverageIssue issue){
        return Rules.Slots[slot]+" · "+issue.part+(issue.affixId==null?"":" "+issue.affixId)+" · "+issue.reason;
    }

    internal static IEnumerable<string> ForDefense(Build build){
        for(int i=0;i<build.gear.Length;i++){
            if(build.gearCoverage!=null&&build.gearCoverage[i]!=null)
                foreach(var gap in build.gearCoverage[i].Where(issue=>!issue.historicalProjectile))yield return Describe(i,gap);
            var item=build.gear[i];
            if(item!=null&&item.IsSteamReference())
                yield return Rules.Slots[i]+" · Защитные эффекты "+(item.cachedUnique==null?"справочного Steam-предмета":
                    "уникального предмета #"+item.cachedUnique.id)+" не подтверждены.";
        }
    }

    internal static IEnumerable<string> ForDamage(Build build,bool bonuses,bool weapon,bool secondHand){
        for(int i=0;i<build.gear.Length;i++){
            bool hand=UsesHand(i,weapon,secondHand);
            var issues=build.gearCoverage==null?null:build.gearCoverage[i];
            if(issues!=null)
                foreach(var issue in issues)
                    if(!issue.historicalProjectile&&(bonuses||weapon&&issue.weaponInput&&(!IsHand(i)||hand)))
                        yield return Describe(i,issue);
            if(build.gear[i]!=null&&build.gear[i].IsSteamReference()&&(bonuses||hand))
                yield return Rules.Slots[i]+" · "+build.gear[i].ReferenceNotice();
        }
    }
}
}
