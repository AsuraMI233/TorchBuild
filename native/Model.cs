using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Web.Script.Serialization;

namespace TorchBuild {
using Stats = Dictionary<string,double>;
#pragma warning disable 0649
class SkillInfo { public string name,tags; }
class Node { public int x,y,max,parent; public string desc; }
class Branch { public string name; public string[] major; public Node[] nodes; }
class Item {
    public string id,name,pool,type,@base;
    public Dictionary<string,string[]> choices;
    public string[] lines;
    public int slot,req,art;
    public bool gold,two;
    public bool Fits(int pos) { return slot==pos || (pos==7&&slot==6) || (pos==9&&slot==4&&!two); }
}
class Affix { public string id,tier,desc,family,kind; public int ilvl; public bool pre; }
class Catalog {
    public string[][] heroes;
    public SkillInfo[] active,passive,support;
    public Branch[] trees;
    public Item[] bases,unique;
    public Dictionary<string,Affix[]> pools;
    public Dictionary<string,Item> items;
    public static Catalog Load(){
        using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("catalog.gz"))
        using(var stream=new GZipStream(file,CompressionMode.Decompress))
        using(var reader=new StreamReader(stream)){
            var c=Storage.Json.Deserialize<Catalog>(reader.ReadToEnd());
            c.items=c.bases.Concat(c.unique).ToDictionary(i=>i.id);
            return c;
        }
    }
}
#pragma warning restore 0649
class Choice {
    public string id;
    public double[] values = new double[0];
    public static readonly Regex Range=new Regex(@"\((-?\d+(?:\.\d+)?)–(-?\d+(?:\.\d+)?)\)");
    public static double Num(string s){return double.Parse(s,CultureInfo.InvariantCulture);}
    public static string Str(double v){return v.ToString("0.####",CultureInfo.InvariantCulture);}
    public static Choice Make(string key,string line){
        return new Choice{id=key,values=Range.Matches(line).Cast<Match>().Select(m=>Num(m.Groups[1].Value)).ToArray()};
    }
    public string Apply(string s){
        int n=0;
        return Range.Replace(s,m=>Str(values[n++]));
    }
    public bool Valid(string line){
        var matches=Range.Matches(line);
        if(matches.Count!=values.Length)return false;
        for(int i=0;i<values.Length;i++){
            double x=Num(matches[i].Groups[1].Value),y=Num(matches[i].Groups[2].Value);
            if(!Rules.Real(values[i])||values[i]<Math.Min(x,y)||values[i]>Math.Max(x,y))return false;
        }
        return true;
    }
}
class Gear {
    public string name,refId;
    public int art,ilvl=100;
    public Stats mods=new Stats();
    public List<Choice> picks=new List<Choice>();
    public Choice[] rolls=new Choice[0];
    public Item Source(Catalog d){return string.IsNullOrEmpty(refId)?null:d.items[refId];}
    public Item Basis(Catalog d){
        var src=Source(d);
        return src!=null&&src.gold ? d.items[src.@base] : src;
    }
    public static Gear From(Item x){
        return new Gear{name=x.name,refId=x.id,art=x.art,rolls=x.gold?x.lines.Select(s=>Choice.Make("",s)).ToArray():new Choice[0]};
    }
    public Affix Find(Catalog d,Choice c){return d.pools[Source(d).pool].First(a=>a.id==c.id);}
    public string RollText(Item x,int i){
        return string.IsNullOrEmpty(rolls[i].id)?x.lines[i]:rolls[i].id;
    }
    public IEnumerable<string> Lines(Catalog d){
        var x=Source(d);
        if(x==null)yield break;
        foreach(var s in Basis(d).lines)yield return s;
        if(x.gold)for(int j=0;j<x.lines.Length;j++)yield return rolls[j].Apply(RollText(x,j));
        foreach(var pick in picks)yield return pick.Apply(Find(d,pick).desc);
    }
    public bool IsValid(Catalog d,int pos){
        if(!Rules.Text(name,180)||!Rules.Mods(mods)||art<0||art>=16||ilvl<1||ilvl>100)return false;
        var item=Source(d);
        if(item==null)return picks.Count==0&&rolls.Length==0;
        if(!item.Fits(pos)||rolls.Length!=(item.gold?item.lines.Length:0))return false;
        for(int i=0;i<rolls.Length;i++){
            if(!string.IsNullOrEmpty(rolls[i].id)&&(item.choices==null||!item.choices.ContainsKey(item.lines[i])||
                !item.choices[item.lines[i]].Contains(rolls[i].id)))return false;
            if(!rolls[i].Valid(RollText(item,i)))return false;
        }
        if(item.gold)return picks.Count==0;
        var affixes=picks.Select(c=>Find(d,c)).ToList();
        return affixes.Count(a=>a.pre)<=3&&affixes.Count(a=>!a.pre)<=3&&
            affixes.Select(a=>a.family).Distinct().Count()==picks.Count&&
            picks.All(c=>Find(d,c).ilvl<=ilvl&&c.Valid(Find(d,c).desc));
    }
}
class Skill {
    public string name;
    public int level=1;
    public double factor=100;
    public Stats mods=new Stats();
    public string[] links=new string[0];
}
class Tree {
    public int id=-1;
    public int[] ranks=new int[0];
    public string[] major={"",""};
    public int Points(){return ranks.Sum();}
    public bool Valid(Catalog d){
        if(id==-1)return ranks.Length==0;
        var nodes=d.trees[id].nodes;
        if(nodes.Length!=ranks.Length||major.Length!=2)return false;
        for(int i=0;i<ranks.Length;i++){
            var n=nodes[i];
            if(ranks[i]==0)continue;
            if(ranks[i]<0||ranks[i]>n.max|| (n.parent>=0 && ranks[n.parent]!=nodes[n.parent].max))return false;
            if(ranks.Where((v,j)=>nodes[j].x<n.x).Sum()<3*n.x)return false;
        }
        return true;
    }
}
class Build {
    public int version=2,hero=-1,trait=0,level=1;
    public string name="Новый билд",id=Guid.NewGuid().ToString("N"),notes="";
    public Stats @base=new Stats{{"aps",1},{"multi",150}};
    public Gear[] gear=new Gear[10];
    public Skill[] skills=new Skill[8];
    public Tree[] trees={new Tree(),new Tree(),new Tree()};
    public string[] Hero(Catalog d){return d.heroes[hero];}
    public bool Check(Catalog d){
        if((version!=1&&version!=2)||!Rules.Text(name,120)||notes==null||notes.Length>100000||
            hero<0||hero>=d.heroes.Length||trait<0||trait+2>=Hero(d).Length||level<1||level>100||
            !Rules.Mods(@base)||gear.Length!=10||skills.Length!=8||trees.Length!=3)return false;
        for(int i=0;i<gear.Length;i++)if(gear[i]!=null&&!gear[i].IsValid(d,i))return false;
        if(gear[4]!=null&&gear[4].Source(d)!=null&&gear[4].Source(d).two&&gear[9]!=null)return false;
        for(int i=0;i<skills.Length;i++){
            var s=skills[i];
            if(s==null)continue;
            if(!(i<5?d.active:d.passive).Any(a=>a.name==s.name)||s.level<1||s.level>20||!Rules.Real(s.factor)||s.factor<0||
               !Rules.Mods(s.mods)||s.links.Length>5||s.links.Any(n=>!d.support.Any(a=>a.name==n)))return false;
        }
        for(int i=0;i<3;i++)if(!trees[i].Valid(d)||trees[i].id>=0&&((i==0)!=(trees[i].id<6)))return false;
        return true;
    }
}
class Library {
    public List<Build> builds=new List<Build>();
    public int current;
}
static class Storage {
    public static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=32000000,RecursionLimit=48};
    public static string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TorchBuild","Native");
    public static string FileName {get{return Path.Combine(Folder,"builds.json");}}
    public static T Clone<T>(T obj){return Json.Deserialize<T>(Json.Serialize(obj));}
    public static Library Open(Catalog d){
        if(!File.Exists(FileName))return new Library();
        var lib=Json.Deserialize<Library>(File.ReadAllText(FileName));
        if(lib==null||lib.builds==null||!lib.builds.All(x=>x.Check(d)))throw new InvalidDataException("Проверьте "+FileName);
        return lib;
    }
    public static void Save(Library lib){
        Directory.CreateDirectory(Folder);
        string tmp=FileName+".tmp";
        File.WriteAllText(tmp,Json.Serialize(lib));
        if(File.Exists(FileName))File.Replace(tmp,FileName,FileName+".bak");
        else File.Move(tmp,FileName);
    }
    public static Build Import(string path,Catalog d){
        if(new FileInfo(path).Length>2000000)throw new InvalidDataException();
        var b=Json.Deserialize<Build>(File.ReadAllText(path));
        if(b==null||!b.Check(d))throw new InvalidDataException();
        b.version=2;b.id=Guid.NewGuid().ToString("N");
        return b;
    }
}
static class Rules {
    internal static readonly string[] Slots={"Шлем","Доспех","Перчатки","Сапоги","Основная рука","Амулет","Кольцо I","Кольцо II","Пояс","Вторая рука"};
    internal static readonly int[] Whirl={113,117,121,125,129,134,138,142,147,151,155,160,165,169,174,179,184,189,194,199};
    public static bool Text(string s,int max){return !string.IsNullOrWhiteSpace(s)&&s.Length<=max;}
    public static bool Real(double n){return Math.Abs(n)<=1e9;}
    public static bool Mods(Stats s){return s!=null&&s.All(k=>Names.ContainsKey(k.Key)&&Real(k.Value));}
    internal static readonly Dictionary<string,string> Names=new Dictionary<string,string>{
        {"flat","Базовый урон"},{"aps","Ударов в сек."},{"inc","Урон, %"},{"speed","Скорость, %"},{"crit","Шанс крита, %"},{"multi","Крит. урон, %"},
        {"hp","Здоровье"},{"mana","Мана"},{"armor","Броня"},{"es","Энергощит"},{"evade","Уклонение"},
        {"fire","Огонь, %"},{"cold","Холод, %"},{"light","Молния, %"},{"decay","Эрозия, %"},
        {"str","Сила"},{"dex","Проворство"},{"int","Интеллект"},{"critRating","Рейтинг крита"},
        {"hpPct","Здоровье, %"},{"manaPct","Мана, %"},{"armorPct","Броня, %"},{"esPct","Энергощит, %"},{"evadePct","Уклонение, %"},
        {"hit","Средний удар"},{"rate","Частота ударов"},{"dps","Оценка DPS"}};
    static readonly Dictionary<string,string> Simple=new Dictionary<string,string>{
        {"к максимальной жизни","hp"},{"к максимальной мане","mana"},{"к максимальному энергощиту","es"},
        {"к броне от предмета","armor"},{"к броне","armor"},{"к энергощиту от предмета","es"},{"к уклонению от предмета","evade"},{"к уклонению","evade"},
        {"% к максимальной жизни","hpPct"},{"% к максимальной мане","manaPct"},{"% к энергощиту","esPct"},{"% к максимальному энергощиту","esPct"},
        {"% к броне","armorPct"},{"% к уклонению","evadePct"},{"% к урону","inc"},{"% к урону от крита","multi"},
        {"к силе","str"},{"к проворству","dex"},{"к интеллекту","int"},{"показателя крита","critRating"},{"к показателю крита","critRating"},
        {"% к сопротивлению огню","fire"},{"% к сопротивлению холоду","cold"},{"% к сопротивлению молнии","light"},{"% к сопротивлению эрозии","decay"}};
    public static double V(this Stats s,string k){return s.ContainsKey(k)?s[k]:0;}
    static void Increase(this Stats s,string k,double v){s[k]=s.V(k)+v;}
    static void Sum(this Stats s,Stats mods){foreach(var pair in mods)s.Increase(pair.Key,pair.Value);}
    public static void Effect(Stats s,string line,string tags,int n){
        foreach(var part in line.Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries)){
            var hit=Regex.Match(part,@"^(?:Добавляет )?(\d+(?:\.\d+)?) - (\d+(?:\.\d+)?) (.*)$");
            if(hit.Success){
                var what=hit.Groups[3].Value;
                if((what=="физического урона"||what.EndsWith("к предмету")||what.EndsWith("к атакам"))&&!tags.Contains("Заклинание")||
                   what.EndsWith("к заклинаниям")&&tags.Contains("Заклинание"))
                    s.Increase(what.Contains("физического")?"physical":"flat",(Choice.Num(hit.Groups[1].Value)+Choice.Num(hit.Groups[2].Value))/2*n);
                continue;
            }
            var m=Regex.Match(part,@"^([+-]?\d+(?:\.\d+)?)\s*(.+)$");
            if(!m.Success)continue;
            var val=Choice.Num(m.Groups[1].Value)*n;
            var tail=m.Groups[2].Value.Trim();
            if(Simple.ContainsKey(tail))s.Increase(Simple[tail],val);
            else if(tail=="% к сопротивлению стихиям"||tail=="% к сопротивлению стихии"){
                foreach(string k in new[]{"fire","cold","light"})s.Increase(k,val);
            }else if(tail=="% к физическому урону предмета")s.Increase("localPhys",val);
            else if(tail=="% к броне от предмета")s.Increase("localArmor",val);
            else if(tail=="% к уклонению от предмета")s.Increase("localEvade",val);
            else if(tail=="% к энергощиту от предмета")s.Increase("localES",val);
            else if(tail=="скорости атаки"&&!tags.Contains("Заклинание"))s.Increase("weaponRate",val);
            else if(tail=="% к скорости атаки предметом")s.Increase("localSpeed",val);
            else if(tail=="% к скорости атаки и заклинания"||tail=="% к скорости атаки"&&tags.Contains("Атака")||
                tail=="% к скорости заклинания"&&tags.Contains("Заклинание"))s.Increase("speed",val);
            else if((tail=="% к урону от атак"||tail=="% к урону от атаки")&&tags.Contains("Атака")||
                tail=="% к урону от заклинаний"&&tags.Contains("Заклинание")||
                tail=="% к урону Ближнего боя"&&tags.Contains("Ближний бой"))s.Increase("inc",val);
        }
    }
    public static Stats Totals(Build b,Catalog d){
        var s=new Stats(b.@base);
        var main=b.skills[0];
        var tags=main==null?"":d.active.First(a=>a.name==main.name).tags;
        for(int pos=0;pos<10;pos++){
            var item=b.gear[pos];
            if(item==null)continue;
            var local=new Stats();
            foreach(string line in item.Lines(d))Effect(local,line,tags,1);
            local.Increase("flat",local.V("physical")*Math.Max(0,1+local.V("localPhys")/100));
            local["armor"]=local.V("armor")*(1+local.V("localArmor")/100);
            local["es"]=local.V("es")*(1+local.V("localES")/100);
            local["evade"]=local.V("evade")*(1+local.V("localEvade")/100);
            if(pos==4&&local.V("weaponRate")>0)s["aps"]=local.V("weaponRate")*(1+local.V("localSpeed")/100);
            s.Sum(local);s.Sum(item.mods);
        }
        foreach(var skill in b.skills)if(skill!=null)s.Sum(skill.mods);
        foreach(var t in b.trees)for(int j=0;j<t.ranks.Length;j++)
            if(t.ranks[j]>0)Effect(s,d.trees[t.id].nodes[j].desc,tags,t.ranks[j]);
        foreach(string k in new[]{"hp","mana","es","armor","evade"})s[k]=Math.Max(0,s.V(k)*(1+s.V(k+"Pct")/100));
        s["crit"]=Math.Min(100,Math.Max(0,s.V("crit")));
        s["multi"]=Math.Max(100,s.V("multi"));
        s["rate"]=Math.Max(0,s.V("aps")*(1+s.V("speed")/100)*(main!=null&&main.name=="Водоворот"?2:1));
        s["hit"]=main==null?0:Math.Max(0,s.V("flat"))*Math.Max(0,1+s.V("inc")/100)*main.factor/100*(1+s["crit"]/100*(s["multi"]/100-1));
        s["dps"]=s["rate"]*s["hit"];
        return s;
    }
}
}

