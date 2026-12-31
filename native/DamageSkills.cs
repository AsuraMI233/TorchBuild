using System;
using System.Collections.Generic;
using System.Linq;

namespace TorchBuild {
static class DamageSkills {
    public const int FrostBolt=7349, FrostSpike=7054, BlazingBullet=7173;
    public const int IceLances=7065, ScorchingBeam=7072, MoonsDawn=7351;
    public const string Resonance="Blazing_Bullet_Dual_Resonance_Noble";
    public const string ResonanceName="Пылающий снаряд: двойной резонанс";
    const string Haunt="Haunt";

    // SS14 Progression, levels 1–20. Values are from the three skill cards.
    static readonly int[,] Bolt={
        {8,13,141},{10,14,143},{13,19,145},{18,27,148},{23,34,150},
        {28,42,152},{33,49,154},{42,62,157},{55,82,159},{67,101,161},
        {88,132,163},{105,157,166},{128,192,168},{153,229,170},{183,275,172},
        {261,391,174},{311,467,177},{434,651,179},{656,984,181},{792,1188,183}
    };
    static readonly int[] Spike={149,151,154,157,159,162,165,168,170,173,176,179,181,184,187,190,192,195,198,201};
    static readonly int[] Bullet={82,84,86,88,90,92,94,96,98,100,102,104,106,108,110,112,114,116,118,121};
    // https://tlidb.com/en/Ice_Lances · direct component, SS14 levels 1–20.
    static readonly int[,] Lances={
        {11,16,177},{12,18,179},{16,24,182},{22,33,185},{29,43,188},
        {35,53,190},{41,62,193},{52,78,196},{69,103,199},{84,127,202},
        {110,165,204},{131,196,207},{160,241,210},{191,286,213},{229,344,216},
        {326,490,218},{389,584,221},{543,815,224},{821,1232,227},{991,1487,229}
    };

    // https://tlidb.com/en/Scorching_Beam · direct component, SS14 levels 1–20.
    static readonly int[,] Beam={
        {2,4,38},{2,4,38},{3,5,38},{4,7,39},{5,10,39},
        {6,12,39},{7,13,39},{9,17,39},{12,22,39},{14,27,40},
        {19,35,40},{22,41,40},{27,50,40},{32,59,40},{38,70,40},
        {53,98,41},{63,116,41},{87,161,41},{130,241,41},{156,289,41}
    };

    // https://tlidb.com/en/Moons_Dawn · direct component, SS14 levels 1–20.
    static readonly int[,] Moon={
        {3,5,56},{4,6,56},{5,8,57},{7,11,58},{8,14,59},
        {10,17,60},{12,20,61},{15,26,62},{20,34,63},{25,42,63},
        {32,54,64},{39,64,65},{47,79,66},{56,94,67},{68,113,68},
        {96,161,69},{115,191,70},{160,267,70},{242,404,71},{292,487,72}
    };

    // SS14 skill-damage row 462 (TLI Companion), cross-checked against the TLIDB damage ranges.
    static readonly int[,] BeamExplosion={
        {6,11,114},{7,12,115},{9,16,115},{12,22,116},{16,29,116},
        {19,35,117},{22,40,117},{27,51,118},{36,66,118},{43,81,119},
        {56,104,119},{66,123,120},{80,149,120},{95,176,121},{113,209,121},
        {159,295,122},{188,349,122},{260,483,123},{390,724,123},{467,867,124}
    };

    // SS14 skill-damage row 1302 (TLI Companion), cross-checked against the TLIDB damage ranges.
    static readonly int[,] SecondaryMoon={
        {2,3,28},{2,3,28},{2,4,29},{3,5,29},{4,7,30},
        {5,9,30},{6,10,30},{8,13,31},{10,17,31},{12,21,32},
        {16,27,32},{19,32,33},{24,39,33},{28,47,33},{34,56,34},
        {48,80,34},{57,96,35},{80,134,35},{121,202,36},{146,244,36}
    };

