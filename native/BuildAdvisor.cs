using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
enum AdviceGoal { Damage, Survival, Clear }
enum AdviceStage { Campaign, FirstMaps, Endgame }

sealed class AdviceOptions {
    public AdviceGoal Goal;
    public AdviceStage Stage;
    public AdviceStage? TargetStage;
    public int FreePoints;
    public int? Budget;
    public bool UseOwned=true,LockMain;
    public bool[] LockedSlots=new bool[10];
    public int SupportSlot=-1,GearSlot=-1;
    public SupportLink OwnedSupport;
    public Gear OwnedGear;
    public Gear[] GearAlternatives;
    public PactSelection OwnedPact;
    public int PactSlot=-1;
}

sealed class AdviceStep {
    public const string TalentRule="ss14.talent.allocate", SupportRule="ss14.support.install", GearRule="ss14.gear.replace",
        PactRule="ss14.pact.equip";
    public string Rule,Title,Requirement;
    public int Slot,Index;
    public bool RemovesOffhand;
    public SupportLink Support;
    public Gear Item;
    public PactSelection Pact;
    public string Key {get{return Rule+":"+Slot+":"+Index+(Support==null?"":":"+Support.id)+(Item==null?"":":"+Item.refId)+
        (Pact==null?"":":"+Pact.id);}}
}

sealed class AdviceProposal {
    public AdviceStep[] Steps;
    public string Evidence,Uncertainty,Tradeoff;
    public bool Comparable;
    public bool? ThreatReady;
    public string Readiness;
    public double Score;
    public int Points {get{return Steps.Count(step=>step.Rule==AdviceStep.TalentRule);}}
    public string Group {get{return Steps.Length==1&&Steps[0].Rule!=AdviceStep.GearRule?"Быстрые правки":"Под цель";}}
}

sealed class AdviceResult {
    public AdviceProposal[] Proposals=new AdviceProposal[0];
    public readonly List<string> Issues=new List<string>();
}

static class BuildAdvisor {
    const string CachedUniqueDamageIssue="Для урона пропущены варианты, зависящие от неподтверждённых уникальных свойств.";
    static readonly string[] Offense={"inc","speed","multi"};
    static readonly string[] Defense={"hp","es","armor","fire","cold","light","decay"};
    static readonly string[] DefenseNodes=Defense.Concat(new[]{"hpPct","esPct","armorPct"}).ToArray();

