using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
enum SurvivalMetric { Ehp, LethalThreshold, SafeHit, StressTime }
enum MinimumStatus { Pass, Fail, Unknown }

sealed class SurvivalReport {
    public readonly List<string> Unknown=new List<string>();
    public SurvivalInput Input;
    public SurvivalResult Result;
    public double TotalLife, ReservedLife, BarrierCapacity;
    public double[] ArmorReduction=new double[5], EffectiveResistance=new double[5];
    public string Status {get{return Unknown.Count==0&&Result!=null?"Оценка":"Неполный расчёт";}}

    public MinimumStatus CheckMinimum(SurvivalMetric metric,double minimum){
        if(!SurvivalProfile.In(minimum,0,double.MaxValue))throw new ArgumentOutOfRangeException("minimum");
        if(Result==null||Unknown.Count!=0)return MinimumStatus.Unknown;
        if(metric==SurvivalMetric.StressTime){
            if(Result.Death.HasValue)return Result.Death.Value>minimum?MinimumStatus.Pass:MinimumStatus.Fail;
            return minimum<=Input.Duration?MinimumStatus.Pass:MinimumStatus.Unknown;
        }
        double? value;
        switch(metric){
            case SurvivalMetric.Ehp:value=Result.Ehp;break;
            case SurvivalMetric.LethalThreshold:value=Result.Threshold;break;
            case SurvivalMetric.SafeHit:
                if(!Input.Dot&&Result.Threshold==0)return MinimumStatus.Fail;
                value=Result.SafeHit;break;
            default:throw new ArgumentOutOfRangeException("metric");
        }
        return !value.HasValue?MinimumStatus.Unknown:value.Value>=minimum?MinimumStatus.Pass:MinimumStatus.Fail;
    }
}

