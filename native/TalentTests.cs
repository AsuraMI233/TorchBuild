#if TEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static int AvailableNode(Build build,Catalog d,int slot){
        var probe=Storage.Clone(build);
        probe.talentBudget=TalentPlan.Spent(build)+1;
        return Enumerable.Range(0,probe.trees[slot].ranks.Length).First(i=>TalentPlan.TryAllocate(probe,d,slot,i,1));
    }
    static void FillTree(Build build,Catalog d,int slot,int target){
        var tree=build.trees[slot];
        var nodes=d.trees[tree.id].nodes;
        var order=Enumerable.Range(0,nodes.Length).OrderBy(i=>nodes[i].x).ToArray();
        while(tree.Points()<target){
            Assert(order.Any(i=>TalentPlan.TryAllocate(build,d,slot,i,1)),"no allocatable node in panel "+slot);
        }
    }
    static void CheckTalentMigration(Catalog d){
        var old=new Build{hero=0,talentBudget=200,id="retained",name="Старый план"};
        Assert(TalentPlan.TrySetPanel(old,d,0,0)&&TalentPlan.TrySetPanel(old,d,1,6),"old fixture panels");
        FillTree(old,d,1,60);
        // The old application allowed an advanced panel from another family.
        var shape=new Build{hero=0,talentBudget=200};
        Assert(TalentPlan.TrySetPanel(shape,d,0,1),"legacy family");
        FillTree(shape,d,0,60);
        old.trees[0]=shape.trees[0];
        old.trees[0].major[0]=d.trees[1].major[0];
        old.trees[0].major[1]=d.trees[1].major[3];

        string previousFolder=Storage.Folder;
        Storage.Folder=Path.Combine(previousFolder,"v4-talent-migration");
        try{
            Directory.CreateDirectory(Storage.Folder);
            var raw=(Dictionary<string,object>)Storage.Json.DeserializeObject(Storage.Json.Serialize(old));
            raw["trees"]=old.trees.Take(3).ToArray();
            raw.Remove("talentBudget");raw.Remove("legacyTreeIds");

            var oldPath=Path.Combine(Storage.Folder,"builds-v3.json");
            raw["version"]=3;
            string json=Storage.Json.Serialize(new{current=1,builds=new object[]{new{version=3,hero=0,name="Первый"},raw}});
            File.WriteAllText(oldPath,json);
            var lib=Storage.Open(d);
            var saved=lib.builds[1];
            Assert(lib.current==1&&saved.id=="retained"&&saved.version==6&&saved.talentBudget==120&&
                saved.trees[3].id==-1&&TalentPlan.Spent(saved)==120,"legacy current and over 115");
            Assert(saved.trees[0].id==1&&saved.trees[1].id==6&&saved.trees[0].major.SequenceEqual(old.trees[0].major)&&
                saved.trees[0].ranks.SequenceEqual(old.trees[0].ranks)&&saved.trees[1].ranks.SequenceEqual(old.trees[1].ranks),
                "legacy panels, major talents and ranks preserved");
            Assert(TalentPlan.HasLegacySelection(saved)&&saved.Check(d),"legacy family accepted");
            Assert(TalentPlan.TrySetPanel(saved,d,3,2)&&saved.Check(d),"legacy can choose fourth");
            Storage.Save(lib);
            var reopened=Storage.Open(d).builds[1];
            Assert(reopened.Check(d)&&reopened.trees[3].id==2&&reopened.talentBudget==120&&
                File.ReadAllText(oldPath)==json&&File.Exists(Storage.FileName+".bak"),"v4 reopen and no writes to v3");

            string import=Path.Combine(Storage.Folder,"import.json");
            raw["skills"]=new object[8];
            foreach(int version in new[]{1,2}){
                raw["version"]=version;
                File.WriteAllText(import,Storage.Json.Serialize(raw));
                var b=Storage.Import(import,d);
                Assert(b.Check(d)&&b.talentBudget==120&&b.trees[3].id==-1&&b.trees[0].ranks.SequenceEqual(old.trees[0].ranks),
                    "legacy import "+version);
            }
            File.WriteAllText(import,Storage.Json.Serialize(reopened));
            var imported=Storage.Import(import,d);
            Assert(imported.Check(d)&&imported.trees[3].id==2&&imported.talentBudget==120,"v4 export/import");
            Assert(TalentPlan.TrySetPanel(imported,d,1,10)&&imported.Check(d)&&!TalentPlan.HasLegacySelection(imported),
                "legacy exception ends after compatible replacement");
        }finally{Storage.Folder=previousFolder;}
    }
    static void CheckTalentPlan(Catalog d,Planner plan){
        CheckTalentMigration(d);
        var example=new Build{hero=0,name="Четыре панели"};
        Assert(example.trees.Length==4&&example.talentBudget==115&&!TalentPlan.PanelOptions(example,d,1).Any(),"default and first required");
        for(int first=0;first<6;first++){
            Assert(TalentPlan.TrySetPanel(example,d,0,first),"basic selection");
            Assert(TalentPlan.PanelOptions(example,d,1).SequenceEqual(Enumerable.Range(6+first*4,4)),"second family "+first);
        }
        Assert(TalentPlan.TrySetPanel(example,d,1,26)&&!TalentPlan.TrySetPanel(example,d,2,26)&&
            TalentPlan.TrySetPanel(example,d,2,1),"compatible, no duplicate, third basic");
        Assert(TalentPlan.ClearsSecond(example,0,0)&&TalentPlan.TrySetPanel(example,d,0,0)&&example.trees[1].id==-1,
            "changing first frees second");
        Assert(TalentPlan.TrySetPanel(example,d,1,6),"set final advanced");
        FillTree(example,d,0,32);FillTree(example,d,1,40);FillTree(example,d,2,31);
        plan.SelectBuild(example);plan.UpdateLayout();Press(plan,"Таланты");
        ClickTag(plan,"talent-panel-3");
        var selector=Find<ComboBox>(plan).Single();
        Assert(!selector.Items.Contains(d.trees[1].name),"no used panel in UI");
        selector.SelectedItem=d.trees[2].name;
        plan.UpdateLayout();
        Assert(example.trees[3].id==2&&example.Check(d),"fourth basic in UI");
        var nodes=d.trees[2].nodes;
        int locked=Array.FindIndex(nodes,n=>n.x>0);
        Assert(!TalentPlan.TryAllocate(example,d,3,locked,1),"node threshold");
        Action<int> selectNode=i=>{plan.node=i;plan.ShowMain();plan.UpdateLayout();};
        Assert(TalentPlan.TrySetBudget(example,115),"set default");
        FillTree(example,d,3,11);
        int root=AvailableNode(example,d,3);
        selectNode(root);
        Assert(!Find<ComboBox>(plan).ElementAt(1).IsEnabled,"major locked at eleven");
        Press(plan,"＋");
        Assert(TalentPlan.Spent(example)==115&&example.Check(d)&&Find<ComboBox>(plan).ElementAt(1).IsEnabled,
            "total reaches limit and third/fourth basic first major opens");
        Find<ComboBox>(plan).ElementAt(1).SelectedIndex=1;plan.UpdateLayout();
        selectNode(AvailableNode(example,d,3));
        Assert(!Find<Button>(plan).Single(x=>x.Content as string=="＋").IsEnabled&&
            !TalentPlan.TryAllocate(example,d,3,plan.node,1),"budget blocks even a free node");
        var budget=Find<TextBox>(plan).Single(x=>x.Tag as string=="talent-budget");
        budget.Text="114";Press(plan,"Применить");
        Assert(example.talentBudget==115&&Find<TextBlock>(plan).Any(x=>x.Text.StartsWith("Укажите целое число")),"can't set budget below spent");
        budget.Text="115";Press(plan,"Применить");
        Shot(plan,"25-talents");plan.Width=900;plan.Height=620;Shot(plan,"25-talents-small");
        plan.Width=1300;plan.Height=820;
        selectNode(root);Press(plan,"−");
        Assert(TalentPlan.Spent(example)==114&&example.trees[3].major[0]==""&&
            Find<Button>(plan).Single(x=>x.Content as string=="＋").IsEnabled,"refund unlocks plus and clears major");
        Find<TextBox>(plan).Single(x=>x.Tag as string=="talent-budget").Text="128";Press(plan,"Применить");
        var stored=Storage.Open(d).builds[0];
        Assert(stored.talentBudget==128&&TalentPlan.Spent(stored)==114&&stored.trees[3].id==2,"UI budget and fourth persist");
        Console.WriteLine("OK four panels, all six families, node and core thresholds, global budget and refunds, v1/v2/v3 to v4");
    }
}
}
#endif
