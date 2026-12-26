using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
#pragma warning disable 0649
class HeroNode {
    public string id,name,parent;
    public int req;
    public string[] rank;
}
class HeroPath {
    public HeroNode[] nodes;
    public string source;
    public int Limit {get{return source=="Creative_Genius"?2:1;}}
    // Pin's Whimsy and Ingenuity lines are separate sets in TLIDB (82001x–3x and 82004x–6x).
    public int Group(HeroNode n){return Limit==2&&int.Parse(n.id)>=820041?1:0;}
    public HeroNode Find(string id){return nodes.FirstOrDefault(x=>x.id==id);}
}
class MemoryMod {
    public string id,desc;
    public int type,kind,tier,ilvl,opens,cap;
    public string Family {get{return id.Substring(0,id.Length-2);}}
}
class HeroData {
    public Dictionary<string,HeroPath> paths;
    public string[] types;
    public MemoryMod[] mods;
    public Dictionary<string,MemoryMod> byId;
    public static HeroData Load(){
        using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("hero.gz"))
        using(var stream=new GZipStream(file,CompressionMode.Decompress))
        using(var reader=new StreamReader(stream)){
            var data=Storage.Json.Deserialize<HeroData>(reader.ReadToEnd());
            data.byId=data.mods.ToDictionary(m=>m.id);
            return data;
        }
    }
}
#pragma warning restore 0649

// One base stat, two fixed, two random, and the optional revival that opens a base slot.
class HeroMemory {
    public int type,rank=1,ilvl=86,grade=3;
    public Choice[] rolls=new Choice[6];
    public static readonly int[] Kinds={0,1,1,2,2,3};
    public static readonly string[] Grades={"Обычная","Магическая","Редкая","Совершенная","Величайшая"};
    public int Rank(HeroData data){
        return rank+rolls.Skip(1).Take(2).Where(c=>c!=null)
            .Count(c=>data.byId[c.id].desc=="+2 к уровню характеристик героя")*2;
    }
    public bool Fits(int pos,MemoryMod mod,HeroData data){
        if(mod.kind!=Kinds[pos]||mod.type!=0&&mod.type!=type||mod.ilvl>ilvl)return false;
        return !rolls.Where((c,i)=>i!=pos&&c!=null).Any(c=>data.byId[c.id].Family==mod.Family);
    }
    public bool Valid(HeroData data,int max){
        if(type<1||type>3||grade<0||grade>=Grades.Length||ilvl<1||ilvl>100||rank<1||
           rolls==null||rolls.Length!=6||rolls[0]==null)return false;
        foreach(var c in rolls.Where(x=>x!=null)){
            if(c.id==null||!data.byId.ContainsKey(c.id)||c.values==null||
                !c.Valid(data.byId[c.id].desc)||c.values.Any(v=>v!=Math.Truncate(v)))return false;
        }
        for(int i=0;i<rolls.Length;i++)
            if(rolls[i]!=null&&!Fits(i,data.byId[rolls[i].id],data))return false;
        return rank<=max&&Rank(data)<=max;
    }
}

class HeroPlan {
    static readonly Dictionary<string,Dictionary<string,double[]>> TraitEffects=
        new Dictionary<string,Dictionary<string,double[]>>{
            {"1120021",new Dictionary<string,double[]>{{"decay",new double[]{10,15,20,25,30}}}},
            {"920011",new Dictionary<string,double[]>{{"fire",new double[]{10}},{"cold",new double[]{10}}}},
            {"320031",new Dictionary<string,double[]>{{"moreHp",new double[]{-15,-10,-5,0,5}}}}
        };
    public static bool HasNumericEffect(string id){return TraitEffects.ContainsKey(id);}
    public static readonly int[] Levels={1,45,60,75};
    public List<string> selected=new List<string>();
    public HeroMemory[] memories=new HeroMemory[4];

