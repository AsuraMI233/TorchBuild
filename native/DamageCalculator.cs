using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
sealed class DamagePacket {
    public int SourceSlot;
    public double ActionShare=1;
    internal bool FixedRate;
    public int Phase=-1;
    public string HitName;
    public DamageType[] Path;
    public DamageHit Input;
    public DamageHitResult Result;
    public string[] Modifiers;
    public string Defense;
}
sealed class DamageReport {
    public Stats Stats;
    public bool CardMode;
    internal bool CachedUniqueUncertainty;
    public readonly List<DamagePacket> Packets=new List<DamagePacket>();
    public readonly List<string> Unknown=new List<string>();
    public readonly List<string> Limitations=new List<string>();
    public readonly List<string> Trace=new List<string>();
    public DamageScenarioReport Scenario;
    public DamageReport ErosionMagus,Rockfall;
    public string Error,Unavailable;
    public double? Dps{
        get{
            double value;
            return Error==null&&Unavailable==null&&Stats.TryGetValue("dps",out value)?(double?)value:null;
        }
    }
    public string Status {get{return Error!=null?"Ошибка":Unavailable!=null?"Нет оценки":Unknown.Count>0?"Частичная оценка":"Оценка";}}
}
static class DamageComparison {
    public static string CoverageIssue(DamageReport report){
        if(report.Error!=null)return report.Error;
        if(report.Unavailable!=null)return report.Unavailable;
        if(report.Unknown.Count>0)return report.Unknown[0];
        if(report.Packets.Count==0)return "Нет рассчитанных попаданий.";
        return null;
    }

    public static string Issue(Build left,Build right,DamageReport first,DamageReport second,double[] common){
        if(BuildRules.Id(left)!=BuildRules.Id(right))return "Снимки правил билдов различаются. Сравнение DPS недоступно.";
        if(left.rulesAsOf!=right.rulesAsOf)return "Даты снимков правил различаются. Сравнение DPS недоступно.";
        string coverage=CoverageIssue(first)??CoverageIssue(second);
        if(coverage!=null)return coverage;
        if(left.scenario!=null||right.scenario!=null){
            if(!DamageScenario.Comparable(left.scenario,right.scenario))
                return "Цели, длительность или условия боевых сценариев различаются либо не подтверждены.";
            if(first.Scenario.ComparisonModes()!=second.Scenario.ComparisonModes())
                return "Режимы источников боевых сценариев различаются.";
        }else if(first.CardMode!=second.CardMode||(left.damage==null)!=(right.damage==null)||
            common==null&&left.damage!=null&&right.damage!=null&&!left.damage.resistance.SequenceEqual(right.damage.resistance))
            return "Профили защиты цели или режимы DPS различаются.";
        return null;
    }
}
static partial class DamageCalculator {
    public static readonly string[] Types={"Физический","Молния","Холод","Огонь","Эрозия","Тип неизвестен"};
    internal const string SpikeWeaponRequirement="Морозный шип требует одноручный меч, коготь или кинжал.";
    internal const string MoonsDawnWeaponRequirement="Лунный рассвет требует жезл, посох, трость, волшебный жезл или меч.";
    static readonly string[] FlatTypes={"физического урона","урона молнией","урона холодом","урона огнем","урона эрозией"};
    const double CalculatedActionLimit=30;
    const int PhysicalMask=1<<(int)DamageType.Physical,ColdMask=1<<(int)DamageType.Cold;
    const int ElementalMask=ColdMask|(1<<(int)DamageType.Lightning)|(1<<(int)DamageType.Fire);
    static readonly Regex FlatLine=new Regex(@"^(?:Добавляет )?(\d+(?:\.\d+)?) - (\d+(?:\.\d+)?) (?:ед\. )?(физического урона|урона молнией|урона холодом|урона огнем|урона эрозией)(.*)$");

    sealed class RangePath {
        public DamageType[] Path;
        public double Min,Max;
        public RangePath(DamageType[] path,double min,double max){Path=path;Min=min;Max=max;}
        public RangePath Part(double fraction,int? destination=null){
            return new RangePath(destination.HasValue?Path.Concat(new[]{(DamageType)destination.Value}).ToArray():Path,
                Min*fraction,Max*fraction);
        }
    }

    sealed class AttackHand {
        public DamageRange[] Ranges;
        public double BaseRate,Crit,BladeCrit;
        public string Name;
    }

    public static DamageReport[] Evaluate(Catalog d,params Build[] builds){
        return EvaluateAgainst(d,null,builds);
    }

    public static DamageReport[] EvaluateAgainst(Catalog d,double[] targetResistance,params Build[] builds){
        var target=targetResistance==null?null:targetResistance.Select(value=>(double?)value).ToArray();
        var reports=builds.Select(build=>{
            var report=build.scenario==null?CompileSource(d,build,0,build.damage,target):build.scenario.Compile(d,build);
            report.ErosionMagus=CompileErosionMagus(d,build,build.erosionMagus);
            report.Rockfall=CompileRockfall(d,build,build.rockfall);
            return report;
        }).ToArray();
        return EvaluateReports(reports);
    }

