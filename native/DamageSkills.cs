using System;
using System.Collections.Generic;
using System.Linq;

namespace TorchBuild {
static class DamageSkills {
    public const int FrostBolt=7349, FrostSpike=7054, BlazingBullet=7173;
    public const string Resonance="Blazing_Bullet_Dual_Resonance_Noble";
    public const string ResonanceName="Пылающий снаряд: двойной резонанс";

    // SS14 Progression, levels 1–20. Values are from the three skill cards.
    static readonly int[,] Bolt={
        {8,13,141},{10,14,143},{13,19,145},{18,27,148},{23,34,150},
        {28,42,152},{33,49,154},{42,62,157},{55,82,159},{67,101,161},
        {88,132,163},{105,157,166},{128,192,168},{153,229,170},{183,275,172},
        {261,391,174},{311,467,177},{434,651,179},{656,984,181},{792,1188,183}
    };
    static readonly int[] Spike={149,151,154,157,159,162,165,168,170,173,176,179,181,184,187,190,192,195,198,201};
    static readonly int[] Bullet={82,84,86,88,90,92,94,96,98,100,102,104,106,108,110,112,114,116,118,121};
    // Card tiers are numbered 0 (highest) to 2.
    static readonly int[,] ResonanceChance={{60,65},{54,57},{49,51}};

    public static bool Supported(int id){return id==FrostBolt||id==FrostSpike||id==BlazingBullet;}
    internal static DamageProfile ImportedSpikeProfile(Catalog catalog,Build build){
        var profile=new DamageProfile{ss14=new DamageSs14{skillId=FrostSpike},
            autoCritMultiplier=true,critMultiplier=Rules.Collect(build,catalog).V("multi")};
        return profile.Valid()?profile:null;
    }

    public static int Id(Catalog catalog,Skill skill){
        if(skill==null)return 0;
        var def=catalog.mechanics.Find(skill.name);
        if(def==null)return 0;
        switch(def.id){
            case "Homing_Frost_Bolt":return FrostBolt;
            case "Frost_Spike":return FrostSpike;
            case "Blazing_Bullet":return BlazingBullet;
            default:return 0;
        }
    }

    internal sealed class Hit {
        public readonly string Name;
        public readonly double Count, Chance, Weight;
        public readonly bool Melee;
        public Hit(string name,double count=1,double chance=1,double weight=1,bool melee=false){
            Name=name;Count=count;Chance=chance;Weight=weight;Melee=melee;
        }
    }

    internal sealed class SpikeSupports {
        public double Damage=1,Melee=1,Speed;
        public bool DualOnslaught;
    }

    internal static SpikeSupports ReadSpikeSupports(Skill skill,bool dualWield,DamageReport report){
        var result=new SpikeSupports();
        foreach(var link in skill.links.Where(x=>x!=null).GroupBy(x=>x.id).Select(x=>x.First())){
            switch(link.id){
                case "Willpower":
                    report.Unknown.Add("Willpower: число слоёв при неподвижности не задано.");
                    continue;
                case "Haunt":
                case "Steamroll":
                case "Multiple_Projectiles":
                case "Dual_Onslaught":
                    if(link.level!=20){
                        report.Unknown.Add(link.id+": коэффициент подтверждён только для поддержки 20-го уровня.");
                        continue;
                    }
                    break;
                default:
                    report.Unknown.Add(link.id+": эффект связанной поддержки вне расчёта.");
                    continue;
            }
            // SS14 cards: 7452, 7443, 7401, 7633.
            switch(link.id){
                case "Haunt":
                    result.Damage*=1.008;
                    report.Trace.Add("Haunt ×1,008 к урону.");
                    report.Unknown.Add("Haunt: попадания двух дополнительных теней не подтверждены.");
                    break;
                case "Steamroll":
                    result.Melee=1.38;
                    result.Speed=-20;
                    report.Trace.Add("Steamroll: укол ×1,38, скорость атаки −20 п.п.");
                    break;
                case "Multiple_Projectiles":
                    result.Damage*=1.15;
                    report.Trace.Add("Multiple Projectiles ×1,15 к урону. Число лезвий определяется Морозным шипом.");
                    break;
                case "Dual_Onslaught":
                    result.DualOnslaught=dualWield;
                    if(dualWield)
                        report.Trace.Add("Dual Onslaught: первое применение +20 п.п. скорости, второе ×1,35 к урону.");
                    else report.Trace.Add("Dual Onslaught требует подтверждённого парного оружия.");
                    break;
            }
        }
        return result;
    }

    public static DamageRange[] SpellRanges(DamageSs14 profile,int level,DamageReport report){
        var row=level-1;
        double effectiveness=Bolt[row,2]/100.0;
        var ranges=profile.added.Select(x=>new DamageRange{min=x.min*effectiveness,max=x.max*effectiveness}).ToArray();
        ranges[(int)DamageType.Cold].min+=Bolt[row,0];
        ranges[(int)DamageType.Cold].max+=Bolt[row,1];
        report.Trace.Add("Холод по карточке "+Bolt[row,0]+"–"+Bolt[row,1]+" · эффективность добавленного урона "+Bolt[row,2]+"%.");
        return ranges;
    }

    public static double AttackFactor(int id,int level){return (id==FrostSpike?Spike:Bullet)[level-1]/100.0;}

