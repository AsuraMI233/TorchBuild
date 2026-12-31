#if TEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckP1(Catalog catalog,Planner plan){
        var old=new Build{hero=0,name="Ключевой талант при нуле"};
        TalentPlan.TrySetPanel(old,catalog,0,0);
        old.trees[0].major[0]=TalentPlan.MajorOptions(catalog,0,0).First();
        string file=Path.Combine(Storage.Folder,"invalid-major.json");
        string data=Storage.Json.Serialize(old);
        File.WriteAllText(file,data);
        string before=File.ReadAllText(Storage.FileName);
        Assert(!old.Check(catalog)&&!old.trees[0].Valid(catalog)&&TalentPlan.Issue(old,catalog).Contains("нужно 12 очков, распределено 0"),
            "model rejects unearned major and names its panel and threshold");
        plan.ImportBuildFile(file);plan.UpdateLayout();ClickTag(plan,"talent-repair-cancel");
        Assert(File.ReadAllText(Storage.FileName)==before&&File.ReadAllText(file)==data,"talent repair preview cancels without writing");
        plan.ImportBuildFile(file);plan.UpdateLayout();ClickTag(plan,"talent-repair-save");
        var repaired=Storage.Open(catalog).builds[0];
        Assert(repaired.id!=old.id&&repaired.Check(catalog)&&repaired.trees[0].id==0&&repaired.trees[0].Points()==0&&
            repaired.trees[0].major[0]==""&&File.ReadAllText(file)==data,"WPF saves only an explicit safe repair as a new build");
        old.trees[0].major[0]=TalentPlan.MajorOptions(catalog,0,1).First();
        Assert(TalentPlan.Issue(old,catalog).Contains("не относится к этой позиции"),"wrong threshold variant is not accepted");

        string log=Path.Combine(Storage.Folder,SteamLogLocator.LogName);
        File.WriteAllText(log,(Login("8003","97")+Dressed("1","1","7349","20")).TrimEnd('\n','\r'));
        plan.ShowSteamImport(log);plan.UpdateLayout();
        var mode=Find<ComboBox>(plan).Single(combo=>combo.Tag as string=="steam-read-mode");
        Assert(mode.SelectedIndex==0,"chosen UE_game.log defaults to archive");
        ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
        Assert(SteamButton(plan,"steam-save").IsEnabled,"complete archival line at EOF can be imported");
        mode.SelectedIndex=1;WaitForSteamPreview(plan);
        Assert(!SteamButton(plan,"steam-save").IsEnabled&&Find<TextBlock>(plan)
            .Any(text=>text.Tag as string=="steam-import-status"&&text.Text.Contains("Незавершённые снимки")),
            "mode change clears and reruns preview; same EOF is incomplete live");
        File.WriteAllText(log,Login("8003","97")+Dressed("1","1","7349","20")+"+skills+skills+...\nend\n");
        plan.ShowSteamJournal(log,true);plan.UpdateLayout();
        Assert(Find<ComboBox>(plan).Single(combo=>combo.Tag as string=="steam-read-mode").SelectedIndex==1,
            "detected journal defaults to live");
        ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
        Assert(!SteamButton(plan,"steam-save").IsEnabled,"live truncated dump cannot be saved even with a following delimiter");

        var spike=new Build{hero=0,name="Сводная оценка Steam",notes=SteamLogSnapshot.NotesMarker};
        spike.skills[0]=new Skill{name="Морозный шип",level=20};
        spike.gear[4]=Gear.From(catalog.items["Rusted_Bronze_Sword"]);
        var legacy=(Dictionary<string,object>)Storage.Json.DeserializeObject(Storage.Json.Serialize(spike));
        legacy.Remove("summaryExplicit");
        Assert(BuildMigration.UpgradeBuild(legacy,catalog).damage.autoCritMultiplier,"legacy field absence still triggers D26");
        spike.damage=DamageSkills.ImportedSpikeProfile(catalog,spike);
        plan.SelectBuild(spike);plan.EditDamage();plan.UpdateLayout();
        before=File.ReadAllText(Storage.FileName);
        ClickTag(plan,"dps-summary");ClickTag(plan,"dps-summary-cancel");
        Assert(!spike.summaryExplicit&&spike.damage!=null&&File.ReadAllText(Storage.FileName)==before,"cancelling summary retains the explicit profile and file");
        ClickTag(plan,"dps-summary");ClickTag(plan,"dps-summary-apply");
        File.WriteAllText(file,Storage.Json.Serialize(spike));
        Assert(spike.summaryExplicit&&Storage.Open(catalog).builds[0].damage==null&&Storage.Import(file,catalog).damage==null,
            "confirmed summary survives reopening and JSON import without D26 restoration");
        plan.EditDamage();plan.UpdateLayout();Press(plan,"Сохранить профиль DPS");
        Assert(spike.damage!=null&&!spike.summaryExplicit&&!Storage.Open(catalog).builds[0].summaryExplicit,"saving detailed profile clears the summary override");
        Console.WriteLine("OK D29 P1: confirmed offhand restriction, major thresholds and safe repair, Steam read modes, persistent summary selection");
    }

    static void CheckAdvisor(Catalog d,Planner plan){
        var source=ScenarioTestBuild(d);
        source.name="Проверка советника";source.level=80;source.scenario=null;
        source.damage.buildBonuses=true;source.damage.resistance[2]=0;
        source.profile.str=source.profile.dex=source.profile.intelligence=0;
        TalentPlan.TrySetPanel(source,d,0,0);
        var helmet=Gear.From(d.items["Footman_Helmet"]);
        helmet.mods["inc"]=12;helmet.mods["hp"]=40;
        var inventory=new Build{hero=0,name="Свои предметы"};
        inventory.gear[0]=helmet;
        var options=new AdviceOptions{Budget=0};
        Assert(BuildAdvisor.Evaluate(d,source,options).Proposals.Length==0,"plan limit 115 does not grant earned points");
        options.FreePoints=1;
        var only=BuildAdvisor.Evaluate(d,source,options);
        Assert(only.Proposals.Length==1&&only.Proposals[0].Comparable&&only.Proposals[0].Points==1,
            "one confirmed point gives one comparable quick change at zero monetary budget");
        options.OwnedGear=helmet;options.GearSlot=0;options.FreePoints=2;
        var campaign=BuildAdvisor.Evaluate(d,source,options);
        Assert(campaign.Proposals.Length>=2&&campaign.Proposals.Length<=3&&campaign.Proposals.Select(p=>p.Evidence).Distinct().Count()==campaign.Proposals.Length&&
            campaign.Proposals[0].Group=="Быстрые правки","different campaign candidates without duplicate results");
        options.Stage=AdviceStage.FirstMaps;
        var maps=BuildAdvisor.Evaluate(d,source,options);
        Assert(maps.Proposals[0].Group=="Под цель"&&maps.Proposals[0].Steps[0].Rule==AdviceStep.GearRule&&
            maps.Proposals[0].Readiness.Contains("заданный удар"),"first maps prioritizes coordinated gear and an explicit threat check");
        options.LockedSlots[0]=true;
        Assert(BuildAdvisor.Evaluate(d,source,options).Proposals.All(p=>p.Steps.All(s=>s.Rule!=AdviceStep.GearRule)),
            "locked gear is never changed");
        options.LockedSlots[0]=false;
        options.OwnedSupport=new SupportLink{id="Seal_Conversion",level=20};options.SupportSlot=0;
        Assert(BuildAdvisor.Evaluate(d,source,options).Issues.Any(reason=>reason.Contains("Поддержка несовместима")),"incompatible selected support is declined");
        options.LockMain=true;
        Assert(BuildAdvisor.Evaluate(d,source,options).Issues.Any(reason=>reason.Contains("Основной навык закреплён")),"main lock protects all links");
        options.LockMain=false;options.OwnedSupport=null;
        var overReserved=Storage.Clone(source);
        for(int i=0;i<3;i++)overReserved.skills[5+i]=new Skill{name=d.mechanics.Find(new[]{"Fearless","Nimbleness","Spell_Amplification"}[i]).name};
        var refused=BuildAdvisor.Evaluate(d,overReserved,options);
        Assert(refused.Proposals.Length==0&&refused.Issues.Any(reason=>reason.Contains("резерв")),"unsafe reservation disqualifies steps");
        var partial=Storage.Clone(source);
        partial.damage.modifiers=new[]{new DamageModifier{name="Условие неизвестно",condition=-1}};
        var limited=BuildAdvisor.Evaluate(d,partial,options);
        Assert(limited.Proposals.Length>0&&limited.Proposals.All(p=>!p.Comparable&&!p.Evidence.Contains("DPS")&&p.Uncertainty.Contains("Неизвестно условие")),
            "partial DPS shows confirmed bonuses only, with reason");
        options.Goal=AdviceGoal.Survival;
        Assert(BuildAdvisor.Evaluate(d,source,options).Proposals.Any(p=>p.Evidence.Contains("общей угрозе")),"survival uses one common threat");
        options.Goal=AdviceGoal.Clear;
        Assert(BuildAdvisor.Evaluate(d,source,options).Proposals.Length==0,"clear-time coverage is explicitly unavailable");
        var historic=Storage.Clone(source);historic.rulesSnapshotId=BuildRules.Ss13;
        options.Goal=AdviceGoal.Damage;
        Assert(BuildAdvisor.Evaluate(d,historic,options).Issues.Single().Contains("SS13"),"SS13 advisor remains unavailable");

        var weapon=Gear.From(d.bases.First(item=>item.two));
        weapon.mods["inc"]=50;
        var dual=Storage.Clone(source);
        dual.gear[9]=Gear.From(d.bases.First(item=>item.slot==9));
        var swap=new AdviceOptions{Goal=AdviceGoal.Damage,OwnedGear=weapon,GearSlot=4,FreePoints=0};
        swap.LockedSlots[9]=true;
        Assert(BuildAdvisor.Evaluate(d,dual,swap).Issues.Any(reason=>reason.Contains("Слот закреплён")),"hidden offhand removal is rejected");
        swap.LockedSlots[9]=false;
        var exchange=BuildAdvisor.Evaluate(d,dual,swap).Proposals.Single();
        Build armed;Reservation after;
        Assert(exchange.Steps[0].RemovesOffhand&&exchange.Steps[0].Title.Contains("снять из второй руки")&&
            BuildAdvisor.Apply(d,dual,swap,exchange.Steps,out armed,out after)==null&&armed.gear[9]==null&&dual.gear[9]!=null,
            "unlocked offhand removal is explicit and applies only to a validated copy");

        var original=ScenarioTestBuild(d);
        original.name="Совет для сценария";original.level=80;
        original.damage.buildBonuses=true;
        TalentPlan.TrySetPanel(original,d,0,0);
        original.scenario.measurement=original.scenario.Capture(original,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        plan.SelectBuild(inventory);plan.SelectBuild(original);plan.UpdateLayout();ClickTag(plan,"nav-advice");
        ClickTag(plan,"advice-evaluate");
        Assert(!AdviceCards(plan).Any(),"empty result is shown before any points or inventory are confirmed");
        Find<ComboBox>(plan).Single(c=>c.Tag as string=="advice-goal").SelectedIndex=(int)AdviceGoal.Clear;
        ClickTag(plan,"advice-evaluate");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("проверенной модели покрытия")),"clear goal explains its scope");
        Find<ComboBox>(plan).Single(c=>c.Tag as string=="advice-goal").SelectedIndex=(int)AdviceGoal.Damage;
        Find<TextBox>(plan).Single(input=>input.Tag as string=="advice-points").Text="2";
        OpenAdviceAdvanced(plan);
        Find<TextBox>(plan).Single(input=>input.Tag as string=="advice-budget").Text="";
        var selection=Find<ComboBox>(plan).Single(c=>c.Tag as string=="advice-gear");
        selection.SelectedItem=selection.Items.Cast<string>().Single(item=>item.Contains("Свои предметы"));
        Find<CheckBox>(plan).Single(t=>t.Tag as string=="advice-owned").IsChecked=true;
        ClickTag(plan,"advice-evaluate");
        Assert(AdviceCards(plan).Count()>=2,"WPF shows multiple owned alternatives with confirmed points");
        ClickTag(plan,"advice-check-ranking");
        Assert(Find<TextBlock>(plan).Any(text=>text.Tag as string=="advice-ranking"&&text.Text.Contains("Порядок совпал"))&&
            Find<TextBlock>(plan).Any(text=>text.Tag as string=="advice-quality"&&text.Text.Contains("лимит не задан")),
            "fixed scenario gives a repeatable ranking and exposes unknown budget");
        string previous=File.ReadAllText(Storage.FileName);
        ClickTag(plan,"advice-preview-1");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("КАМПАНИЯ → ПЕРВЫЕ КАРТЫ"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("Допуск к первым картам не проверен"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("при неизвестном бюджете"))&&File.ReadAllText(Storage.FileName)==previous,
            "preview shows the route, scoped readiness and unknown budget without writing");
        Find<ComboBox>(plan).Single(c=>c.Tag as string=="advice-feedback-budget").SelectedIndex=1;
        ClickTag(plan,"advice-feedback-yes");
        var feedback=new AdviceQualityStore(Storage.Folder).Read().Single();
        Assert(feedback.suitable&&feedback.withinBudget==true&&feedback.rules==BuildRules.Ss14&&
            File.ReadAllText(Storage.FileName)==previous,"feedback is local, scoped to this scenario and separates budget");
        Find<ComboBox>(plan).Single(c=>c.Tag as string=="advice-feedback-budget").SelectedIndex=2;
        ClickTag(plan,"advice-feedback-no");
        feedback=new AdviceQualityStore(Storage.Folder).Read().Single();
        Assert(!feedback.suitable&&feedback.withinBudget==false&&File.ReadAllText(Storage.FileName)==previous,
            "a revised rating replaces the same vote and leaves the original build intact");
        ClickTag(plan,"advice-back");
        Find<ComboBox>(plan).Single(c=>c.Tag as string=="advice-stage").SelectedIndex=(int)AdviceStage.FirstMaps;
        ClickTag(plan,"advice-evaluate");ClickTag(plan,"advice-preview-0");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("ПЛАН ДЛЯ ПЕРВЫХ КАРТ")),"changing stage changes the route");
        ClickTag(plan,"advice-save");
        var library=Storage.Open(d);
        var saved=library.builds[0];
        var old=library.builds.Single(build=>build.id==original.id);
        Assert(saved.id!=old.id&&saved.Check(d)&&saved.scenario.measurement==null&&old.scenario.measurement.sha256==original.scenario.measurement.sha256&&
            old.trees[0].Points()==0&&old.gear[0]==null,"saving advice creates a validated copy and leaves the original and its measurement untouched");
        Console.WriteLine("OK D30.3 advice: confirmed budget, stage/goal, compatibility, readiness, reservations, locked slots, partial metrics, preview and save/open");
    }

    static IEnumerable<Button> AdviceCards(Planner plan){
        return Find<Button>(plan).Where(button=>(button.Tag as string??"").StartsWith("advice-preview-",StringComparison.Ordinal));
    }

    static void OpenAdviceAdvanced(Planner plan){
        Find<Expander>(plan).Single(x=>x.Tag as string=="advice-advanced").IsExpanded=true;
        plan.UpdateLayout();
    }

    static void CheckAdviceQuickControls(Catalog catalog,Planner plan){
        var source=ScenarioTestBuild(catalog);
        source.damage.buildBonuses=true;
        Assert(TalentPlan.TrySetPanel(source,catalog,0,0),"quick advice fixture has a plan with 115 remaining points");
        double width=plan.Width,height=plan.Height;
        try{
            plan.Width=870;plan.Height=690;
            plan.SelectBuild(source);plan.UpdateLayout();ClickTag(plan,"nav-advice");
            foreach(int narrow in new[]{870,900}){
                plan.Width=narrow;plan.UpdateLayout();
                var scroll=Find<ScrollViewer>(plan).First(viewer=>viewer.Content is System.Windows.Controls.Border);
                var controls=new System.Windows.FrameworkElement[]{
                    Find<ComboBox>(plan).Single(x=>x.Tag as string=="advice-stage"),
                    Find<ComboBox>(plan).Single(x=>x.Tag as string=="advice-goal"),
                    Find<TextBox>(plan).Single(x=>x.Tag as string=="advice-points"),
                    SteamButton(plan,"advice-evaluate")
                };
                Assert(scroll.ScrollableWidth==0&&controls.All(control=>{
                    var point=control.TranslatePoint(new System.Windows.Point(),scroll);
                    return point.X>=0&&point.Y>=0&&point.X+control.ActualWidth<=scroll.ActualWidth+1&&
                        point.Y+control.ActualHeight<=scroll.ActualHeight;
                }),"quick advice fits the first viewport at "+narrow+" px");
            }
            var advanced=Find<Expander>(plan).Single(x=>x.Tag as string=="advice-advanced");
            Assert(!advanced.IsExpanded,"advanced options are initially collapsed");
            var header=Find<System.Windows.Controls.Primitives.ToggleButton>(advanced).First(button=>button.IsVisible);
            Assert(header.Focusable&&header.IsTabStop,"native expander header can receive keyboard focus");
            var points=Find<TextBox>(plan).Single(x=>x.Tag as string=="advice-points");
            var status=Find<TextBlock>(plan).Single(x=>x.Tag as string=="advice-points-status");
            Assert(points.Text==""&&status.Text.Contains("неизвестны"),"remaining plan points are not substituted for unknown game points");
            ClickTag(plan,"advice-evaluate");
            Assert(!AdviceCards(plan).Any(),"unknown game points allow zero talent spending");
            points.Text="0";ClickTag(plan,"advice-evaluate");
            Assert(status.Text=="Подтверждённые свободные очки: 0."&&!AdviceCards(plan).Any(),"confirmed zero is distinct from unknown");
            points.Text="1";ClickTag(plan,"advice-evaluate");
            Assert(status.Text.EndsWith("1.")&&AdviceCards(plan).Any(),"one confirmed point can yield a talent proposal");
            points.Text="115";ClickTag(plan,"advice-evaluate");
            Assert(status.Text.EndsWith("115.")&&AdviceCards(plan).Any(),"115 is accepted only when entered explicitly");
            header.IsChecked=true;plan.UpdateLayout();
            Assert(advanced.IsExpanded,"the keyboard-focusable header opens the options");
            var target=Find<ComboBox>(plan).Single(x=>x.Tag as string=="advice-target-stage");
            var budget=Find<TextBox>(plan).Single(x=>x.Tag as string=="advice-budget");
            target.SelectedIndex=2;budget.Text="7";
            header.IsChecked=false;plan.UpdateLayout();
            Assert(!advanced.IsExpanded&&points.Text=="115"&&
                Find<ScrollViewer>(plan).First(viewer=>viewer.Content is System.Windows.Controls.Border).ScrollableWidth==0,
                "collapse leaves the confirmed points and does not add horizontal scrolling");
            header.IsChecked=true;plan.UpdateLayout();
            Assert(target.SelectedIndex==2&&budget.Text=="7"&&
                Find<ScrollViewer>(plan).First(viewer=>viewer.Content is System.Windows.Controls.Border).ScrollableWidth==0,
                "reopening the advanced panel preserves selections and width");
        }finally{plan.Width=width;plan.Height=height;}
        Console.WriteLine("OK D36: narrow advice, unknown/0/1/115 points and advanced options");
    }

    static void CheckRankedComponents(Catalog catalog){
        var b=ScenarioTestBuild(catalog);b.scenario=null;b.level=80;b.damage.buildBonuses=true;
        TalentPlan.TrySetPanel(b,catalog,0,0);
        var options=new AdviceOptions{FreePoints=6,Budget=0};
        var paths=BuildAdvisor.TalentRoutes(catalog,b,options).ToArray();
        Assert(paths.Length>0&&paths.All(path=>path.Length<=6&&path[0].Requirement.Contains("Связующий")),
            "advisor includes affordable linked talent routes");
        Build copy;Reservation reserve;
        Assert(BuildAdvisor.Apply(catalog,b,options,paths[0],out copy,out reserve)==null&&copy.trees[0].Points()==paths[0].Length,
            "route validates every bridge before the target");
        options.FreePoints=0;
        Assert(!BuildAdvisor.TalentRoutes(catalog,b,options).Any(),"zero points cannot produce a paid talent route");
        var weak=Gear.From(catalog.items["Footman_Helmet"]);weak.mods["inc"]=5;
        var strong=Storage.Clone(weak);strong.mods["inc"]=50;
        options.GearSlot=0;options.OwnedGear=weak;options.GearAlternatives=new[]{strong};
        var result=BuildAdvisor.Evaluate(catalog,b,options);
        Assert(result.Proposals.Length==2&&result.Proposals[0].Steps[0].Item.mods["inc"]==50,
            "local confirmed gear alternatives rank by modeled gain");
        options.OwnedGear=null;options.GearAlternatives=null;options.OwnedPact=new PactSelection{id=21220,allocated=1};options.PactSlot=0;
        Assert(BuildAdvisor.Evaluate(catalog,b,options).Proposals.Any(row=>row.Steps[0].Rule==AdviceStep.PactRule),
            "confirmed spell pet uses existing combat effects");
        var spike=CardBuild("Морозный шип",DamageSkills.FrostSpike);
        spike.damage.weapon=false;spike.damage.damage[0]=new DamageRange{min=100,max=100};
        spike.damage.ss14.frostbite=0;spike.damage.ss14.hits=0;spike.damage.resistance[2]=0;
        options.OwnedPact=null;options.OwnedSupport=new SupportLink{id="Steamroll",level=20};options.SupportSlot=0;
        Assert(BuildAdvisor.Evaluate(catalog,spike,options).Proposals.Any(row=>row.Steps[0].Rule==AdviceStep.SupportRule&&
            row.Tradeoff.Contains("−20")), "confirmed Frost Spike support shows its speed tradeoff");
        options.OwnedSupport.level=19;
        Assert(BuildAdvisor.Evaluate(catalog,spike,options).Proposals.Length==0,"unverified support level does not produce a numerical gain");
        Console.WriteLine("OK D33.4: owned gear ranking, talent bridges, confirmed support and combat pet");
    }

    static void CheckAdviceStages(Catalog catalog,Planner plan){
        for(int stage=0;stage<3;stage++){
            var source=ScenarioTestBuild(catalog);source.scenario=null;source.level=30+stage*25;
            source.damage.buildBonuses=true;TalentPlan.TrySetPanel(source,catalog,0,0);
            plan.SelectBuild(source);plan.UpdateLayout();ClickTag(plan,"nav-advice");
            Find<ComboBox>(plan).Single(x=>x.Tag as string=="advice-stage").SelectedIndex=stage;
            OpenAdviceAdvanced(plan);
            Find<ComboBox>(plan).Single(x=>x.Tag as string=="advice-target-stage").SelectedIndex=Math.Min(3,stage+2);
            ClickTag(plan,"advice-evaluate");
            Assert(!AdviceCards(plan).Any()&&Find<Button>(plan).Any(button=>
                button.Content as string=="Примерить сохранённый предмет или поддержку"),"zero resources expose a usable next action");
            Find<TextBox>(plan).Single(x=>x.Tag as string=="advice-points").Text="1";
            ClickTag(plan,"advice-evaluate");
            Assert(AdviceCards(plan).Count()==1,"targets respect one available point");
            ClickTag(plan,"advice-preview-0");
            Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains(" → ")&&text.Text.Contains(AdviceStages[stage].ToUpperInvariant())),
                "current and target stage are shown on the verified route");
        }
        CheckAdviceQuickControls(catalog,plan);
        Console.WriteLine("OK D33.5: three progression contexts, target routes and zero-resource next action");
    }
}
}
#endif