    internal static DamageReport EvaluateSource(Catalog d,Build build,int slot,DamageProfile profile,double?[] target=null){
        return EvaluateReports(new[]{CompileSource(d,build,slot,profile,target)})[0];
    }

    static DamageReport[] EvaluateReports(DamageReport[] reports){
        var calculated=reports.Concat(reports.SelectMany(report=>new[]{report.ErosionMagus,report.Rockfall})
            .Where(minion=>minion!=null)).ToArray();
        var packets=calculated.SelectMany(report=>report.Packets).ToArray();
        var results=DamageBackend.Evaluate(packets.Select(x=>x.Input).ToArray());
        for(int i=0;i<packets.Length;i++)packets[i].Result=results[i];
        foreach(var report in calculated){
            if(report.Scenario==null)SummarizeSource(report);
            else report.Scenario.Summarize(report);
        }
        return reports;
    }

    internal static void SummarizeSource(DamageReport report){
        if(report.Error!=null||report.Unavailable!=null){
            report.Stats.Remove("hit");report.Stats.Remove("dps");
            return;
        }
        report.Stats["hit"]=report.Packets.Where(p=>!p.FixedRate)
            .Sum(p=>p.Result.Expected*p.Input.Hits*p.Input.HitChance*p.Input.Overlap*p.ActionShare);
        report.Stats["dps"]=report.Packets.Sum(p=>p.Result.Dps);
    }

    internal static DamageReport CompileSource(Catalog d,Build b,int slot,DamageProfile profile,double?[] targetResistance,
        double uptime=1,double? activations=null){
        string rulesIssue=BuildRules.CalculationIssue(b);
        if(rulesIssue!=null)return new DamageReport{Error=rulesIssue,Stats=new Stats()};
        var pactEffects=Pactspirits.CombatEffects(b,d.pactspirits).ToArray();
        var skill=b.skills[slot];
        string projectileIssue=BuildRules.HistoricalSkillIssue(b,d,skill);
        if(projectileIssue!=null)return new DamageReport{Error=projectileIssue,Stats=Rules.Collect(b,d,skill,pactEffects)};
        var report=new DamageReport{Stats=Rules.Collect(b,d,skill,pactEffects)};
        if(DamageScenario.SkillId(d,skill)==TrogMageId){
            report.Unavailable=TrogMagePlayerIssue;
            return report;
        }
        report.Error=SpikeWeaponIssue(d,skill,b.gear[4])??MoonsDawnWeaponIssue(d,skill,b.gear[4],report)??
            SpectralSlashWeaponIssue(d,skill,b.gear[4],report);
        if(report.Error!=null)return report;
        if(b.scenario==null&&b.publicGuideCoverage!=null)
            report.Unknown.AddRange(b.publicGuideCoverage.missing);
        if(slot==0&&skill==null&&b.publicGuideCoverage!=null&&b.publicGuideCoverage.mainMissing!=null){
            report.Unavailable=b.publicGuideCoverage.mainMissing;
            return report;
        }
        if(profile==null||profile.buildBonuses){
            var gaps=PassiveCoverage.Ordered(b.passiveCoverage);
            if(gaps!=null)report.Unknown.AddRange(gaps.Select(gap=>gap.Describe()));
        }
        try{
            Compile(d,b,slot,skill,profile,report,targetResistance,pactEffects,activations.HasValue);
            foreach(var packet in report.Packets){
                packet.SourceSlot=slot;
                if(!packet.FixedRate){
                    if(activations.HasValue)packet.Input.Actions=activations.Value*packet.ActionShare;
                    packet.Input.Uptime=uptime;
                }
                if(!packet.Input.Valid())throw new ArgumentException("Один из множителей после объединения вышел за пределы модели.");
            }
            if(activations.HasValue)report.Trace.Add("Использована фактическая частота источника за весь интервал.");
            report.Stats["rate"]=(activations??report.Stats.V("rate"))*uptime;
        }catch(ArgumentException error){
            report.Error=error.Message;
            report.Packets.Clear();
            report.Stats["rate"]=0;
        }
        return report;
    }

