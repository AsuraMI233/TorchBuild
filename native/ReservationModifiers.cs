using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
namespace TorchBuild {
partial class ReservationModifiers {
    public static IEnumerable<string> Lines(Build b,Catalog d){
        foreach(var g in b.gear.Where(x=>x!=null))foreach(var line in g.Lines(d))yield return line;
        foreach(var tree in b.trees.Where(t=>t.id>=0))
            for(int i=0;i<tree.ranks.Length;i++)for(int n=0;n<tree.ranks[i];n++)yield return d.trees[tree.id].nodes[i].desc;
        for(int slot=0;slot<4;slot++){
            var m=b.progress.memories[slot];
            if(m!=null)foreach(var c in m.rolls.Where(c=>c!=null))yield return c.Apply(d.traits.byId[c.id].desc);
            foreach(var node in b.progress.At(b.PathFor(d),slot).Where(n=>b.progress.Active(b.PathFor(d),n)))
                foreach(string line in node.rank[b.progress.EffectiveRank(b.PathFor(d),d.traits,slot)-1].Split('\n'))yield return line;
        }
    }
    public static double ForSkill(Build b,Catalog d,MechanicDef skill,List<string> warnings){
        double result=0;
        foreach(var raw in Lines(b,d))foreach(var line in raw.Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries)){
            if(!line.Contains("возмещению запечатанной маны")&&!line.Contains("компенсации запечатанной"))continue;
            var match=Regex.Match(line,@"^([+-]?\d+(?:\.\d+)?)% к (?:возмещению|компенсации) запечатанной маны(.*)$");
            if(!match.Success){warnings.Add("Условная компенсация не учтена — "+line);continue;}
            string scope=match.Groups[2].Value.Trim();
            string target=scope=="Бастиона энергий"?"Energy_Fortress":scope=="Живости"?"Nimbleness":scope=="Твёрдости"?"Steadfast":null;
            if(scope!=""&&target==null){warnings.Add("Область компенсации не распознана — "+line);continue;}
            if(scope==""||target==skill.id)result+=Choice.Num(match.Groups[1].Value);
        }
        return result;
    }
}
}
