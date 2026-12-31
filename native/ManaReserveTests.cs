#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckManaMeasurement(Catalog catalog,Planner window){
        var source=ScenarioTestBuild(catalog);
        source.name="Проверка замера маны";source.level=94;source.baseMode="legacyManual";
        source.scenario=null;source.damage.buildBonuses=true;source.damage.resistance[2]=0;
        source.@base["mana"]=789.76;source.@base["hp"]=1000;
        source.gear[0]=Gear.From(catalog.items["Footman_Helmet"]);
        source.skills[5]=new Skill{name=catalog.mechanics.Find("Fearless").name,level=20};
        source.skills[6]=new Skill{name=catalog.mechanics.Find("Precise_Projectiles").name,level=20};
        TalentPlan.TrySetPanel(source,catalog,0,0);
        Func<Build,Reservation> calc=build=>catalog.mechanics.CalculateReservation(build,catalog,Rules.Collect(build,catalog));
        var options=new AdviceOptions{FreePoints=1,Budget=0,UseOwned=false};
        var first=calc(source);
        Near(first.mana,1,"two passives total 100 percent nominally");
        Assert(first.MeasuredMana==null&&BuildAdvisor.Evaluate(catalog,source,options).Issues.Any(text=>text.Contains("Замера маны нет")),
            "nominal 100 percent remains guarded without a measurement");
        source.manaMeasurement=ManaReserveMeasurement.Capture(source,catalog,Rules.Collect(source,catalog),first,777,776,DateTimeOffset.UtcNow);
        Assert(source.Check(catalog)&&calc(source).MeasuredMana.Available==1,"verified 777 minus 776 yields exactly one unit");
        Near(Rules.Collect(source,catalog).V("mana"),789.76,"measurement is separate from calculated maximum");
        var independent=Storage.Clone(source);
        independent.@base["inc"]=9;independent.@base["speed"]=3;independent.@base["armor"]=20;
        independent.gear[0].mods["armor"]=20;independent.gear[0].name="Своё имя";
        independent.name="Этикетка";independent.notes="Мои заметки";
        Assert(calc(independent).MeasuredMana.Available==1,"attack, speed and defense changes preserve the input fingerprint");
        var changed=Storage.Clone(source);changed.@base["mana"]++;
        Assert(calc(changed).MeasuredMana==null&&BuildAdvisor.Evaluate(catalog,changed,options).Issues.Any(text=>text.Contains("замер маны устарел")||
            text.Contains("Замер маны устарел")),"mana maximum edits expire the measurement and restore the cautious nominal guard");
        changed=Storage.Clone(source);changed.level++;
        Assert(calc(changed).MeasuredMana==null,"level is part of the measured context even with the legacy manual base");
        changed=Storage.Clone(source);changed.rulesSnapshotId=BuildRules.Ss13;
        Assert(calc(changed).MeasuredMana==null,"another rules snapshot expires the measurement");
        changed=Storage.Clone(source);changed.skills[0].links[0]=new SupportLink{id="Increased_Area",level=20};
        Assert(catalog.mechanics.CanSupport(changed.skills[0],"Increased_Area",0,changed,0)&&
            calc(changed).MeasuredMana.Available==1,"compatible active support changes do not affect measured reserve");
        changed=Storage.Clone(source);changed.skills[5].links[0]=new SupportLink{id="Restrain",level=20};
        Assert(catalog.mechanics.CanSupport(changed.skills[5],"Restrain",0,changed,5)&&
            calc(changed).MeasuredMana==null&&calc(changed).mana<1,"compatible passive support cost edits expire it");
        changed=Storage.Clone(source);changed.skills[5].level--;
        Assert(calc(changed).MeasuredMana==null&&calc(changed).mana==1,"passive level changes expire it even when the displayed total stays at 100%");
        changed=Storage.Clone(source);changed.@base["sealComp"]=5;
        Assert(calc(changed).MeasuredMana==null,"compensation changes expire it");
        changed=Storage.Clone(source);
        changed.gear[0]=Gear.From(catalog.bases.First(item=>item.Fits(0)&&item.id!=source.gear[0].refId));
        Near(Rules.Collect(changed,catalog).V("mana"),789.76,"replacement can leave modeled mana equal");
        Assert(calc(changed).MeasuredMana==null,"same resource totals do not prove an equipment replacement safe");
        changed=Storage.Clone(source);changed.pacts=new PactSelection[Pactspirits.SlotCount];
        changed.pacts[0]=new PactSelection{id=21220,allocated=1};
        Assert(calc(changed).MeasuredMana==null,"a pet change invalidates the mana observation");
        changed.manaMeasurement=ManaReserveMeasurement.Capture(changed,catalog,Rules.Collect(changed,catalog),calc(changed),
            777,776,DateTimeOffset.UtcNow);
        PactDestinies.Set(changed.pacts[0],1,TestDestiny(1,100350102,3));
        Near(Rules.Collect(changed,catalog).V("mana"),789.76,"unsupported Destiny can leave modeled mana equal");
        Assert(changed.Check(catalog)&&calc(changed).MeasuredMana==null,"an unsupported Destiny change still invalidates the observation");
        var zero=Storage.Clone(source);zero.manaMeasurement.sealedMana=777;
        Assert(calc(zero).MeasuredMana.Available==0&&BuildAdvisor.Evaluate(catalog,zero,options).Issues.Any(text=>text.Contains("доступно 0 маны")),
            "a valid zero remainder rejects the step");
        zero.manaMeasurement.sealedMana=778;
        Assert(!zero.Check(catalog),"published measurement cannot seal more than its maximum");
        var advice=BuildAdvisor.Evaluate(catalog,source,options).Proposals;
        Assert(advice.Length>0&&advice.All(item=>item.Points<=1),"matching measurement enables independent legal advice");
        Build accepted;Reservation after;
        Assert(BuildAdvisor.Apply(catalog,source,options,advice[0].Steps,out accepted,out after)==null&&after.MeasuredMana.Available==1,
            "the proposal's checked copy inherits the matching measurement");

        var withDps=ScenarioTestBuild(catalog);
        string beforeFingerprint=withDps.scenario.Snapshot(withDps);
        withDps.manaMeasurement=ManaReserveMeasurement.Capture(withDps,catalog,Rules.Collect(withDps,catalog),calc(withDps),777,776,DateTimeOffset.UtcNow);
        Assert(beforeFingerprint==withDps.scenario.Snapshot(withDps),"mana measurement does not change the DPS fingerprint");

        source.manaMeasurement=null;
        window.SelectBuild(source);window.UpdateLayout();
        string before=File.ReadAllText(Storage.FileName);
        ClickTag(window,"mana-measure-edit");
        Find<TextBox>(window).Single(field=>field.Tag as string=="mana-measure-max").Text="777";
        var sealedField=Find<TextBox>(window).Single(field=>field.Tag as string=="mana-measure-sealed");
        sealedField.Text="778";
        Assert(!SteamButton(window,"mana-measure-save").IsEnabled,"WPF rejects impossible measured input");
        sealedField.Text="776";
        Assert(Find<TextBlock>(window).Any(text=>text.Tag as string=="mana-measure-preview"&&text.Text=="Доступно 1 маны."),
            "WPF shows the difference before saving");
        ClickTag(window,"mana-measure-cancel");
        Assert(source.manaMeasurement==null&&File.ReadAllText(Storage.FileName)==before,"cancelling leaves old JSON byte-identical");
        ClickTag(window,"mana-measure-edit");
        Find<TextBox>(window).Single(field=>field.Tag as string=="mana-measure-max").Text="777";
        Find<TextBox>(window).Single(field=>field.Tag as string=="mana-measure-sealed").Text="776";
        ClickTag(window,"mana-measure-save");
        Assert(Find<TextBlock>(window).Any(text=>text.Tag as string=="mana-measured-values"&&text.Text.Contains("максимум 777 · запечатано 776 · доступно 1"))&&
            Find<TextBlock>(window).Any(text=>text.Text.Contains("Мана · номинально")&&text.Text.Contains("100%")),
            "WPF shows measured mana next to the nominal percentage");
        var reopened=Storage.Open(catalog).builds.Single(build=>build.id==source.id);
        Assert(reopened.Check(catalog)&&calc(reopened).MeasuredMana.Available==1&&reopened.manaMeasurement.source==ManaReserveMeasurement.GameScreen,
            "Save/Open keeps the verified input hash and source");
        ClickTag(window,"nav-advice");
        Find<TextBox>(window).Single(field=>field.Tag as string=="advice-points").Text="1";
        ClickTag(window,"advice-evaluate");ClickTag(window,"advice-preview-0");
        Assert(Find<TextBlock>(window).Any(text=>text.Text.Contains("Действующий замер: доступно 1 маны. Оплата навыков не проверена.")),
            "advice preview explains the mana that its copy actually has available");
        Console.WriteLine("OK D31: 777/776/1, zero, scoped fingerprint, active and passive supports, WPF cancel/save/open and advisor");
    }
}
}
#endif