    static void Compile(Catalog d,Build b,int sourceSlot,Skill main,DamageProfile p,DamageReport report,double?[] targetResistance,
        Pactspirits.Applied[] pactEffects,bool measuredRate){
        var s=report.Stats;
        if(main==null){
            report.Unavailable="Выберите основной навык.";
            s["rate"]=p==null?Math.Max(0,s.V("aps")*(1+s.V("speed")/100)):0;
            return;
        }
        bool includePacts=p==null||p.buildBonuses;
        if(includePacts&&b.pacts!=null&&b.pacts.Take(3).Any(choice=>choice!=null&&
            (choice.allocationUnknown||choice.rankUnknown)))
            report.Unknown.Add("Бонусы боевых питомцев с неподтверждённым рангом или очками пропущены.");
        if(!includePacts&&pactEffects.Length>0){
            report.Trace.Add("Боевые бонусы питомцев отключены вместе с бонусами билда.");
            pactEffects=new Pactspirits.Applied[0];
        }
        var knownPacts=pactEffects.Where(item=>item.Effect.kind!=null).ToArray();
        foreach(var group in pactEffects.Where(item=>item.Effect.kind==null).GroupBy(item=>item.Pet))
            report.Unknown.Add(group.Key.name+": эффекты активных узлов вне расчёта · "+
                string.Join(", ",group.Select(item=>item.Effect.Name).Distinct())+".");
        var skillTags=d.active.First(x=>x.name==main.name).tags;
        foreach(var effect in knownPacts.Select(item=>item.Effect).Where(effect=>effect.StatPool(skillTags)!=null).GroupBy(effect=>effect.Name))
            report.Trace.Add("Питомцы · "+effect.Key+" +"+Value(effect.Sum(item=>item.Value))+"%"+
                (p!=null&&!p.autoCritMultiplier&&effect.First().StatPool(skillTags)=="multi"?" · перекрыт ручным множителем крита.":"."));
        bool whirl=main.name=="Водоворот";
        if(p==null){
            report.CachedUniqueUncertainty=GearCoverage.DependsOnCachedUnique(b,true,false,false);
            report.Unknown.AddRange(GearCoverage.ForDamage(b,true,false,false));
            double rate=Math.Max(0,s.V("aps")*(1+s.V("speed")/100)*(whirl?2:1));
            if(!measuredRate&&rate>CalculatedActionLimit){
                rate=CalculatedActionLimit;
                report.Trace.Add("Расчётная частота ограничена 30/с по правилам SS14.");
            }
            s["rate"]=rate;
            if(b.publicGuideCoverage!=null&&!b.summaryExplicit&&DamageSkills.IsDirectSpell(DamageSkills.Id(d,main))){
                report.Unavailable="Для базового урона этого заклинания откройте карточку SS14.";
                return;
            }
            double flat=Math.Max(0,s.V("flat"));
            if(flat==0){
                report.Unavailable=skillTags.Contains("Заклинание")?"В сводном профиле не задан базовый урон заклинания.":
                    "В сводном профиле не задан базовый урон навыка.";
                return;
            }
            report.Unknown.Add("Старая сводная база без разбивки по типам и сопротивлениям. Подробный режим включается в настройках.");
            if(whirl)report.Unknown.Add("Водоворот представлен обычным ударом. Строгий удар и особые условия наведения не моделируются.");
            if(knownPacts.Any(item=>item.Effect.TypeMask!=0||item.Effect.kind=="coldPen"||item.Effect.kind=="lightningPen"))
                report.Unknown.Add("Типизированные бонусы и пробивание питомцев доступны в подробном профиле DPS.");
            var terms=new List<string>{"Суммарные бонусы старого билда"};
            double more=1, increased=0, penetration=0;
            ApplyPactDamage(knownPacts,0,(int)DamageType.Untyped,terms,ref increased,ref more,ref penetration);
            Add(report,new RangePath(new[]{DamageType.Untyped},flat,flat),main.factor/100,Math.Max(-1,s.V("inc")/100),
                more,1,s["crit"]/100,s["multi"]/100,rate,terms.ToArray(),"Без модели цели");
            return;
        }
        if(!p.Valid())throw new ArgumentException("Проверьте значения профиля DPS.");
        var ss14=p.ss14;
        if(ss14!=null&&ss14.skillId!=DamageSkills.Id(d,main)){
            report.Unknown.Add("Профиль SS14 сохранён для другого основного навыка. Использован ручной режим.");
            ss14=null;
        }
        report.CardMode=ss14!=null;
        var spellCard=ss14==null?null:DamageSkills.Spell(ss14.skillId);
        bool spell=spellCard!=null;
        bool spike=ss14!=null&&ss14.skillId==DamageSkills.FrostSpike;
        var tags=skillTags.Split(',').Select(t=>t.Trim()).ToArray();
        var mainWeapon=WeaponBasis(b.gear[4],d);
        bool useWeapon=p.weapon&&!spell&&tags.Contains("Атака");
        bool secondHand=b.gear[4]==null||!b.gear[4].IsTwoHanded(d);
        report.CachedUniqueUncertainty=GearCoverage.DependsOnCachedUnique(b,p.buildBonuses,useWeapon,secondHand);
        report.Unknown.AddRange(GearCoverage.ForDamage(b,p.buildBonuses,useWeapon,secondHand));
        var hand=new AttackHand{Ranges=p.damage,BaseRate=p.rate,Crit=p.crit,BladeCrit=p.crit};
        var hands=new[]{hand};
        var offWeapon=WeaponBasis(b.gear[9],d);
        bool dualWield=spike&&SpikeWeapon(mainWeapon)&&SpikeWeapon(offWeapon);
        var supports=spike?DamageSkills.ReadSpikeSupports(main,dualWield,report):null;
        double critInc=p.buildBonuses?s.V("critInc"):0;
        double bladeCritInc=p.buildBonuses?s.V("projectileCritInc"):0;
        bool rosa=spike&&b.PathFor(d).source=="Unsullied_Blade";
        if(rosa){
            report.Unknown.Add("Роза: Мир ртути, Крещение и остальные эффекты черт вне расчёта.");
            if(p.buildBonuses&&s.V("incSpell")!=0)
                report.Trace.Add("Непорочный клинок: обычный безусловный урон от заклинаний применяется к атаке.");
        }
        DamageRange[] spellEquipment=null;
        if(spell){
            bool direct=DamageSkills.IsDirectSpell(ss14.skillId);
            spellEquipment=direct&&p.buildBonuses?SpellEquipmentRanges(b,d,report):null;
            hand.Ranges=DamageSkills.SpellRanges(ss14,main.level,report,spellEquipment);
            hand.BaseRate=spellCard.Rate;
            report.Trace.Add(direct?"Ручной добавленный урон вводится сверх подтверждённых прибавок экипировки. Итоговый шанс крита задан вручную.":
                "Добавленный урон и итоговый крит заклинания заданы вручную.");
        }else if(p.weapon&&spike){
            var weaponSlots=dualWield?new[]{4,9}:new[]{4};
            hands=weaponSlots.Select(slot=>{
                var attack=new AttackHand{Name=Rules.Slots[slot]};
                double weaponCrit;
                attack.Ranges=ReadWeapon(b,d,tags,report,measuredRate,out attack.BaseRate,out weaponCrit,slot,true);
                if(p.weaponCrit&&weaponCrit==0)report.Unknown.Add(attack.Name+": базовый рейтинг крита не подтверждён.");
                attack.Crit=p.weaponCrit?WeaponCritChance(weaponCrit,critInc):p.crit;
                attack.BladeCrit=p.weaponCrit?WeaponCritChance(weaponCrit,critInc+bladeCritInc):p.crit;
                return attack;
            }).ToArray();
            if(b.gear[9]!=null&&(b.gear[9].IsSteamReference()||offWeapon!=null&&!SpikeWeapon(offWeapon)))
                report.Unknown.Add("Для Морозного шипа не подтверждено подходящее оружие во второй руке.");
        }else if(p.weapon){
            double weaponCrit;
            hand.Ranges=ReadWeapon(b,d,tags,report,measuredRate,out hand.BaseRate,out weaponCrit);
            if(p.weaponCrit&&weaponCrit==0)report.Unknown.Add("Базовый крит основной руки не подтверждён.");
            hand.Crit=p.weaponCrit?WeaponCritChance(weaponCrit,critInc):p.crit;
        }
        if(!spell)report.Trace.Add(hands.Length==2?"Руки чередуются. Локальные прибавки действуют на свою руку, общие входят в каждый удар.":
            p.weapon?"База из основной руки и распознанных плоских прибавок к атакам.":
            "Введённые диапазоны заменяют весь плоский урон билда.");
        report.Trace.Add(p.buildBonuses?"Суммируемый урон и скорость из билда добавляются один раз к ручным поправкам.":
            "Суммируемый урон и скорость взяты из полей профиля.");
        if(ss14==null){
            report.Limitations.Add("Покрытие отдельных ударов, условные эффекты, болезни и синергии не моделируются.");
            if(whirl)report.Unknown.Add("Водоворот — обычный удар. Строгий удар и дополнительные попадания исключены.");
            else report.Trace.Add("Коэффициент навыка задан вручную.");
        }
        if(!spell)report.Trace.Add(!p.weapon||!p.weaponCrit?"Шанс крита задан вручную.":
            spike?"Шанс крита из рейтинга каждой руки с обычными бонусами.":
            "Шанс крита из рейтинга основной руки с учтёнными глобальными бонусами.");
        double critMultiplier=p.autoCritMultiplier?(p.buildBonuses?s.V("multi"):Math.Max(100,b.@base.V("multi"))):p.critMultiplier;
        report.Trace.Add("Множитель крита "+Value(critMultiplier)+"% · "+(p.autoCritMultiplier?
            p.buildBonuses?"авто по текущему билду.":"авто по базовой характеристике, бонусы билда отключены.":"введён вручную."));

        double baseRate=hands.Average(attack=>attack.BaseRate);
        double speed=p.speed+(p.buildBonuses?s.V("speed"):0)+(supports==null?0:supports.Speed);
        if(speed< -100&&!measuredRate)report.Unknown.Add("Суммарная скорость ограничена нулём.");
        double rateNow=baseRate*Math.Max(0,1+speed/100)*(1+p.speedMore/100)*(whirl?2:1);
        bool dualOnslaught=supports!=null&&supports.DualOnslaught;
        if(dualOnslaught){
            double first=baseRate*Math.Max(0,1+(speed+20)/100)*(1+p.speedMore/100);
            double second=rateNow;
            rateNow=first>0&&second>0?2/(1/first+1/second):0;
            if(!measuredRate)report.Trace.Add("Цикл Dual Onslaught: "+Value(first)+"/с и "+Value(second)+
                "/с → "+Value(Math.Min(CalculatedActionLimit,rateNow))+" применения/с.");
            if(hands.Length==2)report.Unknown.Add("Рука первого применения Dual Onslaught неизвестна. Итог усредняет обе фазы.");
        }
        bool capped=!measuredRate&&rateNow>CalculatedActionLimit;
        if(capped)rateNow=CalculatedActionLimit;
        s["rate"]=rateNow;s["crit"]=hands.Average(attack=>attack.Crit);s["multi"]=critMultiplier;
        s["flat"]=hands.Average(attack=>attack.Ranges.Sum(x=>(x.min+x.max)/2));
        if(!measuredRate&&!dualOnslaught)report.Trace.Add("Частота "+Value(baseRate)+" × "+Value(Math.Max(0,1+speed/100))+" × "+
            Value(1+p.speedMore/100)+(whirl?" × 2 (Водоворот)":"")+
            (capped?" · предел 30/с":"")+" = "+Value(rateNow)+"/с.");
        if(s["flat"]==0){
            report.Unavailable=p.weapon?"Не удалось определить базовый урон оружия.":
                "В ручном профиле не заданы диапазоны базового урона.";
            return;
        }
        double factor=whirl?Rules.Whirl[main.level-1]/100.0:p.factor/100;
        double skillMore=1;
        List<DamageSkills.Hit> hits=null;
        DamageSkills.Hit secondary=null;
        var conversions=p.conversions;
        if(ss14!=null){
            report.Trace.Add("По карточке SS14 · уровень "+main.level+".");
            hits=DamageSkills.CompileHits(main,ss14,report,out skillMore);
            factor=spell?1:DamageSkills.AttackFactor(ss14.skillId,main.level);
            if(spell){
                var special=GuideSupports.For(b,sourceSlot);
                secondary=DamageSkills.SecondarySpellHit(ss14,report,special);
                if(ss14.skillId==DamageSkills.ScorchingBeam)skillMore*=DamageSkills.BeamGuideMore(special,report);
                if(ss14.skillId==DamageSkills.FrostBolt&&!measuredRate){
                    double condensation=1/(1+.55*(rateNow/baseRate-1));
                    report.Trace.Add("Формирование стрелы: "+Value(condensation)+" с · 55% влияния скорости. DPS рассчитан для установившейся частоты.");
                }
            }else{
                int to=(int)(ss14.skillId==DamageSkills.FrostSpike?DamageType.Cold:DamageType.Fire);
                conversions=conversions.Where(c=>c.from!=0||c.to!=to)
                    .Concat(new[]{new DamageConversion{from=0,to=to,percent=100}}).ToArray();
                report.Trace.Add("Встроенная конверсия физического урона в "+Types[to].ToLowerInvariant()+
                    " учтена один раз. Остальные направления распределяются по общим правилам.");
            }
        }
        for(int index=0;index<hands.Length;index++)
            CompileHand(report,p,hands[index],index,hands.Length,rateNow,conversions,hits,supports,
                factor,skillMore,targetResistance,knownPacts,rosa);
        if(secondary!=null){
            var component=new AttackHand{Ranges=DamageSkills.SpellRanges(ss14,main.level,report,spellEquipment,secondary),Crit=hand.Crit};
            CompileHand(report,p,component,0,1,rateNow,conversions,new List<DamageSkills.Hit>{secondary},null,
                factor,skillMore,targetResistance,knownPacts,rosa);
        }
    }

