using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Stats=System.Collections.Generic.Dictionary<string,double>;
namespace TorchBuild {
class SupportLink { public string id; public int? level; }
#pragma warning disable 0649
class MechanicDef {
    public string id,name,category,source,rule;
    public string[] tags,all,any,exclude,excludeIds;
    public bool known,damage,hit,needsDamage,needsHit,convert;
    public int slot=-1;
    public double? reserve,cost;
    public double[] compensation,more;
}
class HeroBaseProfile { public string id,heroName; public double? str,dex,intelligence; }
class Mechanics {
    public string season;
    public MechanicDef[] definitions;
    public HeroBaseProfile[] profiles;
    public static Mechanics Load(){
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("mechanics.json"))){
            var mechanics=Storage.Json.Deserialize<Mechanics>(reader.ReadToEnd());
            mechanics.definitions=mechanics.definitions.Concat(new[]{new MechanicDef{id=DamageCalculator.TrogMageId,
                name=DamageCalculator.TrogMageName,category="active",source="https://tlidb.com/en/Module_Trog_Mage",known=true,
                tags=new[]{"Spell","Summon","Physical"},all=new string[0],any=new string[0],exclude=new string[0],
                excludeIds=new string[0],compensation=new double[20],more=new double[20]}}).ToArray();
            return mechanics;
        }
    }
    public MechanicDef Find(string name){return definitions.FirstOrDefault(x=>x.name==name||x.id==name);}
    public bool CanSupport(Skill skill,string id,int slot,Build build,int skillSlot=-1){
        var s=Find(skill.name);var u=Find(id);
        if(s==null||u==null||!u.known||u.category!="support"||u.slot>=0&&u.slot!=slot)return false;
        if(u.id==DamageSkills.Resonance&&s.id!="Blazing_Bullet")return false;
        if(u.needsDamage&&!s.damage||u.needsHit&&!s.hit)return false;
        var tags=s.tags.Concat(new[]{s.category});
        // SS14 skill stones 7031/7130/7156/7204 have tag 6000140, permitted by support rule 10002160 (7416).
        if(u.id=="Extended_Duration"&&(s.id=="Bulls_Rage"||s.id=="Timid"||s.id=="Thirst_Dew"||s.id=="Nourishment_of_Life"))
            tags=tags.Concat(new[]{"Duration"});
        var effectiveTags=tags.ToArray();
        if(u.all.Any(t=>!effectiveTags.Contains(t))||u.any.Length>0&&!u.any.Any(effectiveTags.Contains)||u.exclude.Any(effectiveTags.Contains)||
           u.excludeIds.Contains(s.id))return false;
        // The Ultimate One replaces support position two of the main skill with Clockwork Core.
        if(build.hero==6&&build.trait==2&&slot==1&&(skillSlot==0||ReferenceEquals(build.skills[0],skill)))return false;
        return true;
    }
    public HeroBaseProfile GetProfile(Build b,Catalog d){
        return profiles.FirstOrDefault(x=>x.heroName==b.Hero(d)[0])??new HeroBaseProfile();
    }
    public void CalculateBase(Build b,Catalog d,Stats stats){
        if(b.baseMode!="automatic")return;
        // Hero starting attributes are unknown. Only documented level growth and known attribute additions are included.
        var catalog=GetProfile(b,d);
        stats["str"]=stats.V("str")+(b.profile.str??catalog.str??0);
        stats["dex"]=stats.V("dex")+(b.profile.dex??catalog.dex??0);
        stats["int"]=stats.V("int")+(b.profile.intelligence??catalog.intelligence??0);
        stats["hp"]=stats.V("hp")+50+13*(b.level-1)+.2*stats.V("str");
        stats["mana"]=stats.V("mana")+40+5*(b.level-1)+.5*stats.V("int");
    }
    public Reservation CalculateReservation(Build b,Catalog d,Stats totals){
        var r=new Reservation();
        if(b.passiveCoverage!=null)
            foreach(var issue in b.passiveCoverage)r.UnknownCost(issue.Describe());
        for(int slot=0;slot<b.skills.Length;slot++){
            var skill=b.skills[slot];
            if(skill==null)continue;
            var def=Find(skill.name);
            if(def==null){r.UnknownCost("Нет данных навыка «"+skill.name+"».");continue;}
            for(int pos=0;pos<5;pos++){
                var link=skill.links[pos];
                if(link==null)continue;
                if(!CanSupport(skill,link.id,pos,b))r.warnings.Add(skill.name+" — несовместимая или непроверенная поддержка "+link.id);
            }
            if(def.category!="passive")continue;
            if(def.reserve==null){r.UnknownCost(skill.name+" — резерв неизвестен.");continue;}
            double fraction=def.reserve.Value/100,normal=totals.V("sealComp"),more=1,cost=1;
            normal+=skill.mods.V("sealComp");
            int previousWarnings=r.warnings.Count;
            normal+=ReservationModifiers.ForSkill(b,d,def,r.warnings);
            if(r.warnings.Count>previousWarnings&&r.CostIssue==null)r.CostIssue=r.warnings[previousWarnings];
            bool hp=false,valid=true;
            var linked=new HashSet<string>();
            foreach(var link in skill.links.Where(x=>x!=null)){
                var sup=Find(link.id);
                if(sup==null||!link.level.HasValue||!CanSupport(skill,link.id,Array.IndexOf(skill.links,link),b)){
                    r.UnknownCost(skill.name+" — уточните поддержку и её уровень.");valid=false;continue;
                }
                if(sup.cost==null){valid=false;r.UnknownCost(sup.name+" — множитель стоимости неизвестен.");continue;}
                if(!linked.Add(sup.id)){valid=false;r.UnknownCost(sup.name+" — повторяющаяся поддержка.");continue;}
                int level=link.level.Value-1;
                cost*=sup.cost.Value/100;
                normal+=sup.compensation[level];
                more*=1+sup.more[level]/100;
                hp|=sup.convert;
            }
            double denominator=(1+normal/100)*more;
            if(denominator<=0){r.UnknownCost(skill.name+" — компенсация даёт недопустимый знаменатель.");valid=false;}
            if(!valid)continue;
            foreach(var support in GuideSupports.For(b,slot))
                if(support.id==GuideSupports.FrequentQuake||support.id==GuideSupports.Malady)cost*=1.1;
            fraction*=cost/denominator;
            if(hp)r.hp+=fraction;
            else{r.mana+=fraction;r.manaFractions[slot]=fraction;}
            r.lines.Add(skill.name+" — "+(hp?"жизнь ":"мана ")+(fraction*100).ToString("0.####")+"%");
        }
        var profile=GetProfile(b,d);
        if(b.baseMode=="automatic"&&((b.profile.str??profile.str)==null||(b.profile.dex??profile.dex)==null||
            (b.profile.intelligence??profile.intelligence)==null))
            r.warnings.Add("Стартовые атрибуты героя не подтверждены. HP/MP учитывают известную часть базы.");
        if(b.manaMeasurement!=null&&b.manaMeasurement.Matches(b,d,totals,r))r.MeasuredMana=b.manaMeasurement;
        return r;
    }
}
#pragma warning restore 0649
class Reservation {
    public double hp,mana;
    public List<string> warnings=new List<string>(),lines=new List<string>();
    internal readonly double?[] manaFractions=new double?[9];
    internal ManaReserveMeasurement MeasuredMana;
    internal string CostIssue;
    internal void UnknownCost(string issue){
        if(CostIssue==null)CostIssue=issue;
        warnings.Add(issue);
    }
    public static int State(double fraction){return fraction>1?2:fraction==1?1:0;}
}
}
