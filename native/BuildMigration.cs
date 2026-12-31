using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
namespace TorchBuild {
static class BuildMigration {
    public static Build UpgradeBuild(object raw,Catalog d){
        Build ignored;
        return UpgradeBuild(raw,d,out ignored,false);
    }
    internal static Build UpgradeBuild(object raw,Catalog d,out Build repaired,bool offerRepair){
        repaired=null;
        var obj=raw as Dictionary<string,object>;
        if(obj==null)throw new InvalidDataException("Ожидался объект билда.");
        int version=obj.ContainsKey("version")?Convert.ToInt32(obj["version"]):1;
        if(version<1||version>6)throw new InvalidDataException("Неизвестная версия билда.");
        if(version<3){
            obj["baseMode"]="legacyManual";
            var skills=obj.ContainsKey("skills")?((IEnumerable)obj["skills"]).Cast<object>().ToList():new List<object>();
            if(skills.Count>8)throw new InvalidDataException("Неверное число навыков.");
            while(skills.Count<9)skills.Add(null);
            foreach(var value in skills){
                var skill=value as Dictionary<string,object>;
                if(skill==null)continue;
                var links=new object[5];
                var old=skill.ContainsKey("links")?((IEnumerable)skill["links"]).Cast<object>().ToArray():new object[0];
                if(old.Length>5)throw new InvalidDataException("Слишком много поддержек.");
                for(int i=0;i<old.Length;i++){
                    string name=old[i] as string;
                    var def=d.mechanics.Find(name);
                    if(def==null)throw new InvalidDataException("Неизвестная поддержка "+name);
                    links[i]=new Dictionary<string,object>{{"id",def.id},{"level",null}};
                }
                skill["links"]=links;
            }
            obj["skills"]=skills;
        }
        if(version<4&&!obj.ContainsKey("trees"))obj["trees"]=new[]{new Tree(),new Tree(),new Tree()};
        var build=Storage.Json.ConvertToType<Build>(obj);
        if(version<4&&build!=null){
            var old=build.trees;
            if(old==null||old.Length!=3||old.Any(t=>t==null||!t.ValidNodes(d))||
                old[0].id>=0&&!TalentPlan.IsBasic(old[0].id)||old.Skip(1).Any(t=>TalentPlan.IsBasic(t.id)))
                throw new InvalidDataException("Неверные панели талантов старого билда.");
            build.trees=old.Concat(new[]{new Tree()}).ToArray();
            build.talentBudget=TalentPlan.DefaultBudget;
            build.talentBudget=Math.Max(TalentPlan.DefaultBudget,TalentPlan.Spent(build));
            build.legacyTreeIds=TalentPlan.HasLegacySelection(build)?old.Select(t=>(int?)t.id).ToArray():new int?[0];
        }
        if(version<5&&build!=null)build.damage=null;
        if(version<6&&build!=null){build.survival=null;build.version=6;}
        if(build==null)throw new InvalidDataException("Неверная структура билда.");
        string talentIssue=TalentPlan.Issue(build,d);
        if(talentIssue!=null){
            if(offerRepair){
                var candidate=Storage.Clone(build);
                if(TalentPlan.ClearInvalidMajors(candidate,d)&&candidate.Check(d))repaired=RestoreSteamProfile(candidate,d,version);
            }
            throw new InvalidDataException(talentIssue);
        }
        if(!build.Check(d))throw new InvalidDataException("Неверная структура билда.");
        return RestoreSteamProfile(build,d,version);
    }
    internal static Build RestoreSteamProfile(Build build,Catalog d,int version){
        if(version==6&&!build.summaryExplicit&&BuildRules.CalculationIssue(build)==null&&
            build.baseMode=="automatic"&&build.damage==null&&SteamLogSnapshot.HasNotesMarker(build.notes)&&
            DamageSkills.Id(d,build.skills[0])==DamageSkills.FrostSpike)build.damage=DamageSkills.ImportedSpikeProfile(d,build);
        return build;
    }
}
}
