#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckPassiveCoverage(Catalog catalog,Planner window){
        string log=Path.Combine(Storage.Folder,"passive-coverage.log");
        string header=Login("15002","94"), baseSkill=Dressed("1","1001","7101","20");
        File.WriteAllText(log,header+baseSkill+Dressed("2","1002","7606","0")+
            Dressed("3","1007","999999","20")+Dressed("4","1007","7101","20")+"+bag+dressSkillItems+...\nend\n");
        var imported=SteamLogImport.Scan(catalog,log,false).Snapshots.Single().CreateBuild(catalog);
        Assert(imported.skills[5]!=null&&imported.skills[5].links[0]==null&&imported.skills[6]==null&&
            imported.passiveCoverage.Any(gap=>gap.slot==5&&gap.support==0&&gap.id=="7606")&&
            imported.passiveCoverage.Any(gap=>gap.slot==6&&gap.support==null&&gap.reason.Contains("противоречивые"))&&
            imported.passiveCoverage.Any(gap=>gap.slot==8&&gap.support==null),"archive preserves invalid support, conflict and clipped slots");
        var cloned=Storage.Clone(imported);
        Assert(cloned.Check(catalog)&&cloned.passiveCoverage.Length==imported.passiveCoverage.Length,"coverage survives JSON roundtrip");
        File.WriteAllText(log,header+baseSkill+Dressed("2","1002","0","0")+"end\n");
        Assert(SteamLogImport.Scan(catalog,log,false).Snapshots.Single().CreateBuild(catalog).passiveCoverage==null,
            "complete branch and explicit zero have no missing-slot warning");
        File.WriteAllText(log,header+"end\n");
        Assert(SteamLogImport.Scan(catalog,log,false).Snapshots.Single().PassiveGaps.Count==4,
            "archive without either branch does not prove empty passives");

        var plain=ScenarioTestBuild(catalog);
        var scenario=plain.scenario;plain.scenario=null;plain.damage.buildBonuses=true;plain.damage.resistance[2]=0;
        plain.level=94;plain.baseMode="legacyManual";plain.@base["hp"]=1000;plain.@base["mana"]=789.76;
        plain.skills[5]=new Skill{name=catalog.mechanics.Find("Fearless").name,level=20};
        plain.skills[6]=new Skill{name=catalog.mechanics.Find("Precise_Projectiles").name,level=20};
        TalentPlan.TrySetPanel(plain,catalog,0,0);
        Func<Build,Reservation> reserve=build=>catalog.mechanics.CalculateReservation(build,catalog,Rules.Collect(build,catalog));
        plain.manaMeasurement=ManaReserveMeasurement.Capture(plain,catalog,Rules.Collect(plain,catalog),reserve(plain),777,776,DateTimeOffset.UtcNow);
        var partial=Storage.Clone(plain);partial.id=Guid.NewGuid().ToString("N");partial.name="Неполный импорт пассивок";
        partial.passiveCoverage=new[]{
            new PassiveCoverageIssue{slot=5,support=0,id="7606",reason="Уровень не подтверждён."},
            new PassiveCoverageIssue{slot=5,support=1,reason="Поддержка не подтверждена."},
            new PassiveCoverageIssue{slot=7,reason="Навык не подтверждён."}};
        Assert(reserve(plain).MeasuredMana.Available==1&&reserve(partial).MeasuredMana==null&&reserve(partial).CostIssue!=null,
            "a newly discovered gap invalidates the previously scoped measurement");
        partial.manaMeasurement=ManaReserveMeasurement.Capture(partial,catalog,Rules.Collect(partial,catalog),reserve(partial),
            777,776,DateTimeOffset.UtcNow);
        Assert(reserve(partial).MeasuredMana.Available==1&&reserve(partial).CostIssue!=null&&
            BuildAdvisor.Evaluate(catalog,partial,new AdviceOptions{FreePoints=1}).Issues.Any(text=>text.Contains("Резерв не подтверждён")),
            "a fresh game measurement leaves unknown life reserve and the dependent advice gate in effect");
        var stable=Storage.Clone(partial);Array.Reverse(stable.passiveCoverage);
        Assert(reserve(stable).MeasuredMana.Available==1&&scenario.Snapshot(partial)==scenario.Snapshot(stable)&&
            scenario.Snapshot(plain)!=scenario.Snapshot(partial),"gap order does not change the scoped mana or DPS hash");
        var edited=Storage.Clone(partial);
        var draft=Storage.Clone(edited.skills[5]);draft.level--;
        PassiveCoverage.SaveSkill(edited,5,draft,new int[0]);
        Assert(edited.passiveCoverage.Length==3,"parent level edit does not clear support gaps");
        draft=Storage.Clone(edited.skills[5]);draft.links[0]=new SupportLink{id="Restrain",level=20};
        PassiveCoverage.SaveSkill(edited,5,draft,new int[0]);
        Assert(edited.passiveCoverage.Length==2&&edited.passiveCoverage.Any(gap=>gap.support==1),"support replacement only clears that position");
        PassiveCoverage.SaveSkill(edited,5,Storage.Clone(edited.skills[5]),new[]{1});
        Assert(edited.passiveCoverage.Length==1&&edited.passiveCoverage[0].slot==7,"confirming empty support leaves the neighboring passive untouched");
        PassiveCoverage.SaveSkill(edited,7,null,new int[0]);
        Assert(edited.passiveCoverage==null&&reserve(edited).MeasuredMana==null,"confirming empty clears the last gap and expires the measurement");

        var armor=Storage.Clone(plain);armor.id=Guid.NewGuid().ToString("N");armor.name="Неполный аффикс";
        armor.gear[0]=Gear.From(catalog.items["Footman_Helmet"]);
        armor.gearCoverage=new GearCoverageIssue[10][];
        armor.gearCoverage[0]=new[]{new GearCoverageIssue{part="Аффикс",affixId="123456",reason="Пропущен."}};
        var reference=Storage.Clone(plain);
        reference.gear[1]=new Gear{name=Gear.SteamReferencePrefix+"Проверка"};
        var historical=Storage.Clone(plain);
        GearCoverage.RecordProjectileRisk(historical,4,"Только снаряды.");
        var reports=SurvivalCalculator.Evaluate(catalog,SurvivalCalculator.DefaultThreat,armor,reference,historical,partial);
        Assert(reports[0].Unknown.Any(text=>text.Contains("123456"))&&
            reports[1].Unknown.Any(text=>text.Contains("справочного Steam-предмета"))&&
            !reports[2].Unknown.Any(text=>text.Contains("Только снаряды"))&&
            reports[3].Unknown.Any(text=>text.Contains("Пассивный слот"))&&
            reports[0].CheckMinimum(SurvivalMetric.SafeHit,10)==MinimumStatus.Unknown&&
            reports[3].CheckMinimum(SurvivalMetric.SafeHit,10)==MinimumStatus.Unknown,"missing defense and reserved life qualify the threshold");
        armor.skills[5]=null;armor.skills[6]=null;
        var better=Gear.From(catalog.items["Footman_Helmet"]);better.mods["hp"]=40;
        var options=new AdviceOptions{Goal=AdviceGoal.Survival,OwnedGear=better,GearSlot=0};
        var advice=BuildAdvisor.Evaluate(catalog,armor,options);
        Assert(advice.Proposals.Length==0&&advice.Issues.Any(text=>text.Contains("Совет по защите не подтверждён")),
            "defense advice cannot use an incomplete baseline");
        window.SelectBuild(partial);window.UpdateLayout();
        Assert(Find<TextBlock>(window).Any(text=>text.Text.Contains("Жизнь · известная часть"))&&
            Find<TextBlock>(window).Any(text=>text.Tag as string=="mana-measured-values"&&text.Text.Contains("доступно 1")),
            "WPF shows the mana measurement alongside unknown life reservation");
        var panel=new StackPanel();window.AddSurvivalComparison(panel,new[]{reports[0],reports[2]});
        Assert(Find<TextBlock>(panel).Count(text=>text.Tag as string=="survival-comparison-delta"&&text.Text=="—")==3,
            "WPF withholds every defense delta for a partial pair");
        DialogAction(dialog=>{
            var confirm=Find<Button>(dialog).Single(control=>control.Tag as string=="passive-confirm-support-1");
            Press(dialog,(string)confirm.Content);
            Press(dialog,"Сохранить");
        });
        window.EditSkill(5);
        Assert(partial.passiveCoverage.Length==2&&partial.passiveCoverage.Any(gap=>gap.slot==5&&gap.support==0),
            "WPF confirmation only clears the chosen support");
        DialogAction(dialog=>Press(dialog,"Подтвердить пустой слот"));
        window.EditSkill(7);
        var reopened=Storage.Open(catalog).builds.Single(build=>build.id==partial.id);
        Assert(reopened.passiveCoverage.Length==1&&reopened.passiveCoverage[0].slot==5&&reopened.passiveCoverage[0].support==0,
            "WPF saved the partial correction without erasing the other gap");
        Console.WriteLine("OK D32.1: passive import and partial edits, coverage hashes, D31 measurement, and incomplete defense");
    }
}
}
#endif