    public static AdviceResult Evaluate(Catalog catalog,Build source,AdviceOptions options){
        var result=new AdviceResult();
        string problem=BuildRules.CalculationIssue(source);
        if(problem!=null){result.Issues.Add(problem);return result;}
        if(!source.Check(catalog)){result.Issues.Add("Билд не прошёл проверку модели.");return result;}
        var target=options.TargetStage??options.Stage;
        if(target<options.Stage){result.Issues.Add("Целевой этап предшествует текущему. Проверьте выбор.");return result;}
        if(options.Goal==AdviceGoal.Clear){
            result.Issues.Add("Для зачистки пока нет проверенной модели покрытия и времени прохождения.");
            return result;
        }
        var passiveGap=PassiveCoverage.Ordered(source.passiveCoverage);
        if(passiveGap!=null){
            result.Issues.Add("Резерв не подтверждён. "+passiveGap[0].Describe());
            return result;
        }
        if(options.Goal==AdviceGoal.Survival){
            var gap=GearCoverage.ForDefense(source).FirstOrDefault();
            if(gap!=null){result.Issues.Add("Совет по защите не подтверждён. "+gap);return result;}
        }
        if(options.Goal==AdviceGoal.Damage&&source.skills[0]==null){
            result.Issues.Add("Выберите основной навык для оценки урона.");return result;
        }
        var damageSlots=source.scenario==null?new[]{0}:source.scenario.sources.Where(row=>row.mode!=DamageSource.Off).Select(row=>row.slot).ToArray();
        string historicIssue=options.Goal==AdviceGoal.Damage?damageSlots.Select(slot=>BuildRules.HistoricalSkillIssue(source,catalog,source.skills[slot]))
            .FirstOrDefault(issue=>issue!=null):null;
        if(historicIssue!=null){result.Issues.Add(historicIssue);return result;}
        if(options.FreePoints<0||options.FreePoints>TalentPlan.Evaluate(source)[0].Remaining||options.Budget<0){
            result.Issues.Add("Подтверждённые свободные очки должны помещаться в остаток плана. Бюджет указывается целым неотрицательным числом.");
            return result;
        }
        if(options.Goal==AdviceGoal.Damage){
            var baseline=DamageCalculator.Evaluate(catalog,source)[0];
            if(baseline.Unavailable!=null){
                result.Issues.Add("Совет по DPS недоступен. "+baseline.Unavailable);
                if(baseline.CachedUniqueUncertainty)result.Issues.Add(CachedUniqueDamageIssue);
                return result;
            }
        }
        var steps=new List<AdviceStep>();
        if(options.FreePoints>0)steps.AddRange(TalentSteps(catalog,source,options.Goal));
        if(options.UseOwned)AddOwned(catalog,source,options,steps,result.Issues);
        var proposals=new List<AdviceProposal>();
        foreach(var step in steps){
            var value=TryEvaluate(catalog,source,options,new[]{step},result.Issues);
            if(value!=null)proposals.Add(value);
        }
        foreach(var route in TalentRoutes(catalog,source,options)){
            var value=TryEvaluate(catalog,source,options,route,null);
            if(value!=null)proposals.Add(value);
        }

        // Only combine validated quick changes and one confirmed replacement.
        var best=Rank(proposals.Where(proposal=>proposal.Steps.Length==1),target).Take(4).ToArray();
        foreach(var first in best)
            foreach(var second in best.Where(p=>string.CompareOrdinal(p.Steps[0].Key,first.Steps[0].Key)>=0)){
                var a=first.Steps[0];var b=second.Steps[0];
                if(a.Rule==b.Rule&&a.Rule!=AdviceStep.TalentRule)continue;
                if(options.Stage==AdviceStage.Campaign&&a.Rule!=AdviceStep.TalentRule&&b.Rule!=AdviceStep.TalentRule)continue;
                bool talentFirst=options.Stage==AdviceStage.Campaign;
                var pair=(a.Rule==AdviceStep.TalentRule)==talentFirst?new[]{a,b}:new[]{b,a};
                var value=TryEvaluate(catalog,source,options,pair,null);
                if(value!=null&&value.Comparable==first.Comparable&&value.Comparable==second.Comparable&&
                    value.Score>Math.Max(first.Score,second.Score)+1e-8)proposals.Add(value);
            }

        var ranked=Rank(proposals,target).GroupBy(value=>value.Evidence,StringComparer.Ordinal).Select(group=>group.First()).ToArray();
        var visible=new List<AdviceProposal>();
        var groups=target==AdviceStage.Campaign?new[]{"Быстрые правки","Под цель"}:new[]{"Под цель","Быстрые правки"};
        foreach(string group in groups){
            var representative=ranked.FirstOrDefault(value=>value.Group==group);
            if(representative!=null)visible.Add(representative);
        }
        visible.AddRange(ranked.Where(value=>!visible.Contains(value)).Take(3-visible.Count));
        result.Proposals=visible.ToArray();
        if(visible.Count==0&&result.Issues.Count==0)
            result.Issues.Add("С указанными очками и компонентами подтверждённых улучшений для этой цели нет.");
        return result;
    }

    static IOrderedEnumerable<AdviceProposal> Rank(IEnumerable<AdviceProposal> proposals,AdviceStage stage){
        return proposals.OrderByDescending(value=>stage!=AdviceStage.Campaign&&value.ThreatReady==true)
            .ThenByDescending(value=>value.Comparable).ThenByDescending(value=>value.Score)
            .ThenBy(value=>value.Steps.Length).ThenBy(value=>string.Join(",",value.Steps.Select(step=>step.Key)),StringComparer.Ordinal);
    }

