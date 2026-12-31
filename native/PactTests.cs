#if TEST
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckPactspirits(Catalog d,Planner plan,string mode){
        var catalog=d.pactspirits;
        Assert(catalog.patch=="SS14"&&catalog.revision==515&&catalog.license=="CC0-1.0"&&
            catalog.pets.Count(pet=>pet.category==Pactspirits.Combat)==114&&
            catalog.pets.Count(pet=>pet.category==Pactspirits.Loot)==70&&
            catalog.Find(10110)==null&&catalog.Find(10120)==null,"SS14 Pactspirit projection");
        var heart=catalog.Find(21220);
        Assert(heart.order.Take(10).SequenceEqual(new[]{1,2,7,3,4,8,5,6,9,10})&&
            heart.order.Skip(10).SequenceEqual(Enumerable.Range(11,6)),"combat prerequisites and destinies");
        for(int rank=1;rank<=6;rank++){
            Assert(ReferenceEquals(heart.Node(rank,1),heart.Node(1,1)),"inherits the base node at rank "+rank);
            Assert(heart.Node(rank,10).Count(e=>e.stat==332988)==1,"major node replaces the earlier rank");
        }

        var neutral=new Build{hero=0,name="Эталон питомцев",damage=new DamageProfile{weapon=false}};
        neutral.skills[0]=new Skill{name="Ледяное кольцо"};
        neutral.damage.damage[2]=new DamageRange{min=100,max=100};
        neutral.damage.resistance[2]=0;
        var original=Storage.Json.DeserializeObject(Storage.Json.Serialize(neutral)) as System.Collections.Generic.Dictionary<string,object>;
        original.Remove("pacts");
        neutral=BuildMigration.UpgradeBuild(original,d);
        Assert(neutral.pacts==null&&neutral.version==6,"old schema 6 has an empty pact lineup");
        Near(Rules.Totals(neutral,d)["dps"],100,"no pacts in legacy JSON");

        neutral.pacts=new PactSelection[6];
        var choice=new PactSelection{id=21220};
        neutral.pacts[0]=choice;
        Near(Rules.Totals(neutral,d)["dps"],100,"new combat pet starts with zero points");
        choice.allocated=3;
        Near(Rules.Totals(neutral,d)["dps"],148,"third allocated point is node seven");
        choice.allocated=10;
        Near(Rules.Totals(neutral,d)["dps"],180.264,"Heartbloom C1");
        choice.rank=6;
        var heartReport=DamageCalculator.Evaluate(d,neutral)[0];
        Near(heartReport.Stats["dps"],222.025856,"Heartbloom C6");
        Near(heartReport.Stats["crit"],0,"unverified critical rating leaves critical chance alone");
        Assert(heartReport.Unknown.Any(line=>line.Contains("101010087"))&&
            DamageBackend.LastNativeBatchSize==(mode=="native"?1:0),"pact unknown and backend batch");
        Near(DamageBackend.Managed(heartReport.Packets.Single().Input).Dps,222.025856,"pact packet parity");
        neutral.damage.buildBonuses=false;
        Near(Rules.Totals(neutral,d)["dps"],100,"build bonuses off excludes every pact combat bonus");
        neutral.damage.buildBonuses=true;

        choice.id=21210;choice.rank=1;
        Near(Rules.Totals(neutral,d)["dps"],140.616,"Ripplepop C1");
        choice.rank=6;
        Near(Rules.Totals(neutral,d)["dps"],163.448064,"Ripplepop C6");
        neutral.pacts[0]=null;
        var twins=new PactSelection{id=21130};
        neutral.pacts[3]=twins;
        foreach(int rank in new[]{1,6}){
            twins.rank=rank;
            Near(Rules.Totals(neutral,d)["dps"],100,"loot has no DPS C"+rank);
            Near(catalog.Find(21130).Node(rank,10).Single().Value,rank==1?18:28,"verified loot copying C"+rank);
        }
        Assert(Pactspirits.ActivePoints(catalog.Find(21130),twins)==10&&twins.allocated==0&&neutral.Check(d),"loot auto activation");
        twins.allocated=1;Assert(!neutral.Check(d),"cannot allocate loot points");
        twins.allocated=0;neutral.pacts[4]=twins;
        Assert(!neutral.Check(d),"duplicates rejected");
        neutral.pacts[4]=null;neutral.pacts[0]=twins;neutral.pacts[3]=null;
        Assert(!neutral.Check(d),"invalid slot category");
        neutral.pacts[0]=new PactSelection{id=10110};
        Assert(!neutral.Check(d),"unknown pact rejected");
        neutral.pacts[0]=new PactSelection{id=21220,rank=7};
        Assert(!neutral.Check(d),"invalid rank rejected");
        neutral.pacts[0]=new PactSelection{id=21220,allocated=11};
        Assert(!neutral.Check(d),"invalid allocation rejected");

        var typed=Storage.Clone(neutral);
        typed.pacts[0]=new PactSelection{id=2310,allocated=2};
        typed.damage.conversions=new[]{new DamageConversion{from=0,to=1,percent=100}};
        typed.damage.damage[2]=new DamageRange();
        typed.damage.damage[0]=new DamageRange{min=100,max=100};
        typed.damage.resistance[1]=0;
        Near(Rules.Totals(typed,d)["dps"],124,"pact lightning increase follows conversion");
        typed.pacts[1]=new PactSelection{id=7310,allocated=5};
        typed.damage.resistance[1]=50;
        typed.damage.penetration[1]=20;
        Near(Rules.Totals(typed,d)["dps"],93,"lightning pact penetration sums once");
        typed.pacts[0]=new PactSelection{id=15210,allocated=2};
        typed.damage.conversions[0].to=4;
        typed.damage.resistance[4]=0;
        Near(Rules.Totals(typed,d)["dps"],128,"erosion increased damage on matching paths only");
        typed.pacts[0]=new PactSelection{id=7130,rank=6,allocated=10};
        typed.damage.conversions[0].to=3;
        typed.damage.resistance[3]=0;
        Near(Rules.Totals(typed,d)["dps"],112,"additional fire damage from the rank node");
        typed.pacts[0]=new PactSelection{id=7210,allocated=5};
        typed.damage.conversions[0].to=2;
        typed.damage.resistance[2]=50;
        Near(Rules.Totals(typed,d)["dps"],55,"cold pact penetration");
        typed.pacts[0]=new PactSelection{id=1130,allocated=9};
        typed.skills[0]=new Skill{name="Морозный шип"};
        Near(Rules.Totals(typed,d)["rate"],1.16,"attack speed matches attacks");
        typed.skills[0]=new Skill{name="Ледяное кольцо"};
        Near(Rules.Totals(typed,d)["rate"],1,"attack speed does not affect a spell");

        neutral.pacts=null;
        plan.SelectBuild(neutral);plan.UpdateLayout();
        var navigation=Find<WrapPanel>(plan).Single(panel=>panel.Children.OfType<Button>().Any(button=>button.Tag as string=="nav-pacts"));
        var labels=navigation.Children.OfType<Button>().Select(button=>button.Content as string).ToArray();
        Assert(Array.IndexOf(labels,"Питомцы")==Array.IndexOf(labels,"Таланты")+1&&plan.Title.StartsWith("TorchBuild "+Program.Version+" "),
            "top navigation exposes Pets directly next to Talents in the current release");
        ClickTag(plan,"nav-pacts");
        var firstSlot=PactControl<Button>(plan,"pact-slot-1");
        Assert(firstSlot.Focusable&&System.Windows.Automation.AutomationProperties.GetName(firstSlot)=="Боевой слот 1: Выбрать питомца"&&
            System.Windows.Automation.AutomationProperties.GetName(PactControl<Button>(plan,"pact-slot-4")).StartsWith("Трофейный слот 4:")&&
            System.Windows.Automation.AutomationProperties.GetName(PactControl<TextBox>(plan,"pact-search")).Contains("Поиск"),
            "empty slots and catalog have distinct accessible names");
        Assert(PactControl<ListBox>(plan,"pact-catalog").Items.Count==114,"default filter shows combat pets");
        PactControl<ComboBox>(plan,"pact-category").SelectedIndex=0;
        Assert(PactControl<ListBox>(plan,"pact-catalog").Items.Count==184,"all named pets available in the catalog");
        PactControl<ComboBox>(plan,"pact-rarity").SelectedIndex=3;
        Assert(PactControl<ListBox>(plan,"pact-catalog").Items.Count==
            catalog.pets.Count(pet=>pet.rarity==100),"rarity filter uses catalog values");
        PactControl<ComboBox>(plan,"pact-rarity").SelectedIndex=0;
        PactControl<TextBox>(plan,"pact-search").Text="нежного сердца";
        var matches=PactControl<ListBox>(plan,"pact-catalog").Items.Cast<string>().ToArray();
        Assert(matches.Length==2&&matches.Any(name=>name.EndsWith(" · 21220"))&&
            matches.Any(name=>name.EndsWith(" · 21120")),"catalog name search includes both Heartbloom variants");
        SelectPact(plan,21220);
        ClickTag(plan,"pact-equip");
        var locked=PactControl<Button>(plan,"pact-node-2");
        Assert(!locked.IsEnabled&&(string)locked.ToolTip=="Сначала вложите очко в предыдущий узел цепочки.",
            "node two is locked until the previous point is allocated");
        ClickTag(plan,"pact-node-1");
        ClickTag(plan,"pact-node-2");
        Assert(PactControl<Button>(plan,"pact-slot-1")==firstSlot&&Find<TextBlock>(firstSlot).Any(text=>text.Text.Contains("боевые очки 2 / 10")),
            "slot keeps its control and updates visible allocation");
        Assert(PactControl<Button>(plan,"pact-node-7").IsEnabled&&
            !PactControl<Button>(plan,"pact-node-3").IsEnabled,"node seven opens before node three");
        foreach(int point in heart.order.Skip(2).Take(8))ClickTag(plan,"pact-node-"+point);
        for(int rank=2;rank<=6;rank++){
            PactControl<ComboBox>(plan,"pact-rank").SelectedIndex=rank-1;
            plan.UpdateLayout();
            Assert(PactControl<ComboBox>(plan,"pact-rank").SelectedIndex==rank-1&&
                Find<TextBlock>(plan).Any(t=>t.Text.Contains("10 / 10")),"UI rank and allocation C"+rank);
        }
        Assert(neutral.pacts==null&&Find<TextBlock>(plan).Any(t=>t.Text.Contains("урон приспешников"))&&
            Find<TextBlock>(plan).Any(t=>t.Text.Contains("Эффект вне расчёта")&&t.Text.Contains("statId 101010087"))&&
            Find<TextBlock>(firstSlot).Any(text=>text.Text.Contains("C6 · боевые очки 10 / 10")),
            "draft isolation, visible rank and separate unsupported effects");
        ClickTag(plan,"pact-slot-2");
        SelectPact(plan,21220);
        Assert(!PactControl<Button>(plan,"pact-equip").IsEnabled,"UI duplicate blocked");
        ClickTag(plan,"pact-slot-4");
        SelectPact(plan,21130);
        ClickTag(plan,"pact-equip");
        Assert(Find<TextBlock>(plan).Any(t=>t.Text.Contains("копирования добычи")&&t.Text.Contains("18%")),"UI shows C1 loot copying");
        Assert(Find<TextBlock>(PactControl<Button>(plan,"pact-slot-4")).Any(text=>text.Text.Contains("10 трофейных узлов активны")),
            "loot slot communicates automatic node activation");
        PactControl<ComboBox>(plan,"pact-rank").SelectedIndex=5;
        plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(t=>t.Text.Contains("копирования добычи")&&t.Text.Contains("28%")),"UI shows C6 loot copying");
        ClickTag(plan,"pact-save");
        var saved=Storage.Open(d).builds.Single(build=>build.id==neutral.id);
        Assert(saved.version==6&&saved.pacts[0].rank==6&&saved.pacts[0].allocated==10&&
            saved.pacts[3].rank==6&&saved.pacts[3].allocated==0,"saved and reopened lineup");
        Near(Rules.Totals(saved,d)["dps"],222.025856,"saved pact DPS");
        string export=Path.Combine(Storage.Folder,"pacts-export.json");
        File.WriteAllText(export,Storage.Json.Serialize(saved));
        var imported=Storage.Import(export,d);
        imported.pacts[0].rank=1;
        Assert(saved.pacts[0].rank==6&&imported.pacts[3].id==21130,"import and independent deep copy");

        plan.lib.builds[plan.lib.builds.IndexOf(neutral)]=saved;
        plan.SelectBuild(saved);plan.UpdateLayout();
        ClickTag(plan,"nav-pacts");
        ClickTag(plan,"pact-replace");
        Assert(PactControl<TextBox>(plan,"pact-search").Text==""&&
            PactControl<ComboBox>(plan,"pact-category").SelectedIndex==1,"replace opens the relevant catalog with no search filter");
        SelectPact(plan,21210);
        Assert(PactControl<Button>(plan,"pact-equip").Content as string=="Заменить питомца","replacement has an explicit action");
        ClickTag(plan,"pact-equip");
        Assert(PactControl<ComboBox>(plan,"pact-rank").SelectedIndex==0,"replacement starts at C1");
        PactControl<ComboBox>(plan,"pact-rank").SelectedIndex=2;
        ClickTag(plan,"pact-save");
        var replacement=Storage.Open(d).builds.Single(build=>build.id==saved.id).pacts[0];
        Assert(replacement.id==21210&&replacement.rank==3&&replacement.allocated==0,"replacement and new rank survive save and reopen");
        Near(Rules.Totals(saved,d)["dps"],100,"replacement leaves no prior combat bonus");
        ClickTag(plan,"nav-pacts");ClickTag(plan,"pact-remove");ClickTag(plan,"pact-save");
        Assert(saved.pacts[0]==null&&saved.pacts[3].id==21130,"removal clears only the selected slot");
        string beforeCancel=File.ReadAllText(Storage.FileName);
        ClickTag(plan,"nav-pacts");ClickTag(plan,"pact-slot-4");ClickTag(plan,"pact-remove");ClickTag(plan,"pact-cancel");
        Assert(saved.pacts[3].id==21130&&File.ReadAllText(Storage.FileName)==beforeCancel,"cancel discards draft removal");
        Console.WriteLine("OK D37: accessible pet slots, ranks, live points, replace/remove and cancel");
        Console.WriteLine("OK Pactspirits: 184 entries, ranks, zero points, type bonuses, loot, WPF and JSON ("+mode+")");
    }

    static TControl PactControl<TControl>(Planner plan,string tag) where TControl:Control {
        return Find<TControl>(plan).Single(control=>control.Tag as string==tag);
    }

    static void SelectPact(Planner plan,int id){
        PactControl<TextBox>(plan,"pact-search").Text=id.ToString(CultureInfo.InvariantCulture);
        var catalog=PactControl<ListBox>(plan,"pact-catalog");
        Assert(catalog.Items.Count==1,"catalog ID search");
        catalog.SelectedIndex=0;
        plan.UpdateLayout();
    }
}
}
#endif
