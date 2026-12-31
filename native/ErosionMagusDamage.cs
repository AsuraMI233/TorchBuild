using System;
using System.Collections.Generic;
using System.Linq;

namespace TorchBuild {
sealed class ErosionMagusProfile {
    public double? min,max,resistance;
    public int? level,bleakGrassLevel,worldOfThornsLevel,bleakGrassDebuffStacks;
    public double? scatteredMudHitsPerSecond,bleakGrassHitsPerSecond,worldOfThornsFirstHitsPerSecond,
        worldOfThornsSecondHitsPerSecond,paybackHitShare;
    public bool? paybackStage4;

    public bool Valid(){
        return min.HasValue==max.HasValue&&(!min.HasValue||
            DamageProfile.Between(min.Value,0,1e12)&&DamageProfile.Between(max.Value,min.Value,1e12))&&
            (!resistance.HasValue||DamageProfile.Between(resistance.Value,-400,100))&&
            new[]{level,bleakGrassLevel,worldOfThornsLevel}.All(value=>!value.HasValue||value>=1&&value<=20)&&
            new[]{scatteredMudHitsPerSecond,bleakGrassHitsPerSecond,worldOfThornsFirstHitsPerSecond,worldOfThornsSecondHitsPerSecond}
                .All(value=>!value.HasValue||DamageProfile.Between(value.Value,0,1000))&&
            (!paybackHitShare.HasValue||DamageProfile.Between(paybackHitShare.Value,0,100))&&
            (!bleakGrassDebuffStacks.HasValue||bleakGrassDebuffStacks>=0&&bleakGrassDebuffStacks<=4)&&
            (worldOfThornsSecondHitsPerSecond??0)<=(worldOfThornsFirstHitsPerSecond??0);
    }
}

static partial class DamageCalculator {
    // SS14 Scattered Mud, skill 7215: https://tlidb.com/en/Scattered_Mud
    const double ScatteredMudRate=1.25;
    // Minion progression, SS14 levels 1–60: https://tlidb.com/en/Summon_Erosion_Magus
    static readonly int[] ErosionMagusBase={10,12,16,20,24,28,34,40,48,58,66,74,84,96,108,124,150,180,220,300};
    static readonly int[] ScatteredMud={67,69,71,72,74,76,78,80,82,84,86,88,90,92,93,95,97,99,101,100};
    // SS14: https://tlidb.com/en/Bleak_Grass and https://tlidb.com/en/World_of_Thorns.
    static readonly int[] BleakGrass={108,111,113,116,118,121,124,126,129,131,134,138,141,144,147,150,153,156,160,162};
    static readonly int[] WorldOfThorns={613,704,799,898,1001,1107,1218,1333,1452,1577,1706,1839,1978,2020,2064,2108,2153,2200,2247,2298};

    public static DamageReport EvaluateErosionMagus(Catalog catalog,Build build,ErosionMagusProfile profile){
        var report=CompileErosionMagus(catalog,build,profile);
        return report==null?null:EvaluateReports(new[]{report})[0];
    }