    static IEnumerable<AdviceStep> TalentSteps(Catalog d,Build source,AdviceGoal goal){
        var skill=source.skills[0];
        string tags=skill==null?"":d.active.Single(entry=>entry.name==skill.name).tags;
        string[] wanted=goal==AdviceGoal.Damage?Offense:DefenseNodes;
        for(int slot=0;slot<TalentPlan.Slots;slot++){
            var tree=source.trees[slot];
            if(tree.id<0)continue;
            var branch=d.trees[tree.id];
            for(int i=0;i<branch.nodes.Length;i++){
                var node=branch.nodes[i];
                if(tree.ranks[i]>=node.max||node.parent>=0&&tree.ranks[node.parent]!=branch.nodes[node.parent].max||
                    tree.ranks.Where((rank,j)=>branch.nodes[j].x<node.x).Sum()<3*node.x)continue;
                var effect=new Stats();
                Rules.Effect(effect,node.desc,tags,1);
                if(wanted.Any(key=>effect.V(key)>0))
                    yield return new AdviceStep{Rule=AdviceStep.TalentRule,Slot=slot,Index=i,
                        Title=branch.name+" · узел "+(i+1)+" · "+node.desc,Requirement="Одно подтверждённое свободное очко."};
            }
        }
    }

    internal static IEnumerable<AdviceStep[]> TalentRoutes(Catalog d,Build source,AdviceOptions options){
        if(options.FreePoints<2)yield break;
        var skill=source.skills[0];
        string tags=skill==null?"":d.active.Single(entry=>entry.name==skill.name).tags;
        var wanted=options.Goal==AdviceGoal.Damage?Offense:DefenseNodes;
        int limit=Math.Min(options.FreePoints,6);
        for(int slot=0;slot<TalentPlan.Slots;slot++){
            var tree=source.trees[slot];
            if(tree.id<0)continue;
            var branch=d.trees[tree.id];
            for(int target=0;target<branch.nodes.Length;target++){
                var node=branch.nodes[target];var effect=new Stats();
                if(tree.ranks[target]>=node.max)continue;
                Rules.Effect(effect,node.desc,tags,1);
                if(!wanted.Any(key=>effect.V(key)>0))continue;
                var draft=Storage.Clone(source);
                var steps=new List<AdviceStep>();
                while(steps.Count<limit){
                    int next=target;
                    var ranks=draft.trees[slot].ranks;
                    for(int parent=branch.nodes[next].parent;parent>=0&&ranks[parent]<branch.nodes[parent].max;parent=branch.nodes[next].parent)
                        next=parent;
                    if(!TalentPlan.TryAllocate(draft,d,slot,next,1)){
                        int column=branch.nodes[next].x;
                        var bridge=Enumerable.Range(0,ranks.Length).Where(index=>branch.nodes[index].x<column&&
                            TalentPlan.TryAllocate(draft,d,slot,index,1)).Select(index=>(int?)index).FirstOrDefault();
                        if(!bridge.HasValue)break;
                        next=bridge.Value;
                    }
                    steps.Add(new AdviceStep{Rule=AdviceStep.TalentRule,Slot=slot,Index=next,
                        Title=branch.name+" · узел "+(next+1)+" · "+branch.nodes[next].desc,
                        Requirement=next==target?"Одно подтверждённое свободное очко.":"Связующий узел · одно подтверждённое очко."});
                    if(next==target){if(steps.Count>1)yield return steps.ToArray();break;}
                }
            }
        }
    }