static class SurvivalCalculator {
    static readonly string[] Resistances={"light","cold","fire","decay"};
    static readonly string[] ModeledStats={"hp","hpPct","es","esPct","armor","armorPct","fire","cold","light","decay"};
    static readonly Regex DefenseEffect=new Regex(
        "максимальн.*(?:жизн|энергощит)|сопротивлен|поглощен|барьер|брон|восстановлен.*(?:жизн|энергощит)|заряд.*энергощит|блокир|получаем.*урон|уклонен",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static readonly SurvivalThreat DefaultThreat=new SurvivalThreat();

    public static SurvivalReport[] Evaluate(Catalog catalog,SurvivalThreat threat,params Build[] builds){
        if(threat==null||!threat.Valid())throw new ArgumentException("Неверный профиль угрозы.","threat");
        var reports=builds.Select(b=>Compile(catalog,b,threat)).ToArray();
        var ready=reports.Where(x=>x.Input!=null).ToArray();
        var results=SurvivalBackend.Evaluate(ready.Select(x=>x.Input).ToArray());
        for(int i=0;i<ready.Length;i++)ready[i].Result=results[i];
        return reports;
    }

    static SurvivalReport Compile(Catalog catalog,Build build,SurvivalThreat threat){
        var report=new SurvivalReport();
        string rulesIssue=BuildRules.CalculationIssue(build);
        if(rulesIssue!=null){report.Unknown.Add(rulesIssue);return report;}
        var profile=build.survival??new SurvivalProfile();
        if(!profile.Valid()){report.Unknown.Add("Настройки защиты вне допустимых границ.");return report;}
        var totals=Rules.Collect(build,catalog);
        report.Unknown.AddRange(GearCoverage.ForDefense(build));
        if(build.publicGuideCoverage!=null)
            report.Unknown.Add("Бонусы из публичного гайда перенесены частично. Защита рассчитана по подтверждённым входам.");
        var reserve=catalog.mechanics.CalculateReservation(build,catalog,totals);
        report.Unknown.AddRange(reserve.warnings.Distinct());
        double life=totals.V("hp"), shield=totals.V("es");
        report.TotalLife=life;
        if(life<=0)report.Unknown.Add("Максимум жизни не задан. Уточните базовые характеристики.");
        var unmodeled=UnmodeledDefense(build,catalog);
        if(unmodeled>0)report.Unknown.Add("Есть условные или нераспознанные эффекты защиты ("+unmodeled+"). Проверьте числа по карточке персонажа.");
        if(!threat.dot&&totals.V("evade")>0&&!profile.evadeChance.HasValue)
            report.Unknown.Add("Рейтинг уклонения не переведён в шанс для этой угрозы. Вероятность и средний EHP используют 0% до ввода шанса.");
        double reserved=life*reserve.hp;
        report.ReservedLife=reserved;
        double available=Math.Max(0,life-reserved);
        report.BarrierCapacity=profile.barrier ? .20*(life+shield) : 0;
        var input=new SurvivalInput{
            MaxLife=available,Life=available*(profile.life/100),MaxShield=shield,Shield=shield*(profile.shield/100),
            Barrier=report.BarrierCapacity*(profile.barrierFill/100),BarrierFraction=.5,
            LifeRegen=profile.lifeRegen,ShieldRegen=profile.shieldRegen,Delay=profile.chargeDelay,Charge=shield*(profile.chargeSpeed/100),
            Evade=threat.dot?0:(profile.evadeChance??0)/100,Avoid=threat.dot?0:profile.avoidChance/100,
            BlockChance=threat.dot?0:profile.blockChance/100,BlockRatio=threat.dot?0:profile.blockRatio/100,
            Dot=threat.dot,Blocked=threat.blocked,Duration=threat.duration,Interval=threat.interval,
            Damage=threat.damage,Mitigation=new double[5],Bypass=profile.bypass.Select(x=>x/100).ToArray()
        };
        double armor=totals.V("armor");
        double denominator=.9*armor+3000+300*Math.Min(threat.enemyLevel,90);
        double physicalRemaining=threat.dot?1:Math.Max(.20,(denominator-armor)/denominator);
        for(int i=0;i<5;i++){
            double armorRemaining=i==0?physicalRemaining:.4+.6*physicalRemaining;
            double resist=i==0?0:Math.Min(totals.V(Resistances[i-1]),profile.cap);
            double penetration=i==0?0:threat.penetration[i-1];
            // Subtract in percentage units so, for example, 80% leaves exactly the double for 0.2.
            double resistanceRemaining=(100-resist+penetration)/100;
            input.Mitigation[i]=armorRemaining*resistanceRemaining*(profile.taken[i]/100);
            report.ArmorReduction[i]=1-armorRemaining;
            report.EffectiveResistance[i]=resist-penetration;
        }
        if(!input.Valid()){report.Unknown.Add("Итоговые параметры защиты вне диапазона модели.");return report;}
        report.Input=input;
        return report;
    }

    static int UnmodeledDefense(Build b,Catalog d){
        var lines=b.gear.Where(x=>x!=null).SelectMany(x=>x.Lines(d))
            .Concat(b.trees.Where(t=>t.id>=0).SelectMany(t=>d.trees[t.id].nodes
                .Where((n,i)=>t.ranks[i]>0).Select(n=>n.desc)));
        int unknown=0;
        foreach(string part in lines.SelectMany(x=>x.Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries))){
            if(!DefenseEffect.IsMatch(part))continue;
            var recognized=new Stats();
            Rules.Effect(recognized,part,"",1);
            if(!recognized.Keys.Any(k=>ModeledStats.Contains(k)||k=="localArmor"||k=="localES"||k=="evade"||k=="evadePct"||k=="localEvade"))unknown++;
        }
        var path=b.PathFor(d);
        for(int slot=0;slot<HeroPlan.Levels.Length;slot++){
            int rank=b.progress.EffectiveRank(path,d.traits,slot);
            unknown+=b.progress.At(path,slot).Count(n=>b.progress.Active(path,n)&&!HeroPlan.HasNumericEffect(n.id)&&
                DefenseEffect.IsMatch(n.rank[Math.Min(rank,n.rank.Length)-1]));
        }
        return unknown;
    }
}
}