    static void CompileHand(DamageReport report,DamageProfile p,AttackHand hand,int index,int handCount,double rate,
        DamageConversion[] conversions,List<DamageSkills.Hit> hits,DamageSkills.SpikeSupports supports,double factor,
        double skillMore,double?[] targetResistance,Pactspirits.Applied[] knownPacts,bool rosa){
        var s=report.Stats;
        double critMultiplier=s.V("multi")/100;
        double bladeCritMultiplier=p.buildBonuses&&p.autoCritMultiplier?
            Math.Max(1,critMultiplier+s.V("projectileCritMulti")/100):critMultiplier;
        foreach(var packet in Convert(hand.Ranges,conversions,report)){
            double increased=p.buildBonuses?s.V("inc")/100:0;
            var groups=new Dictionary<int,double>();
            var terms=new List<string>();
            if(p.buildBonuses)terms.Add("Из билда "+Value(increased*100)+"%");
            int mask=packet.Path.Aggregate(0,(a,t)=>a|(1<<(int)t));
            if(p.buildBonuses&&report.CardMode){
                if((mask&PhysicalMask)!=0)AddTypedIncrease(s,"incPhysical","Физический урон",terms,ref increased);
                if((mask&ElementalMask)!=0)AddTypedIncrease(s,"incElemental","Стихийный урон",terms,ref increased);
                if((mask&ColdMask)!=0)AddTypedIncrease(s,"incCold","Урон холодом",terms,ref increased);
                if(rosa)AddTypedIncrease(s,"incSpell","Урон от заклинаний через Непорочный клинок",terms,ref increased);
            }
            foreach(var mod in p.modifiers.Where(m=>m.types==0||(m.types&mask)!=0)){
                if(mod.condition<0){report.Unknown.Add("Неизвестно условие «"+mod.name+"».");terms.Add(mod.name+" пропущен");continue;}
                if(mod.condition==0){terms.Add(mod.name+" выключен");continue;}
                terms.Add(mod.name+" "+Value(mod.percent)+"%"+(mod.more?" (группа "+mod.group+")":""));
                if(mod.more){
                    double current;
                    groups.TryGetValue(mod.group,out current);
                    groups[mod.group]=current+mod.percent/100;
                }else increased+=mod.percent/100;
            }
            double more=1;
            foreach(double amount in groups.Values)more*=Math.Max(0,1+amount);
            int end=(int)packet.Path.Last();
            double penetration=p.penetration[end];
            ApplyPactDamage(knownPacts,mask,end,terms,ref increased,ref more,ref penetration);
            if(increased< -1||groups.Values.Any(v=>v< -1))report.Unknown.Add("Отрицательный множитель урона ограничен нулём.");
            double? resist=targetResistance==null?p.resistance[end]:targetResistance[end];
            double mitigation=resist.HasValue?1-(resist.Value-penetration)/100:1;
            if(!resist.HasValue)report.Unknown.Add("Не задана защита цели для типа «"+Types[end]+"». Использован нейтральный множитель.");
            string defense=resist.HasValue?"Защита "+Value(resist.Value)+"%, пробивание "+Value(penetration)+"%":
                "Защита неизвестна";
            if(hits==null)
                Add(report,packet,factor,Math.Max(-1,increased),more,mitigation,hand.Crit/100,critMultiplier,rate,terms.ToArray(),defense);
            else{
                if(skillMore!=1)terms.Add("Условия навыка ×"+Value(skillMore));
                bool cycle=supports!=null&&supports.DualOnslaught;
                int phases=cycle?2:1;
                double share=1.0/(phases*handCount);
                for(int phase=0;phase<phases;phase++){
                    bool second=cycle&&(handCount==2?index!=phase:phase==1);
                    foreach(var hit in hits){
                        bool blade=supports!=null&&!hit.Melee;
                        double supportMore=supports==null?1:supports.Damage*(hit.Melee?supports.Melee:1)*(second?1.35:1);
                        string name=(hand.Name==null?"":hand.Name+" · ")+
                            (cycle?(second?"2-е применение · ":"1-е применение · "):"")+hit.Name;
                        Add(report,packet,factor,Math.Max(-1,increased),more*skillMore*supportMore,mitigation,
                            (blade?hand.BladeCrit:hand.Crit)/100,blade?bladeCritMultiplier:critMultiplier,
                            (hit.FixedRate??rate)*share,terms.ToArray(),defense,hit,name,share,
                            cycle&&handCount==2?phase:-1);
                    }
                }
            }
        }
    }

