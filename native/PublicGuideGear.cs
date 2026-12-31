using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TorchBuild {
using Fields=Dictionary<string,object>;
using Stats=Dictionary<string,double>;

static partial class PublicGuideImport {
    // Exact translations of unconditional SS14 lines. Preserve both the damage type and its scope.
    static readonly Dictionary<string,string[]> RollTemplates=new Dictionary<string,string[]>{
        {"+# max life",new[]{"+# к максимальной жизни"}},
        {"+#% max life",new[]{"+#% к максимальной жизни"}},
        {"+# strength",new[]{"+# к силе"}},
        {"+# dexterity",new[]{"+# к проворству"}},
        {"+# intelligence",new[]{"+# к интеллекту"}},
        {"+# max energy shield",new[]{"+# к максимальному энергощиту"}},
        {"+#% max energy shield",new[]{"+#% к максимальному энергощиту"}},
        {"+# gear energy shield",new[]{"+# к энергощиту от предмета"}},
        {"+#% gear energy shield",new[]{"+#% к энергощиту от предмета","+#% к энергощиту предмета"}},
        {"+# gear armor",new[]{"+# к броне от предмета"}},
        {"+#% gear armor",new[]{"+#% к броне от предмета"}},
        {"+# gear evasion",new[]{"+# к уклонению от предмета"}},
        {"+#% gear evasion",new[]{"+#% к уклонению от предмета"}},
        {"+#% fire resistance",new[]{"+#% к сопротивлению огню"}},
        {"+#% cold resistance",new[]{"+#% к сопротивлению холоду"}},
        {"-#% cold resistance",new[]{"-#% к сопротивлению холоду","#% к сопротивлению холоду"}},
        {"+#% lightning resistance",new[]{"+#% к сопротивлению молнии"}},
        {"+#% erosion resistance",new[]{"+#% к сопротивлению эрозии"}},
        {"+#% elemental resistance",new[]{"+#% к сопротивлению стихиям","+#% к сопротивлению стихии"}},
        {"+#% damage",new[]{"+#% к урону"}},
        {"+#% physical damage",new[]{"+#% к физическому урону"}},
        {"+#% elemental damage",new[]{"+#% к стихийному урону"}},
        {"+#% cold damage",new[]{"+#% к урону холодом"}},
        {"+#% spell damage",new[]{"+#% к урону от заклинаний"}},
        {"+#% attack damage",new[]{"+#% к урону от атак","+#% к урону от атаки"}},
        {"+#% melee damage",new[]{"+#% к урону ближнего боя"}},
        {"+#% critical strike rating",new[]{"+#% к показателю крита"}},
        {"+#% critical strike damage",new[]{"+#% к урону от крита"}},
        {"+#% gear critical strike rating",new[]{"+#% к показателю крита для атак предметом"}},
        {"+#% gear physical damage",new[]{"+#% к физическому урону предмета"}},
        {"+#% gear attack speed",new[]{"+#% к скорости атаки предметом"}},
        {"+#% attack speed",new[]{"+#% к скорости атаки"}},
        {"+#% cast speed",new[]{"+#% к скорости заклинания"}},
        {"+#% attack and cast speed",new[]{"+#% к скорости атаки и заклинания"}},
        {"adds # - # physical damage to the gear",new[]{"добавляет # - # ед. физического урона к предмету"}},
        {"adds # - # cold damage to the gear",new[]{"добавляет # - # ед. урона холодом к предмету"}},
        {"adds # - # fire damage to the gear",new[]{"добавляет # - # ед. урона огнём к предмету"}},
        {"adds # - # physical damage to attacks and spells",new[]{"добавляет # - # ед. физического урона к атакам и заклинаниям"}},
        {"adds # - # cold damage to attacks and spells",new[]{"добавляет # - # ед. урона холодом к атакам и заклинаниям"}},
        {"adds # - # cold damage to spells",new[]{"добавляет # - # ед. урона холодом к заклинаниям"}}
    };
    static readonly HashSet<string> PartialUniqueStats=new HashSet<string>{
        "hp","hpPct","es","esPct","str","dex","int","fire","cold","light","decay","inc","incPhysical","incElemental","incCold","critInc","multi"
    };
    static readonly Regex GuideRollNumber=new Regex(@"#|\d+(?:\.\d+)?");
    static readonly Regex CatalogRollNumber=new Regex(@"\((-?\d+(?:\.\d+)?)–(-?\d+(?:\.\d+)?)\)|\d+(?:\.\d+)?");

    sealed class PublishedRoll {
        public string[] Templates;
        public double[] Values,Min,Max;
    }

    static PublishedRoll ReadPublishedRoll(Fields row,string description,bool concrete){
        var line=Str(row,description);
        if(string.IsNullOrWhiteSpace(line)||line.Length>160)return null;
        line=line.Trim().ToLowerInvariant();
        string[] templates;
        if(!RollTemplates.TryGetValue(GuideRollNumber.Replace(line,"#"),out templates))return null;
        var numbers=GuideRollNumber.Matches(line);
        var values=Rows(row,"rolledValues");
        if(values==null||values.Length!=numbers.Count)return null;
        var roll=new PublishedRoll{Templates=templates,Values=new double[values.Length],Min=new double[values.Length],Max=new double[values.Length]};
        for(int i=0;i<values.Length;i++){
            var entry=values[i] as Fields;
            var token=numbers[i];
            int after=token.Index+token.Length;
            bool percent=after<line.Length&&line[after]=='%';
            var sign=token.Index==1&&(line[0]=='+'||line[0]=='-')?line.Substring(0,1):null;
            double? value=RollNumber(entry,"value"),min=RollNumber(entry,"minValue"),max=RollNumber(entry,"maxValue");
            if(!value.HasValue||!min.HasValue||!max.HasValue||min>value||value>max||
                Str(entry,"sign")!=sign||Str(entry,"unit")!=(percent?"%":null)||
                (sign=="-"?max>0:min<0)||
                (concrete&&token.Value=="#"||token.Value!="#"&&Choice.Num(token.Value)!=Math.Abs(value.Value)))return null;
            roll.Values[i]=value.Value;roll.Min[i]=min.Value;roll.Max[i]=max.Value;
        }
        if(roll.Values.Length==2&&roll.Values[0]>roll.Values[1])return null;
        return roll;
    }

    internal static double? RollNumber(Fields row,string name){
        var raw=Get(row,name);
        if(!(raw is int||raw is long||raw is decimal||raw is double))return null;
        double number=Convert.ToDouble(raw,System.Globalization.CultureInfo.InvariantCulture);
        return Rules.Real(number)?(double?)number:null;
    }

    static Choice MatchRoll(PublishedRoll roll,string id,string line){
        if(!roll.Templates.Contains(CatalogRollNumber.Replace(line.ToLowerInvariant(),"#")))return null;
        var numbers=CatalogRollNumber.Matches(line);
        if(numbers.Count!=roll.Values.Length)return null;
        var values=new List<double>();
        for(int i=0;i<numbers.Count;i++){
            var token=numbers[i];
            bool variable=token.Groups[1].Success;
            double low=Choice.Num(variable?token.Groups[1].Value:token.Value);
            if(!variable&&token.Index>0&&line[token.Index-1]=='-')low=-low;
            double high=variable?Choice.Num(token.Groups[2].Value):low;
            if(roll.Min[i]!=low||roll.Max[i]!=high)return null;
            if(variable)values.Add(roll.Values[i]);
        }
        return new Choice{id=id,values=values.ToArray()};
    }

    static void ReadOrdinaryRolls(Catalog catalog,Item basis,Fields item,Gear gear,int? level,out int skipped){
        skipped=0;
        Affix[] pool;
        if(!catalog.pools.TryGetValue(basis.pool??"",out pool))pool=new Affix[0];
        var matched=new List<Tuple<Affix,Choice>>();
        foreach(string side in new[]{"prefixes","suffixes"}){
            var rows=Rows(item,side);
            if(rows==null){skipped++;continue;}
            if(rows.Length>3||!level.HasValue){skipped+=rows.Count(row=>row!=null);continue;}
            foreach(var entry in rows.Where(row=>row!=null)){
                var line=entry as Fields;
                var roll=ReadPublishedRoll(line,"modifierDescription",false);
                var tier=Str(line,"tier");
                if(roll==null||tier==null){skipped++;continue;}
                var choices=pool.Where(affix=>affix.pre==(side=="prefixes")&&affix.tier==tier&&affix.ilvl<=level.Value)
                    .Select(affix=>Tuple.Create(affix,MatchRoll(roll,affix.id,affix.desc)))
                    .Where(match=>match.Item2!=null).Take(2).ToArray();
                if(choices.Length==1)matched.Add(choices[0]);
                else skipped++;
            }
        }
        foreach(var family in matched.GroupBy(match=>match.Item1.family)){
            if(family.Count()==1)gear.picks.Add(family.First().Item2);
            else skipped+=family.Count();
        }
    }

    // Published Oathkeeper records in both the Rehan T1–T7 and Rosa Until T7 snapshots.
    static readonly Dictionary<string,string> OathkeeperRolls=new Dictionary<string,string>{
        {"5b495ac5-8f70-5630-af3c-d0dfb1d009cd","Добавляет (25–26) - (33–36) ед. урона огнём к предмету"},
        {"32d1df76-e938-508e-9dc6-d1b0c2fc65e9","+(11–13)% к скорости атаки предметом"}
    };

    internal static bool ValidCompendiumRolls(Gear item,int slot){
        return item.compendiumRolls==null||item.refId=="Heros_Longsword"&&GearCoverage.IsHand(slot)&&
            item.compendiumRolls.Length>0&&item.compendiumRolls.Length<=OathkeeperRolls.Count&&item.picks.Count==0&&
            item.compendiumRolls.All(choice=>choice!=null&&choice.id!=null&&choice.values!=null&&
                OathkeeperRolls.ContainsKey(choice.id)&&choice.Valid(OathkeeperRolls[choice.id]))&&
            item.compendiumRolls.Select(choice=>choice.id).Distinct().Count()==item.compendiumRolls.Length;
    }

    internal static IEnumerable<string> CompendiumRollLines(Gear item){
        if(item.compendiumRolls!=null)
            foreach(var roll in item.compendiumRolls)yield return roll.Apply(OathkeeperRolls[roll.id]);
    }

    static void ReadUniqueRolls(Item item,Fields source,Gear basis,out int imported,out int skipped){
        imported=0;skipped=0;
        var rows=Rows(source,"legendaryMods");
        if(rows==null||rows.Length>40||item==null){
            skipped=rows==null?1:Math.Max(1,rows.Length);
            return;
        }
        if(item.id=="Oathkeeper"){
            var exact=rows.OfType<Fields>().Where(row=>Str(row,"modId")!=null&&OathkeeperRolls.ContainsKey(Str(row,"modId")))
                .GroupBy(row=>Str(row,"modId")).Where(group=>group.Count()==1)
                .Select(group=>Tuple.Create(group.Key,group.First()))
                .Select(entry=>{
                    var roll=Str(entry.Item2,"variant")=="normal"?ReadPublishedRoll(entry.Item2,"description",true):null;
                    return roll==null?null:MatchRoll(roll,entry.Item1,OathkeeperRolls[entry.Item1]);
                }).Where(choice=>choice!=null).OrderBy(choice=>choice.id,StringComparer.Ordinal).ToArray();
            if(exact.Length>0)basis.compendiumRolls=exact;
            imported=exact.Length;
            skipped=Math.Max(rows.Length,item.lines.Length)-imported;
            return;
        }
        var matched=new List<Tuple<int,Choice>>();
        foreach(object entry in rows){
            var line=entry as Fields;
            var roll=Str(line,"variant")=="normal"?ReadPublishedRoll(line,"description",true):null;
            if(roll==null){skipped++;continue;}
            var choices=Enumerable.Range(0,item.lines.Length)
                .Select(index=>Tuple.Create(index,MatchRoll(roll,"",item.lines[index])))
                .Where(match=>match.Item2!=null).Take(2).ToArray();
            if(choices.Length==1)matched.Add(choices[0]);
            else skipped++;
        }
        var verified=new Dictionary<int,Choice>();
        foreach(var line in matched.GroupBy(match=>match.Item1)){
            if(line.Count()==1)verified.Add(line.Key,line.First().Item2);
            else skipped+=line.Count();
        }
        // ponytail: incomplete uniques can use existing global modifiers; local lines need a full verified item.
        foreach(var known in verified){
            var stats=new Stats();
            Rules.Effect(stats,known.Value.Apply(item.lines[known.Key]),"",1);
            if(stats.Count==0||stats.Keys.Any(key=>!PartialUniqueStats.Contains(key))){skipped++;continue;}
            foreach(var stat in stats)basis.mods[stat.Key]=basis.mods.V(stat.Key)+stat.Value;
            imported++;
        }
        skipped=Math.Max(skipped,item.lines.Length-imported);
    }
}
}