    internal sealed class SpellCard {
        public readonly DamageType Type;
        public readonly double Rate;
        public readonly int[,] Progression,Secondary;
        public readonly string HitName,Missing;
        public SpellCard(DamageType type,double rate,int[,] progression,string hitName=null,string missing=null,int[,] secondary=null){
            Type=type;Rate=rate;Progression=progression;HitName=hitName;Missing=missing;Secondary=secondary;
        }
    }

    static readonly Dictionary<int,SpellCard> Spells=new Dictionary<int,SpellCard>{
        {FrostBolt,new SpellCard(DamageType.Cold,1.54,Bolt)},
        {IceLances,new SpellCard(DamageType.Cold,1.54,Lances,"Прямое попадание ледяного копья",
            "Ледяные копья: учтён один прямой удар. Прыжки, перекрытие и особые условия не подтверждены.")},
        {ScorchingBeam,new SpellCard(DamageType.Fire,3,Beam,"Прямое попадание луча",
            "Обжигающий луч: учтён прямой луч. Частота попаданий взрыва или его перекрытие не подтверждены.",BeamExplosion)},
        {MoonsDawn,new SpellCard(DamageType.Physical,1.25,Moon,"Попадание основного лунного клинка",
            "Лунный рассвет: учтён основной клинок. Число или вес попаданий вторичных клинков не подтверждены.",SecondaryMoon)}
    };

    internal static SpellCard Spell(int id){
        SpellCard data;
        return Spells.TryGetValue(id,out data)?data:null;
    }

    internal static bool IsDirectSpell(int id){return id!=FrostBolt&&Spells.ContainsKey(id);}

    internal static DamageProfile PublicGuideProfile(Catalog catalog,Build build){
        int id=Id(catalog,build.skills[0]);
        if(id==FrostSpike)return ImportedSpikeProfile(catalog,build);
        return Spell(id)!=null?new DamageProfile{ss14=new DamageSs14{skillId=id},weapon=false,weaponCrit=false,
            autoCritMultiplier=true}:null;
    }

    // Card tiers are numbered 0 (highest) to 2.
    static readonly int[,] ResonanceChance={{60,65},{54,57},{49,51}};