    static double WeaponCritChance(double baseChance,double increased){
        return Math.Min(100,baseChance*Math.Max(0,1+increased/100));
    }

    static void AddTypedIncrease(Stats stats,string key,string title,List<string> terms,ref double increased){
        double amount=stats.V(key);
        if(amount==0)return;
        increased+=amount/100;
        terms.Add(title+" "+Value(amount)+"%");
    }

    static void ApplyPactDamage(Pactspirits.Applied[] effects,int mask,int end,List<string> terms,
        ref double increased,ref double more,ref double penetration){
        foreach(var applied in effects){
            var effect=applied.Effect;
            if(effect.TypeMask!=0&&(mask&effect.TypeMask)==0)continue;
            switch(effect.kind){
                case "lightning":
                case "erosion":
                    increased+=effect.Value/100;
                    break;
                case "fireMore":
                case "playerMore":
                case "playerAndMinionMore":
                    more*=1+effect.Value/100;
                    break;
                case "coldPen":
                case "lightningPen":
                    int type=(int)(effect.kind=="coldPen"?DamageType.Cold:DamageType.Lightning);
                    if(end!=type)continue;
                    penetration+=effect.Value;
                    break;
                default: continue; // Global summable stats were applied by Rules.Collect.
            }
            terms.Add(applied.Pet.name+" · "+effect.Name+" +"+Value(effect.Value)+"%");
        }
    }