    static int SupportPosition(Catalog d,Build source,int slot,SupportLink link){
        if(slot<0||slot>=source.skills.Length||source.skills[slot]==null||link==null||link.level<1||link.level>20||
            !link.level.HasValue)return -1;
        var skill=source.skills[slot];
        if(skill.links.Any(entry=>entry!=null&&entry.id==link.id))return -1;
        return Enumerable.Range(0,skill.links.Length).Where(i=>skill.links[i]==null&&
            d.mechanics.CanSupport(skill,link.id,i,source,slot)).DefaultIfEmpty(-1).First();
    }

    static void AddOwned(Catalog d,Build source,AdviceOptions options,List<AdviceStep> steps,List<string> issues){
        if(options.OwnedSupport!=null){
            int position=SupportPosition(d,source,options.SupportSlot,options.OwnedSupport);
            if(options.LockMain&&options.SupportSlot==0)issues.Add("Основной навык закреплён вместе с поддержками.");
            else if(position<0)issues.Add("Поддержка несовместима, уже установлена или свободный допустимый слот отсутствует.");
            else steps.Add(new AdviceStep{Rule=AdviceStep.SupportRule,Slot=options.SupportSlot,Index=position,
                Support=Storage.Clone(options.OwnedSupport),
                Title=source.skills[options.SupportSlot].name+" · "+d.mechanics.Find(options.OwnedSupport.id).name+
                    ", ур. "+options.OwnedSupport.level+" → слот "+(position+1),
                Requirement="Свой камень указанного уровня и свободный совместимый слот."});
        }
        var replacement=PrepareOwnedGear(d,source,options,issues);
        if(replacement!=null)steps.Add(replacement);
        if(options.GearAlternatives!=null){
            var alternativeOptions=Storage.Clone(options);
            foreach(var item in options.GearAlternatives){
                alternativeOptions.OwnedGear=item;
                var alternative=PrepareOwnedGear(d,source,alternativeOptions,new List<string>());
                if(alternative!=null)steps.Add(alternative);
            }
        }
        if(options.OwnedPact!=null&&options.PactSlot>=0&&options.PactSlot<3){
            var pet=options.OwnedPact;
            var definition=d.pactspirits.Find(pet.id);
            if(definition!=null&&!pet.rankUnknown&&!pet.allocationUnknown&&pet.allocated>0)
                steps.Add(new AdviceStep{Rule=AdviceStep.PactRule,Slot=options.PactSlot,Pact=Storage.Clone(pet),
                    Title="Боевой питомец · "+definition.name+" · "+Pactspirits.RankLabel(pet),
                    Requirement="Свой питомец с указанным рангом и сохранённым распределением узлов."});
        }
    }

    internal static AdviceStep PrepareOwnedGear(Catalog d,Build source,AdviceOptions options,List<string> issues,bool equivalent=false){
        if(options.OwnedGear==null||!options.UseOwned)return null;
        int slot=options.GearSlot;
        var gear=options.OwnedGear;
        if(slot<0||slot>=source.gear.Length){issues.Add("Укажите слот своего предмета.");return null;}
        if(options.LockedSlots[slot]){issues.Add("Слот «"+Rules.Slots[slot]+"» закреплён.");return null;}
        var item=gear.Source(d);
        if(item==null||gear.IsSteamReference()||!gear.IsValid(d,slot)||source.level<item.req){
            issues.Add("Свой предмет несовместим со слотом или с текущим уровнем.");return null;
        }
        bool removesOffhand=slot==4&&gear.IsTwoHanded(d)&&source.gear[9]!=null;
        if(removesOffhand&&options.LockedSlots[9]){issues.Add("Двуручное оружие требует свободной второй руки. Слот закреплён.");return null;}
        if(!equivalent&&Storage.Json.Serialize(gear)==Storage.Json.Serialize(source.gear[slot]))return null;
        return new AdviceStep{Rule=AdviceStep.GearRule,Slot=slot,Item=Storage.Clone(gear),RemovesOffhand=removesOffhand,
            Title=Rules.Slots[slot]+" · "+(source.gear[slot]==null?"пусто":source.gear[slot].name)+" → "+gear.name+
                (removesOffhand?" · снять из второй руки «"+source.gear[9].name+"»":""),
            Requirement="Свой предмет с указанными свойствами и уровень героя "+item.req+" или выше."};
    }

