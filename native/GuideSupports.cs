using System;
using System.Linq;
using System.Collections.Generic;

namespace TorchBuild {
using Fields=Dictionary<string,object>;

sealed class GuideSupport {
    public int slot,position,id;
    public int? rank,tier;
    public double? roll;
}

static class GuideSupports {
    public const int FrequentQuake=7929, Malady=7931, Supercharge=7907, Immolate=7910;

    // SS14 TLIDB tiers ordered 0, 1, 2. Source keys are Compendium line IDs.
    sealed class Rule {
        public readonly int Id,Position;
        public readonly string Skill,Name,Type,Line;
        public readonly double[,] Ranges;
        public Rule(int id,int position,string skill,string name,string type,string line,double[,] ranges){
            Id=id;Position=position;Skill=skill;Name=name;Type=type;Line=line;Ranges=ranges;
        }
    }

    static readonly Dictionary<string,Rule> RulesByGuid=new Dictionary<string,Rule>{
        {"45d4c348-9b95-5c5b-9556-97c4bc34699e",new Rule(FrequentQuake,2,"Summon_Erosion_Magus","Frequent Quake",
            "magnificent_support","77103128",new double[,]{{-15,-8},{-25,-20},{-35,-30}})},
        {"4906f4c4-7b90-5d3e-9a29-42696dbb8ae6",new Rule(Malady,4,"Summon_Erosion_Magus","Malady",
            "noble_support","77103130",new double[,]{{24,30},{20,22},{17,19}})},
        {"802dc9de-ebeb-5321-974e-01e35155125b",new Rule(Supercharge,2,"Scorching_Beam","Supercharge",
            "magnificent_support",null,new double[,]{{6.8,7.6},{6,6.4},{5.2,5.6}})},
        {"98baf0db-4b57-5804-8ca5-fd50b4f2211e",new Rule(Immolate,4,"Scorching_Beam","Immolate",
            "noble_support",null,new double[,]{{10,16},{5,7},{1,3}})}
    };
    static readonly Dictionary<int,Rule> ById=RulesByGuid.Values.ToDictionary(rule=>rule.Id);

    internal static GuideSupport Read(Catalog catalog,Skill skill,int slot,int position,Fields data){
        Rule rule;
        var guid=PublicGuideImport.Str(data,"supportGuid");
        if(guid==null||!RulesByGuid.TryGetValue(guid,out rule)||position!=rule.Position||
            DamageScenario.SkillId(catalog,skill)!=rule.Skill||PublicGuideImport.Str(data,"type")!=rule.Type)return null;
        var tier=rule.Line==null?PublicGuideImport.Int(data,"tier"):
            PublicGuideImport.Int(PublicGuideImport.Child(data,"lineTiers"),rule.Line);
        var values=rule.Line==null?PublicGuideImport.Rows(data,"rollValues"):
            PublicGuideImport.Rows(PublicGuideImport.Child(data,"lineRolls"),rule.Line);
        double? roll=values!=null&&values.Length==1?PublicGuideImport.RollNumber(new Fields{{"value",values[0]}},"value"):null;
        if(!tier.HasValue||tier<0||tier>2||!roll.HasValue||!DamageProfile.Between(roll.Value,rule.Ranges[tier.Value,0],rule.Ranges[tier.Value,1])){
            tier=null;roll=null;
        }
        var rank=PublicGuideImport.Int(data,"rank");
        if(rank<1||rank>5)rank=null;
        return new GuideSupport{slot=slot,position=position,id=rule.Id,rank=rank,tier=tier,roll=roll};
    }

    internal static bool Valid(Build build,Catalog catalog){
        return build.compendiumSupports==null||build.compendiumSupports.Length<=10&&
            build.compendiumSupports.All(link=>ValidLink(link,build,catalog))&&
            build.compendiumSupports.Select(link=>link.slot*5+link.position).Distinct().Count()==build.compendiumSupports.Length;
    }
    static bool ValidLink(GuideSupport link,Build build,Catalog catalog){
        Rule rule;
        if(link==null||link.slot<0||link.slot>=build.skills.Length||!ById.TryGetValue(link.id,out rule)||
            link.position!=rule.Position||link.rank<1||link.rank>5)return false;
        var skill=build.skills[link.slot];
        if(DamageScenario.SkillId(catalog,skill)!=rule.Skill||skill.links[link.position]!=null)return false;
        return link.tier.HasValue==link.roll.HasValue&&(!link.tier.HasValue||link.tier>=0&&link.tier<=2&&
            DamageProfile.Between(link.roll.Value,rule.Ranges[link.tier.Value,0],rule.Ranges[link.tier.Value,1]));
    }
    internal static GuideSupport[] For(Build build,int slot){
        return build.compendiumSupports==null?new GuideSupport[0]:build.compendiumSupports.Where(link=>link.slot==slot).ToArray();
    }
    internal static void Remove(Build build,int slot,int? position=null){
        if(build.compendiumSupports==null)return;
        var keep=build.compendiumSupports.Where(link=>link.slot!=slot||position.HasValue&&link.position!=position).ToArray();
        build.compendiumSupports=keep.Length==0?null:keep;
    }

    internal static string Describe(GuideSupport link){
        return ById[link.id].Name+" · ранг "+(link.rank.HasValue?link.rank.Value.ToString():"не подтверждён")+
            (link.roll.HasValue?" · тир "+link.tier+" · ролл "+Choice.Str(link.roll.Value)+"%":" · ролл не подтверждён");
    }
}
}