    static DamageReport CompileErosionMagus(Catalog catalog,Build build,ErosionMagusProfile profile){
        var definition=catalog.mechanics.Find("Summon_Erosion_Magus");
        if(definition==null)return null;
        int[] slots=Enumerable.Range(5,4)
            .Where(slot=>build.skills[slot]!=null&&build.skills[slot].name==definition.name).ToArray();
        if(slots.Length==0)return null;
        var report=new DamageReport{CardMode=true,Stats=new Dictionary<string,double>()};
        report.Error=BuildRules.CalculationIssue(build);
        if(report.Error!=null)return report;
        if(slots.Length!=1){
            report.Unavailable="Для Scattered Mud нужен один однозначно распознанный пассивный призыв.";
            return report;
        }
        if(profile!=null&&!profile.Valid()){
            report.Error="Проверьте диапазон урона, уровень Scattered Mud и сопротивление эрозии.";
            return report;
        }
        int summonLevel=build.skills[slots[0]].level;
        int? specifiedLevel=profile==null?null:profile.level;
        int level=specifiedLevel??summonLevel;
        if(level<1||level>ScatteredMud.Length){
            report.Unavailable="Уровень Scattered Mud вне подтверждённой прогрессии 1–20.";
            return report;
        }
        double? manualMin=profile==null?null:profile.min;
        double? manualMax=profile==null?null:profile.max;
        double? resistance=profile==null?null:profile.resistance;
        if(!manualMin.HasValue&&(summonLevel<1||summonLevel>60)){
            report.Unavailable="Уровень призыва вне подтверждённой прогрессии 1–60 для базы духа.";
            return report;
        }
        double min=manualMin??ErosionMagusBase[Math.Min(summonLevel,ErosionMagusBase.Length)-1];
        double max=manualMax??min;
        if(!specifiedLevel.HasValue)
            report.Unknown.Add("Уровень Scattered Mud не задан. Для оценки взят уровень пассивного камня ("+level+").");
        report.Trace.Add((manualMin.HasValue?"Ручная абсолютная база духа":"Табличная база призыва · ур. "+summonLevel)+
            " · "+Value(min)+"–"+Value(max)+".");
        var settings=profile??new ErosionMagusProfile();
        double scatteredRate=settings.scatteredMudHitsPerSecond??ScatteredMudRate;
        double bleakRate=settings.bleakGrassHitsPerSecond??0;
        double thornRate=settings.worldOfThornsFirstHitsPerSecond??0;
        double secondThornRate=settings.worldOfThornsSecondHitsPerSecond??0;
        int bleakLevel=settings.bleakGrassLevel??summonLevel;
        int thornLevel=settings.worldOfThornsLevel??summonLevel;
        if(bleakRate>0&&(bleakLevel<1||bleakLevel>20)||thornRate>0&&(thornLevel<1||thornLevel>20)){
            report.Error="Для дополнительных действий укажите подтверждённый уровень 1–20.";
            return report;
        }

        if(!settings.scatteredMudHitsPerSecond.HasValue)
            report.Unknown.Add("Scattered Mud · использован условный базовый сценарий 1,25 попадания/с. При замене ударов укажите реальную частоту, включая 0.");
        if(!settings.bleakGrassHitsPerSecond.HasValue)report.Unknown.Add("Bleak Grass · частота контактов и взрывов неизвестна.");
        if(!settings.worldOfThornsFirstHitsPerSecond.HasValue||thornRate>0&&!settings.worldOfThornsSecondHitsPerSecond.HasValue)
            report.Unknown.Add("World of Thorns · частота первого или повторного попадания неизвестна.");
        if(!settings.paybackHitShare.HasValue)report.Unknown.Add("Withering Payback · доля попаданий под баффом неизвестна. Бафф пропущен.");
        if(thornRate>0&&settings.paybackHitShare>0&&!settings.paybackStage4.HasValue)
            report.Unknown.Add("Withering Payback · Stage 4 не подтверждён. Условный бонус ультимейта пропущен.");
        if(!resistance.HasValue)report.Unknown.Add("Сопротивление эрозии неизвестно. Для оценки использована нейтральная цель.");
        report.Limitations.Add("Это оценка одного духа. Бонусы и DPS игрока, ротация и замер боевого сценария сюда не входят.");

        double supportMore=1,duration=6;
        foreach(var link in GuideSupports.For(build,slots[0])){
            report.Trace.Add(GuideSupports.Describe(link));
            if(link.rank==3)supportMore*=1.08;
            else if(link.rank==5)supportMore*=1.20;
            else if(link.rank!=1)report.Unknown.Add("Ранговый множитель этой поддержки духа не подтверждён.");
            if(link.id==GuideSupports.Malady&&link.roll.HasValue)supportMore*=1+link.roll.Value/100;
            if(link.id==GuideSupports.FrequentQuake&&link.roll.HasValue)duration*=1+link.roll.Value/100;
            if(!link.roll.HasValue)report.Unknown.Add("Ролл особой поддержки духа не подтверждён.");
        }
        if(GuideSupports.For(build,slots[0]).Length>0)
            report.Unknown.Add("Условные срабатывания и скорость особых поддержек не переводятся в частоту автоматически.");
        report.Trace.Add("Withering Payback · действует "+Value(duration)+" с. Долю попаданий под баффом задаёт пользователь.");
        if(!settings.bleakGrassDebuffStacks.HasValue)
            report.Unknown.Add("Bleak Grass · уже активные слои уязвимости Stage 3 неизвестны. Их множитель пропущен.");
        else{
            supportMore*=Math.Pow(1.04,settings.bleakGrassDebuffStacks.Value);
            report.Trace.Add("Bleak Grass · уже активных слоёв уязвимости Stage 3: "+settings.bleakGrassDebuffStacks.Value+".");
        }
        double share=(settings.paybackHitShare??0)/100;
        double payback=1+.2*share;
        double thornPayback=1+(settings.paybackStage4==true?.8:.2)*share;
        report.Stats["rate"]=scatteredRate+bleakRate+thornRate+secondThornRate;
        AddMagusAction(report,slots[0],"Scattered Mud",min,max,ScatteredMud[level-1],scatteredRate,supportMore*payback,resistance);
        if(bleakRate>0)AddMagusAction(report,slots[0],"Bleak Grass · контакты и взрывы",min,max,BleakGrass[bleakLevel-1],
            bleakRate,supportMore*payback,resistance);
        if(thornRate>0)AddMagusAction(report,slots[0],"World of Thorns · первое попадание",min,max,WorldOfThorns[thornLevel-1],
            thornRate,supportMore*thornPayback,resistance);
        if(secondThornRate>0)AddMagusAction(report,slots[0],"World of Thorns · второе попадание",min,max,WorldOfThorns[thornLevel-1],
            secondThornRate,supportMore*thornPayback,resistance,.95);
        return report;
    }

    static void AddMagusAction(DamageReport report,int slot,string name,double min,double max,int coefficient,double rate,
        double more,double? resistance,double overlap=1){
        Add(report,new RangePath(new[]{DamageType.Erosion},min,max),coefficient/100.0,0,more,
            1-(resistance??0)/100,0,1,rate,new string[0],
            resistance.HasValue?"Сопротивление эрозии "+Value(resistance.Value)+"%":"Сопротивление неизвестно",
            new DamageSkills.Hit(name,weight:overlap),name);
        report.Packets[report.Packets.Count-1].SourceSlot=slot;
    }
}
}