    internal static string Apply(Catalog d,Build source,AdviceOptions options,AdviceStep[] steps,out Build copy,out Reservation final){
        copy=Storage.Clone(source);final=null;
        if(BuildRules.CalculationIssue(source)!=null||!copy.Check(d))return "Билд или снимок правил больше не подходит.";
        int used=0;
        foreach(var step in steps){
            if(step.Rule==AdviceStep.TalentRule){
                if(++used>options.FreePoints||!TalentPlan.TryAllocate(copy,d,step.Slot,step.Index,1))
                    return "Талант недоступен при подтверждённых очках и текущих связях.";
            }else if(step.Rule==AdviceStep.SupportRule){
                if(!options.UseOwned||options.LockMain&&step.Slot==0||SupportPosition(d,copy,step.Slot,step.Support)!=step.Index)
                    return "Поддержка больше не подходит к выбранному слоту.";
                copy.skills[step.Slot].links[step.Index]=Storage.Clone(step.Support);
            }else if(step.Rule==AdviceStep.GearRule){
                if(!options.UseOwned||options.LockedSlots[step.Slot]||!step.Item.IsValid(d,step.Slot)||
                    copy.level<step.Item.Source(d).req)return "Предмет больше не подходит к выбранному слоту.";
                bool removesOffhand=step.Slot==4&&step.Item.IsTwoHanded(d)&&copy.gear[9]!=null;
                if(removesOffhand!=step.RemovesOffhand||removesOffhand&&options.LockedSlots[9])
                    return "Условия для второй руки изменились. Подберите варианты заново.";
                if(removesOffhand)copy.SetGear(9,null);
                copy.SetGear(step.Slot,Storage.Clone(step.Item));
            }else if(step.Rule==AdviceStep.PactRule){
                if(!options.UseOwned||step.Slot<0||step.Slot>=3||step.Pact==null)return "Слот питомца не подтверждён.";
                if(copy.pacts==null)copy.pacts=new PactSelection[Pactspirits.SlotCount];
                copy.pacts[step.Slot]=Storage.Clone(step.Pact);
            }else return "Правило совета неизвестно.";
            if(!copy.Check(d))return "Состав после шага несовместим: "+step.Title+".";
            final=d.mechanics.CalculateReservation(copy,d,Rules.Collect(copy,d));
            if(final.CostIssue!=null)return "Резерв не подтверждён. "+final.CostIssue;
            if(copy.skills.Skip(5).Any(skill=>skill!=null)&&(copy.gear.Any(item=>item!=null&&item.IsSteamReference())||
                copy.gearCoverage!=null&&copy.gearCoverage.Any(slot=>slot!=null&&slot.Any(issue=>!issue.historicalProjectile))))
                return "Резерв поддерживаемых навыков нельзя подтвердить при неполном импорте экипировки.";
            if(final.hp>=1)return "Шаг запечатывает всю жизнь или превышает доступный резерв жизни: "+step.Title+".";
            if(final.MeasuredMana==null?final.mana>=1:final.MeasuredMana.Available==0)
                return "Шаг не проходит проверку резерва маны: "+step.Title+". "+ManaReserveMeasurement.Status(copy,final);
        }
        if(copy.scenario!=null)copy.scenario.measurement=null;
        return null;
    }