    static Item WeaponBasis(Gear gear,Catalog d){
        var basis=gear==null?null:gear.Basis(d);
        return basis!=null&&basis.slot==4?basis:null;
    }

    static bool SpikeWeapon(Item basis){
        return basis!=null&&basis.slot==4&&!basis.two&&(basis.pool=="One-Handed_Sword"||basis.pool=="Dagger"||basis.pool=="Claw");
    }

    internal static string SpikeWeaponIssue(Catalog catalog,Skill skill,Gear mainHand){
        if(mainHand==null||DamageSkills.Id(catalog,skill)!=DamageSkills.FrostSpike)return null;
        var basis=mainHand.Basis(catalog);
        return basis==null||SpikeWeapon(basis)?null:
            "Основная рука «"+mainHand.name+"» несовместима с навыком. "+SpikeWeaponRequirement;
    }

    internal static bool HasAddedAttackDamage(string description){
        return description.Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries)
            .Any(part=>part.Contains("урона")&&(part.EndsWith("к атакам")||part.EndsWith("к атакам и заклинаниям")));
    }

    static string MoonsDawnWeaponIssue(Catalog catalog,Skill skill,Gear mainHand,DamageReport report){
        if(DamageSkills.Id(catalog,skill)!=DamageSkills.MoonsDawn)return null;
        var basis=mainHand==null?null:mainHand.Basis(catalog);
        switch(basis==null?null:basis.pool){
            case "Wand":case "Tin_Staff":case "Cane":case "Scepter":
            case "One-Handed_Sword":case "Two-Handed_Sword":
                return null;
            case "Bow":case "Crossbow":case "Claw":case "Dagger":case "Fire_Cannon":case "Musket":case "Pistol":
            case "One-Handed_Axe":case "Two-Handed_Axe":case "One-Handed_Hammer":case "Two-Handed_Hammer":
            case "STR_Shield":case "DEX_Shield":case "INT_Shield":
                return MoonsDawnWeaponRequirement+" Выбрано: "+basis.type+".";
            default:
                report.Unknown.Add(MoonsDawnWeaponRequirement+" Совместимость оружия не подтверждена.");
                return null;
        }
    }

    static string SpectralSlashWeaponIssue(Catalog catalog,Skill skill,Gear mainHand,DamageReport report){
        if(DamageScenario.SkillId(catalog,skill)!="Spectral_Slash")return null;
        const string requirement="Удар клона требует меч, топор или молот.";
        var basis=mainHand==null?null:mainHand.Basis(catalog);
        switch(basis==null?null:basis.pool){
            case "One-Handed_Sword":case "Two-Handed_Sword":case "One-Handed_Axe":case "Two-Handed_Axe":
            case "One-Handed_Hammer":case "Two-Handed_Hammer":return null;
            case "Bow":case "Crossbow":case "Claw":case "Dagger":case "Fire_Cannon":case "Musket":case "Pistol":
            case "Wand":case "Tin_Staff":case "Cane":case "Scepter":case "STR_Shield":case "DEX_Shield":case "INT_Shield":
                return requirement+" Выбрано: "+basis.type+".";
            default:
                report.Unknown.Add(requirement+" Совместимость оружия не подтверждена.");
                return null;
        }
    }

    static DamageRange[] SpellEquipmentRanges(Build build,Catalog catalog,DamageReport report){
        var ranges=Enumerable.Range(0,5).Select(index=>new DamageRange()).ToArray();
        foreach(var item in build.gear.Where(gear=>gear!=null)){
            foreach(string part in item.Lines(catalog).SelectMany(line=>line.Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries))){
                var match=FlatLine.Match(part.Replace('ё','е'));
                if(!match.Success)continue;
                string scope=match.Groups[4].Value.Trim();
                if(scope!="к заклинаниям"&&scope!="к атакам и заклинаниям")continue;
                var range=ranges[Array.IndexOf(FlatTypes,match.Groups[3].Value)];
                range.min+=Choice.Num(match.Groups[1].Value);
                range.max+=Choice.Num(match.Groups[2].Value);
            }
        }
        for(int i=0;i<ranges.Length;i++){
            if(ranges[i].max>0)
                report.Trace.Add("Добавлено экипировкой до эффективности навыка · "+Types[i]+" "+Value(ranges[i].min)+"–"+Value(ranges[i].max)+".");
        }
        return ranges;
    }

    static DamageRange[] ReadWeapon(Build b,Catalog d,string[] tags,DamageReport report,bool measuredRate,
        out double rate,out double chance,int handSlot=4,bool spike=false){
        var ranges=Enumerable.Range(0,5).Select(i=>new DamageRange()).ToArray();
        rate=0;chance=0;
        var weapon=b.gear[handSlot];
        var basis=spike?WeaponBasis(weapon,d):weapon==null?null:weapon.Basis(d);
        if(!tags.Contains("Атака")||tags.Contains("Заклинание")||basis==null){
            report.Unknown.Add("Для этой базы нужна распознанная атака и оружие в основной руке. Укажите диапазоны вручную.");
            return ranges;
        }
        if(spike&&!SpikeWeapon(basis)){
            report.Unknown.Add(SpikeWeaponRequirement+" Укажите проверенную базу вручную.");
            return ranges;
        }
        var local=new Stats();
        foreach(string line in weapon.Lines(d))Rules.Effect(local,line,string.Join(", ",tags),1);
        rate=local.V("weaponRate")*Math.Max(0,1+local.V("localSpeed")/100);
        if(rate==0&&!measuredRate)report.Unknown.Add(Rules.Slots[handSlot]+": частота оружия не найдена.");
        foreach(string line in basis.lines){
            var m=Regex.Match(line,@"^(\d+(?:\.\d+)?) показателя крита$");
            if(m.Success)chance=Choice.Num(m.Groups[1].Value)/100;
        }
        if(spike)chance*=Math.Max(0,1+local.V("localCrit")/100);
        if(!spike&&WeaponBasis(b.gear[9],d)!=null)
            report.Unknown.Add("Попадания второй руки не моделируются.");
        for(int slot=0;slot<b.gear.Length;slot++){
            var item=b.gear[slot];
            if(item==null)continue;
            foreach(string part in item.Lines(d).SelectMany(l=>l.Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries))){
                var m=FlatLine.Match(part.Replace('ё','е'));
                if(!m.Success)continue;
                string tail=m.Groups[4].Value.Trim();
                bool localDamage=tail=="к предмету"||tail==""&&(spike||m.Groups[3].Value=="физического урона");
                if(localDamage?slot!=handSlot:tail!="к атакам"&&tail!="к атакам и заклинаниям")continue;
                int type=Array.IndexOf(FlatTypes,m.Groups[3].Value);
                double scalar=localDamage&&type==0?Math.Max(0,1+local.V("localPhys")/100):1;
                ranges[type].min+=scalar*Choice.Num(m.Groups[1].Value);
                ranges[type].max+=scalar*Choice.Num(m.Groups[2].Value);
            }
        }
        if(b.@base.V("flat")!=0||b.gear.Any(g=>g!=null&&g.mods.V("flat")!=0)||b.skills.Any(k=>k!=null&&k.mods.V("flat")!=0))
            report.Unknown.Add("Плоские поправки без типа пропущены в типизированной базе.");
        report.Limitations.Add(spike?"Условные свойства экипировки, ауры и дополнительные срабатывания вне расчёта.":
            "Сложные свойства экипировки и локальные поправки к рейтингу крита проверяйте вручную.");
        return ranges;
    }

    static IEnumerable<RangePath> Convert(DamageRange[] ranges,DamageConversion[] conversions,DamageReport report){
        var waiting=Enumerable.Range(0,5).Select(i=>new List<RangePath>()).ToArray();
        for(int i=0;i<5;i++)if(ranges[i].max>0)
            waiting[i].Add(new RangePath(new[]{(DamageType)i},ranges[i].min,ranges[i].max));
        for(int i=0;i<5;i++){
            int from=i;
            var rules=conversions.Where(c=>c.from==from&&c.percent>0).OrderBy(c=>c.to).ToArray();
            double sum=rules.Sum(c=>c.percent);
            double divisor=Math.Max(100,sum);
            foreach(var packet in waiting[i]){
                if(sum<divisor)yield return packet.Part(1-sum/divisor);
                foreach(var rule in rules){
                    double effective=rule.percent/divisor;
                    var part=packet.Part(effective,rule.to);
                    waiting[rule.to].Add(part);
                    report.Trace.Add(PathText(part.Path)+" · "+Value(effective*100)+"% (введено "+Value(rule.percent)+"%).");
                }
            }
        }
    }

    static void Add(DamageReport report,RangePath path,double factor,double increased,double more,
        double mitigation,double crit,double multiplier,double rate,string[] terms,string defense,DamageSkills.Hit hit=null,
        string hitName=null,double share=1,int phase=-1){
        report.Packets.Add(new DamagePacket{Path=path.Path,Modifiers=terms,Defense=defense,HitName=hitName,ActionShare=share,
            Phase=phase,FixedRate=hit!=null&&hit.FixedRate.HasValue,Input=new DamageHit{
            Min=path.Min,Max=path.Max,Factor=factor,Increased=increased,More=more,Mitigation=mitigation,
            Crit=crit,CritMultiplier=multiplier,Actions=rate,Hits=hit==null?1:hit.Count,
            HitChance=hit==null?1:hit.Chance,Uptime=1,Overlap=hit==null?1:hit.Weight
        }});
    }

    public static string PathText(DamageType[] path){return string.Join(" → ",path.Select(x=>Types[(int)x]));}
    static string Value(double n){return n.ToString("0.####",System.Globalization.CultureInfo.InvariantCulture);}
}
}
