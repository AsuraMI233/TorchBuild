using System;
using System.Linq;

namespace TorchBuild {
enum SteamCoverage { Missing, Partial, Supported }

static class SteamReimport {
    internal static readonly string[] Sections={"Уровень","Навыки","Экипировка","Черты и воспоминания","Таланты","Питомцы"};

    static object Value(Build build,int section){
        switch(section){
            case 0:return build.level;
            case 1:return new{build.skills,coverage=PassiveCoverage.Ordered(build.passiveCoverage)};
            case 2:return new{build.gear,build.gearCoverage};
            case 3:return build.progress;
            case 4:return build.trees;
            default:return build.pacts;
        }
    }

    internal static string Hash(Build build,int section){
        var fields=Storage.Json.DeserializeObject(Storage.Json.Serialize(Value(build,section)));
        return DamageScenario.Hash(Storage.Json.Serialize(DamageScenario.Canonical(fields)));
    }

    internal static bool Matches(Build source,Build incoming){
        return source.hero==incoming.hero&&source.trait==incoming.trait&&BuildRules.Id(source)==BuildRules.Id(incoming);
    }

    internal static Build Merge(Build source,Build incoming,bool[] selected){
        if(!Matches(source,incoming))throw new ArgumentException("Для повторного импорта нужны одинаковые специализация и правила.");
        var copy=Storage.Clone(source);
        var update=Storage.Clone(incoming);
        if(copy.steamBaseline==null)copy.steamBaseline=new string[Sections.Length];
        for(int i=0;i<Sections.Length;i++){
            if(!selected[i]||incoming.steamBaseline[i]==null)continue;
            switch(i){
                case 0:copy.level=update.level;break;
                case 1:copy.skills=update.skills;copy.passiveCoverage=update.passiveCoverage;break;
                case 2:copy.gear=update.gear;copy.gearCoverage=update.gearCoverage;break;
                case 3:copy.progress=update.progress;break;
                case 4:copy.trees=update.trees;break;
                case 5:copy.pacts=update.pacts;break;
            }
            copy.steamBaseline[i]=incoming.steamBaseline[i];
        }
        copy.id=Guid.NewGuid().ToString("N");
        copy.name=source.name.Substring(0,Math.Min(99,source.name.Length))+" · повторный импорт";
        return copy;
    }

    internal static string Describe(Build build,int section){
        switch(section){
            case 0:return "Уровень "+build.level;
            case 1:return string.Join(", ",build.skills.Where(skill=>skill!=null).Select(skill=>skill.name+" "+skill.level));
            case 2:return string.Join(", ",build.gear.Where(item=>item!=null).Select(item=>item.name));
            case 3:return build.progress.selected.Count+" черт, "+build.progress.memories.Count(item=>item!=null)+" воспоминаний";
            case 4:return string.Join(" / ",build.trees.Select(tree=>tree.Points()))+" очков";
            default:return build.pacts==null?"—":string.Join(", ",build.pacts.Where(pet=>pet!=null).Select(pet=>"#"+pet.id));
        }
    }
}
}