    static AdviceProposal TryEvaluate(Catalog d,Build source,AdviceOptions options,AdviceStep[] steps,List<string> issues){
        Build copy;
        Reservation after;
        string invalid=Apply(d,source,options,steps,out copy,out after);
        if(invalid!=null){
            if(issues!=null&&!issues.Contains(invalid))issues.Add(invalid);
            return null;
        }
        if(options.Goal==AdviceGoal.Survival){
            var gap=GearCoverage.ForDefense(copy).FirstOrDefault();
            if(gap!=null){
                if(issues!=null)issues.Add("Совет по защите не подтверждён. "+gap);
                return null;
            }
        }
        var result=new AdviceProposal{Steps=steps,Tradeoff=Tradeoff(source,steps)};
        var threat=source.survival==null?SurvivalCalculator.DefaultThreat:source.survival.threat;
        var defense=SurvivalCalculator.Evaluate(d,threat,source,copy);
        SetReadiness(result,defense[1],threat);
        string changedCoverage=ChangedCoverage(d,source,steps);
        if(changedCoverage!=null&&result.ThreatReady.HasValue){
            result.ThreatReady=null;
            result.Readiness="Проверка угрозы не завершена. "+changedCoverage;
        }
        if(options.Goal==AdviceGoal.Damage){
            var reports=DamageCalculator.Evaluate(d,source,copy);
            result.Uncertainty=DamageComparison.Issue(source,copy,reports[0],reports[1],null)??changedCoverage;
            if(result.Uncertainty==null)
                return Numeric(result,"DPS",reports[0].Stats.V("dps"),reports[1].Stats.V("dps"));
            if(reports.Any(report=>report.CachedUniqueUncertainty)){
                if(issues!=null&&!issues.Contains(CachedUniqueDamageIssue))issues.Add(CachedUniqueDamageIssue);
                return null;
            }
            var main=source.scenario==null?null:source.scenario.sources.FirstOrDefault(row=>row.slot==0&&row.mode!=DamageSource.Off);
            if(source.damage!=null&&!source.damage.buildBonuses||source.scenario!=null&&
                (main==null||!(main.amount>0)||source.damage==null||main.skillId!=DamageScenario.SkillId(d,source.skills[0]))){
                if(issues!=null&&!issues.Contains(result.Uncertainty))issues.Add(result.Uncertainty);
                return null;
            }
            var keys=source.damage==null||source.damage.autoCritMultiplier?Offense:new[]{"inc","speed"};
            if(main!=null&&main.mode==DamageSource.Independent)keys=keys.Where(key=>key!="speed").ToArray();
            return KnownStats(result,Rules.Collect(source,d),Rules.Collect(copy,d),keys,null,
                main==null?"Подтверждённые изменения":"Подтверждённые изменения для основного навыка");
        }
        result.Uncertainty=defense.SelectMany(report=>report.Unknown).FirstOrDefault()??changedCoverage;
        if(result.Uncertainty==null&&defense.All(report=>report.Result!=null&&report.Result.Threshold.HasValue))
            return Numeric(result,"порог летальности при общей угрозе",defense[0].Result.Threshold.Value,defense[1].Result.Threshold.Value);
        if(result.Uncertainty==null)result.Uncertainty="Нет сопоставимого порога летальности для общей угрозы.";
        var before=Rules.Collect(source,d);var next=Rules.Collect(copy,d);
        var reserve=d.mechanics.CalculateReservation(source,d,before);
        if(reserve.CostIssue==null){before["hp"]*=1-reserve.hp;next["hp"]*=1-after.hp;}
        return KnownStats(result,before,next,Defense,reserve.CostIssue==null?"Доступное здоровье":null);
    }

    static void SetReadiness(AdviceProposal value,SurvivalReport report,SurvivalThreat threat){
        double check=threat.dot?threat.duration:threat.damage.Sum();
        var status=report.CheckMinimum(threat.dot?SurvivalMetric.StressTime:SurvivalMetric.SafeHit,check);
        value.ThreatReady=status==MinimumStatus.Unknown?(bool?)null:status==MinimumStatus.Pass;
        string trial=threat.dot?"стресс за "+Format(check)+" с":"заданный удар "+Format(check)+" ед.";
        value.Readiness=value.ThreatReady==true?"Выдерживает "+trial+".":
            value.ThreatReady==false?"Не выдерживает "+trial+" в расчётной модели.":
            "Проверка угрозы не завершена. "+(report.Unknown.FirstOrDefault()??"Нет сопоставимого порога.");
    }

