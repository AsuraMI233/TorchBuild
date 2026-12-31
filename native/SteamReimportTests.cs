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
        string path=Path.Combine(Storage.Folder,"atomic-export.json");
        Storage.ExportBuild(path,old);Storage.ExportBuild(path,copy);
        Assert(Storage.Import(path,catalog).level==82,"atomic export replaces a round-trip file");
        File.WriteAllText(path,new string('x',Storage.SeparateBuildBytes+1));
        bool refused=false;
        try{Storage.Import(path,catalog);}catch(InvalidDataException){refused=true;}
        Assert(refused,"oversized separate JSON is rejected by byte count");
        plan.ShowMain();
        Console.WriteLine("OK D33.2: protected repeated Steam import with preview and atomic bounded build JSON");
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
