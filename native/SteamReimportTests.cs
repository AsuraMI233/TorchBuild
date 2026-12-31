#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckSteamReimport(Catalog catalog,Planner plan){
        string log=Path.Combine(Storage.Folder,"repeat.log");
        File.WriteAllText(log,Login("8003","81")+Dressed("1","1","7349","19")+"end\n");
        var old=SteamLogImport.Scan(catalog,log,false).Snapshots.Single().CreateBuild(catalog);
        old.skills[0].level=18;
        old.notes+="\nМоя ручная правка";
        File.WriteAllText(log,Login("8003","82")+Dressed("1","1","7349","20")+"end\n");
        var next=SteamLogImport.Scan(catalog,log,false).Snapshots.Single();
        plan.SelectBuild(old);plan.UpdateLayout();
        string bytes=File.ReadAllText(Storage.FileName);
        plan.ShowSteamReimport(old,next,plan.Content);plan.UpdateLayout();
        Assert(Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-0").IsChecked==true&&
            Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-1").IsChecked==false&&
            !Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-2").IsEnabled,
            "reimport selects untouched level, protects manual skill and disables missing gear");
        ClickTag(plan,"steam-repeat-back");
        Assert(File.ReadAllText(Storage.FileName)==bytes,"reimport preview and cancel are read-only");
        plan.ShowSteamReimport(old,next,plan.Content);plan.UpdateLayout();ClickTag(plan,"steam-repeat-save");
        var copy=Storage.Open(catalog).builds[0];
        Assert(copy.id!=old.id&&copy.level==82&&copy.skills[0].level==18&&copy.notes==old.notes&&old.level==81,
            "picked section updates only the copy");
        old.steamBaseline=null;
        plan.ShowSteamReimport(old,next,plan.Content);plan.UpdateLayout();
        Assert(!SteamButton(plan,"steam-repeat-save").IsEnabled,"legacy reimport starts with an explicit choice");
        File.WriteAllText(log,Login("8003","83")+Dressed("1","1","7054","20")+"end\n");
        var switched=SteamLogImport.Scan(catalog,log,false).Snapshots.Single();
        plan.ShowSteamReimport(old,switched,plan.Content);plan.UpdateLayout();
        var skills=Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-1");
        Assert(skills.IsEnabled,"Frost Spike skill section is complete");skills.IsChecked=true;
        ClickTag(plan,"steam-repeat-save");
        var justSaved=plan.b;
        Assert(justSaved.id!=old.id&&justSaved.level==old.level&&justSaved.damage!=null&&
            justSaved.damage.ss14.skillId==DamageSkills.FrostSpike&&old.damage==null&&
            DamageSkills.Id(catalog,old.skills[0])==DamageSkills.FrostBolt,"merged copy has its auto profile immediately");
        var reopened=Storage.Open(catalog).builds[0];
        Assert(reopened.id==justSaved.id&&reopened.damage!=null&&reopened.damage.ss14.skillId==DamageSkills.FrostSpike&&
            reopened.damage.autoCritMultiplier==justSaved.damage.autoCritMultiplier,"automatic profile survives reopening");
        old.summaryExplicit=true;
        plan.ShowSteamReimport(old,switched,plan.Content);plan.UpdateLayout();
        Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-1").IsChecked=true;
        ClickTag(plan,"steam-repeat-save");
        Assert(plan.b.summaryExplicit&&plan.b.damage==null&&Storage.Open(catalog).builds[0].damage==null,
            "explicit summary is kept during merge and reopening");
        old.summaryExplicit=false;
        old.damage=new DamageProfile{weapon=false,rate=4};
        plan.ShowSteamReimport(old,switched,plan.Content);plan.UpdateLayout();
        Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-1").IsChecked=true;
        ClickTag(plan,"steam-repeat-save");
        Assert(plan.b.damage.ss14==null&&plan.b.damage.rate==4&&old.damage.rate==4&&
            Storage.Open(catalog).builds[0].damage.rate==4,"manual profile is kept during merge and reopening");
        Console.WriteLine("OK audit: Steam merge DPS profile before and after reopening");
        string path=Path.Combine(Storage.Folder,"atomic-export.json");
        Storage.ExportBuild(path,old);Storage.ExportBuild(path,copy);
        Assert(Storage.Import(path,catalog).level==82,"atomic export replaces a round-trip file");
        File.WriteAllText(path,new string('x',Storage.SeparateBuildBytes+1));
        bool refused=false;
        try{Storage.Import(path,catalog);}catch(InvalidDataException){refused=true;}
        Assert(refused,"oversized separate JSON is rejected by byte count");
        plan.ShowMain();
        CheckSteamReimportDetails(catalog,plan);
        Console.WriteLine("OK D33.2: protected repeated Steam import with preview and atomic bounded build JSON");
    }

    static void CheckSteamReimportDetails(Catalog catalog,Planner plan){
        var snapshot=new SteamLogSnapshot{Hero=0,Level=90};
        for(int i=0;i<snapshot.Coverage.Length;i++)snapshot.Coverage[i]=SteamCoverage.Supported;
        snapshot.Skills[0]=new Skill{name="Морозный шип",level=18};
        snapshot.Skills[0].links[0]=new SupportLink{id="Haunt",level=19};
        snapshot.Gear[0]=Gear.From(catalog.items["Rock_Lizards_Skull"]);
        snapshot.Pacts[0]=new PactSelection{id=21220,rank=2,allocated=1};
        var original=snapshot.CreateBuild(catalog);
        var trait=original.PathFor(catalog).nodes.Where(node=>node.req>1).OrderBy(node=>node.req).First();
        original.gear[0].rolls[1].values[0]=85;
        snapshot.Gear[0].rolls[1].values[0]=100;
        snapshot.Level=91;
        snapshot.Skills[0].level=20;snapshot.Skills[0].links[0].level=20;
        snapshot.Progress.selected.Add(trait.id);
        snapshot.Trees[0]=new Tree{id=0,ranks=new int[catalog.trees[0].nodes.Length]};
        snapshot.Trees[0].ranks[Array.FindIndex(catalog.trees[0].nodes,node=>node.x==0&&node.parent<0)]=1;
        snapshot.Pacts[0].rank=3;snapshot.Pacts[0].allocated=3;
        plan.SelectBuild(original);plan.UpdateLayout();
        string bytes=File.ReadAllText(Storage.FileName);
        plan.ShowSteamReimport(original,snapshot,plan.Content);plan.UpdateLayout();
        Func<int,string> change=section=>Find<TextBlock>(plan).Single(text=>text.Tag as string=="steam-repeat-change-"+section).Text;
        Assert(change(0).Contains("90")&&change(0).Contains("91")&&
            change(1).Contains("ур. 18")&&change(1).Contains("ур. 19")&&change(1).Contains("ур. 20")&&
            change(1).Contains(catalog.mechanics.Find("Haunt").name)&&
            change(2).Contains("85")&&change(2).Contains("100")&&change(2).Contains(original.gear[0].name)&&
            change(3).Contains(trait.name)&&change(4).Contains("1 очков")&&
            change(5).Contains("C2")&&change(5).Contains("C3")&&change(5).Contains("очки 1")&&change(5).Contains("очки 3"),
            "all six sections show actual changes, including affixes with the same item name");
        Assert(Find<TextBlock>(plan).Any(text=>text.Tag as string=="steam-repeat-unchanged-1")&&
            Find<TextBlock>(plan).Any(text=>text.Tag as string=="steam-repeat-manual-2")&&
            Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-2").IsChecked==false,
            "separate unchanged details and conflicts leave manual changes unchecked");
        ClickTag(plan,"steam-repeat-back");
        Assert(File.ReadAllText(Storage.FileName)==bytes,"detailed preview and cancel are read-only");
        snapshot.Coverage[5]=SteamCoverage.Partial;
        snapshot.PactSlotIssues[1]="Ранг не подтверждён журналом.";
        plan.ShowSteamReimport(original,snapshot,plan.Content);plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Tag as string=="steam-repeat-unknown-5")&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("Ранг не подтверждён журналом"))&&
            !Find<CheckBox>(plan).Single(x=>x.Tag as string=="steam-repeat-section-5").IsEnabled,
            "unknown inputs remain separate and the partial section is unavailable for replacement");
        ClickTag(plan,"steam-repeat-save");
        var saved=Storage.Open(catalog).builds[0];
        Assert(saved.id!=original.id&&saved.level==91&&saved.skills[0].links[0].level==20&&
            saved.gear[0].rolls[1].values[0]==85&&saved.progress.selected.Contains(trait.id)&&saved.trees[0].Points()==1&&
            saved.pacts[0].rank==2&&original.level==90&&original.skills[0].links[0].level==19&&original.progress.selected.Count==0,
            "the copy applies complete selected sections and protects the manual gear and partial pets");
        Console.WriteLine("OK D36: detailed repeat Steam preview for all six sections");
    }

    static void CheckVariants(Catalog catalog,Planner plan){
        var source=ScenarioTestBuild(catalog);source.name="D33.3 original";source.scenario=null;source.level=80;
        var donor=Storage.Clone(source);donor.id=Guid.NewGuid().ToString("N");donor.name="D33.3 donor";
        donor.gear[0]=Gear.From(catalog.items["Footman_Helmet"]);
        plan.SelectBuild(donor);plan.SelectBuild(source);plan.UpdateLayout();
        string bytes=File.ReadAllText(Storage.FileName);
        ClickTag(plan,"nav-variants");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="variant-gear").SelectedItem=
            Find<ComboBox>(plan).Single(x=>x.Tag as string=="variant-gear").Items.Cast<string>().Single(x=>x.Contains(donor.name));
        ClickTag(plan,"variant-preview");
        Assert(Find<TextBlock>(plan).Any(x=>x.Text.Contains("Примерка · номинальный резерв"))&&
            Find<TextBlock>(plan).Any(x=>x.Text.Contains("ЗАЩИТА ОТ ОБЩЕЙ УГРОЗЫ")),"try-on reports reserve, DPS and defense");
        ClickTag(plan,"variant-back");
        Assert(source.gear[0]==null&&File.ReadAllText(Storage.FileName)==bytes,"try-on cancel leaves original unchanged");
        ClickTag(plan,"nav-variants");
        Find<TextBox>(plan).Single(x=>x.Tag as string=="variant-name").Text="D33.3 route";
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="variant-support").SelectedIndex=1;
        ClickTag(plan,"variant-preview");ClickTag(plan,"variant-save");
        var variant=Storage.Open(catalog).builds[0];
        Assert(variant.name=="D33.3 route"&&variant.variantRootId==source.id&&variant.skills[0].links[0]!=null&&source.skills[0].links[0]==null,
            "named variant saves a compatible support and links to the original");
        ClickTag(plan,"nav-variants");
        var family=Find<ComboBox>(plan).Single(x=>x.Tag as string=="variant-related");
        Assert(family.Items.Count==2&&!family.Items.Cast<string>().Any(label=>label.Contains(donor.name)),
            "variant switcher only lists the root family");
        family.SelectedIndex=0;
        ClickTag(plan,"variant-open");
        Assert(plan.b.id==source.id,"variant switcher opens the original");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="variant-related").SelectedIndex=1;
        ClickTag(plan,"variant-open");
        Assert(plan.b.id==variant.id,"original switcher returns to the named variant");
        plan.CompareView();plan.UpdateLayout();
        var selectors=Find<ComboBox>(plan).Where(x=>x.Tag as string=="comparison-left"||x.Tag as string=="comparison-right").ToArray();
        selectors[0].SelectedItem=selectors[0].Items.Cast<string>().Single(x=>x.Contains(donor.name));
        selectors[1].SelectedItem=selectors[1].Items.Cast<string>().Single(x=>x.Contains(source.name));
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="survival-comparison-threat").SelectedIndex=1;
        Find<CheckBox>(plan).Single().IsChecked=false;
        plan.ShowMain();plan.CompareView();plan.UpdateLayout();
        Assert(Find<ComboBox>(plan).Single(x=>x.Tag as string=="comparison-left").SelectedItem.ToString().Contains(donor.name)&&
            Find<ComboBox>(plan).Single(x=>x.Tag as string=="comparison-right").SelectedItem.ToString().Contains(source.name)&&
            Find<ComboBox>(plan).Single(x=>x.Tag as string=="survival-comparison-threat").SelectedIndex==1&&
            Find<CheckBox>(plan).Single().IsChecked==false,"pair GUIDs and comparison settings survive navigation");
        Console.WriteLine("OK D33.3: reversible try-on, named variant and session comparison");
    }
}
}
#endif