    static string ChangedCoverage(Catalog d,Build source,AdviceStep[] steps){
        var skill=source.skills[0];
        string tags=skill==null?"":d.active.Single(entry=>entry.name==skill.name).tags;
        foreach(var step in steps){
            if(step.Rule==AdviceStep.SupportRule){
                if(step.Slot==0&&source.damage!=null&&source.damage.ss14!=null&&source.damage.ss14.skillId==DamageSkills.FrostSpike&&
                    DamageSkills.Id(d,source.skills[0])==DamageSkills.FrostSpike&&step.Support.level==20&&
                    (step.Support.id=="Steamroll"||step.Support.id=="Multiple_Projectiles"))continue;
                return "Полный эффект установленной поддержки вне подтверждённой модели.";
            }
            if(step.Rule==AdviceStep.PactRule)continue;
            var old=step.Rule==AdviceStep.GearRule?source.gear[step.Slot]:null;
            var off=step.RemovesOffhand?source.gear[9]:null;
            var lines=step.Rule==AdviceStep.GearRule?new[]{old,step.Item,off}.Where(item=>item!=null).SelectMany(item=>item.Lines(d)):
                new[]{d.trees[source.trees[step.Slot].id].nodes[step.Index].desc};
            foreach(var part in lines.SelectMany(line=>line.Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries))){
                var stats=new Stats();
                Rules.Effect(stats,part,tags,1);
                if(stats.Count==0)return "У изменённого компонента есть свойства вне подтверждённой модели.";
            }
        }
        return null;
    }

    static string Tradeoff(Build source,AdviceStep[] steps){
        var parts=new List<string>();
        foreach(var step in steps){
            if(step.Rule==AdviceStep.GearRule&&source.gear[step.Slot]!=null)parts.Add("снимается "+source.gear[step.Slot].name);
            if(step.Rule==AdviceStep.PactRule&&source.pacts!=null&&source.pacts[step.Slot]!=null)parts.Add("снимается прежний боевой питомец");
            if(step.Rule==AdviceStep.SupportRule&&step.Slot==0&&step.Support.id=="Steamroll"&&step.Support.level==20&&
                source.damage!=null&&source.damage.ss14!=null&&source.damage.ss14.skillId==DamageSkills.FrostSpike)
                parts.Add("Разгром: −20 п. п. скорости на подтверждённой карточке Морозного шипа");
        }
        return parts.Count==0?null:string.Join(" · ",parts);
    }

    static AdviceProposal Numeric(AdviceProposal value,string name,double before,double after){
        if(after-before<=1e-8)return null;
        value.Comparable=true;value.Score=(after-before)/Math.Max(1,Math.Abs(before));
        value.Evidence=name+" · "+Format(before)+" → "+Format(after);
        return value;
    }
    static AdviceProposal KnownStats(AdviceProposal value,Stats before,Stats after,IEnumerable<string> keys,string lifeLabel=null,
        string title="Подтверждённые изменения"){
        var positives=new List<string>();
        foreach(string key in keys){
            double change=after.V(key)-before.V(key);
            if(change< -1e-8)return null;
            if(change<=1e-8)continue;
            positives.Add((key=="hp"&&lifeLabel!=null?lifeLabel:Rules.Names[key])+" +"+Format(change));
            value.Score+=change/Math.Max(1,Math.Abs(before.V(key)));
        }
        if(positives.Count==0)return null;
        value.Evidence=title+" · "+string.Join(" · ",positives);
        return value;
    }
    static string Format(double value){return value.ToString("0.##",CultureInfo.GetCultureInfo("ru-RU"));}
}
}