    public Choice Opener(){
        return memories.Skip(1).Where(m=>m!=null).Select(m=>m.rolls[5]).FirstOrDefault(c=>c!=null);
    }
    public MemoryMod Special(HeroData data){
        var c=Opener();return c==null?null:data.byId[c.id];
    }
    public double Scale(){
        var c=Opener();return c==null?1:1+(c.values.Length==0?-60:c.values[0])/100;
    }
    public static int MaxRank(HeroPath path,int slot){
        return Math.Min(5,path.nodes.Where(n=>n.req==Levels[slot]).Min(n=>n.rank.Length));
    }
    public int EffectiveRank(HeroPath path,HeroData data,int slot){
        int rank=memories[slot]==null?1:memories[slot].Rank(data);
        if(slot>0&&path.Limit==2&&memories[0]!=null&&Special(data).cap==4&&memories[0].Rank(data)==5)rank++;
        return rank;
    }
    public IEnumerable<HeroNode> At(HeroPath path,int slot){
        return path.nodes.Where(n=>n.req==Levels[slot]&&(slot==0||selected.Contains(n.id)));
    }
    public bool ParentChosen(HeroPath path,HeroNode n){
        return n.parent==null||n.parent==path.nodes[0].id||selected.Contains(n.parent);
    }
    public bool Active(HeroPath path,HeroNode n){
        if(n.req==1)return true;
        return selected.Contains(n.id)&&memories[Array.IndexOf(Levels,n.req)]!=null&&
            (n.parent==null||Active(path,path.Find(n.parent)));
    }
    public void Toggle(Build b,Catalog d,HeroNode n){
        var path=b.PathFor(d);
        if(n.req==1||n.req>b.level||path.Find(n.id)!=n||!ParentChosen(path,n))return;
        if(!selected.Remove(n.id)){
            var old=At(path,Array.IndexOf(Levels,n.req)).FirstOrDefault(x=>path.Group(x)==path.Group(n));
            if(old!=null)selected.Remove(old.id);
            selected.Add(n.id);
        }
        Trim(b,d);
    }
    public void Trim(Build b,Catalog d){
        var path=b.PathFor(d);
        for(int i=1;i<4;i++){
            int req=Levels[i];
            if(b.level<req)memories[i]=null;
            foreach(var n in path.nodes.Where(x=>x.req==req))
                if(req>b.level||!ParentChosen(path,n))selected.Remove(n.id);
        }
        var special=Special(d.traits);
        var extra=memories[0];
        if(extra!=null&&(special==null||special.opens!=extra.type||special.cap<extra.grade))memories[0]=null;
    }
    public bool Valid(Build b,Catalog d){
        var path=b.PathFor(d);
        if(selected==null||selected.Count>3*path.Limit||selected.Distinct().Count()!=selected.Count||
           memories==null||memories.Length!=4)return false;
        foreach(string id in selected){
            var n=path.Find(id);
            if(n==null||n.req==1||n.req>b.level||!ParentChosen(path,n))return false;
        }
        for(int i=1;i<4;i++){
            if(At(path,i).GroupBy(path.Group).Any(g=>g.Count()>1))return false;
            var m=memories[i];
            if(m!=null&&(b.level<Levels[i]||m.type!=i||!m.Valid(d.traits,MaxRank(path,i))))return false;
        }
        if(memories.Skip(1).Count(m=>m!=null&&m.rolls[5]!=null)>1)return false;
        var extra=memories[0];
        if(extra==null)return true;
        var special=Special(d.traits);
        return special!=null&&extra.type==special.opens&&extra.grade<=special.cap&&
            extra.Valid(d.traits,MaxRank(path,0))&&extra.rolls[5]==null;
    }

    // Only stat lines supported by the planner. Never parse prose or conditional triggers as buffs.
    public static Stats ModStats(MemoryMod mod,Choice c,string tags){
        var s=new Stats();
        if(mod.kind==3)return s;
        var line=c.Apply(mod.desc);
        if(tags.Contains("Атака"))line=line.Replace("к урону от крита атаки","к урону от крита");
        if(tags.Contains("Заклинание"))line=line.Replace("к урону от крита заклинания","к урону от крита");
        Rules.Effect(s,line,tags,1);
        return s;
    }
    public Stats Bonuses(Build b,Catalog d,string tags){
        var stats=new Stats();
        var path=b.PathFor(d);
        for(int slot=0;slot<4;slot++){
            var m=memories[slot];
            foreach(var c in m==null?new Choice[0]:m.rolls.Where(x=>x!=null)){
                var mod=d.traits.byId[c.id];
                double factor=slot==0&&(mod.kind==0||mod.kind==2)?Scale():1;
                foreach(var pair in ModStats(mod,c,tags))
                    stats[pair.Key]=stats.V(pair.Key)+pair.Value*factor;
            }
            int rank=EffectiveRank(path,d.traits,slot);
            foreach(var n in At(path,slot).Where(n=>Active(path,n)&&HasNumericEffect(n.id))){
                foreach(var effect in TraitEffects[n.id]){
                    var values=effect.Value;
                    stats[effect.Key]=stats.V(effect.Key)+values[Math.Min(rank,values.Length)-1];
                }
            }
        }
        return stats;
    }
}
}