    public static bool Supported(int id){return Spells.ContainsKey(id)||id==FrostSpike||id==BlazingBullet;}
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
            case "Ice_Lances":return IceLances;
            case "Scorching_Beam":return ScorchingBeam;
            case "Moons_Dawn":return MoonsDawn;
            case "Frost_Spike":return FrostSpike;
            case "Blazing_Bullet":return BlazingBullet;
            default:return 0;
        }
    }

    internal sealed class Hit {
        public readonly string Name;
        public readonly double Count, Chance, Weight;
        public readonly bool Melee;
        public readonly double? FixedRate;
        public Hit(string name,double count=1,double chance=1,double weight=1,bool melee=false,double? fixedRate=null){
            Name=name;Count=count;Chance=chance;Weight=weight;Melee=melee;FixedRate=fixedRate;
        }
    }

    internal sealed class SpikeSupports {
        public double Damage=1,Melee=1,Speed;
        public bool DualOnslaught;
    }

    internal static bool HasHaunt20(Skill skill){
        var link=skill.links.FirstOrDefault(x=>x!=null&&x.id==Haunt);
        return link!=null&&link.level==20;
    }

    internal static SpikeSupports ReadSpikeSupports(Skill skill,bool dualWield,DamageReport report){
        var result=new SpikeSupports();
        foreach(var link in skill.links.Where(x=>x!=null).GroupBy(x=>x.id).Select(x=>x.First())){
            switch(link.id){
                case "Willpower":
                    report.Unknown.Add("Willpower: число слоёв при неподвижности не задано.");
                    continue;
                case Haunt:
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
                case Haunt:
                    result.Damage*=1.008;
                    report.Trace.Add("Haunt ×1,008 к урону.");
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

    public static DamageRange[] SpellRanges(DamageSs14 profile,int level,DamageReport report,DamageRange[] equipment=null,
        Hit secondary=null){
        var row=level-1;
        var card=Spell(profile.skillId);
        int[,] progression=secondary==null?card.Progression:card.Secondary;
        double effectiveness=progression[row,2]/100.0;
        var ranges=profile.added.Select((range,index)=>new DamageRange{
            min=(range.min+(equipment==null?0:equipment[index].min))*effectiveness,
            max=(range.max+(equipment==null?0:equipment[index].max))*effectiveness
        }).ToArray();
        int type=(int)card.Type;
        ranges[type].min+=progression[row,0];
        ranges[type].max+=progression[row,1];
        report.Trace.Add((secondary==null?"":secondary.Name+" · ")+DamageCalculator.Types[type]+
            " по карточке "+progression[row,0]+"–"+progression[row,1]+
            " · эффективность добавленного урона "+progression[row,2]+"%.");
        return ranges;
    }

    internal static Hit SecondarySpellHit(DamageSs14 profile,DamageReport report,GuideSupport[] supports){
        if(profile.skillId!=MoonsDawn&&profile.skillId!=ScorchingBeam)return null;
        if(profile.skillId==MoonsDawn){
            if(profile.moonSecondaryHits==0){report.Trace.Add("Попадания вторичных лунных клинков · 0.");return null;}
            if(profile.moonSecondaryHits.HasValue&&profile.moonSecondaryWeight.HasValue)
                return new Hit("Вторичный лунный клинок",profile.moonSecondaryHits.Value,weight:profile.moonSecondaryWeight.Value/100);
        }else{
            report.Limitations.Add(profile.beamChannelStacks.HasValue?
                "Пресет предполагает непрерывный канал, один слой за действие и попадание каждого взрыва по выбранной цели.":
                "В ручном режиме частота следует введённым попаданиям. Из числа стаков она не выводится.");
            double? frequency=profile.beamExplosionsPerSecond??profile.beamExplosionsPerAction;
            if(profile.beamChannelStacks.HasValue){
                if(supports.Any(link=>link.id==GuideSupports.Supercharge)){
                    report.Unknown.Add("Supercharge: упрощённый непрерывный канал отключён. Укажите фактические попадания взрыва.");
                    return null;
                }
                if(profile.beamChannelStacks!=3&&supports.Any(link=>link.id==GuideSupports.Immolate)){
                    report.Unknown.Add("Immolate меняет частоту взрывов. Выберите условие с 3 слоями или ручную частоту.");
                    return null;
                }
                frequency=1.0/profile.beamChannelStacks.Value;
                report.Trace.Add("Условный непрерывный канал · 1 слой на действие · 1 попадание взрыва на "+
                    profile.beamChannelStacks.Value+" действия при попадании по цели.");
            }
            if(frequency==0){report.Trace.Add("Попадания взрывов луча · 0.");return null;}
            if(frequency.HasValue&&profile.beamExplosionOverlap.HasValue){
                double weight=profile.beamExplosionOverlap.Value?.70:1;
                report.Trace.Add("Вес взрыва · "+(profile.beamExplosionOverlap.Value?"70% при подтверждённом перекрытии.":"100% без перекрытия."));
                if(profile.beamExplosionsPerSecond.HasValue){
                    report.Trace.Add("Частота взрывов задана за весь интервал. Средний урон за действие луча показан отдельно.");
                    return new Hit("Взрыв обжигающего луча",weight:weight,fixedRate:frequency.Value);
                }
                return new Hit("Взрыв обжигающего луча",frequency.Value,weight:weight);
            }
        }
        report.Unknown.Add(Spell(profile.skillId).Missing);
        return null;
    }

    internal static double BeamGuideMore(GuideSupport[] supports,DamageReport report){
        double more=1;
        foreach(var link in supports){
            if(link.rank==3)more*=1.08;
            else if(link.rank==5)more*=1.20;
            else if(link.rank!=1)report.Unknown.Add("Ранговый множитель особой поддержки луча не подтверждён.");
            if(link.id==GuideSupports.Immolate&&link.roll.HasValue){
                more*=1+link.roll.Value/100;
                report.Trace.Add("Immolate · подтверждённый бонус урона "+Choice.Str(link.roll.Value)+"%.");
            }
            if(link.id==GuideSupports.Supercharge)
                report.Unknown.Add("Supercharge · бонус за слои зависит от канала. Он пропущен до подтверждения условий.");
            else if(!link.roll.HasValue)report.Unknown.Add("Immolate · ролл дополнительного урона не подтверждён.");
        }
        return more;
    }

    public static double AttackFactor(int id,int level){return (id==FrostSpike?Spike:Bullet)[level-1]/100.0;}

    public static List<Hit> CompileHits(Skill skill,DamageSs14 p,DamageReport report,out double more){
        more=1;
        var hits=new List<Hit>();
        report.Limitations.Add("Болезни, особые эффекты героя, экипировки и сезонные синергии требуют отдельной проверки.");
        bool resonance=skill.links[4]!=null&&skill.links[4].id==Resonance;
        if(p.skillId!=FrostSpike&&skill.links.Where((link,index)=>link!=null&&!(index==4&&resonance&&p.skillId==BlazingBullet)).Any())
            report.Unknown.Add("Особые эффекты связанных поддержек автоматически не добавлены. Введите подтверждённые поправки.");
        if(IsDirectSpell(p.skillId)){
            var card=Spell(p.skillId);
            hits.Add(new Hit(card.HitName));
            if(p.skillId==IceLances){
                if(!p.iceExtraHits.HasValue||p.iceExtraHits>1&&!p.iceExtraWeight.HasValue)
                    report.Unknown.Add(card.Missing);
                else if(p.iceExtraHits>0){
                    double weight=p.iceExtraHits==1?.8:p.iceExtraWeight.Value/100;
                    hits.Add(new Hit("Повторные попадания ледяных копий",p.iceExtraHits.Value,weight:weight));
                }else report.Trace.Add("Повторные попадания по той же цели · 0.");
            }
            return hits;
        }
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
            int blades=p.BladeLimit;
            if(!p.frostbite.HasValue)report.Unknown.Add("Frostbite неизвестен. Условные бонусы пропущены.");
            else report.Trace.Add("Frostbite "+p.frostbite.Value+" · порог 30 "+(p.frostbite>=30?"достигнут":"не достигнут")+
                " · порог 60 "+(p.frostbite>=60?"достигнут":"не достигнут")+".");
            more=(p.frostbite>=30?1.10:1)*(1+.08*(blades-2));
            int count=Count(p.hits,blades,0,"Попадания лезвий",report);
            report.Trace.Add("Лезвий выпущено при уколе: "+blades+" · попаданий в сценарии: "+count+".");
            hits.Add(new Hit("Игрок · Укол",melee:true));
            AddScenario(hits,"Игрок · Ледяное лезвие",count,p.hitWeight,report);
            if(HasHaunt20(skill))AddShadowHits(hits,p,report);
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

    static void AddShadowHits(List<Hit> hits,DamageSs14 p,DamageReport report){
        int count=Count(p.shadowHits,2,0,"Попадания теней Haunt",report);
        if(count==2&&!p.shadowSimultaneous.HasValue){
            report.Unknown.Add("Haunt: одновременность попаданий теней неизвестна. Попадания второй тени пропущены.");
            count=1;
        }
        for(int i=1;i<=count;i++){
            string name="Тень "+i;
            double overlap=i==2&&p.shadowSimultaneous==true?.30:1;
            hits.Add(new Hit(name+" · Укол",weight:overlap,melee:true));
            int blades=Count(i==1?p.shadowBladeHits1:p.shadowBladeHits2,p.BladeLimit,0,name+" · попадания лезвий",report);
            AddScenario(hits,name+" · Ледяное лезвие",blades,p.hitWeight,report,overlap);
        }
    }

    static int Count(int? input,int maximum,int fallback,string label,DamageReport report){
        if(!input.HasValue){
            report.Unknown.Add(label+": покрытие неизвестно. В расчёте "+fallback+".");
            return fallback;
        }
        if(input.Value>maximum)throw new ArgumentException(label+": число попаданий выше числа доступных снарядов или взрывов.");
        return input.Value;
    }

    static void AddScenario(List<Hit> hits,string name,int count,double? weight,DamageReport report,double overlap=1){
        if(count==0)return;
        if(!weight.HasValue){
            report.Unknown.Add(name+": укажите вес попадания для этого сценария. Урон пропущен.");
            return;
        }
        hits.Add(new Hit(name,count,weight:overlap*weight.Value/100));
    }
}
}
