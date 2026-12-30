using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace TorchBuild {
sealed class PatchConsequence {
    public string Status,Title,Reason,Source;
    public object Before,After;
    public bool HasValues;
    public int? Slot;
    public bool Replaceable;
    public int? RequiredBase;
}

sealed class HistoricalTransfer {
    public Build Copy;
    public string Error,DpsIssue;
    public double? DpsDelta;
    public readonly List<PatchConsequence> Consequences=new List<PatchConsequence>();
    public readonly List<string> Issues=new List<string>();
}

static class PatchAdaptation {
    public const string ChromaticId="1120",ChromaticSlug="Chromatic_Shot";
    public const string ProjectileRemoval="ss14-purple-projectile-affix-removal";
    const string OfficialSs14="https://torchlight.xd.com/ss14pn?lang=en";
    const string Ss13Start="2026-07-17", CompanionObserved="2026-12-02";

    public static HistoricalTransfer Adapt(Catalog d,Build source,PatchSnapshot before,PatchSnapshot target,DateTime asOf,AdviceOptions replacement=null){
        var result=new HistoricalTransfer();
        result.Issues.Add("Архив частичный. Подтверждённые записи не покрывают полный билд, его ротацию и условия боя.");
        asOf=asOf.Date;
        if(before.Id!=BuildRules.Id(source)||!source.Check(d)||before.Id==target.Id||
            before.previous!=target.Id&&target.previous!=before.Id){
            result.Error="Для исходного билда и выбранного снимка нет проверенного перехода.";
            return result;
        }
        bool forward=target.previous==before.Id;
        var old=forward?before:target;
        var current=forward?target:before;
        var original=Resolve(old,null,current.Changes,asOf);
        var updated=Resolve(current,old,current.Changes,asOf);
        var left=forward?original:updated;
        var right=forward?updated:original;

        var levels=source.skills.Take(5).Where(skill=>IsChromatic(d,skill)).Select(skill=>skill.level).Distinct().OrderBy(level=>level).ToArray();
        foreach(int level in levels)
            AddField(result,left,right,"basePhysicalDamage",level,"Хроматические стрелы · базовый физический урон · ур. "+level,
                "База урона подтверждена отдельно от частоты и числа попаданий.");
        if(levels.Length>0)AddField(result,left,right,"overlapPercent",null,"Хроматические стрелы · коэффициент повторных попаданий, %",
            "Коэффициент подтверждён для повторных попаданий. Покрытие цели неизвестно.");
        if(!Started(target,asOf)){
            result.Error="На "+BuildRules.AsDate(asOf)+" снимок "+target.season+" ещё не действовал.";
            return result;
        }
        if(!Started(before,asOf)){
            result.Error="На "+BuildRules.AsDate(asOf)+" исходный снимок "+before.season+" ещё не действовал.";
            return result;
        }

        var copy=Storage.Clone(source);
        copy.id=Guid.NewGuid().ToString("N");
        copy.name=source.name.Substring(0,Math.Min(110,source.name.Length))+" · "+target.season;
        copy.rulesSnapshotId=target.Id;copy.rulesSourceBuildId=source.id;copy.rulesAsOf=BuildRules.AsDate(asOf);
        if(copy.scenario!=null){copy.scenario.season=target.season;copy.scenario.conditionsConfirmed=false;}
        var removal=right.Values.FirstOrDefault(row=>row.id==ProjectileRemoval&&row.value==null);
        if(forward){
            if(removal==null)
                result.Issues.Add("Удаление базового аффикса снарядов не подтверждено действующими правилами на выбранную дату.");
            ReviewWeapons(d,copy,removal,result);
        }
        if(replacement!=null&&replacement.OwnedGear!=null){
            if(removal==null||!forward||!result.Consequences.Any(row=>row.Slot==replacement.GearSlot&&row.Replaceable))
                result.Issues.Add("Для выбранного слота подтверждённая замена на эту дату недоступна.");
            else copy=Replace(d,copy,result,replacement,removal.source);
        }
        if(!copy.Check(d)){
            result.Error="Копия после переноса не прошла проверку билда.";
            return result;
        }
        result.Copy=copy;
        var reports=DamageCalculator.Evaluate(d,source,copy);
        result.DpsIssue=DamageComparison.Issue(source,copy,reports[0],reports[1],null);
        if(result.DpsIssue==null)result.DpsDelta=reports[1].Stats.V("dps")-reports[0].Stats.V("dps");
        else if(before.Id==BuildRules.Ss13||target.Id==BuildRules.Ss13)
            result.DpsIssue+=" Полная модель SS13 недоступна.";
        return result;
    }

    static bool IsChromatic(Catalog d,Skill skill){
        return skill!=null&&DamageScenario.SkillId(d,skill)==ChromaticSlug;
    }
    static bool Started(PatchSnapshot snapshot,DateTime date){
        DateTime start;
        return BuildRules.TryDate(snapshot.effective,out start)&&start<=date;
    }
    static string Key(PatchField field){return field.kind+"|"+field.entityId+"|"+field.field+"|"+field.level+"|"+field.condition;}

    // The pinned snapshots stay immutable. For the undated main equipment entry
    // use a conservative bound from the dated supplement and the SS14 launch.
    static string Publication(PatchChange change){
        if(change.published!=null)return change.published;
        return change.id==ProjectileRemoval&&change.source==OfficialSs14&&change.operation=="remove"?"2026-10-16":null;
    }
    static bool Published(string value,DateTime date){
        DateTime published;
        return BuildRules.TryDate(value,out published)&&published<=date;
    }
    static bool KnowFact(PatchFact fact,PatchChange[] timeline,DateTime date){
        var citesOld=timeline.FirstOrDefault(change=>change.supersedes==fact.id);
        if(fact.source==OfficialSs14&&citesOld!=null)return Published(Publication(citesOld),date);
        if(fact.source=="https://torchlight.xd.com/ss13pn/?lang=en")return Published(Ss13Start,date);
        if(fact.source=="https://tlicompanion.com/api/data/v1/tables/skill-damage/rows/41")return Published(CompanionObserved,date);
        return false;
    }

    internal static Dictionary<string,PatchFact> Resolve(PatchSnapshot snapshot,PatchSnapshot previous,PatchChange[] timeline,DateTime date){
        var result=new Dictionary<string,PatchFact>();
        if(!Started(snapshot,date))return result;
        var changed=new HashSet<string>(snapshot.Changes.Select(Key));
        foreach(var group in snapshot.Facts.Where(fact=>!changed.Contains(Key(fact))).GroupBy(Key)){
            var facts=group.ToArray();
            if(facts.Length==1&&KnowFact(facts[0],timeline,date))result.Add(group.Key,facts[0]);
        }
        if(previous==null||snapshot.previous!=previous.Id)return result;
        foreach(var changes in snapshot.Changes.GroupBy(Key)){
            var candidates=previous.Facts.Where(row=>Key(row)==changes.Key).ToArray();
            if(candidates.Length!=1||!KnowFact(candidates[0],timeline,date))continue;
            PatchFact accepted=candidates[0];
            var eligible=changes.Where(row=>Published(row.effective,date)&&Published(Publication(row),date)).
                OrderBy(row=>row.effective,StringComparer.Ordinal).ThenBy(Publication,StringComparer.Ordinal).ToArray();
            if(eligible.Length==0||eligible.GroupBy(row=>row.effective+"|"+Publication(row)).Any(group=>group.Count()>1)||
                changes.Any(row=>Published(row.effective,date)&&!Published(Publication(row),date)))continue;
            foreach(var change in eligible){
                if(change.@from!=previous.Id||change.to!=snapshot.Id||change.supersedes!=accepted.id||
                    Storage.Json.Serialize(change.old)!=Storage.Json.Serialize(accepted.value)||
                    (change.operation!="set"&&change.operation!="remove"&&change.operation!="replace"&&change.operation!="move")||
                    (change.@new==null)!=(change.operation=="remove")){
                    accepted=null;break;
                }
                accepted=new PatchFact{id=change.id,kind=change.kind,entityId=change.entityId,field=change.field,
                    level=change.level,condition=change.condition,source=change.source,coverage=change.coverage,value=change.@new};
            }
            if(accepted!=null)result.Add(changes.Key,accepted);
        }
        return result;
    }

    static void AddField(HistoricalTransfer result,Dictionary<string,PatchFact> left,Dictionary<string,PatchFact> right,
        string field,int? level,string title,string reason){
        var before=left.Values.SingleOrDefault(fact=>fact.entityId==ChromaticId&&fact.kind=="skill-stone"&&fact.field==field&&fact.level==level);
        var after=right.Values.SingleOrDefault(fact=>fact.entityId==ChromaticId&&fact.kind=="skill-stone"&&fact.field==field&&fact.level==level);
        var row=new PatchConsequence{Title=title,Before=before==null?null:before.value,After=after==null?null:after.value,
            HasValues=true,Status="Недостаточно данных",Reason="Нет согласованных значений для обеих сторон на выбранную дату.",
            Source=string.Join("\n",new[]{before==null?null:before.source,after==null?null:after.source}.Where(url=>url!=null).Distinct())};
        if(before!=null&&after!=null){
            var first=NumericParts(before.value);var second=NumericParts(after.value);
            if(first.Length==second.Length&&first.Length>0){
                var comparisons=first.Select((value,i)=>second[i].CompareTo(value)).ToArray();
                row.Status=comparisons.All(value=>value==0)?"Без изменений":comparisons.All(value=>value<=0)?"Ослаблен":
                    comparisons.All(value=>value>=0)?"Усилен":"Изменён";
                row.Reason=reason;
            }
        }
        result.Consequences.Add(row);
    }

    static double[] NumericParts(object value){
        if(value is int||value is double||value is decimal)return new[]{Convert.ToDouble(value)};
        var values=value as IList;
        if(values==null||values.Cast<object>().Any(part=>!(part is int||part is double||part is decimal)))return new double[0];
        return values.Cast<object>().Select(Convert.ToDouble).ToArray();
    }

    static void ReviewWeapons(Catalog d,Build copy,PatchFact removal,HistoricalTransfer result){
        foreach(int slot in new[]{4,9}){
            var item=copy.gear[slot];
            if(item==null)continue;
            var basis=item.Basis(d);
            if(item.recordedRareWeapon==false||item.recordedBaseProjectileCount==0||
                basis!=null&&(basis.slot!=4||item.Source(d).gold))continue;
            string title=Rules.Slots[slot]+" · "+item.name;
            if(removal!=null&&basis!=null&&item.recordedRareWeapon==true&&item.recordedBaseProjectileCount>0){
                bool required=item.recordedBaseProjectilesRequired;
                result.Consequences.Add(new PatchConsequence{Title=title,Status=required?"Требует замены":"Ослаблен",Slot=slot,
                    Replaceable=required,RequiredBase=required?item.recordedBaseProjectileCount:null,
                    Before=item.recordedBaseProjectileCount.Value,After=0,HasValues=true,Source=removal.source,
                    Reason="Снят только подтверждённый базовый бонус количества снарядов. Остальные свойства и поддержки сохранены."});
                item.recordedBaseProjectileCount=0;
                GearCoverage.RecordProjectileRisk(copy,slot,"Базовый аффикс снят. Уточните количество снарядов и попаданий для новых правил.");
            }else{
                string reason=removal==null?"Действие правила удаления на выбранную дату не подтверждено.":
                    "Историческая редкость или точная базовая строка не подтверждены. Предмет сохранён справочно в части снарядов.";
                GearCoverage.RecordProjectileRisk(copy,slot,reason);
                result.Consequences.Add(new PatchConsequence{Title=title,Status="Недостаточно данных",
                    Slot=slot,Replaceable=removal!=null,Source=removal==null?null:removal.source,Reason=reason});
            }
        }
    }

    internal static string ReplacementIssue(Catalog d,Build source,PatchConsequence condition,Gear candidate){
        var old=source.gear[condition.Slot.Value];
        var before=old==null?null:old.Basis(d);
        var after=candidate.Basis(d);
        if(before==null||after==null||before.slot!=4||after.slot!=4||before.pool!=after.pool)
            return "Для замены не подтверждён тот же тип оружия.";
        if(condition.RequiredBase.HasValue&&
            (candidate.recordedRareWeapon!=false||!(candidate.recordedBaseProjectileCount>=condition.RequiredBase.Value)))
            return "У замены не подтверждён обязательный базовый бонус.";
        if(candidate.recordedRareWeapon!=false&&candidate.recordedBaseProjectileCount>0)
            return "Свой предмет также опирается на прежний базовый бонус снарядов.";
        return null;
    }

    static Build Replace(Catalog d,Build source,HistoricalTransfer result,AdviceOptions options,string citation){
        var original=result.Consequences.Single(row=>row.Slot==options.GearSlot&&row.Replaceable);
        string problem=ReplacementIssue(d,source,original,options.OwnedGear);
        if(problem!=null){
            result.Issues.Add(problem);
            return source;
        }
        var optionsIssues=new List<string>();
        var step=BuildAdvisor.PrepareOwnedGear(d,source,options,optionsIssues,true);
        if(step==null){
            result.Issues.AddRange(optionsIssues);
            if(optionsIssues.Count==0)result.Issues.Add("Выбранный предмет не даёт подтверждённой замены.");
            return source;
        }
        Build replaced;Reservation reserve;
        string error=BuildAdvisor.Apply(d,source,options,new[]{step},out replaced,out reserve);
        if(error!=null){result.Issues.Add(error);return source;}
        if(replaced.scenario!=null)replaced.scenario.measurement=source.scenario.measurement;
        original.Status="Заменён";
        original.Reason=step.Title+". Свой предмет на выбранную дату. Покупки 0 ед. · правило "+step.Rule+".";
        original.Source=citation;
        if(step.RemovesOffhand){
            var off=result.Consequences.FirstOrDefault(row=>row.Slot==9);
            if(off!=null){off.Status="Снят";off.Reason="Снят при установке двуручного оружия. Слот не закреплён.";}
        }
        return replaced;
    }
}
}
