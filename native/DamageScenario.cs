using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TorchBuild {
class DamageSource {
    public const int Off=0, Rotation=1, Independent=2;
    public int slot,mode;
    public string skillId="";
    // Rotation: percentage of the interval. Independent: actual activations per second.
    public double? amount;
    public DamageProfile profile;

    public bool Valid(){
        return slot>=0&&slot<5&&mode>=Off&&mode<=Independent&&skillId!=null&&skillId.Length<=120&&
            (!amount.HasValue||DamageProfile.Between(amount.Value,0,mode==Rotation?100:1000))&&
            (slot==0?profile==null:profile==null||profile.Valid());
    }
}

class DamageMeasurement {
    public const int Game=0, Synthetic=1;
    public const int UnknownScope=0, ModeledHits=1;
    public double damage,duration;
    public int origin,scope;
    public string date,snapshot,sha256;
    public bool Valid(){
        DateTime dateValue;
        return DamageProfile.Between(damage,0,1e24)&&DamageScenario.DurationValid(duration)&&
            (origin==Game||origin==Synthetic)&&(scope==UnknownScope||scope==ModeledHits)&&
            date!=null&&DateTime.TryParseExact(date,"o",CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out dateValue)&&
            Rules.Text(snapshot,500000)&&sha256==DamageScenario.Hash(snapshot);
    }
}

class DamageScenario {
    public int version=1;
    public string season="SS14",target="",conditions="";
    public int? targetLevel;
    public double?[] resistance=new double?[5];
    public double duration=20;
    public bool conditionsConfirmed;
    public DamageSource[] sources=new DamageSource[0];
    public DamageMeasurement measurement;

    public static bool DurationValid(double value){return DamageProfile.Between(value,.001,86400);}

    public bool Valid(){
        return version==1&&Rules.Text(season,40)&&target!=null&&target.Length<=120&&conditions!=null&&
            conditions.Length<=2000&&(!targetLevel.HasValue||targetLevel.Value>=1&&targetLevel.Value<=1000)&&
            DurationValid(duration)&&resistance!=null&&resistance.Length==5&&
            resistance.All(value=>!value.HasValue||DamageProfile.Between(value.Value,-400,100))&&
            sources!=null&&sources.Length<=5&&sources.All(source=>source!=null&&source.Valid())&&
            sources.Select(source=>source.slot).Distinct().Count()==sources.Length&&
            sources.Where(source=>source.mode==DamageSource.Rotation).Sum(source=>(decimal)(source.amount??0))<=100m&&
            (measurement==null||measurement.Valid());
    }

    public static string SkillId(Catalog d,Skill skill){
        if(skill==null)return "";
        var definition=d.mechanics.Find(skill.name);
        return definition==null?skill.name:definition.id;
    }

    string MissingConditions(){
        if(!string.Equals(season,"SS14",StringComparison.OrdinalIgnoreCase))
            return "Для этого сезона модель эффектов не подтверждена.";
        if(!Rules.Text(target,120)||!targetLevel.HasValue||resistance.Any(value=>!value.HasValue))
            return "Укажите ID, уровень и все пять защит цели.";
        if(!conditionsConfirmed||!Rules.Text(conditions,2000))
            return "Опишите и подтвердите условия боя и состав учитываемых попаданий.";
        return null;
    }

    internal DamageReport Compile(Catalog d,Build b){
        var result=new DamageReport{Stats=new Dictionary<string,double>(),Scenario=new DamageScenarioReport(this,b)};
        result.Error=BuildRules.CalculationIssue(b);
        if(result.Error!=null)return result;
        if(!Valid()){
            result.Error="Проверьте входы сценария и сумму долей ротации.";
            return result;
        }
        result.Stats=Rules.Collect(b,d);
        string missing=MissingConditions();
        if(missing!=null)result.Unknown.Add(missing);
        if(b.publicGuideCoverage!=null)result.Unknown.AddRange(b.publicGuideCoverage.missing);
        result.Limitations.Add("Сценарий оценивает указанные попадания. Урон со временем и дополнительные срабатывания без заданного источника вне расчёта.");
        string blockedSource=null;
        foreach(var source in sources.Where(item=>item.mode!=DamageSource.Off).OrderBy(item=>item.slot)){
            var skill=b.skills[source.slot];
            var profile=source.slot==0?b.damage:source.profile;
            string title="Слот "+(source.slot+1)+(skill==null?"":" · "+skill.name);
            var row=new DamageScenarioSourceReport{Title=title,Mode=source.mode,Amount=source.amount};
            result.Scenario.Sources.Add(row);
            if(skill==null)row.Missing=(source.slot==0&&b.publicGuideCoverage!=null?b.publicGuideCoverage.mainMissing:null)
                ??"В активном слоте отсутствует навык.";
            else if(SkillId(d,skill)==DamageCalculator.TrogMageId)row.Missing=DamageCalculator.TrogMagePlayerIssue;
            else if(string.IsNullOrEmpty(source.skillId))row.Missing="Профиль не привязан к навыку.";
            else if(SkillId(d,skill)!=source.skillId||profile!=null&&profile.ss14!=null&&profile.ss14.skillId!=DamageSkills.Id(d,skill))
                row.Missing="Профиль устарел после смены навыка.";
            else if(profile==null)row.Missing="Нет подробного профиля DPS.";
            else if(!source.amount.HasValue)row.Missing="Не задана доля ротации или фактическая частота.";
            else{
                var damage=DamageCalculator.CompileSource(d,b,source.slot,profile,resistance,
                    source.mode==DamageSource.Rotation?source.amount.Value/100:1,
                    source.mode==DamageSource.Independent?source.amount:null);
                result.CachedUniqueUncertainty|=damage.CachedUniqueUncertainty;
                if(damage.Error!=null){
                    row.Missing=damage.Error;
                    if(blockedSource==null)blockedSource=damage.Error;
                }
                else if(damage.Unavailable!=null)row.Missing=damage.Unavailable;
                else{
                    row.Damage=damage;
                    result.Packets.AddRange(damage.Packets);
                    foreach(var issue in damage.Unknown.Distinct())result.Unknown.Add(title+" · "+issue);
                }
            }
            if(row.Missing!=null)result.Unknown.Add(title+" · "+row.Missing);
        }
        if(result.Scenario.Sources.Count==0)result.Unavailable="Включите хотя бы один источник урона.";
        else if(result.Scenario.Sources.All(row=>row.Damage==null)){
            result.Error=blockedSource??sources.Where(source=>source.mode!=DamageSource.Off)
                .Select(source=>BuildRules.HistoricalSkillIssue(b,d,b.skills[source.slot])).FirstOrDefault(issue=>issue!=null);
            if(result.Error==null){
                var first=result.Scenario.Sources[0];
                result.Unavailable=first.Title+" · "+first.Missing;
            }
        }
        return result;
    }

    public DamageMeasurement Capture(Build build,double damage,double seconds,int origin,int scope){
        string snapshot=Snapshot(build);
        return new DamageMeasurement{damage=damage,duration=seconds,origin=origin,scope=scope,
            date=DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture),snapshot=snapshot,sha256=Hash(snapshot)};
    }

    internal string Snapshot(Build b){
        var input=new{
            b.hero,b.trait,b.level,b.baseMode,b.profile,b.progress,b.@base,gear=b.gear.Select(GearProjection).ToArray(),b.skills,b.trees,
            pacts=b.pacts==null?null:b.pacts.Select(PactProjection).ToArray(),
            version,season,target,targetLevel,resistance,duration,conditions,conditionsConfirmed,
            sources=sources.Where(source=>source.mode!=DamageSource.Off).OrderBy(source=>source.slot).Select(source=>new{
                source.slot,source.mode,source.skillId,source.amount,
                profile=Projection(source.slot==0?b.damage:source.profile)
            }).ToArray()
        };
        var fields=SnapshotFields(input);
        var activeSpecial=b.compendiumSupports==null?new GuideSupport[0]:b.compendiumSupports
            .Where(support=>support.slot<5).OrderBy(support=>support.slot).ThenBy(support=>support.position).ToArray();
        if(activeSpecial.Length>0)fields.Add("compendiumSupports",activeSpecial);
        var passiveGaps=PassiveCoverage.Ordered(b.passiveCoverage);
        if(passiveGaps!=null)fields.Add("passiveCoverage",passiveGaps);
        if(BuildRules.Id(b)!=BuildRules.Ss14)fields.Add("rulesSnapshotId",BuildRules.Id(b));
        if(b.rulesAsOf!=null)fields.Add("rulesAsOf",b.rulesAsOf);
        if(b.publicGuideCoverage!=null)fields.Add("publicGuideCoverage",b.publicGuideCoverage);
        if(b.gearCoverage!=null&&b.gearCoverage.Any(slot=>slot!=null))
            fields.Add("gearCoverage",b.gearCoverage.Select(slot=>slot==null?null:slot.Select(CoverageProjection).ToArray()).ToArray());
        return Storage.Json.Serialize(Canonical(fields));
    }

    static object PactProjection(PactSelection choice){
        if(choice==null)return null;
        var fields=new Dictionary<string,object>{{"id",choice.id},{"rank",choice.rank},{"allocated",choice.allocated}};
        if(choice.rankUnknown)fields.Add("rankUnknown",true);
        if(choice.allocationUnknown)fields.Add("allocationUnknown",true);
        if(choice.destinies!=null&&choice.destinies.Length>0)fields.Add("destinies",choice.destinies.OrderBy(entry=>entry.node).ToArray());
        if(choice.destinyUnknown!=null&&choice.destinyUnknown.Length>0)fields.Add("destinyUnknown",choice.destinyUnknown.OrderBy(node=>node).ToArray());
        return fields;
    }
    static object GearProjection(Gear item){
        if(item==null)return null;
        var fields=SnapshotFields(item);
        if(item.cachedUnique==null)fields.Remove("cachedUnique");
        if(item.compendiumRolls==null)fields.Remove("compendiumRolls");
        if(!item.referenceTwoHanded.HasValue)fields.Remove("referenceTwoHanded");
        if(!item.recordedRareWeapon.HasValue)fields.Remove("recordedRareWeapon");
        if(!item.recordedBaseProjectileCount.HasValue)fields.Remove("recordedBaseProjectileCount");
        if(!item.recordedBaseProjectilesRequired)fields.Remove("recordedBaseProjectilesRequired");
        return fields;
    }
    static object CoverageProjection(GearCoverageIssue issue){
        var fields=SnapshotFields(issue);
        if(!issue.historicalProjectile)fields.Remove("historicalProjectile");
        return fields;
    }

    static object Projection(DamageProfile profile){
        if(profile==null)return null;
        // The scenario's target fully replaces defense values from either profile.
        var fields=new{profile.weapon,profile.buildBonuses,profile.weaponCrit,profile.factor,profile.rate,profile.crit,
            profile.critMultiplier,profile.speed,profile.speedMore,profile.damage,profile.penetration,
            profile.conversions,profile.modifiers,ss14=CardProjection(profile.ss14)};
        if(!profile.autoCritMultiplier)return fields;
        var automatic=SnapshotFields(fields);
        automatic.Remove("critMultiplier");
        automatic.Add("autoCritMultiplier",true);
        return automatic;
    }

    static object CardProjection(DamageSs14 card){
        if(card==null)return null;
        var fields=SnapshotFields(card);
        foreach(string key in new[]{"shadowHits","shadowSimultaneous","shadowBladeHits1","shadowBladeHits2",
            "iceExtraHits","iceExtraWeight","beamExplosionsPerSecond","beamExplosionsPerAction","beamExplosionOverlap",
            "moonSecondaryHits","moonSecondaryWeight","beamChannelStacks"})
            if(fields[key]==null)fields.Remove(key);
        return fields;
    }

    static Dictionary<string,object> SnapshotFields(object value){
        return (Dictionary<string,object>)Storage.Json.DeserializeObject(Storage.Json.Serialize(value));
    }

    internal static object Canonical(object value){
        var dictionary=value as Dictionary<string,object>;
        if(dictionary!=null){
            var ordered=new SortedDictionary<string,object>(StringComparer.Ordinal);
            foreach(var pair in dictionary)ordered.Add(pair.Key,Canonical(pair.Value));
            return ordered;
        }
        var array=value as IList;
        return array==null?value:array.Cast<object>().Select(Canonical).ToArray();
    }

    internal static string Hash(string snapshot){
        return Storage.ContentHash(Encoding.UTF8.GetBytes(snapshot));
    }

    public static bool Comparable(DamageScenario a,DamageScenario b){
        return a!=null&&b!=null&&a.MissingConditions()==null&&b.MissingConditions()==null&&
            a.season==b.season&&a.target==b.target&&a.targetLevel==b.targetLevel&&a.duration==b.duration&&
            a.conditions==b.conditions&&a.resistance.SequenceEqual(b.resistance);
    }
}

