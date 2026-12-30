#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckGameData(Planner plan,bool shipped){
        string path=GameDataReader.DefaultPath;
        Assert(File.Exists(path)==shipped,"isolated data package presence");
        if(!shipped){
            Press(plan,"Каталог");
            Assert(Find<TextBlock>(plan).Any(t=>t.Text.Contains("heroes.sqlite не найден")),"optional catalog page");
            Console.WriteLine("OK WPF without optional heroes catalog");
            return;
        }
        byte[] before=File.ReadAllBytes(path);
        string buildsBefore=File.ReadAllText(Storage.FileName);
        using(var reader=new GameDataReader(path)){
            var snapshot=reader.Active();
            Assert(snapshot.Patch=="SS14"&&snapshot.Revision==515&&snapshot.Lang=="ru"&&
                snapshot.Traits==196&&snapshot.Memories==3&&snapshot.License=="CC0-1.0","catalog metadata and actual counts");
            var trait=reader.Search(snapshot.Id,"hero-traits","310011").Single();
            Assert(trait.Id==310011&&trait.GroupId==1001&&trait.Unlock==45&&trait.Data.Contains("310001"),"trait ID and relation");
            Assert(reader.Search(snapshot.Id,"hero-traits","1001").Count>1,"group prefix");
            var memory=reader.Search(snapshot.Id,"memories","71003").Single();
            Assert(memory.GroupId==3&&memory.Data.Contains("1001")&&!memory.Data.Contains("\"name\""),"numeric memory projection");
            Assert(reader.Search(snapshot.Id,"memories","310011").Count==0,"table filter");
            Assert(reader.Search(new string('f',64),"hero-traits","310011").Count==0,"snapshot binding");
            bool rejected=false;
            try{reader.Search(snapshot.Id,"","' OR 1=1");}catch(ArgumentException){rejected=true;}
            Assert(rejected,"numeric search validation");
        }
        Press(plan,"Каталог");
        var query=Find<TextBox>(plan).Single(x=>x.Tag as string=="hero-catalog-query");
        query.Text="310011";plan.UpdateLayout();
        var results=Find<ListBox>(plan).Single(x=>x.Tag as string=="hero-catalog-results");
        Assert(results.Items.Count==1&&((GameDataEntry)((ListBoxItem)results.SelectedItem).Tag).Id==310011,"search in WPF");
        Shot(plan,"p1-heroes");
        var kind=Find<ComboBox>(plan).Single();
        kind.SelectedIndex=2;
        query.Text="71003";plan.UpdateLayout();
        Assert(results.Items.Count==1&&Find<TextBlock>(plan).Any(x=>x.Text.Contains("Редкость 5")),"memory details in WPF");
        plan.Width=900;plan.Height=620;Shot(plan,"p1-memories-compact");
        var catalogButton=Find<Button>(plan).Single(x=>x.Content as string=="Каталог");
        var importButton=Find<Button>(plan).Single(x=>x.Content as string=="Импорт");
        var catalogRect=catalogButton.TransformToAncestor(plan).TransformBounds(new Rect(catalogButton.RenderSize));
        var importRect=importButton.TransformToAncestor(plan).TransformBounds(new Rect(importButton.RenderSize));
        Assert(!catalogRect.IntersectsWith(importRect),"catalog navigation must not overlap import in narrow window");
        Press(plan,"К билду");Press(plan,"Каталог");
        Assert(Find<TextBox>(plan).Any(x=>x.Tag as string=="hero-catalog-query"),"catalog navigation in narrow window");
        plan.Width=1300;plan.Height=820;
        Assert(File.ReadAllBytes(path).SequenceEqual(before)&&File.ReadAllText(Storage.FileName)==buildsBefore,
            "read-only catalog and isolated build library");
        Console.WriteLine("OK offline game data: SS14 rev 515 RU, 196 traits and 3 memories, read-only WPF search");
    }
}
}
#endif
