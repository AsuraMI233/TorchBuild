#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Collections.Generic;

namespace TorchBuild {
partial class Planner {
    static void Assert(bool condition,string cause){if(!condition)throw new Exception(cause);}
    static IEnumerable<T> Find<T>(DependencyObject obj) where T:DependencyObject{
        if(obj is T)yield return (T)obj;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)
            foreach(var x in Find<T>(VisualTreeHelper.GetChild(obj,i)))yield return x;
    }
    static void Press(Window w,string text){
        var button=Find<Button>(w).FirstOrDefault(btn=>btn.Content as string==text);
        if(button==null)throw new Exception("button: "+text);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        w.UpdateLayout();
    }
    static void Shot(Window w,string name){
        w.UpdateLayout();
        var root=(FrameworkElement)VisualTreeHelper.GetChild(w,0);
        var snap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        snap.Render(root);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(snap));
        using(var file=File.Create(".test/native-"+name+".png"))png.Save(file);
    }
    static void DialogAction(Action<Window> fn){
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            var w=Application.Current.Windows.OfType<Window>().Last();
            try{fn(w);}catch(Exception e){Console.Error.WriteLine(e);Environment.Exit(1);}
        }));
    }
    public static int Test(Catalog d,string[] args){
        string mode=args.Length==0?"managed":args[0];
        CheckTalentBudgetBackend(mode);
        CheckDamageBackend(mode);
        CheckSurvivalBackend(mode);
        if(mode=="incompatible"||mode=="unavailable")return 0;
        Storage.Folder=Path.GetFullPath(".test/run-"+Guid.NewGuid().ToString("N"));
        Assert(d.unique.Length==339 && d.bases.Length==636,"catalog size");
        CheckHeroData(d);
        int count=0;
        foreach(var item in d.items.Values){
            var bmp=Icons.Value.For(item);
            Assert(bmp!=null&&bmp.PixelWidth>10&&bmp.PixelHeight>10,"missing icon: "+item.id);
            var gear=Gear.From(item);
            Assert(gear.Basis(d)!=null&&gear.IsValid(d,item.slot)&&(!item.gold||item.lines.Length>0),item.id);
            var lines=gear.Lines(d).ToArray();
            Assert(!lines.Any(s=>s.Contains("<div")||s.Contains("</")||s.Contains("data-")),item.name);
            if(item.choices!=null)foreach(var entry in item.choices){
                int idx=Array.IndexOf(item.lines,entry.Key);
                foreach(string id in entry.Value){
                    string alternative=item.ChoiceText(id);
                    gear.rolls[idx]=Choice.Make(id,alternative);
                    var loaded=Storage.Clone(gear);
                    Assert(loaded.IsValid(d,item.slot)&&loaded.Lines(d).Contains(gear.rolls[idx].Apply(alternative)),item.name+" random");
                }
            }
        }
        foreach(var pool in d.pools){
            var gear=Gear.From(d.bases.First(basis=>basis.pool==pool.Key));
            foreach(var a in pool.Value){
                gear.picks.Clear();
                gear.picks.Add(Choice.Make(a.id,a.desc));
                Assert(gear.IsValid(d,gear.Source(d).slot),a.desc);
                count++;
            }
        }
        Console.WriteLine("OK inventory: "+d.items.Count+" entries, "+count+" tiered mods");
        Console.WriteLine("OK icon coverage: "+Icons.Value.Map.Count+" references, "+Icons.Value.Map.Values.Distinct().Count()+" images");
        var x=new Build{baseMode="legacyManual",hero=0};
        Gear skull=Gear.From(d.items["Rock_Lizards_Skull"]);
        x.gear[0]=skull;
        Assert(Rules.Totals(x,d)["armor"]==285&&Rules.Totals(x,d)["hp"]==80,"skull base");
        skull.rolls[1].values[0]=100;
        Assert(Rules.Totals(x,d)["hp"]==100,"unique roll");
        x.gear[0]=Gear.From(d.items["Footman_Helmet"]);
        var aff=d.pools["STR_Helmet"].First(a=>a.id=="104700001");
        var choice=Choice.Make(aff.id,aff.desc);
        x.gear[0].picks.Add(choice);
        Assert(Rules.Totals(x,d)["hp"]==154,"craft roll");
        choice.values[0]=230;
        Assert(!x.Check(d),"illegal roll");
        choice.values[0]=185;
        x.gear[0].picks.Add(choice);
        Assert(!x.Check(d),"duplicate");
        x.gear[0].picks.RemoveAt(1);
        x.gear[0].ilvl=50;
        Assert(!x.Check(d),"ilvl");
        x.gear[0].ilvl=100;
        Assert(x.Check(d),"craft");
        var plan=new Planner(d){ShowInTaskbar=false,Opacity=0,WindowState=WindowState.Normal,Width=1300,Height=820};
        foreach(var h in d.heroes)foreach(var t in h.Skip(2))Portraits.Value.Get("heroes"+t);
        foreach(var a in d.active)plan.Ability(a.name,false);
        foreach(var a in d.passive)plan.Ability(a.name,true);
        foreach(var a in d.support)Portraits.Value.Get(SupportIconKey(a.name));
        Console.WriteLine("OK all portraits and skills");
        plan.Show();Shot(plan,"start");
        Press(plan,"Обновления");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("Переносная копия.",StringComparison.Ordinal))&&
            Find<Button>(plan).Any(button=>button.Content as string=="Открыть выпуски GitHub"),"portable Updates view");
        Press(plan,"Конструктор");
        Console.WriteLine("OK WPF Updates navigation and portable installer action");
        CheckImportHub(d);
        var hero=Find<Button>(plan).First(btn=>Find<TextBlock>(btn).Any(t=>t.Text=="Джемма"));
        Assert(System.Windows.Automation.AutomationProperties.GetName(hero)=="Выбрать героя: Джемма","hero picker accessible name");
        hero.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));plan.UpdateLayout();
        Press(plan,"Создать билд");
        Assert(plan.b.hero==4&&plan.b.gear.All(g=>g==null)&&plan.b.skills.All(s=>s==null)&&plan.b.trees.All(t=>t.id<0),"empty");
        plan.b.baseMode="legacyManual";Shot(plan,"blank");
        Action<int> edit=pos=>{
            plan.EditGear(pos);plan.UpdateLayout();
            Assert(Application.Current.Windows.Count==1,"gear must stay inline");
        };
        Action<string> choose=id=>{
            var list=Find<ListBox>(plan).First();
            list.SelectedItem=list.Items.Cast<ListBoxItem>().First(li=>((Item)li.Tag).id==id);
            list.ScrollIntoView(list.SelectedItem);
            plan.UpdateLayout();
        };
        edit(2);
        Press(plan,"Уникальные");choose("Deaths_Touch");
        Press(plan,"Выбрать  ·  Случайный аффикс крита или урона оружием");
        Assert(Application.Current.Windows.Count==1,"unique subpage");
        var opt=Find<Button>(plan).First(btn=>btn.Content is TextBlock);
        opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));plan.UpdateLayout();
        Press(plan,"Надеть");
        Assert(Storage.Open(d).builds[0].gear[2].rolls.Last().id.Length>0,"random effect UI");
        edit(2);Press(plan,"Снять");
        Assert(plan.b.gear[2]==null,"unequip");
        edit(0);Press(plan,"Уникальные");choose("Rock_Lizards_Skull");
        var query=Find<TextBox>(plan).First();
        query.Text="несуществующий шлем";
        plan.UpdateLayout();
        Assert(Find<ListBox>(plan).First().Items.Count==0,"empty search");
        query.Text="каменной ящерицы";
        plan.UpdateLayout();
        Assert(((Item)((ListBoxItem)Find<ListBox>(plan).First().SelectedItem).Tag).id=="Rock_Lizards_Skull","helmet search");
        query.Text="";
        plan.UpdateLayout();
        Find<Slider>(plan).First().Value=91;
        var input=Find<TextBox>(plan).First(box=>box.Text=="91");
        input.Text="109";Assert(input.Tag!=null,"invalid roll");
        input.Text="92";Assert(input.Tag==null,"valid roll");
        Shot(plan,"gold");
        Press(plan,"Дополнительные бонусы вручную");
        Assert(Application.Current.Windows.Count==1,"bonus subpage");
        Press(plan,"Применить");
        Press(plan,"Надеть");
        Assert(Rules.Totals(plan.b,d)["hp"]==92,"gold UI");
        edit(0);
        Find<ComboBox>(plan).First().SelectedIndex=6;
        plan.UpdateLayout();
        Assert(Find<ListBox>(plan).First().Items.Cast<ListBoxItem>().All(li=>((Item)li.Tag).slot==6),"change slot in editor");
        Press(plan,"Отмена");
        edit(1);
        var armor=Find<ListBox>(plan).First().Items.Cast<ListBoxItem>().First(li=>((Item)li.Tag).pool=="STR_Chest_Armor");
        choose(((Item)armor.Tag).id);
        Press(plan,"＋  Добавить префикс");
        Assert(Application.Current.Windows.Count==1,"affix subpage");
        var affixes=Find<ListBox>(plan).Last();
        affixes.SelectedItem=affixes.Items.Cast<ListBoxItem>().First(li=>((Affix)li.Tag).tier=="1");
        Shot(plan,"mods");Press(plan,"Выбрать");
        Shot(plan,"craft");Press(plan,"Надеть");
        Assert(plan.b.gear[1].picks.Count==1,"affix UI");
        edit(4);
        Press(plan,"Уникальные");
        plan.Width=930;plan.Height=625;plan.UpdateLayout();
        Shot(plan,"narrow");
        Press(plan,"Отмена");
        Assert(plan.b.gear[4]==null,"cancel gear");
        plan.Width=1300;plan.Height=820;
        edit(9);choose(d.bases.First(q=>q.slot==9).id);Press(plan,"Надеть");
        edit(4);choose(d.bases.First(q=>q.two).id);Press(plan,"Надеть");
        Assert(Application.Current.Windows.Count==1,"inline confirmation");
        Press(plan,"Снять и надеть");
        Assert(plan.b.gear[9]==null&&plan.b.gear[4].Source(d).two,"two handed");
        Shot(plan,"equipped");
        edit(9);Press(plan,"←  К билду");
        plan.tab=1;plan.ShowMain();Shot(plan,"slots");
        plan.tab=0;plan.ShowMain();
        DialogAction(w=>{
            Find<ListBox>(w).First().SelectedIndex=5;
            w.UpdateLayout();Shot(w,"skill");Press(w,"Сохранить");
        });
        plan.EditSkill(0);
        Assert(plan.b.skills[0]!=null,"skill UI");
        plan.tab=3;plan.ShowMain();plan.UpdateLayout();
        Find<ComboBox>(plan).First().SelectedIndex=1;plan.UpdateLayout();
        plan.node=9;plan.ShowMain();plan.UpdateLayout();Press(plan,"＋");
        Assert(plan.b.trees[0].Points()==1,"node UI");
        Shot(plan,"talent");
        plan.tab=4;plan.ShowMain();plan.UpdateLayout();
        Find<TextBox>(plan).First().Text="Сохранено";
        var restored=Storage.Open(d).builds[0];
        Assert(restored.notes=="Сохранено"&&restored.gear[1].picks.Count==1&&restored.gear[0].rolls[1].values[0]==92,"restore");
        File.WriteAllText(Storage.Folder+"/json-test.json",Storage.Json.Serialize(restored));
        Assert(Storage.Import(Storage.Folder+"/json-test.json",d).Check(d),"round-trip");
        plan.Copy();plan.CompareView();Shot(plan,"compare");
        plan.LibraryView();Shot(plan,"list");
        if(File.Exists(".test/example.json")){
            var imported=Storage.Import(".test/example.json",d);
            plan.SelectBuild(imported);
            Shot(plan,"legacy");
            Console.WriteLine("OK import v1");
        }
        Console.WriteLine("OK native controls, hero, equipment, talents, skills, JSON, save and restore");
        CheckHeroView(plan,d);
        CheckMechanics(d,plan);
        CheckTalentPlan(d,plan);
        CheckBudgetComparison(d,plan,mode);
        CheckDamageModel(d,plan,mode);
        CheckSurvivalModel(d,plan,mode);
        CheckGameData(plan,args.Contains("--game-data"));
        CheckPactspirits(d,plan,mode);
        CheckDestinies(d,plan);
        CheckDamageScenario(d,plan,mode);
        CheckSteamImport(d,plan,mode);
        CheckP0(d,plan,mode);
        CheckPatchCatalog(d,plan,args.Contains("--game-data"));
        CheckP1(d,plan);
        CheckAdvisor(d,plan);
        if(args.Contains("--game-data"))CheckPatchAdaptation(d,plan);
        CheckUniqueCache(d);
        CheckPublicBuilds(d);
        CheckSeasonAdvice();
        CheckManaMeasurement(d,plan);
        CheckPassiveCoverage(d,plan);
        CheckDamageReportView(d,plan);
        CheckAdaptiveOverview(d,plan);
        CheckDamageAvailability(d,plan);
        CheckPublicGuideImport(d);
        CheckDirectSpellsAndErosionMagus(d,plan);
        CheckSecondarySpells(d,plan);
        CheckD41Minions(d,plan);
        CheckD41Presets(d,plan);
        CheckSteamReimport(d,plan);
        CheckVariants(d,plan);
        CheckRankedComponents(d);
        CheckAdviceStages(d,plan);
        CheckBuildExchange(d,plan);
        CheckScopedExamples(d,plan);
        plan.Close();
        return 0;
    }
}
}
#endif
