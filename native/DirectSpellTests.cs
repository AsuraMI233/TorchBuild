#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static Build DirectSpellBuild(Catalog catalog,string id,int level){
        var build=new Build{hero=0,level=100,name="D39 · "+id};
        build.skills[0]=new Skill{name=catalog.mechanics.Find(id).name,level=level};
        build.gear[4]=Gear.From(catalog.items["Headless_Cleric_Wand"]);
        build.damage=new DamageProfile{weapon=false,weaponCrit=false,buildBonuses=false,
            ss14=new DamageSs14{skillId=DamageSkills.Id(catalog,build.skills[0])},resistance=new double?[]{0,0,0,0,0}};
        return build;
    }

    static void CheckDirectSpellsAndErosionMagus(Catalog catalog,Planner plan){
        var ice=DirectSpellBuild(catalog,"Ice_Lances",20);
        var beam=DirectSpellBuild(catalog,"Scorching_Beam",20);
        var moon=DirectSpellBuild(catalog,"Moons_Dawn",20);
        var spells=new[]{ice,beam,moon};
        var neutral=DamageCalculator.Evaluate(catalog,spells);
        var expected=new[]{1908.06,667.5,486.875};
        for(int i=0;i<spells.Length;i++){
            Assert(spells[i].Check(catalog)&&neutral[i].CardMode&&neutral[i].Packets.Count==1&&neutral[i].Unknown.Count>0,
                "only the proven direct spell component is compiled");
            Near(neutral[i].Dps.Value,expected[i],"SS14 direct spell neutral oracle");
            var immune=Storage.Clone(spells[i]);
            immune.damage.resistance=new double?[]{100,100,100,100,100};
            var zero=DamageCalculator.Evaluate(catalog,immune)[0];
            Assert(zero.Dps==0&&zero.Packets.Count==1,"full protection yields a computed zero");
        }
        ice.skills[0].level=1;
        Near(DamageCalculator.Evaluate(catalog,ice)[0].Dps.Value,20.79,"Ice Lances level one");
        ice.skills[0].level=20;
        var added=ice.damage.ss14.added[(int)DamageType.Cold];
        added.min=added.max=10;
        Near(DamageCalculator.Evaluate(catalog,ice)[0].Dps.Value,1943.326,"Ice Lances added damage effectiveness");
        ice.damage.buildBonuses=true;
        var wand=ice.gear[4];
        var cold=catalog.pools[wand.Source(catalog).pool].Single(a=>a.tier=="1"&&a.desc=="Добавляет (64–66) - (85–87) ед. урона холодом к заклинаниям");
        wand.picks.Add(new Choice{id=cold.id,values=new[]{65.0,86}});
        var ring=Gear.From(catalog.items["Myriad_Radiance_Ward_Ring"]);
        var shared=catalog.pools[ring.Source(catalog).pool].Single(a=>a.tier=="1"&&a.desc=="Добавляет (44–46) - (54–56) ед. физического урона к атакам и заклинаниям");
        ring.picks.Add(new Choice{id=shared.id,values=new[]{45.0,55}});
        ice.gear[6]=ring;
        var dagger=Gear.From(catalog.items["Thief_Short_Dagger"]);
        var local=catalog.pools[dagger.Source(catalog).pool].Single(a=>a.tier=="1"&&a.desc=="Добавляет (125–127) - (165–167) ед. урона холодом к предмету");
        dagger.picks.Add(new Choice{id=local.id,values=new[]{126.0,166}});
        ice.gear[9]=dagger;
        var equipped=DamageCalculator.Evaluate(catalog,ice)[0];
        Near(equipped.Dps.Value,(1239+(10+75.5+50)*2.29)*1.54*1.4,"manual and spell equipment each enter effectiveness once");
        Assert(equipped.Packets.Count==2&&equipped.Trace.Count(x=>x.StartsWith("Добавлено экипировкой"))==2,
            "spell-specific and shared lines remain typed, offhand local is excluded");
        var bolt=Storage.Clone(ice);
        bolt.skills[0].name=catalog.mechanics.Find("Homing_Frost_Bolt").name;
        bolt.damage.ss14.skillId=DamageSkills.FrostBolt;
        Near(DamageCalculator.Evaluate(catalog,bolt)[0].Dps.Value,(990+10*1.83)*1.54*1.4,"old Frost Bolt still uses manual added damage");

        beam.damage.speed=1500;
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,6675,"calculated direct spell rate cap");
        beam.scenario=new DamageScenario{sources=new[]{new DamageSource{slot=0,skillId="Scorching_Beam",
            mode=DamageSource.Independent,amount=40}},resistance=new double?[]{0,0,0,0,0}};
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,8900,"measured beam activations remain uncapped");

        moon.gear[4]=Gear.From(catalog.items["Woodvine_Light_Crossbow"]);
        var wrong=DamageCalculator.Evaluate(catalog,moon)[0];
        Assert(wrong.Error.Contains(DamageCalculator.MoonsDawnWeaponRequirement)&&!wrong.Dps.HasValue,
            "Moon's Dawn blocks a known incompatible weapon");
        moon.gear[4]=Gear.From(catalog.items["Witherbark_Staff"]);
        var unknown=DamageCalculator.Evaluate(catalog,moon)[0];
        Assert(unknown.Dps>0&&unknown.Unknown.Any(text=>text.Contains("Совместимость оружия не подтверждена")),
            "uncertain weapon classification keeps a conditional estimate only");

        const string moonGuid="818c9a95-5438-5fb2-a70c-898a28ddf9d7";
        var imported=PublicGuideImport.Read(GuideFixture(mainSkillGuid:moonGuid),GuideTestSlug).CreateBuild(catalog,"base");
        Assert(imported.damage!=null&&imported.damage.ss14.skillId==DamageSkills.MoonsDawn&&
            DamageCalculator.Evaluate(catalog,imported)[0].CardMode,"a public Moon's Dawn opens with direct card");
        imported.damage=null;
        imported.@base["flat"]=35;
        var earlier=DamageCalculator.Evaluate(catalog,imported)[0];
        Assert(!earlier.Dps.HasValue&&earlier.Unavailable.Contains("карточку SS14"),"old public Moon's Dawn avoids partial flat-only DPS");
        plan.SelectBuild(imported);plan.UpdateLayout();
        ClickTag(plan,"dps-open-card");
        Assert(Find<CheckBox>(plan).Single(control=>control.Tag as string=="dps-ss14").IsChecked==true&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("вторичные клинки вне расчёта"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("Дополнительные ручные диапазоны",StringComparison.OrdinalIgnoreCase)),
            "the imported overview links to the right editable spell card");
        Press(plan,"Сохранить профиль DPS");
        Assert(Storage.Open(catalog).builds.Single(build=>build.id==imported.id).damage.ss14.skillId==DamageSkills.MoonsDawn,
            "the linked spell card can be saved and reopened");

        var iris=PublicGuideImport.Read(GuideFixture(),GuideTestSlug).CreateBuild(catalog,"iris");
        iris.erosionMagus=new ErosionMagusProfile{min=100,max=100,level=20,resistance=0};
        var report=DamageCalculator.Evaluate(catalog,iris)[0];
        Assert(!report.Dps.HasValue&&report.Unavailable.Contains("Module: Trog Mage")&&report.Packets.Count==0&&
            report.ErosionMagus.Packets.Single().Path.Single()==DamageType.Erosion&&report.ErosionMagus.Unknown.Count>0,
            "Iris has a separate Scattered Mud estimate while her main skill stays unavailable");
        Near(report.ErosionMagus.Dps.Value,125,"Scattered Mud level 20");
        iris.erosionMagus.level=1;
        Near(DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Dps.Value,83.75,"Scattered Mud level one");
        iris.erosionMagus.level=19;
        Near(DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Dps.Value,126.25,"Scattered Mud follows the published row 19");
        iris.erosionMagus.resistance=100;
        Assert(DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Dps==0,"minion full protection gives zero");
        iris.erosionMagus.min=null;
        Assert(!iris.Check(catalog)&&DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Error!=null,"minion range requires both bounds");
        iris.erosionMagus=null;
        var automatic=DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus;
        Near(automatic.Dps.Value,375,"Scattered Mud uses the level 20 summon base when the override is absent");
        Assert(automatic.Trace.Any(text=>text.Contains("Табличная база призыва"))&&automatic.Unknown.Count>0,
            "automatic minion base and remaining uncertainties are visible");
        iris.skills[5].level=1;
        Near(DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Dps.Value,8.375,"level one summon base and matching action level");
        iris.erosionMagus=new ErosionMagusProfile{level=20,resistance=0};
        Near(DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Dps.Value,12.5,
            "manual action level never changes the level one summon base");
        iris.skills[5].level=20;
        iris.erosionMagus.level=1;
        Near(DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Dps.Value,251.25,
            "Scattered Mud coefficient can be modeled at a different level from the summon");
        iris.skills[5].level=21;
        iris.erosionMagus.level=20;
        Near(DamageCalculator.Evaluate(catalog,iris)[0].ErosionMagus.Dps.Value,375,
            "published summon base stays at 300 above level 20 when the action level is confirmed");
        iris.skills[5].level=20;
        iris.erosionMagus=null;

        var scenario=ScenarioTestBuild(catalog);
        scenario.skills[5]=new Skill{name=iris.skills[5].name,level=20};
        scenario.scenario.measurement=scenario.scenario.Capture(scenario,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        string fingerprint=scenario.scenario.Snapshot(scenario);
        scenario.erosionMagus=new ErosionMagusProfile{min=99,max=101,resistance=0};
        scenario.@base["inc"]=1000; // Kept out of both the closed player profile and the minion calculation.
        var twoReports=DamageCalculator.Evaluate(catalog,scenario)[0];
        Near(twoReports.Dps.Value,140,"minion never enters player DPS");
        Near(twoReports.ErosionMagus.Dps.Value,125,"minion ignores player bonuses");
        Assert(twoReports.ErosionMagus.Unknown.Any(text=>text.Contains("уровень пассивного камня"))&&
            (!DamageBackend.NativeAvailable||DamageBackend.LastNativeBatchSize==twoReports.Packets.Count+1),
            "minion uses the shared packet batch with explicit level fallback");
        scenario.@base.Remove("inc");
        var measured=DamageCalculator.Evaluate(catalog,scenario)[0];
        Assert(scenario.scenario.Snapshot(scenario)==fingerprint&&measured.Scenario.Deviation.HasValue,
            "separate minion inputs do not invalidate existing player measurements");
        Near(measured.Scenario.Deviation.Value,12,"existing player comparison remains separate");

        plan.SelectBuild(iris);plan.UpdateLayout();ClickTag(plan,"dps-open-report");
        Assert(Find<TextBlock>(plan).Single(text=>text.Tag as string=="dps-magus-value").Text.StartsWith("375 DPS")&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("Module: Trog Mage")),"report shows the automatic minion separately");
        string saved=File.ReadAllText(Storage.FileName);
        ClickTag(plan,"dps-magus-edit");
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-min").Text="100";
        ClickTag(plan,"dps-magus-save");
        Assert(File.ReadAllText(Storage.FileName)==saved&&iris.erosionMagus==null,"invalid minion input does not save");
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-max").Text="100";
        ClickTag(plan,"dps-magus-preview");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("≈ 125 DPS"))&&File.ReadAllText(Storage.FileName)==saved,
            "minion preview shows the verified result without saving");
        ClickTag(plan,"dps-magus-back");
        Assert(iris.erosionMagus==null,"cancel leaves the minion profile empty");
        ClickTag(plan,"dps-magus-edit");
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-min").Text="100";
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-max").Text="100";
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-level").Text="20";
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-res").Text="25";
        ClickTag(plan,"dps-magus-save");
        var reopened=Storage.Open(catalog).builds.Single(build=>build.id==iris.id);
        Assert(reopened.erosionMagus.resistance==25&&reopened.erosionMagus.level==20&&
            Find<TextBlock>(plan).Single(text=>text.Tag as string=="dps-magus-value").Text.StartsWith("93,75 DPS"),
            "saved minion profile reopens with its own resistance");
        Near(DamageCalculator.Evaluate(catalog,reopened)[0].ErosionMagus.Dps.Value,93.75,"saved minion target");
        ClickTag(plan,"dps-magus-edit");
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-min").Text="";
        Find<TextBox>(plan).Single(text=>text.Tag as string=="magus-max").Text="";
        ClickTag(plan,"dps-magus-save");
        var cleared=Storage.Open(catalog).builds.Single(build=>build.id==iris.id);
        Assert(!cleared.erosionMagus.min.HasValue&&cleared.erosionMagus.resistance==25,"clearing both bounds restores the base without losing the target");
        Near(DamageCalculator.Evaluate(catalog,cleared)[0].ErosionMagus.Dps.Value,281.25,"reopened summon table base and saved target");
        plan.ShowMain();
        Console.WriteLine("OK D39 spell cards and Scattered Mud: direct oracles, weapon guard, typed equipment, separate batch and WPF");
    }
}
}
#endif