    public static List<Hit> CompileHits(Skill skill,DamageSs14 p,DamageReport report,out double more){
        more=1;
        var hits=new List<Hit>();
        report.Limitations.Add("Болезни, особые эффекты героя, экипировки и сезонные синергии требуют отдельной проверки.");
        bool resonance=skill.links[4]!=null&&skill.links[4].id==Resonance;
        if(p.skillId!=FrostSpike&&skill.links.Where((link,index)=>link!=null&&!(index==4&&resonance&&p.skillId==BlazingBullet)).Any())
            report.Unknown.Add("Особые эффекты связанных поддержек автоматически не добавлены. Введите подтверждённые поправки.");
        if(p.skillId==FrostBolt){
            int bolts=1+Math.Min(2,(p.projectileBonus??0)/2);
            int count=Count(p.hits,bolts,1,"Попадания стрел",report);
            if(!p.projectileBonus.HasValue)report.Unknown.Add("Бонус количества снарядов неизвестен. Сценарий использует одну выпущенную стрелу.");
            if(!p.unfired.HasValue)report.Unknown.Add("Запас невыпущенных стрел неизвестен. Бонус запаса пропущен.");
            more=1+.04*Math.Min(6,p.unfired??0);
            report.Trace.Add("Стрел выпущено за применение: "+bolts+" · попаданий по цели: "+count+".");
            if(count>0)hits.Add(new Hit("Первая стрела"));
            if(count>1)hits.Add(new Hit("Повторные стрелы",count-1,weight:.6));
            return hits;
        }
        if(p.skillId==FrostSpike){
            int bonus=p.frostbite>=60?1:0;
            if(!p.frostbite.HasValue)report.Unknown.Add("Frostbite неизвестен. Условные бонусы пропущены.");
            else report.Trace.Add("Frostbite "+p.frostbite.Value+" · порог 30 "+(p.frostbite>=30?"достигнут":"не достигнут")+
                " · порог 60 "+(p.frostbite>=60?"достигнут":"не достигнут")+".");
            more=(p.frostbite>=30?1.10:1)*(1+.08*bonus);
            int count=Count(p.hits,2+bonus,0,"Попадания лезвий",report);
            report.Trace.Add("Лезвий выпущено при уколе: "+(2+bonus)+" · попаданий в сценарии: "+count+".");
            hits.Add(new Hit("Укол",melee:true));
            AddScenario(hits,"Ледяное лезвие",count,p.hitWeight,report);
            return hits;
        }

        int pierces=2+(p.extraPierces??0);
        if(!p.extraPierces.HasValue)report.Unknown.Add("Дополнительные пробития неизвестны. Учтены два встроенных.");
        more=1+.07*pierces;
        if(resonance&&skill.links[4].level!=5){
            report.Unknown.Add("Dual Resonance подтверждена в пятом слоте, но коэффициент уровня подтверждён для уровня 5.");
        }else if(resonance)more*=1.20;
        else if(p.resonanceChance.HasValue||p.resonanceTier.HasValue)
            report.Unknown.Add("Условия Dual Resonance пропущены: поддержка в пятом слоте не подтверждена.");

        if(!resonance&&!p.projectileBonus.HasValue)
            report.Unknown.Add("Бонус количества снарядов неизвестен. Сценарий использует один снаряд.");
        int projectiles=resonance?1:1+(p.projectileBonus??0);
        int direct=Count(p.directHits,projectiles,1,"Прямые попадания",report);
        int explosions=Count(p.hits,pierces*projectiles,0,"Попадания взрывов",report);
        report.Trace.Add("Выпущено снарядов: "+projectiles+" · прямых попаданий в сценарии: "+direct+
            " · попаданий взрывов: "+explosions+" · пробитий: "+pierces+".");
        if(direct>0)hits.Add(new Hit("Прямое попадание"));
        AddScenario(hits,"Повторное прямое попадание",Math.Max(0,direct-1),p.directWeight,report);
        AddScenario(hits,"Взрыв при пробитии",explosions,p.hitWeight,report);
        if(resonance&&explosions>0){
            if(!p.resonanceTier.HasValue||!p.resonanceChance.HasValue){
                report.Unknown.Add("Для вторичного взрыва Dual Resonance укажите тир и фактический шанс.");
            }else{
                int tier=p.resonanceTier.Value;
                double chance=p.resonanceChance.Value;
                if(!DamageProfile.Between(chance,ResonanceChance[tier,0],ResonanceChance[tier,1]))
                    throw new ArgumentException("Шанс вторичного взрыва Dual Resonance вне диапазона выбранного тира.");
                if(p.hitWeight.HasValue){
                    // The explicit scenario assumes that secondary rolls are independent.
                    double probability=chance/100;
                    double first=1-Math.Pow(1-probability,explosions);
                    double weight=p.hitWeight.Value/100;
                    hits.Add(new Hit("Первый вторичный взрыв Dual Resonance",chance:first,weight:weight));
                    if(explosions>1){
                        report.Trace.Add("Сценарий Dual Resonance предполагает независимые срабатывания вторичных взрывов.");
                        hits.Add(new Hit("Повторные вторичные взрывы Dual Resonance",
                            count:Math.Max(0,explosions*probability-first),weight:.5*weight));
                    }
                }
            }
        }
        return hits;
    }

    static int Count(int? input,int maximum,int fallback,string label,DamageReport report){
        if(!input.HasValue){
            report.Unknown.Add(label+": покрытие неизвестно. В расчёте "+fallback+".");
            return fallback;
        }
        if(input.Value>maximum)throw new ArgumentException(label+": число попаданий выше числа доступных снарядов или взрывов.");
        return input.Value;
    }

    static void AddScenario(List<Hit> hits,string name,int count,double? weight,DamageReport report){
        if(count==0)return;
        if(!weight.HasValue){
            report.Unknown.Add(name+": укажите вес попадания для этого сценария. Урон пропущен.");
            return;
        }
        hits.Add(new Hit(name,count,weight:weight.Value/100));
    }
}
}
