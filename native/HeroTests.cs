#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static Choice Property(Catalog d,string id){
        return Choice.Make(id,d.traits.byId[id].desc);
    }
    static HeroMemory Example(Catalog d,int type,int rank=1){
        var m=new HeroMemory{type=type,rank=rank};
        m.rolls[0]=Property(d,new[]{"","402162601","402150401","402150901"}[type]);
        return m;
    }
    static void CheckHeroData(Catalog d){
        string original=Storage.Folder;
        Storage.Folder=Path.Combine(original,"migration");
        Directory.CreateDirectory(Storage.Folder);
        string old=Path.Combine(Storage.Folder,"builds.json");
        string before="{\"builds\":[{\"hero\":0,\"name\":\"2.2\",\"version\":2}]}";
        File.WriteAllText(old,before);
        var lib=Storage.Open(d);
        Assert(File.Exists(Storage.FileName)&&lib.builds[0].progress.selected.Count==0,"read legacy");
        lib.builds[0].name="2.3";
        Storage.Save(lib);
        Assert(File.ReadAllText(old)==before&&!File.Exists(old+".bak")&&File.Exists(Storage.FileName+".bak"),"legacy unchanged");
        File.WriteAllText(old,"{}");
        Assert(Storage.Open(d).builds[0].name=="2.3","prefer 2.3");
        Storage.Folder=original;
        var data=d.traits;
        Assert(data.paths.Count==28&&data.mods.Length==1272,"hero catalog coverage");
        int count=0,ranks=0;
        for(int i=0;i<d.heroes.Length;i++)for(int j=0;j<d.heroes[i].Length-2;j++){
            var build=new Build{baseMode="legacyManual",hero=i,trait=j,level=100};
            var p=build.PathFor(d);
            for(int slot=1;slot<4;slot++)build.progress.memories[slot]=Example(d,slot,5);
            foreach(var n in p.nodes){
                count++;
                Assert(TraitIcons.Value.Get(n.id).PixelWidth>8,"missing node icon "+n.id);
                foreach(var desc in n.rank){
                    ranks++;
                    Assert(desc.Length>2&&!System.Text.RegularExpressions.Regex.IsMatch(desc,@"[а-яё][А-ЯЁ]|¶|<div|data-src"),"unparsed "+n.name);
                }
                if(n.req>1){
                    build.progress.selected.Clear();
                    for(var u=n;u.req>1;u=u.parent==null?p.nodes[0]:p.Find(u.parent))build.progress.selected.Add(u.id);
                    Assert(build.Check(d)&&build.progress.Active(p,n),"node not selectable "+n.name);
                    Rules.Totals(build,d);
                }
            }
        }
        Assert(count==195&&ranks==988,"node ranks");
        for(int i=1;i<=3;i++)Assert(TraitIcons.Value.Get("m"+i).PixelHeight>10,"memory icon");
        foreach(var mod in data.mods){
            var m=Example(d,mod.type==0?1:mod.type);
            int index=Array.IndexOf(HeroMemory.Kinds,mod.kind);
            m.rolls[index]=Property(d,mod.id);
            Assert(m.Valid(data,5),"invalid mod "+mod.id);
            HeroPlan.ModStats(mod,m.rolls[index],"Атака");
        }
        Console.WriteLine("OK migration, 28 paths, "+count+" nodes, "+ranks+" ranks, "+data.mods.Length+" memory rows");
        var x=new Build{baseMode="legacyManual",hero=4,trait=2,level=75};
        var a=x.progress;
        var path=x.PathFor(d);
        a.Toggle(x,d,path.Find("920011"));
        Assert(x.Check(d)&&Rules.Totals(x,d).V("fire")==0,"plan must not activate");
        a.memories[1]=Example(d,1);
        Assert(Rules.Totals(x,d)["fire"]==10&&Rules.Totals(x,d)["cold"]==10,"active trait");
        a.memories[2]=Example(d,2);
        a.memories[3]=Example(d,3);
        var first=a.memories[1];
        first.rolls[1]=Property(d,"402152701");
        first.rolls[2]=Property(d,"402151201");
        first.rolls[3]=Property(d,"402166500");
        x.skills[0]=new Skill{name="Водоворот"};
        x.@base["flat"]=100;
        var stats=Rules.Totals(x,d);
        Assert(x.Check(d)&&first.Rank(data)==3&&Math.Abs(stats["hp"]-363)<.00001&&stats["inc"]==148&&stats["speed"]==36,"memory math");
        first.rank=4;Assert(!x.Check(d),"rank overflow");first.rank=1;
        first.ilvl=82;Assert(!x.Check(d),"min ilvl");first.ilvl=86;
        first.rolls[4]=Property(d,"402166501");Assert(!x.Check(d),"duplicate family");first.rolls[4]=null;
        first.rolls[1].values[0]=15;Assert(!x.Check(d),"bad roll");first.rolls[1].values[0]=10;
        first.rolls[4]=Property(d,"402160300");Assert(!x.Check(d),"foreign pool");first.rolls[4]=null;
        a.memories[3]=Example(d,2);Assert(!x.Check(d),"foreign memory");a.memories[3]=Example(d,3);
        a.memories[0]=Example(d,1);Assert(!x.Check(d),"no special slot");
        first.rolls[5]=Property(d,"500201200");
        a.memories[0].rolls[1]=Property(d,"402152601");
        Assert(x.Check(d)&&Math.Abs(Rules.Totals(x,d)["inc"]-228)<.00001,"special reduction except fixed");
        a.memories[2].rolls[5]=Property(d,"500201300");Assert(!x.Check(d),"two revival mods");a.memories[2].rolls[5]=null;
        first.rolls[5]=Property(d,"500101601");Assert(!x.Check(d),"quality cap");
        a.memories[0].grade=2;Assert(x.Check(d)&&a.Scale()==.65,"rare slot");
        first.rolls[5]=null;a.Trim(x,d);Assert(a.memories[0]==null,"orphaned extra");
        x.ChangeHero(d,4,2,59);Assert(a.memories[1]!=null&&a.memories[2]==null&&a.memories[3]==null,"level down");
        x.ChangeHero(d,4,2,44);Assert(a.selected.Count==0&&a.memories.All(m=>m==null),"level down 44");
        x.ChangeHero(d,3,1,75);
        path=x.PathFor(d);a=x.progress;
        foreach(string id in new[]{"820011","820041","820042","820021","820052","820032","820061"})a.Toggle(x,d,path.Find(id));
        Assert(x.Check(d)&&a.selected.Count==6&&!a.selected.Contains("820041"),"Pin groups");
        a.selected.Remove("820011");a.selected.Add("820041");Assert(!x.Check(d),"two Pin extras");a.selected.Remove("820041");
        a.memories[1]=Example(d,1,5);a.memories[1].rolls[5]=Property(d,"500201200");
        a.memories[0]=Example(d,1,5);Assert(x.Check(d)&&a.EffectiveRank(path,data,1)==6,"Pin moon");
        x.ChangeHero(d,5,0,75);Assert(x.progress.selected.Count==0&&x.progress.memories.All(m=>m==null),"hero reset");
        path=x.PathFor(d);a=x.progress;
        a.Toggle(x,d,path.Find("1100032"));Assert(!a.selected.Any(),"no parent");
        foreach(string id in new[]{"1100031","1100032","1100033"})a.Toggle(x,d,path.Find(id));
        Assert(x.Check(d)&&a.selected.Count==3,"connected path");
        a.Toggle(x,d,path.Find("1100011"));Assert(a.selected.Count==1,"prune descendants");
        x.ChangeHero(d,5,2,75);
        Assert(x.progress.selected.Count==0,"trait reset");
        x.progress.selected.Add("1120021");x.progress.memories[2]=Example(d,2,4);
        Assert(x.Check(d)&&Rules.Totals(x,d)["decay"]==25,"erosion rank");
        x.progress.selected.Add("920011");Assert(!x.Check(d),"foreign node");
        Directory.CreateDirectory(Storage.Folder);
        string invalid=Path.Combine(Storage.Folder,"invalid.json");
        File.WriteAllText(invalid,Storage.Json.Serialize(x));
        bool rejected=false;
        try{Storage.Import(invalid,d);}catch(InvalidDataException){rejected=true;}
        Assert(rejected,"bad import");
        Console.WriteLine("OK ranks, tags, inactive nodes, connected branches, Pin, special slots, validation, resets");
    }
    static void ClickTag(Planner plan,string tag){
        var button=Find<Button>(plan).First(x=>x.Tag as string==tag);
        Assert(button.IsEnabled,"disabled "+tag);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));plan.UpdateLayout();
    }
    static void PickMod(Planner plan,string id){
        var list=Find<ListBox>(plan).Single();
        list.SelectedItem=list.Items.Cast<ListBoxItem>().First(li=>((MemoryMod)li.Tag).id==id);
        plan.UpdateLayout();
    }
    static void CheckHeroView(Planner plan,Catalog d){
        var x=new Build{baseMode="legacyManual",hero=4,trait=2,level=45,name="Джемма · Лёд и огонь"};
        x.skills[0]=new Skill{name="Ледяное кольцо"};
        x.@base["flat"]=250;x.@base["hp"]=1000;x.@base["mana"]=400;x.@base["crit"]=15;
        plan.SelectBuild(x);plan.UpdateLayout();
        Press(plan,"Черты героя и воспоминания");
        ClickTag(plan,"slot2");
        Assert(!Find<Button>(plan).Single(btn=>btn.Content as string=="Установить").IsEnabled,"locked UI");
        Shot(plan,"hero-locked");
        ClickTag(plan,"slot0");Shot(plan,"hero-base");
        ClickTag(plan,"slot1");ClickTag(plan,"920011");
        Assert(x.progress.selected.Single()=="920011"&&Rules.Totals(x,d).V("cold")==0,"plan UI");
        Press(plan,"Установить");
        PickMod(plan,"402162601");
        ClickTag(plan,"prop1");
        Find<TextBox>(plan).Last().Text="максимальной жизни";plan.UpdateLayout();
        PickMod(plan,"402152701");
        Find<Slider>(plan).First().Value=13;
        var field=Find<TextBox>(plan).First(t=>t.Text=="13");
        field.Text="18";
        Assert(!Find<Button>(plan).Single(btn=>btn.Content as string=="Установить").IsEnabled,"block invalid value");
        field.Text="13";
        ClickTag(plan,"prop2");PickMod(plan,"402151201");
        ClickTag(plan,"prop3");PickMod(plan,"402166600");
        ClickTag(plan,"prop5");PickMod(plan,"500201300");
        ClickTag(plan,"prop3");
        Shot(plan,"memory");
        plan.Width=880;plan.Height=590;Shot(plan,"memory-small");
        plan.Width=1300;plan.Height=820;plan.UpdateLayout();
        Press(plan,"Установить");
        Assert(x.progress.memories[1].rolls[1].values[0]==13&&Rules.Totals(x,d)["cold"]==10,"install UI");
        Press(plan,"Изменить героя и уровень");
        Find<ComboBox>(plan).First().SelectedIndex=99;plan.UpdateLayout();Press(plan,"Сохранить");
        Assert(x.level==100&&x.progress.memories[1]!=null,"level UI");
        ClickTag(plan,"slot0");Press(plan,"Установить");PickMod(plan,"402150401");Press(plan,"Установить");
        Assert(x.progress.memories[0]!=null,"special UI");
        ClickTag(plan,"slot1");Press(plan,"Настроить");
        Find<Slider>(plan).First().Value=12;Press(plan,"Сохранить");
        Assert(x.progress.memories[1].rolls[1].values[0]==12,"edit UI");
        Press(plan,"Настроить");Find<Slider>(plan).First().Value=10;Press(plan,"Отмена");
        Assert(x.progress.memories[1].rolls[1].values[0]==12,"cancel UI");
        ClickTag(plan,"slot2");ClickTag(plan,"920021");Press(plan,"Установить");PickMod(plan,"402150401");Press(plan,"Установить");
        ClickTag(plan,"slot3");ClickTag(plan,"920031");Press(plan,"Установить");PickMod(plan,"402151001");Press(plan,"Установить");
        ClickTag(plan,"slot1");Shot(plan,"hero");
        Find<ComboBox>(plan).Single().SelectedIndex=4;plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(t=>t.Text.Contains("+22% к урону холодом"))&&x.progress.memories[1].Rank(d.traits)==3,"preview only");
        ClickTag(plan,"slot1");
        plan.Width=880;plan.Height=590;Shot(plan,"hero-small");
        plan.Width=1300;plan.Height=820;plan.UpdateLayout();
        var restored=Storage.Open(d).builds[0];
        string file=Path.Combine(Storage.Folder,"hero-export.json");
        File.WriteAllText(file,Storage.Json.Serialize(restored));
        var imported=Storage.Import(file,d);
        Assert(imported.progress.selected.SequenceEqual(x.progress.selected)&&imported.progress.memories[1].rolls[1].values[0]==x.progress.memories[1].rolls[1].values[0]&&x.id!=imported.id,"hero import");
        Press(plan,"Копия");Press(plan,"Черты героя и воспоминания");ClickTag(plan,"slot1");
        Press(plan,"Настроить");Press(plan,"Снять обе памяти");
        Assert(plan.b.progress.memories[0]==null&&plan.b.progress.memories[1]==null&&x.progress.memories[0]!=null,"copy independent");
        ClickTag(plan,"slot2");Press(plan,"Настроить");Press(plan,"Снять");
        Assert(plan.b.progress.memories[2]==null&&x.progress.memories[2]!=null,"remove");
        Press(plan,"Изменить героя и уровень");Find<ComboBox>(plan).First().SelectedIndex=0;
        plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(t=>t.Text.StartsWith("После сохранения")),"reset warning");
        Press(plan,"Сохранить");
        Assert(plan.b.progress.selected.Count==0&&plan.b.progress.memories.All(m=>m==null),"actual reset UI");
        plan.SelectBuild(new Build{baseMode="legacyManual",hero=3,trait=1,level=85,name="Пин · Два генератора"});
        plan.UpdateLayout();Press(plan,"Черты героя и воспоминания");ClickTag(plan,"slot1");
        ClickTag(plan,"820011");ClickTag(plan,"820041");ClickTag(plan,"820042");
        Assert(plan.b.progress.selected.SequenceEqual(new[]{"820011","820042"}),"dual choice UI");
        Press(plan,"Установить");PickMod(plan,"402150301");Press(plan,"Установить");
        Shot(plan,"hero-pin");
        Press(plan,"Изменить героя и уровень");
        Find<ComboBox>(plan).Last().SelectedIndex=0;
        plan.UpdateLayout();Press(plan,"Сохранить");
        Assert(plan.b.trait==0&&plan.b.progress.selected.Count==0&&plan.b.progress.memories[1]==null,"trait change UI");
        Assert(Application.Current.Windows.Count==1,"inline hero editor");
        Console.WriteLine("OK WPF hero, memory install/edit/cancel/remove, warnings, autosave, independent copy and JSON roundtrip");
    }
}
}
#endif