sealed class DamageScenarioSourceReport {
    public string Title,Missing;
    public int Mode;
    public double? Amount;
    public DamageReport Damage;
}

sealed class DamageScenarioReport {
    readonly DamageScenario scenario;
    readonly Build build;
    public readonly List<DamageScenarioSourceReport> Sources=new List<DamageScenarioSourceReport>();
    public double? MeasuredDps,Deviation;
    public string MeasurementIssue;

    public DamageScenarioReport(DamageScenario scenario,Build build){this.scenario=scenario;this.build=build;}

    internal string ComparisonModes(){
        return string.Join(",",Sources.Where(row=>row.Damage!=null)
            .Select(row=>row.Mode*2+(row.Damage.CardMode?1:0)).Distinct().OrderBy(mode=>mode));
    }

    public void Summarize(DamageReport result){
        foreach(var source in Sources.Where(source=>source.Damage!=null))DamageCalculator.SummarizeSource(source.Damage);
        if(result.Error==null&&result.Unavailable==null)result.Stats["dps"]=result.Packets.Sum(packet=>packet.Result.Dps);
        else result.Stats.Remove("dps");
        result.Stats.Remove("hit");
        result.Stats.Remove("rate");
        var measurement=scenario.measurement;
        if(measurement==null)return;
        MeasuredDps=measurement.damage/measurement.duration;
        string coverage=DamageComparison.CoverageIssue(result);
        if(measurement.sha256!=DamageScenario.Hash(scenario.Snapshot(build))){
            var measuredRules=BuildRules.MeasurementId(measurement);
            MeasurementIssue=measuredRules!=null&&measuredRules!=BuildRules.Id(build)?
                "Замер несопоставим: снимок "+BuildRules.Season(measuredRules)+" отличается от правил текущего билда.":
                "Замер устарел: изменились входы расчёта.";
        }
        else if(measurement.duration!=scenario.duration)
            MeasurementIssue="Длительность замера отличается от длительности сценария.";
        else if(measurement.scope!=DamageMeasurement.ModeledHits)
            MeasurementIssue="Состав урона замера неизвестен или шире рассчитанных попаданий.";
        else if(coverage!=null)
            MeasurementIssue="Отклонение скрыто: неизвестные или неполные входы. "+coverage;
        else if(MeasuredDps<=0)
            MeasurementIssue="Отклонение недоступно при нулевом DPS замера.";
        else{
            double change=(result.Stats["dps"]-MeasuredDps.Value)/MeasuredDps.Value*100;
            if(Rules.Real(change))Deviation=change;
            else MeasurementIssue="Отклонение выходит за числовой диапазон.";
        }
    }
}
}
