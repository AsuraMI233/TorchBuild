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
        if(section==2){
            var equipment=(System.Collections.Generic.Dictionary<string,object>)fields;
            foreach(var gear in ((object[])equipment["gear"]).OfType<System.Collections.Generic.Dictionary<string,object>>())
                if(gear["compendiumRolls"]==null)gear.Remove("compendiumRolls");
        }
        return DamageScenario.Hash(Storage.Json.Serialize(DamageScenario.Canonical(fields)));
    }

    internal static bool Matches(Build source,Build incoming){
        return source.hero==incoming.hero&&source.trait==incoming.trait&&BuildRules.Id(source)==BuildRules.Id(incoming);
    }

    internal static Build Merge(Build source,Build incoming,bool[] selected,Catalog catalog){
        if(!Matches(source,incoming))throw new ArgumentException("Для повторного импорта нужны одинаковые специализация и правила.");
        var copy=Storage.Clone(source);
        var update=Storage.Clone(incoming);
        if(copy.steamBaseline==null)copy.steamBaseline=new string[Sections.Length];
        for(int i=0;i<Sections.Length;i++){
            if(!selected[i]||incoming.steamBaseline[i]==null)continue;
            switch(i){
                case 0:copy.level=update.level;break;
                case 1:copy.skills=update.skills;copy.passiveCoverage=update.passiveCoverage;copy.compendiumSupports=update.compendiumSupports;break;
                case 2:copy.gear=update.gear;copy.gearCoverage=update.gearCoverage;break;
                case 3:copy.progress=update.progress;break;
                case 4:copy.trees=update.trees;break;
                case 5:copy.pacts=update.pacts;break;
            }
            copy.steamBaseline[i]=incoming.steamBaseline[i];
        }
        copy.id=Guid.NewGuid().ToString("N");
        copy.name=source.name.Substring(0,Math.Min(99,source.name.Length))+" · повторный импорт";
        return copy.Check(catalog)?BuildMigration.RestoreSteamProfile(copy,catalog,copy.version):null;
    }

    internal static string[] Slots(int section){
        switch(section){
            case 1:return Enumerable.Range(0,9).Select(slot=>slot<5?"Активный слот "+(slot+1):"Пассивный слот "+(slot-4)).ToArray();
            case 2:return Rules.Slots;
            case 3:return new[]{"Черты","Дополнительное воспоминание","Воспоминание 1","Воспоминание 2","Воспоминание 3"};
            case 4:return Enumerable.Range(1,4).Select(slot=>"Панель "+slot).ToArray();
            case 5:return Enumerable.Range(1,6).Select(slot=>(slot<=3?"Боевой":"Трофейный")+" слот "+slot).ToArray();
            default:return new[]{"Уровень"};
        }
    }

    internal static string[] Describe(Build build,int section,Catalog catalog){
        switch(section){
            case 0:return new[]{build.level.ToString()};
            case 1:return build.skills.Select(skill=>skill==null?null:skill.name+" · ур. "+skill.level+
                string.Concat(skill.links.Select((link,index)=>link==null?"":"\nПоддержка "+(index+1)+" · "+
                    catalog.mechanics.Find(link.id).name+(link.level.HasValue?" · ур. "+link.level:" · уровень неизвестен")))).ToArray();
            case 2:return build.gear.Select(gear=>gear==null?null:string.Join("\n",new[]{gear.name+" · ур. предмета "+gear.ilvl}
                .Concat(gear.Lines(catalog)).Concat(gear.mods.OrderBy(mod=>mod.Key).Select(mod=>Rules.Names[mod.Key]+" "+Choice.Str(mod.Value))))).ToArray();
            case 3:
                var path=build.PathFor(catalog);
                var traits=build.progress.selected.Count==0?null:string.Join(", ",build.progress.selected.Select(id=>path.Find(id).name));
                return new[]{traits}.Concat(build.progress.memories.Select(memory=>memory==null?null:
                    string.Join("\n",new[]{HeroMemory.Grades[memory.grade]+" · ур. "+memory.ilvl+" · ранг "+memory.Rank(catalog.traits)}
                    .Concat(memory.rolls.Where(roll=>roll!=null).Select(roll=>roll.Apply(catalog.traits.byId[roll.id].desc)))))).ToArray();
            case 4:return build.trees.Select(tree=>{
                if(tree.id<0)return null;
                var branch=catalog.trees[tree.id];
                return string.Join("\n",new[]{branch.name+" · "+tree.Points()+" очков"}
                    .Concat(tree.major.Where(major=>major!=""))
                    .Concat(branch.nodes.Select((node,index)=>tree.ranks[index]==0?null:node.desc+" ×"+tree.ranks[index])
                        .Where(node=>node!=null)));
            }).ToArray();
            default:return (build.pacts??new PactSelection[Pactspirits.SlotCount]).Select((pet,slot)=>pet==null?null:
                catalog.pactspirits.Find(pet.id).name+" · "+Pactspirits.RankLabel(pet)+(slot>=3?" · трофейный":
                    pet.allocationUnknown?" · боевые очки неизвестны":" · боевые очки "+pet.allocated)).ToArray();
        }
    }
}
}
