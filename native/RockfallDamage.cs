using System.Collections.Generic;
using System.Linq;

namespace TorchBuild {
sealed class RockfallProfile {
    public double? min,max,hitsPerSecond,resistance;

    public bool Valid(){
        return min.HasValue==max.HasValue&&(!min.HasValue||
            DamageProfile.Between(min.Value,0,1e12)&&DamageProfile.Between(max.Value,min.Value,1e12))&&
            (!hitsPerSecond.HasValue||DamageProfile.Between(hitsPerSecond.Value,0,1000))&&
            (!resistance.HasValue||DamageProfile.Between(resistance.Value,-400,100));
    }
}

static partial class DamageCalculator {
    internal const string TrogMageId="Module_Trog_Mage",TrogMageName="Module: Trog Mage";
    internal const string TrogMagePlayerIssue="Module: Trog Mage призывает миньона. Смотрите отдельную оценку Rockfall.";

    public static DamageReport EvaluateRockfall(Catalog catalog,Build build,RockfallProfile profile){
        var report=CompileRockfall(catalog,build,profile);
        return report==null?null:EvaluateReports(new[]{report})[0];
    }

    static DamageReport CompileRockfall(Catalog catalog,Build build,RockfallProfile profile){
        int[] slots=Enumerable.Range(0,5).Where(slot=>DamageScenario.SkillId(catalog,build.skills[slot])==TrogMageId).ToArray();
        if(slots.Length==0)return null;
        var report=new DamageReport{CardMode=true,Stats=new Dictionary<string,double>()};
        report.Error=BuildRules.CalculationIssue(build);
        if(report.Error!=null)return report;
        if(slots.Length!=1){
            report.Unavailable="Для Rockfall нужен один однозначно распознанный Module: Trog Mage.";
            return report;
        }
        // SS14 item 7235: levels 1–3/4–17/18–20 have a summon limit of 2/3/4.
        int level=build.skills[slots[0]].level;
        int limit=level>=18?4:level>=4?3:2;
        report.Trace.Add("Module: Trog Mage · ур. "+level+" · лимит призыва "+limit+".");
        if(profile!=null&&!profile.Valid()){
            report.Error="Проверьте диапазон базы Rockfall, попадания в секунду и защиту цели.";
            return report;
        }
        if(profile==null||!profile.min.HasValue||!profile.hitsPerSecond.HasValue){
            report.Unavailable="Введите абсолютную базу Rockfall и подтверждённые попадания по цели за секунду.";
            return report;
        }
        report.Unknown.Add("Rockfall · частичная оценка по введённым попаданиям. Механики залпов и поддержек не экстраполируются.");
        if(!profile.resistance.HasValue)report.Unknown.Add("Снижение физического урона неизвестно. Для оценки использована нейтральная цель.");
        report.Stats["rate"]=profile.hitsPerSecond.Value;
        Add(report,new RangePath(new[]{DamageType.Physical},profile.min.Value,profile.max.Value),.34,0,1,
            1-(profile.resistance??0)/100,0,1,profile.hitsPerSecond.Value,new string[0],
            profile.resistance.HasValue?"Снижение физического урона "+Value(profile.resistance.Value)+"%":"Защита неизвестна",
            hitName:"Rockfall");
        report.Packets[0].SourceSlot=slots[0];
        return report;
    }
}
}
