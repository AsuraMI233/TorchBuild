#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static DamageProfile ScenarioTestProfile(double damage,double rate){
        var result=new DamageProfile{weapon=false,buildBonuses=false,rate=rate};
        result.damage[2]=new DamageRange{min=damage,max=damage};
        return result;
    }

    static Build ScenarioTestBuild(Catalog d){
        var b=new Build{hero=0,name="Эталон сценария",damage=ScenarioTestProfile(100,2)};
        b.skills[0]=new Skill{name="Ледяное кольцо"};
        b.skills[1]=new Skill{name="Морозный шип"};
        b.scenario=new DamageScenario{target="test-target",targetLevel=90,duration=20,
            conditions="Два заданных прямых попадания",conditionsConfirmed=true,
            resistance=new double?[]{20,20,20,20,20},sources=new[]{
                new DamageSource{slot=0,mode=DamageSource.Rotation,amount=75,skillId=DamageScenario.SkillId(d,b.skills[0])},
                new DamageSource{slot=1,mode=DamageSource.Independent,amount=.5,skillId=DamageScenario.SkillId(d,b.skills[1]),
                    profile=ScenarioTestProfile(50,22)}
            }};
        return b;
    }

    static void CheckDamageReportView(Catalog catalog,Planner plan){
        var fixture=ScenarioTestBuild(catalog);
        fixture.scenario.measurement=fixture.scenario.Capture(fixture,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        Action overview=()=>{plan.SelectBuild(fixture);plan.UpdateLayout();};
        overview();
        string before=File.ReadAllText(Storage.FileName);
        DamageBackend.Evaluate(new DamageHit[0]);
        ClickTag(plan,"dps-open-report");
        Assert(DamageBackend.LastNativeBatchSize==0&&Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("≈ 140 DPS"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("test-target · ур. 90 · 20 с"))&&
            Find<TextBlock>(plan).Any(text=>text.Text=="Два заданных прямых попадания"),"overview opens the already evaluated report with scenario context");
        var contributions=Find<TextBlock>(plan).Where(text=>text.Tag as string=="dps-source-contribution").ToArray();
        Assert(contributions.Length==2&&contributions[0].Text.EndsWith("120 DPS")&&contributions[1].Text.EndsWith("20 DPS")&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("125 DPS"))&&
            Find<TextBlock>(plan).Single(text=>text.Tag as string=="scenario-deviation").Text.EndsWith("+12%")&&
            !Find<TextBox>(plan).Any(),"report shows native contributions and a comparable synthetic measurement without editors");
        ClickTag(plan,"dps-report-back");
        ClickTag(plan,"dps-explain");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text=="Подробный расчёт DPS")&&File.ReadAllText(Storage.FileName)==before,
            "both overview routes and back leave the library byte-identical");
        ClickTag(plan,"dps-report-settings");
        Assert(Find<TextBox>(plan).Any(control=>control.Tag as string=="dps-res-0"),"settings remain available by a separate action");

        fixture.scenario.measurement=fixture.scenario.Capture(fixture,2500,20,DamageMeasurement.Game,DamageMeasurement.UnknownScope);
        overview();ClickTag(plan,"dps-open-report");
        Assert(!Find<TextBlock>(plan).Any(text=>text.Tag as string=="scenario-deviation")&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("Состав урона замера неизвестен")),"unknown measurement scope gets a reason and no percentage");
        fixture.rulesSnapshotId=BuildRules.Ss13;
        fixture.scenario.measurement=fixture.scenario.Capture(fixture,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        fixture.rulesSnapshotId=null;
        overview();ClickTag(plan,"dps-open-report");
        Assert(!Find<TextBlock>(plan).Any(text=>text.Tag as string=="scenario-deviation")&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("снимок SS13 отличается")),"foreign rules get a reason and no percentage");
        fixture.scenario=null;overview();ClickTag(plan,"dps-open-report");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("Ручной профиль DPS"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("Защита цели из профиля")),"single-source detailed profile has target resistance context");
        fixture.damage=null;fixture.@base["flat"]=100;
        overview();ClickTag(plan,"dps-open-report");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Сводная оценка объединяет урон")),"legacy summary explains why there is no breakdown by type");
        fixture.skills[0]=null;
        overview();ClickTag(plan,"dps-open-report");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Нет рассчитанных попаданий для разбивки")),"empty build explains the missing packets");
        ClickTag(plan,"dps-report-back");
        CheckSpikeWeaponRestriction(catalog,plan);
        CheckDamageEditorPrecision(catalog,plan);
        CheckScenarioSummaryCopy(catalog,plan);
        Console.WriteLine("OK D33.1: read-only DPS report, scenario sources, target, compared and uncomparable measurements, legacy/empty and return");
    }

    static void CheckScenarioSummaryCopy(Catalog catalog,Planner plan){
        var original=ScenarioTestBuild(catalog);
        original.scenario.sources=original.scenario.sources.Take(1).ToArray();
        original.scenario.measurement=original.scenario.Capture(original,2000,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        string snapshot=original.scenario.Snapshot(original);
        string measurement=original.scenario.measurement.sha256;
        plan.SelectBuild(original);plan.EditDamage();plan.UpdateLayout();
        string bytes=File.ReadAllText(Storage.FileName);
        int count=plan.lib.builds.Count;
        ClickTag(plan,"dps-summary");
        Assert(Find<TextBox>(plan).Any(field=>field.Tag as string=="dps-summary-copy-name")&&
            !Find<Button>(plan).Any(button=>button.Tag as string=="dps-summary-apply"),"scenario can only switch via an explicit copy");
        ClickTag(plan,"dps-summary-cancel");
        Assert(plan.b==original&&File.ReadAllText(Storage.FileName)==bytes,"summary cancellation leaves scenario and library intact");

        ClickTag(plan,"dps-summary");
        Find<TextBox>(plan).Single(field=>field.Tag as string=="dps-summary-copy-name").Text="Контрольная сводная копия";
        string folder=Storage.Folder;
        string blocked=Path.Combine(folder,"summary-save-blocked");
        File.WriteAllText(blocked,"file");
        try{
            Storage.Folder=blocked;
            ClickTag(plan,"dps-summary-copy-save");
            Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Не удалось записать билд")),
                "write failure leaves the copy confirmation open with a reason");
        }finally{Storage.Folder=folder;}
        Assert(plan.b==original&&plan.lib.builds.Count==count&&File.ReadAllText(Storage.FileName)==bytes&&
            original.scenario.Snapshot(original)==snapshot,"failed write leaves the original and the disk library intact");

        ClickTag(plan,"dps-summary-copy-save");
        var copy=plan.b;
        Assert(copy.id!=original.id&&copy.variantRootId==original.id&&copy.name=="Контрольная сводная копия"&&
            copy.summaryExplicit&&copy.damage==null&&copy.scenario==null&&plan.lib.builds.Count==count+1,
            "named summary copy is linked and leaves the scenario behind");
        var reopened=Storage.Open(catalog);
        var saved=reopened.builds.Single(build=>build.id==copy.id);
        var retained=reopened.builds.Single(build=>build.id==original.id);
        Assert(saved.summaryExplicit&&saved.damage==null&&saved.scenario==null&&saved.variantRootId==original.id&&
            retained.damage!=null&&retained.scenario.Snapshot(retained)==snapshot&&retained.scenario.measurement.sha256==measurement,
            "both summary copy and complete original survive reopening");
        Near(DamageCalculator.Evaluate(catalog,retained)[0].Stats["dps"],120,"the original scenario keeps its DPS");
        Console.WriteLine("OK D36: WPF summary copy, cancellation, write failure and reopen");
    }

    static void CheckDamageEditorPrecision(Catalog catalog,Planner plan){
        var fixture=ScenarioTestBuild(catalog);
        fixture.damage.rate=1.234567;
        fixture.damage.resistance[2]=1.234567;
        fixture.damage.modifiers=new[]{new DamageModifier{name="Точная поправка",percent=1.234567}};
        fixture.scenario.measurement=fixture.scenario.Capture(fixture,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        var before=DamageCalculator.Evaluate(catalog,fixture)[0];
        string snapshot=fixture.scenario.Snapshot(fixture);
        plan.SelectBuild(fixture);plan.EditDamage();plan.UpdateLayout();
        foreach(string tag in new[]{"dps-rate","dps-res-2","dps-mod-0"})
            Assert(Find<TextBox>(plan).Single(field=>field.Tag as string==tag).Text=="1.234567","round-trip text for "+tag);
        Press(plan,"Сохранить профиль DPS");
        var reopened=Storage.Open(catalog).builds.Single(build=>build.id==fixture.id);
        var after=DamageCalculator.Evaluate(catalog,reopened)[0];
        Assert(reopened.damage.rate==1.234567&&reopened.damage.resistance[2]==1.234567&&reopened.damage.modifiers[0].percent==1.234567&&
            reopened.scenario.Snapshot(reopened)==snapshot&&reopened.scenario.measurement.sha256==fixture.scenario.measurement.sha256&&
            after.Stats["dps"]==before.Stats["dps"]&&after.Scenario.Deviation==before.Scenario.Deviation&&after.Scenario.Deviation.HasValue,
            "saving DPS settings without edits preserves exact inputs, calculation and the matching measurement");
        Console.WriteLine("OK D36: round-trip DPS editor precision and measurement");
    }

    static void CheckSpikeWeaponRestriction(Catalog catalog,Planner plan){
        var spike=CardBuild("Морозный шип",DamageSkills.FrostSpike);
        spike.damage.ss14.frostbite=spike.damage.ss14.hits=0;
        var card=spike.damage;
        var crossbow=Gear.From(catalog.items["Woodvine_Light_Crossbow"]);
        var shield=Gear.From(catalog.bases.First(item=>item.slot==9));
        foreach(var gear in new[]{crossbow,shield}){
            spike.gear[4]=gear;
            foreach(var profile in new[]{null,ScenarioTestProfile(100,1),card}){
                spike.damage=profile;
                var report=DamageCalculator.Evaluate(catalog,spike)[0];
                Assert(report.Error!=null&&report.Error.Contains(gear.name)&&report.Packets.Count==0&&
                    !report.Stats.ContainsKey("dps"),"known invalid Frost Spike weapon blocks all profile modes");
            }
        }
        foreach(var pool in new[]{"One-Handed_Sword","Dagger","Claw"}){
            spike.gear[4]=Gear.From(catalog.bases.First(item=>item.slot==4&&item.pool==pool));
            Assert(DamageCalculator.Evaluate(catalog,spike)[0].Error==null,"eligible weapon "+pool);
        }
        spike.gear[4]=null;
        Near(DamageCalculator.Evaluate(catalog,spike)[0].Stats["dps"],201,"explicit manual base without an equipped weapon");
        spike.gear[4]=new Gear{name="Неизвестная основа"};
        Assert(DamageCalculator.Evaluate(catalog,spike)[0].Error==null,"unknown basis is not a known incompatibility");

        var scenario=ScenarioTestBuild(catalog);
        scenario.gear[4]=crossbow;
        var mixed=DamageCalculator.Evaluate(catalog,scenario)[0];
        Near(mixed.Stats["dps"],120,"the compatible scenario source keeps its contribution");
        Assert(mixed.Error==null&&mixed.Unknown.Any(text=>text.Contains(crossbow.name))&&mixed.Packets.Count==1,
            "mixed scenario exposes the blocked source");
        scenario.scenario.sources=scenario.scenario.sources.Skip(1).ToArray();
        var blocked=DamageCalculator.Evaluate(catalog,scenario)[0];
        Assert(blocked.Error!=null&&blocked.Error.Contains(crossbow.name)&&!blocked.Stats.ContainsKey("dps"),
            "a wholly blocked scenario has an error instead of zero DPS");

        spike.damage=null;spike.gear[4]=crossbow;
        plan.SelectBuild(spike);plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text=="Нет оценки")&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains(DamageCalculator.SpikeWeaponRequirement)),
            "overview explains the lost estimate");
        DialogAction(dialog=>{
            Assert(Find<TextBlock>(dialog).Any(text=>text.Text.Contains(crossbow.name)&&
                text.Text.Contains(DamageCalculator.SpikeWeaponRequirement)),"skill editor shows incompatibility");
            Press(dialog,"Отмена");
        });
        plan.EditSkill(0);
        plan.EditGear(4);plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains(crossbow.name)&&
            text.Text.Contains(DamageCalculator.SpikeWeaponRequirement)),"weapon picker shows incompatibility");
        plan.ShowMain();
        Console.WriteLine("OK D36: Frost Spike weapon requirement, partial and blocked scenario, WPF");
    }

    static void CheckDamageScenario(Catalog d,Planner plan,string mode){
        var b=ScenarioTestBuild(d);
        b.scenario.sources[1].profile.speed=500;
        var report=DamageCalculator.Evaluate(d,b)[0];
        Near(report.Stats["dps"],140,"scenario neutral two-source reference");
        Near(report.Scenario.Sources[0].Damage.Stats["dps"],120,"rotation source contribution");
        Near(report.Scenario.Sources[1].Damage.Stats["dps"],20,"independent source contribution");
        Assert(!report.Stats.ContainsKey("rate")&&!report.Stats.ContainsKey("hit")&&
            report.Packets[0].Input.Uptime==.75&&report.Packets[1].Input.Actions==.5&&
            report.Packets[1].Input.Uptime==1&&report.Packets.Select(p=>p.SourceSlot).SequenceEqual(new[]{0,1})&&
            DamageBackend.LastNativeBatchSize==(mode=="native"?2:0),"per-source metrics and a single backend batch");
        var scenario=b.scenario;
        scenario.measurement=scenario.Capture(b,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        var measured=DamageCalculator.Evaluate(d,b)[0];
        Near(measured.Scenario.MeasuredDps.Value,125,"synthetic measurement DPS");
        Near(measured.Scenario.Deviation.Value,12,"synthetic deviation");
        Assert(measured.Status=="Оценка"&&measured.Scenario.MeasurementIssue==null,"general scope notices do not block a matched snapshot");
        var passive=Storage.Clone(b);
        passive.damage.buildBonuses=true;
        passive.scenario.measurement=passive.scenario.Capture(passive,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        Near(DamageCalculator.Evaluate(d,passive)[0].Scenario.Deviation.Value,12,"complete passive inputs allow comparison");
        var gap=new PassiveCoverageIssue{slot=6,support=1,id="7606",reason="Уровень пассивной поддержки не подтверждён."};
        passive.passiveCoverage=new[]{gap};
        passive.scenario.measurement=passive.scenario.Capture(passive,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        var partial=DamageCalculator.Evaluate(d,passive)[0];
        Near(partial.Stats["dps"],140,"passive gaps preserve the calculated DPS");
        Near(partial.Scenario.MeasuredDps.Value,125,"passive gaps preserve the measured DPS");
        Assert(!partial.Scenario.Deviation.HasValue&&partial.Scenario.MeasurementIssue.Contains(gap.Describe())&&
            partial.Scenario.Sources[0].Damage.Unknown.Contains(gap.Describe())&&
            !partial.Scenario.Sources[1].Damage.Unknown.Contains(gap.Describe()),"fresh measurement is partial only for a dependent source");
        Assert(DamageCalculator.EvaluateSource(d,passive,0,null).Unknown.Contains(gap.Describe()),"legacy DPS reports the passive gap");
        passive.damage.buildBonuses=false;
        passive.scenario.measurement=passive.scenario.Capture(passive,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        Near(DamageCalculator.Evaluate(d,passive)[0].Scenario.Deviation.Value,12,"closed manual profiles ignore passive gaps");
        Console.WriteLine("OK audit: passive DPS coverage, matching measurement and manual profile");
        string snapshot=scenario.measurement.sha256;
        var copy=Storage.Clone(b);copy.id=Guid.NewGuid().ToString("N");copy.name="Копия";copy.notes="Изменены заметки.";
        Assert(copy.Check(d)&&DamageScenario.Hash(copy.scenario.Snapshot(copy))==snapshot&&
            DamageCalculator.Evaluate(d,copy)[0].Scenario.Deviation.HasValue,"name, ID and notes do not stale a cloned snapshot");
        copy.@base=new System.Collections.Generic.Dictionary<string,double>(copy.@base.Reverse().ToDictionary(pair=>pair.Key,pair=>pair.Value));
        Assert(DamageScenario.Hash(copy.scenario.Snapshot(copy))==snapshot,"dictionary key order is canonical");
        copy.gear[4]=Gear.From(d.items["Rusted_Bronze_Sword"]);
        Assert(DamageCalculator.Evaluate(d,copy)[0].Scenario.MeasurementIssue.Contains("устарел"),"gear stales measurement");
        copy=Storage.Clone(b);copy.pacts=new PactSelection[6];copy.pacts[0]=new PactSelection{id=21220};
        Assert(!DamageCalculator.Evaluate(d,copy)[0].Scenario.Deviation.HasValue,"pet stales measurement");
        var knownFingerprint=copy.scenario.Snapshot(copy);
        Assert(knownFingerprint.Contains("\"pacts\":[{\"allocated\":0,\"id\":21220,\"rank\":1},null,null,null,null,null]"),
            "old known lineup keeps the exact scenario snapshot representation");
        copy.pacts[0].rankUnknown=true;copy.pacts[0].allocationUnknown=true;
        var unknownFingerprint=copy.scenario.Snapshot(copy);
        Assert(unknownFingerprint.Contains("\"allocationUnknown\":true")&&unknownFingerprint.Contains("\"rankUnknown\":true")&&
            unknownFingerprint!=knownFingerprint,"unknown pet flags are tracked as changed scenario inputs");
        copy.damage.buildBonuses=true;
        copy.scenario.measurement=copy.scenario.Capture(copy,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        var unknownPet=DamageCalculator.Evaluate(d,copy)[0];
        Assert(unknownPet.Unknown.Any(text=>text.Contains("Бонусы боевых питомцев"))&&!unknownPet.Scenario.Deviation.HasValue,
            "the scenario with unresolved combat pets cannot claim a comparable measurement");
        copy.damage.buildBonuses=false;
        copy.scenario.measurement=copy.scenario.Capture(copy,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        Assert(DamageCalculator.Evaluate(d,copy)[0].Scenario.Deviation.HasValue,"explicitly excluded build bonuses do not block comparison");
        copy=Storage.Clone(b);copy.scenario.conditions="Иные условия";
        Assert(DamageCalculator.Evaluate(d,copy)[0].Scenario.MeasurementIssue.Contains("устарел"),"conditions stale measurement");
        copy=Storage.Clone(b);copy.scenario.season="SS15";
        copy.scenario.measurement=copy.scenario.Capture(copy,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        Assert(!DamageCalculator.Evaluate(d,copy)[0].Scenario.Deviation.HasValue,"unsupported season blocks fresh measurement");

        scenario.measurement=scenario.Capture(b,2500,19,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        Assert(DamageCalculator.Evaluate(d,b)[0].Scenario.MeasurementIssue.Contains("Длительность"),"different intervals block deviation");
        scenario.measurement=scenario.Capture(b,2500,20,DamageMeasurement.Game,DamageMeasurement.UnknownScope);
        Assert(DamageCalculator.Evaluate(d,b)[0].Scenario.MeasurementIssue.Contains("Состав"),"different damage scope blocks deviation");
        scenario.measurement=scenario.Capture(b,0,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        Assert(DamageCalculator.Evaluate(d,b)[0].Scenario.MeasurementIssue.Contains("нулевом"),"zero DPS blocks deviation");
        scenario.conditionsConfirmed=false;
        scenario.measurement=scenario.Capture(b,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        Assert(DamageCalculator.Evaluate(d,b)[0].Scenario.MeasurementIssue.Contains("неизвестные"),"unknown fight conditions block deviation");
        scenario.conditionsConfirmed=true;
        scenario.sources[1].mode=DamageSource.Rotation;scenario.sources[1].amount=40;
        Assert(!b.Check(d),"sequential allocation over 100 percent rejected");
        scenario.sources[1].mode=DamageSource.Off;
        Near(DamageCalculator.Evaluate(d,b)[0].Stats["dps"],120,"disabled source omitted");

        b=ScenarioTestBuild(d);
        b.skills[1]=new Skill{name="Пылающий снаряд"};
        var stale=DamageCalculator.Evaluate(d,b)[0];
        Assert(b.Check(d)&&stale.Scenario.Sources[1].Missing.Contains("устарел")&&stale.Packets.Count==1,"changed skill is a partial report, not an invalid build");
        b.skills[1]=null;
        Assert(b.Check(d)&&DamageCalculator.Evaluate(d,b)[0].Scenario.Sources[1].Missing.Contains("отсутствует"),"removed skill stays importable");
        b=ScenarioTestBuild(d);
        b.damage.buildBonuses=true;b.scenario.sources[1].profile.buildBonuses=true;
        b.pacts=new PactSelection[6];b.pacts[0]=new PactSelection{id=21220,allocated=2};
        Near(DamageCalculator.Evaluate(d,b)[0].Stats["dps"],168.8,"spell-tagged pact applies only to the spell source");

        var bolt=ScenarioTestBuild(d);
        bolt.skills[0]=new Skill{name="Ищущая ледяная стрела",level=20};
        bolt.damage.ss14=new DamageSs14{skillId=DamageSkills.FrostBolt,projectileBonus=2,unfired=0,hits=2};
        bolt.scenario.resistance=new double?[]{0,0,0,0,0};
        bolt.scenario.sources[0].skillId=DamageScenario.SkillId(d,bolt.skills[0]);bolt.scenario.sources[0].amount=50;
        bolt.scenario.sources[1].mode=DamageSource.Off;
        Near(DamageCalculator.Evaluate(d,bolt)[0].Stats["dps"],1219.68,"public card reference, not a game measurement");
        bolt.scenario.measurement=bolt.scenario.Capture(bolt,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        Assert(DamageCalculator.Evaluate(d,bolt)[0].Scenario.Deviation.HasValue,"D19 generic card note does not block a complete hit scenario");
        bolt.damage.ss14.hits=null;
        bolt.scenario.measurement=bolt.scenario.Capture(bolt,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        Assert(!DamageCalculator.Evaluate(d,bolt)[0].Scenario.Deviation.HasValue,"missing card coverage blocks fresh measurement");

        var ui=ScenarioTestBuild(d);ui.scenario=null;
        for(int i=0;i<5;i++)ui.damage.resistance[i]=20;
        plan.SelectBuild(ui);plan.EditDamage();plan.UpdateLayout();
        Press(plan,"Боевой сценарий");
        ScenarioText(plan,"scenario-target","test-target");
        ScenarioText(plan,"scenario-level","90");
        ScenarioText(plan,"scenario-conditions","Два заданных прямых попадания");
        Find<CheckBox>(plan).Single(x=>x.Tag as string=="scenario-confirmed").IsChecked=true;
        ScenarioText(plan,"scenario-amount-0","75");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="scenario-mode-1").SelectedIndex=DamageSource.Independent;
        ScenarioText(plan,"scenario-amount-1","0,5");
        ClickTag(plan,"scenario-profile-1");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="dps-base-source").SelectedIndex=0;
        ScenarioText(plan,"dps-min-2","50");ScenarioText(plan,"dps-max-2","50");
        Press(plan,"Сохранить профиль DPS");
        Press(plan,"Рассчитать");
        Assert(Find<TextBlock>(plan).Any(x=>x.Text.StartsWith("≈ 140 DPS"))&&ui.scenario==null,"scenario preview has two sources and leaves saved build untouched");
        ScenarioText(plan,"scenario-measure-damage","2500");ScenarioText(plan,"scenario-measure-time","20");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="scenario-measure-origin").SelectedIndex=DamageMeasurement.Synthetic;
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="scenario-measure-scope").SelectedIndex=DamageMeasurement.ModeledHits;
        ClickTag(plan,"scenario-capture");
        Assert(Find<TextBlock>(plan).Single(x=>x.Tag as string=="scenario-deviation").Text.Contains("+12%"),"synthetic result is visible");
        ClickTag(plan,"scenario-save");
        var saved=Storage.Open(d).builds.Single(build=>build.id==ui.id);
        Near(DamageCalculator.Evaluate(d,saved)[0].Stats["dps"],140,"reopened WPF scenario");
        string path=Path.Combine(Storage.Folder,"scenario-export.json");
        File.WriteAllText(path,Storage.Json.Serialize(saved));
        var imported=Storage.Import(path,d);
        Assert(imported.id!=saved.id&&DamageCalculator.Evaluate(d,imported)[0].Scenario.Deviation.HasValue,"exact exported scenario imports with a valid snapshot");
        imported.scenario.target="other-target";
        plan.SelectBuild(imported);
        plan.CompareView();plan.UpdateLayout();
        Find<CheckBox>(plan).Single(c=>c.Content is TextBlock&&
            ((TextBlock)c.Content).Text=="Общая защита цели для DPS").IsChecked=true;
        Assert(Find<CheckBox>(plan).Single(c=>c.Content is TextBlock&&
            ((TextBlock)c.Content).Text=="Общая защита цели для DPS").IsChecked==true&&
            Find<TextBlock>(plan).Single(x=>x.Tag as string=="comparison-dps-delta").Text=="—"&&
            Find<TextBlock>(plan).Any(t=>t.Text.Contains("other-target"))&&
            Find<TextBlock>(plan).Any(t=>t.Text.Contains("используют свои цели")),"shared checkbox keeps scenario targets and hides incomparable delta");
        plan.EditScenario();plan.UpdateLayout();
        ScenarioText(plan,"scenario-res-2","50");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="scenario-mode-1").SelectedIndex=DamageSource.Off;
        Press(plan,"Рассчитать");
        Assert(!Find<TextBlock>(plan).Any(t=>t.Tag as string=="scenario-deviation")&&
            Find<TextBlock>(plan).Any(t=>t.Text.StartsWith("≈ 75 DPS")),"edited target and disabled source update preview and stale measurement");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="scenario-measure-mode").SelectedIndex=1;
        ScenarioText(plan,"scenario-duration","12");
        ScenarioText(plan,"scenario-measure-damage","4397519634");ScenarioText(plan,"scenario-measure-time","12");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="scenario-measure-origin").SelectedIndex=DamageMeasurement.Game;
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="scenario-measure-scope").SelectedIndex=DamageMeasurement.UnknownScope;
        ClickTag(plan,"scenario-capture");
        Assert(!Find<TextBlock>(plan).Any(x=>x.Tag as string=="scenario-deviation"),"unknown scope has no comparison percentage");
        ClickTag(plan,"scenario-save");
        var screenshot=Storage.Open(d).builds.Single(build=>build.id==imported.id);
        var measurement=screenshot.scenario.measurement;
        var screenshotReport=DamageCalculator.Evaluate(d,screenshot)[0].Scenario;
        Assert(measurement.damage==52770235608&&measurement.duration==12&&screenshotReport.MeasuredDps==4397519634&&
            measurement.scope==DamageMeasurement.UnknownScope&&!screenshotReport.Deviation.HasValue&&
            screenshotReport.MeasurementIssue.Contains("Состав урона замера неизвестен"),
            "average DPS input round-trips as total damage and duration without claiming in-game parity");
        Console.WriteLine("OK DPS scenario: 140 and 1219.68 DPS, synthetic 125/+12%, snapshot and WPF lifecycle ("+mode+")");
    }

    static void ScenarioText(Planner plan,string tag,string value){
        Find<TextBox>(plan).Single(input=>input.Tag as string==tag).Text=value;
    }
}
}
#endif
