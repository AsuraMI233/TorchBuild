#if TEST
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckDamageAvailability(Catalog catalog,Planner plan){
        const string missingSpellBase="В сводном профиле не задан базовый урон заклинания.";
        Build missing=null;
        foreach(string id in new[]{"Ice_Lances","Scorching_Beam","Homing_Frost_Bolt"}){
            var source=new Build{hero=0,name="D38 "+id};
            source.skills[0]=new Skill{name=catalog.mechanics.Find(id).name,level=20};
            if(missing==null)missing=source;
            int card=DamageSkills.Id(catalog,source.skills[0]);
            double expected=id=="Ice_Lances"?1908.06:id=="Scorching_Beam"?667.5:1524.6;
            var summary=DamageCalculator.Evaluate(catalog,source)[0];
            Assert(summary.Unavailable==missingSpellBase&&summary.Error==null&&!summary.Dps.HasValue&&
                !summary.Stats.ContainsKey("dps")&&summary.Packets.Count==0,"missing spell base for "+id);
            plan.SelectBuild(source);plan.UpdateLayout();
            var tile=Find<Button>(plan).Single(button=>button.Tag as string=="dps-open-report");
            Assert(Find<TextBlock>(tile).Any(text=>text.Text=="Нет оценки")&&
                Find<TextBlock>(plan).Any(text=>text.Text==missingSpellBase)&&
                Find<Button>(plan).Any(button=>button.Tag as string=="dps-open-card"),"overview shows the reason for "+id);
            ClickTag(plan,"dps-open-report");
            Assert(Find<TextBlock>(plan).Any(text=>text.Text=="DPS недоступен")&&
                Find<TextBlock>(plan).Any(text=>text.Text==missingSpellBase)&&
                Find<Button>(plan).Any(button=>button.Tag as string=="dps-open-card"),"report shows the reason for "+id);
            {
                string library=File.ReadAllText(Storage.FileName);
                ClickTag(plan,"dps-open-card");
                Assert(Find<CheckBox>(plan).Single(check=>check.Tag as string=="dps-ss14").IsChecked==true&&
                    Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("≈ "+Format(expected)+" DPS"))&&
                    source.damage==null&&File.ReadAllText(Storage.FileName)==library,"quick route previews the SS14 card without saving");
                Press(plan,"Сохранить профиль DPS");
                Assert(source.damage.ss14.skillId==card&&source.damage.ss14.hits==null,"explicit save keeps the card and unknown inputs");
                Near(DamageCalculator.Evaluate(catalog,source)[0].Dps.Value,expected,"card calculation replaces the missing estimate");
            }
        }

        missing.damage=null;
        var zero=Storage.Clone(missing);
        zero.id=System.Guid.NewGuid().ToString("N");zero.name="D38 полная защита";
        zero.damage=ScenarioTestProfile(100,1);zero.damage.resistance[2]=100;
        var fullyResisted=DamageCalculator.Evaluate(catalog,zero)[0];
        Assert(fullyResisted.Dps==0&&fullyResisted.Packets.Count==1&&fullyResisted.Packets[0].Input.Min==100&&
            fullyResisted.Unavailable==null,"known base with complete mitigation remains numeric zero");
        plan.SelectBuild(zero);plan.UpdateLayout();
        ClickTag(plan,"dps-open-report");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("≈ 0 DPS")),"the report keeps a true zero");
        plan.SelectBuild(missing);
        plan.compareLeft=missing.id;plan.compareRight=zero.id;plan.compareShared=false;
        plan.CompareView();plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Single(text=>text.Tag as string=="comparison-dps-left").Text=="—"&&
            Find<TextBlock>(plan).Single(text=>text.Tag as string=="comparison-dps-right").Text=="0"&&
            Find<TextBlock>(plan).Single(text=>text.Tag as string=="comparison-dps-delta").Text=="—"&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains(missingSpellBase)),"comparison distinguishes missing DPS from zero");
        plan.ShowMain();plan.UpdateLayout();ClickTag(plan,"nav-advice");ClickTag(plan,"advice-evaluate");
        Assert(!AdviceCards(plan).Any()&&Find<TextBlock>(plan).Single(text=>text.Tag as string=="advice-status").Text.Contains(missingSpellBase),
            "advisor explains that the missing base prevents a DPS recommendation");

        const string manualBase="В ручном профиле не заданы диапазоны базового урона.";
        var mixed=ScenarioTestBuild(catalog);
        mixed.damage=ScenarioTestProfile(0,2);
        mixed.scenario.measurement=mixed.scenario.Capture(mixed,400,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        var partial=DamageCalculator.Evaluate(catalog,mixed)[0];
        Assert(partial.Dps==20&&partial.Unavailable==null&&partial.Unknown.Any(text=>text.Contains(manualBase))&&
            partial.Scenario.Sources[0].Missing==manualBase&&partial.Scenario.Sources[1].Damage.Dps==20&&
            !partial.Scenario.Deviation.HasValue,"one missing source leaves the other source and suppresses comparison");
        plan.SelectBuild(mixed);plan.UpdateLayout();ClickTag(plan,"dps-open-report");
        Assert(Find<TextBlock>(plan).Single(text=>text.Tag as string=="dps-source-contribution").Text.EndsWith("20 DPS")&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains(manualBase)),"scenario report shows only the surviving contribution");
        mixed.scenario.sources[1].mode=DamageSource.Off;
        var noBasis=DamageCalculator.Evaluate(catalog,mixed)[0];
        Assert(!noBasis.Dps.HasValue&&!noBasis.Stats.ContainsKey("dps")&&noBasis.Unavailable.Contains(manualBase),
            "a scenario with no computable source has no numeric DPS");
        plan.ShowMain();plan.UpdateLayout();ClickTag(plan,"dps-open-report");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text=="DPS недоступен")&&
            !Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("≈ 0 DPS")),"scenario with missing base shows an explanation");
        plan.ShowMain();
        System.Console.WriteLine("OK D38: missing spell bases, SS14 draft shortcut, real zero, comparison, advisor and scenarios");
    }
}
}
#endif
