using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
using System.Security;
using System.Globalization;
using Microsoft.Win32;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
partial class Planner : Window {

    readonly Catalog db;
    readonly Library lib;
    internal readonly UniqueCache itemCache;
    internal readonly PublicBuildCache publicBuilds;
    Build b;
    int tab,branch,node;
    bool ok=true;
    public Planner(Catalog database):this(database,false){}
    internal Planner(Catalog database,bool installationCheck):this(database,new UniqueCache(Path.Combine(Storage.Folder,"unique-cache")),
        installationCheck:installationCheck){}
    internal Planner(Catalog database,UniqueCache cache,PublicBuildCache references=null,bool installationCheck=false){
        db=database;lib=Storage.Open(db,!installationCheck);
        itemCache=cache;
        publicBuilds=references??new PublicBuildCache(Path.Combine(Storage.Folder,"public-builds-v1"));
#if !TEST
        if(!installationCheck)Loaded+=async(sender,args)=>await itemCache.Refresh(false);
#endif
        FontFamily=new FontFamily("Segoe UI");FontSize=14;Background=Paint(Bg);Foreground=Paint(Ink);
        UseLayoutRounding=true;
        Title="TorchBuild "+Program.Version+"   ·   Torchlight: Infinite";
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(1440,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(935,SystemParameters.WorkArea.Height-24);
        MinWidth=870;MinHeight=570;
        if(SystemParameters.WorkArea.Width<=1440||SystemParameters.WorkArea.Height<880)WindowState=WindowState.Maximized;
        if(lib.builds.Count>0)b=lib.builds.ElementAtOrDefault(lib.current)??lib.builds.First();
        ShowMain();
    }
    void Save(){
        try{
            lib.current=Math.Max(0,lib.builds.IndexOf(b));
            Storage.Save(lib);ok=true;
        }catch(Exception e){
            if(ok)Tell("Не удалось записать файл. Экспортируйте сборку вручную.\n"+e.Message);
            ok=false;
        }
    }
    void Commit(){Save();ShowMain();}
    void SelectBuild(Build x){
        if(!lib.builds.Contains(x))lib.builds.Insert(0,x);
        b=x;tab=branch=node=heroSlot=0;Commit();
    }
    string SaveNewBuild(Build build){
        var staged=new Library{builds=new List<Build>(lib.builds),current=0,Recovery=lib.Recovery};
        staged.builds.Insert(0,build);
        try{Storage.Save(staged);}
        catch(IOException){return "Не удалось записать билд. Библиотека сохранена в прежнем состоянии.";}
        catch(UnauthorizedAccessException){return "Нет доступа на запись. Библиотека сохранена в прежнем состоянии.";}
        catch(SecurityException){return "Нет доступа на запись. Библиотека сохранена в прежнем состоянии.";}
        lib.builds=staged.builds;lib.current=staged.current;
        b=build;tab=branch=node=heroSlot=0;ok=true;
        ShowMain();
        return null;
    }
    void ShowImport(){ShowImport(Content);}
    void ShowImport(object previous){
        Action routes=()=>ShowImport(previous);
        var cancel=Flat("Отмена",()=>Content=previous);cancel.Tag="import-cancel";
        var json=B("Импорт JSON",()=>ShowJsonImport(routes));json.Tag="import-json";
        var code=B("Импорт кода TB1",()=>ShowCodeImport(routes));code.Tag="import-tb1";
        var steam=B("Импорт из Steam",()=>ImportSteam(routes));steam.Tag="import-steam";
        var guide=B("Публичный билд SS14",()=>ShowPublicGuideImport(routes));guide.Tag="import-public-guide";
        Page(Stack(Split(T("Импорт билда",24,Ink,true),cancel),
            Gap(Box(Stack(json,Gap(T("Локальный файл .json, экспортированный из TorchBuild.",13,Soft),6)),14),12),
            Gap(Box(Stack(code,Gap(T("Скопированный код билда с префиксом TB1:",13,Soft),6)),14),8),
            Gap(Box(Stack(steam,Gap(T("Локальный журнал .log со снимком персонажа Steam-версии.",13,Soft),6)),14),8),
            Gap(Box(Stack(guide,Gap(T("Публичная ссылка или slug гайда TLI Compendium.",13,Soft),6)),14),8)));
    }

    void ShowJsonImport(Action back){
        object previous=null;
        var path=Input("");path.Tag="json-import-path";path.IsReadOnly=true;
        var issue=T("",13,Gold);issue.Tag="json-import-status";
        var choose=B("Выбрать файл .json",()=>ChooseImportFile(file=>path.Text=file));choose.Tag="json-import-browse";
        var save=B("Импортировать файл",()=>ImportBuildFile(path.Text,message=>issue.Text=message,()=>Content=previous),true);
        save.Tag="json-import-apply";save.IsEnabled=false;
        path.TextChanged+=(sender,args)=>{issue.Text="";save.IsEnabled=!string.IsNullOrWhiteSpace(path.Text);};
        var cancel=Flat("Назад к способам импорта",back);cancel.Tag="json-import-back";
        Page(Box(Stack(Split(T("Импорт JSON",24,Ink,true),cancel),
            Gap(T("Выберите экспортированный билд TorchBuild размером до 2 000 000 байт.",13,Soft),8),
            Gap(Field("Локальный файл",path),8),Gap(Row(Gap(choose,0,8),save),10),Gap(issue,6)),14));
        previous=Content;
    }

    void ChooseImportFile(Action<string> selected){
        var dialog=new OpenFileDialog{Title="Импорт билда TorchBuild",Filter="Билд TorchBuild|*.json"};
        if(dialog.ShowDialog(this)!=true)return;
        selected(dialog.FileName);
    }
    void ImportBuildFile(string path,Action<string> report=null,Action back=null){
        Build repaired=null;
        var tell=report??(message=>Tell(message));
        try{
            var issue=SaveNewBuild(Storage.Import(path,db,out repaired));
            if(issue!=null)tell(issue);
        }
        catch(InvalidDataException error){
            if(repaired==null){tell(string.IsNullOrEmpty(error.Message)?"Не удалось прочитать билд.":error.Message);return;}
            var issue=T("",13,Gold);
            var save=B("Сохранить исправленную копию",()=>{
                var copy=Storage.Clone(repaired);
                copy.id=Guid.NewGuid().ToString("N");
                issue.Text=copy.Check(db)?SaveNewBuild(copy)??"":"Исправленная копия не прошла проверку.";
            },true);
            save.Tag="talent-repair-save";
            var cancel=Flat("Отмена",back??ShowMain);cancel.Tag="talent-repair-cancel";
            Page(Box(Stack(T("Исправление ключевых талантов",22,Ink,true),Gap(T(error.Message,14,Gold),8),
                Gap(T("В копии снимаются только недоступные ключевые таланты. Обычные узлы и лимит очков сохраняются.",13,Soft),7),
                Gap(Row(cancel,Gap(save,0,0,0,8)),12),Gap(issue,6))));
        }
        catch{tell("Не удалось прочитать билд. Выберите JSON, экспортированный из TorchBuild версий 1–"+Program.Version+".");}
    }
    void Export(){
        var filename=b.name;
        foreach(var c in Path.GetInvalidFileNameChars())filename=filename.Replace(c,'-');
        var dialog=new SaveFileDialog{Title="Экспорт билда",FileName=filename.Trim().TrimEnd('.')+".json",Filter="Билд TorchBuild|*.json",DefaultExt=".json"};
        if(dialog.ShowDialog(this)!=true)return;
        try{Storage.ExportBuild(dialog.FileName,b);}catch(Exception e){Tell(e.Message);}
    }
    void Copy(){
        var copy=Storage.Clone(b);copy.id=Guid.NewGuid().ToString("N");copy.name=b.name.Substring(0,Math.Min(95,b.name.Length))+" · копия";SelectBuild(copy);
    }
    FrameworkElement Header(){
        var mark=new System.Windows.Shapes.Path{Data=Geometry.Parse("M26,0 L21,16 36,8 32,19 40,16 33,34 19,45 25,31 15,35 24,21 10,30 12,38 2,29 7,9 11,19 Z"),
            Width=28,Height=33,Stretch=Stretch.Fill,Fill=new LinearGradientBrush(Color.FromRgb(255,209,90),Color.FromRgb(255,92,17),90)};
        var logo=Row(mark,Gap(T("Torch",23,Ink,true),0,0,0,9),T("Build",23,Gold,true),Gap(T(Program.Version,14,Soft,true),0,0,0,5));
        var nav=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        foreach(var link in new[]{Flat("Конструктор",ShowMain),Flat("Мои билды  ·  "+lib.builds.Count,LibraryView),
                Flat("Сравнение",CompareView),Flat("Каталог",GameDataView),Flat("Обновления",UpdatesView)}){
            link.Padding=new Thickness(9,9,9,9);
            nav.Children.Add(link);
        }
        if(lib.Recovery!=null)nav.Children.Add(Flat("Восстановление · "+lib.Recovery.rejected.Length,LibraryView));
        var import=B("Импорт",ShowImport);import.Tag="nav-import";
        var actions=Row(import,Gap(B("＋  Новый билд",()=>ChooseHero(false),true),0,0,0,10));
        return new Border{Background=Paint("#151922"),Padding=new Thickness(25,13,25,13),BorderBrush=Paint(Line),BorderThickness=new Thickness(0,0,0,1),
            Child=Col(new double[]{0,1,0},logo,Gap(nav,0,0,0,12),actions)};
    }
    void Page(UIElement page){
        var root=Frame(Header(),Scroll(new Border{Padding=new Thickness(24,16,24,18),MaxWidth=1490,Child=page}));
        root.Background=Paint(Bg);Content=root;
    }
    void ChooseHero(bool edit){
        Build x=edit?Storage.Clone(b):new Build();
        var input=Input(edit?x.name:"",95);
        var level=Combo(Enumerable.Range(1,100).Select(n=>n.ToString()),x.level-1);
        var side=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var tiles=new UniformGrid{Columns=4};
        var warning=T("",13,Gold,true);
        Action warn=()=>{
            if(!edit)return;
            var preview=Storage.Clone(b);
            preview.ChangeHero(db,x.hero,x.trait,level.SelectedIndex+1);
            int lost=b.progress.memories.Count(m=>m!=null)-preview.progress.memories.Count(m=>m!=null);
            int nodes=b.progress.selected.Count-preview.progress.selected.Count;
            warning.Text=lost+nodes==0?"":"После сохранения будут сняты воспоминания ("+lost+") и сброшены узлы ("+nodes+"). Для сохранения исходного варианта сначала создайте копию.";
        };
        level.SelectionChanged+=(s,e)=>warn();
        Action paint=null;
        paint=()=>{
            warn();
            tiles.Children.Clear();
            for(int j=0;j<db.heroes.Length;j++){
                int i=j;var h=db.heroes[i];
                var art=new Border{Height=112,Child=Pic(Avatar(i,x.hero==i?x.trait:0),110,x.hero==i?Gold:Line)};
                var item=Tile(Stack(art,Gap(T(h[0],16,x.hero==i?Gold:Ink,true),7),T(h[1],12,Soft)),()=>{
                    if(x.hero!=i){x.hero=i;x.trait=0;paint();}
                },x.hero==i);
                AutomationProperties.SetName(item,"Выбрать героя: "+h[0]);
                item.Padding=new Thickness(7);tiles.Children.Add(Gap(item,0,11,11));
            }
            if(x.hero<0){
                side.Content=Stack(T("Выберите героя",19,Ink,true),Gap(T("Нажмите на портрет, чтобы выбрать характеристику героя. Снаряжение, навыки и таланты останутся пустыми.",14,Soft)));
            }else{
                var h=x.Hero(db);var trait=Combo(h.Skip(2),x.trait);
                AutomationProperties.SetName(trait,"Специализация героя");
                trait.SelectionChanged+=(s,e)=>{if(trait.SelectedIndex>=0 && x.trait!=trait.SelectedIndex){x.trait=trait.SelectedIndex;paint();}};
                side.Content=Stack(T(h[0],22,Gold,true),T(h[1],14,Soft),Gap(Field("Характеристика героя",trait),14));
            }
        };
        Action apply=()=>{
            if(x.hero<0){Tell("Сначала выберите героя.");return;}
            x.name=string.IsNullOrWhiteSpace(input.Text)?x.Hero(db)[0]+" · "+x.Hero(db)[2+x.trait]:input.Text.Trim();
            x.level=level.SelectedIndex+1;
            if(edit){b.name=x.name;b.ChangeHero(db,x.hero,x.trait,x.level);heroSlot=0;Commit();}
            else SelectBuild(x);
        };
        var settings=Box(Stack(T("Параметры билда",19,Ink,true),Gap(Field("Название",input),19),Gap(T("Можно оставить пустым",12,Soft),4),
            Gap(Field("Уровень",level),14),Gap(side,24),Gap(warning),Gap(B(edit?"Сохранить":"Создать билд",apply,true),14),
            b==null?null:Gap(Flat("Отмена",ShowMain),6)),20);
        paint();settings.VerticalAlignment=VerticalAlignment.Top;
        Page(Stack(T(edit?"Изменить героя":"Новый билд",28,Ink,true),Gap(T(edit?"Снаряжение и выбранные навыки сохранятся.":"Выберите героя и начните с пустой сборки.",15,Soft),4),
            Gap(Col(new double[]{1,-300},tiles,Gap(settings,0,0,0,8)),22)));
    }
    void ShowMain(){
        if(b==null){ChooseHero(false);return;}
        var titleText=T(b.name,24,Ink,true);titleText.TextWrapping=TextWrapping.NoWrap;titleText.TextTrimming=TextTrimming.CharacterEllipsis;titleText.ToolTip=b.name;
        var title=Split(Col(new double[]{1,0},titleText,Gap(Flat("Изменить",()=>ChooseHero(true)),0,15,0,0)),
            Row(T(ok?"✓  Сохранено":"Ошибка записи",12,ok?Green:Red),Gap(B("Копия",Copy),0,10,0,14),B("Экспорт",Export)));
        var tabs=new WrapPanel();
        string[] labels={"Обзор","Снаряжение","Навыки","Таланты","Заметки","Черты героя и воспоминания"};
        foreach(int index in new[]{0,5,1,2,3,4}){
            var button=Flat(labels[index],()=>{tab=index;ShowMain();},index==tab);
            button.Padding=new Thickness(11,8,11,8);
            tabs.Children.Add(Gap(button,0,5));
            if(index==3){
                var pets=Flat("Питомцы",EditPacts);
                pets.Padding=button.Padding;pets.Tag="nav-pacts";
                tabs.Children.Add(Gap(pets,0,5));
            }
        }
        var advice=Flat("Советы по билду",AdviceView);
        advice.Tag="nav-advice";
        advice.Padding=new Thickness(11,8,11,8);
        tabs.Children.Add(Gap(advice,0,5));
        var variant=Flat("Примерка и варианты",ShowVariants);variant.Tag="nav-variants";
        tabs.Children.Add(Gap(variant,0,5));
        var exchange=Flat("Обмен и поиск вещей",ShowExchange);exchange.Tag="nav-exchange";
        tabs.Children.Add(Gap(exchange,0,5));
        if(tab==5){
            var shell=Frame(Stack(title,Gap(tabs,9,0,13)),HeroView());
            Content=Frame(Header(),new Border{Padding=new Thickness(24,16,24,18),MaxWidth=1490,Child=shell});
            return;
        }
        if(tab==0){
            Page(Stack(title,Gap(tabs,9,0,13),AdaptiveOverview()));
            return;
        }
        FrameworkElement body;
        switch(tab){
            case 1:body=GearList();break;
            case 2:body=Skills(true);break;
            case 3:body=Talents();break;
            case 4:
                var notes=Input(b.notes,100000);notes.AcceptsReturn=true;notes.TextWrapping=TextWrapping.Wrap;notes.Height=500;notes.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
                notes.TextChanged+=(s,e)=>{b.notes=notes.Text;Save();};
                body=Box(Stack(T("Заметки",19,Ink,true),Gap(notes,14)));break;
            default:body=Skills(false);break;
        }
        Page(Stack(title,Gap(tabs,9,0,13),Col(new double[]{2.22,1},Gap(body,0,15),StatsView())));
    }

    FrameworkElement AdaptiveOverview(){
        var host=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,Tag="overview-layout"};
        bool? compact=null;
        Action<double> arrange=width=>{
            bool narrow=width<930;
            if(compact==narrow)return;
            compact=narrow;
            Grid layout;
            if(narrow){
                var pacts=b.pacts??new PactSelection[Pactspirits.SlotCount];
                var pets=Tile(Stack(T("Питомцы",15,Ink,true),Gap(T("Боевые "+pacts.Take(3).Count(x=>x!=null)+
                    " / 3 · Трофейные "+pacts.Skip(3).Count(x=>x!=null)+" / 3",12,Soft),4)),EditPacts);
                pets.Tag="overview-pacts";
                AutomationProperties.SetName(pets,"Открыть состав питомцев");
                var primary=Box(Stack(T("Основной навык",15,Ink,true),Gap(SkillTile(0,false),6)),12);
                layout=Col(new double[]{1,1},Gap(StatsView(true),0,12),
                    Stack(primary,Gap(pets,8),Gap(Character(),12),Gap(Skills(false,includeMain:false),12)));
            }else{
                var body=Col(new double[]{1.14,1},Gap(Character(),0,15),Skills(false));
                layout=Col(new double[]{2.22,1},Gap(body,0,15),StatsView());
            }
            layout.Tag=narrow?"overview-compact":"overview-wide";
            host.Content=layout;
        };
        arrange((ActualWidth>0?ActualWidth:Width)-48);
        host.SizeChanged+=(sender,args)=>{if(args.WidthChanged)arrange(args.NewSize.Width);};
        return host;
    }

    static readonly int[] GearDisplayOrder={0,1,2,3,8,5,6,7,4,9};
    FrameworkElement Character(){
        var h=b.Hero(db);
        var stage=new Grid{Background=new ImageBrush(HeroArt(b.hero)){Stretch=Stretch.UniformToFill,AlignmentY=AlignmentY.Top},Height=460};
        stage.Children.Add(new Border{Background=new LinearGradientBrush(Color.FromArgb(0,0,0,0),Color.FromArgb(245,12,15,20),90){StartPoint=new Point(.5,.46),EndPoint=new Point(.5,1)}});
        for(int side=0;side<2;side++){
            var rack=new UniformGrid{Rows=5,Columns=1,HorizontalAlignment=side==0?HorizontalAlignment.Left:HorizontalAlignment.Right,Margin=new Thickness(11,10,11,10)};
            for(int j=0;j<5;j++){
                int pos=GearDisplayOrder[side*5+j];var g=b.gear[pos];
                var icon=g==null?null:GearPic(g,51);
                if(icon!=null)icon.BorderThickness=new Thickness(0);
                var slot=B(icon==null?(object)T("+",27,Soft):icon,()=>EditGear(pos));
                slot.Tag="gear-slot-"+pos;
                AutomationProperties.SetName(slot,Rules.Slots[pos]+": "+(g==null?"выбрать предмет":g.name));
                slot.Width=slot.Height=57;slot.Padding=new Thickness(2);slot.VerticalAlignment=VerticalAlignment.Center;
                slot.Background=Paint("#141923");slot.Opacity=g==null?.91:1;
                slot.BorderBrush=Brushes.Transparent;
                slot.ToolTip=Rules.Slots[pos]+(g==null?"  ·  Выбрать предмет":"\n"+g.name+"\n"+
                    (g.IsSteamReference()?g.ReferenceNotice():string.Join("\n",g.Lines(db))));
                rack.Children.Add(slot);
            }
            stage.Children.Add(rack);
        }
        var hero=Stack(T(h[0]+"  ·  "+b.level,21,Ink,true),T(h[b.trait+2],13,Gold,true));
        foreach(TextBlock text in hero.Children)text.TextAlignment=TextAlignment.Center;
        var name=Flat(Stack(Pic(Avatar(b.hero,b.trait),54,Gold),hero),()=>ChooseHero(true));name.Margin=new Thickness(70,0,70,12);name.VerticalAlignment=VerticalAlignment.Bottom;stage.Children.Add(name);
        AutomationProperties.SetName(name,"Изменить героя: "+h[0]+" · "+h[b.trait+2]);
        var overview=Stack(Gap(Split(T("Персонаж",18,Ink,true),Flat("Изменить",()=>ChooseHero(true))),5,8,5,12),
            Gap(OriginShortcut(),0,12,0,12),stage,
            Flat("Снаряжение     "+b.gear.Count(v=>v!=null)+" / 10      →",()=>{tab=1;ShowMain();}));
        overview.VerticalAlignment=VerticalAlignment.Top;
        overview.Tag="overview-character";
        return overview;
    }
    FrameworkElement GearList(){
        var grid=new UniformGrid{Columns=2};
        for(int j=0;j<10;j++){
            int i=GearDisplayOrder[j];var g=b.gear[i];
            var coverage=b.gearCoverage==null?null:b.gearCoverage[i];
            var left=g==null?(FrameworkElement)Box(T("+",20,Soft),12):GearPic(g,59);
            var info=Stack(T(Rules.Slots[i],12,Soft),T(g==null?"Выбрать предмет":g.name,15,g==null?Ink:Gold,true),
                g==null?null:T(g.IsSteamReference()?g.ReferenceNotice():string.Join("  ·  ",g.Lines(db).Take(2)),12,Soft),
                coverage==null?null:T("Пропуски импорта · "+coverage.Length,12,Gold));
            var btn=Tile(Col(new double[]{0,1},left,Gap(info,0,0,0,10)),()=>EditGear(i));
            AutomationProperties.SetName(btn,Rules.Slots[i]+": "+(g==null?"выбрать предмет":g.name));
            btn.MinHeight=94;
            if(g!=null)btn.ToolTip=g.IsSteamReference()?g.ReferenceNotice():string.Join("\n",g.Lines(db));
            if(coverage!=null)btn.ToolTip=string.Join("\n",coverage.Select(issue=>GearCoverage.Describe(i,issue)).Distinct());
            grid.Children.Add(Gap(btn,0,9,9));
        }
        return Box(Stack(T("Снаряжение",19,Ink,true),Gap(grid,16)));
    }
    static string[] MainStats={"hit","rate","crit","multi","hp","mana","armor","es","evade","fire","cold","light","decay","str","dex","int","critRating"};
    FrameworkElement StatsView(bool compact=false){
        var damage=DamageCalculator.Evaluate(db,b)[0];var s=damage.Stats;
        string rulesIssue=BuildRules.CalculationIssue(b);
        bool missingMain=compact&&b.skills[0]==null&&b.scenario==null&&damage.Error==null&&
            (b.publicGuideCoverage==null||b.publicGuideCoverage.mainMissing==null);
        var statsHeader=Stack(Split(T(tab==5?"Итоги":"Характеристики",17,Ink,true),
            rulesIssue==null?Flat("База",()=>EditNumbers(b.@base,true,this,Commit)):null),
            Gap(Flat("Правила билда · "+BuildRules.Season(BuildRules.Id(b))+(b.rulesAsOf==null?"":" · "+b.rulesAsOf),PatchView),5));
        var p=compact?Stack():statsHeader;
        bool guideSummary=b.publicGuideCoverage!=null&&b.scenario==null&&b.damage==null&&damage.Dps.HasValue;
        string damageTitle=guideSummary?"Сводная оценка":b.scenario==null?"Расчётный DPS":"Расчётный DPS сценария";
        var dps=Tile(Stack(T(damageTitle+"  ·  "+damage.Status,13,"#FFD2A6"),
            T(missingMain?"Выберите основной навык":damage.Dps.HasValue?"≈ "+Format(damage.Dps.Value):"Нет оценки",26,Gold,true),
            T(missingMain?"К выбору навыка  →":"Подробности расчёта  →",12,Soft)),
            ()=>{if(missingMain)EditSkill(0);else ShowDamageReport(damage);},true);
        dps.Tag="dps-open-report";
        AutomationProperties.SetName(dps,missingMain?"Выбрать основной навык":"Открыть подробный расчёт DPS");
        p.Children.Add(Gap(dps,10));
        if(guideSummary)p.Children.Add(Gap(T("Обобщённая база билда без подтверждённой механики выбранного навыка.",12,Soft),6));
        if(compact&&rulesIssue==null)p.Children.Add(Gap(SurvivalCard(),8));
        if(compact)p.Children.Add(Gap(statsHeader,12));
        if(damage.Unavailable!=null&&!missingMain)p.Children.Add(Gap(T(damage.Unavailable,13,Gold),7));
        var shortcut=DamageCardShortcut(damage,ShowMain);
        if(shortcut!=null)p.Children.Add(Gap(shortcut,7));
        if(b.scenario!=null){
            p.Children.Add(Gap(Flat("Боевой сценарий",()=>EditScenario()),5));
            if(damage.Scenario.MeasuredDps.HasValue)
                p.Children.Add(Gap(T((b.scenario.measurement.origin==DamageMeasurement.Synthetic?"Синтетический замер: ":"Игровой замер: ")+
                    Format(damage.Scenario.MeasuredDps.Value)+" DPS",12,Soft),5));
            if(damage.Scenario.MeasurementIssue!=null)p.Children.Add(Gap(T(damage.Scenario.MeasurementIssue,12,Soft),5));
        }
        if(rulesIssue!=null){p.Children.Add(Gap(T(rulesIssue,13,Gold),7));return Box(p,15);}
        if(damage.Error!=null)p.Children.Add(Gap(T(damage.Error,13,Gold),7));
        if(tab==0&&!compact)p.Children.Add(Gap(SurvivalCard(),8));
        if(b.damage==null&&b.skills[0]!=null&&s.V("flat")==0)p.Children.Add(Gap(B("Задать базовый урон",()=>EditNumbers(b.@base,true,this,Commit))));
        foreach(string k in MainStats.Take(9)){
            if(b.scenario!=null&&(k=="hit"||k=="rate"||k=="crit"||k=="multi"))continue;
            if(k=="hit"||k=="hp")p.Children.Add(Sub(k=="hp"?"Защита и ресурсы":"Атака"));
            bool missingAttack=!damage.Dps.HasValue&&(k=="hit"||k=="rate"||k=="crit"||k=="multi");
            p.Children.Add(Gap(Split(T(DamageStatName(k,damage.CardMode),14,Soft),T(missingAttack?"—":Format(s.V(k)),14,
                k=="hp"?"#FF9394":k=="mana"?"#87BDFD":Ink,true)),0,0,5));
        }
        p.Children.Add(Sub("Сопротивления"));
        var res=new UniformGrid{Columns=2};
        foreach(string k in MainStats.Skip(9).Take(4))res.Children.Add(Gap(T(Rules.Names[k].Split(',')[0]+"  "+Format(s.V(k))+"%",13,Gold,true),0,0,5));
        p.Children.Add(res);
        p.Children.Add(Gap(T("СИЛ  "+Format(s.V("str"))+"     ПРВ  "+Format(s.V("dex"))+"     ИНТ  "+Format(s.V("int")),13,Soft),12));
        var explain=Flat("Как считается урон?",()=>ShowDamageReport(damage));explain.Tag="dps-explain";
        p.Children.Add(Gap(explain));
        return tab==2?Stack(ResourceView(s),Gap(Box(p,15))):Stack(Box(p,15),Gap(ResourceView(s)));
    }
    void LibraryView(){
        var p=Stack(Split(T("Мои билды",26,Ink,true),B("Создать с нуля",()=>ChooseHero(false),true)));
        p.Children.Add(Gap(Flat("Обмен и поиск вещей",ShowExchange),6));
        var recovery=lib.Recovery;
        if(recovery!=null){
            var details=Stack(T("Восстановление библиотеки",18,Gold,true),
                Gap(T("Автосохранение идёт в отдельный файл восстановления. Основной файл и резервная копия защищены.",13,Soft),6));
            if(recovery.rootIssue!=null)details.Children.Add(Gap(T(recovery.rootIssue,13,Gold),6));
            if(recovery.AccessIssue!=null)details.Children.Add(Gap(T(recovery.AccessIssue,13,Red),6));
            foreach(var entry in recovery.rejected)
                details.Children.Add(Gap(T("Запись "+entry.row+" · "+entry.reason,13,Gold),5));
            if(recovery.rejected.Length==0&&!recovery.Blocked)
                details.Children.Add(Gap(B("Восстановить основную библиотеку",()=>{
                    if(!Confirm("Записать доступные билды в основную библиотеку? Исходный файл будет сохранён отдельно."))return;
                    try{Storage.Restore(lib);LibraryView();}
                    catch(IOException e){Tell(e.Message);}
                    catch(UnauthorizedAccessException e){Tell(e.Message);}
                }),9));
            p.Children.Add(Gap(Box(details,14),14));
        }
        if(lib.builds.Count==0){
            var import=B("Импортировать билд",ShowImport);import.Tag="library-import";
            p.Children.Add(Gap(Stack(T("Коллекция пуста.",16,Soft),Gap(import,8)),25));
        }
        foreach(var x in lib.builds){
            var info=Col(new double[]{0,1},Pic(Avatar(x.hero,x.trait),58),Gap(Stack(T(x.name,18,Ink,true),T(x.Hero(db)[0]+"  ·  Ур. "+x.level+"    /    "+(x.skills[0]==null?"Нет навыка":x.skills[0].name),14,Soft)),0,0,0,12));
            var actions=Row(B("Открыть",()=>SelectBuild(x),true),Flat("Копия",()=>{b=x;Copy();}),Flat("Удалить",()=>{
                if(!Confirm("Удалить «"+x.name+"»?"))return;
                lib.builds.Remove(x);if(x==b){b=lib.builds.FirstOrDefault();tab=branch=node=0;}Save();LibraryView();
            }));
            p.Children.Add(Gap(Box(Split(info,actions),14),14));
        }
        Page(p);
    }
    string compareLeft,compareRight;
    int compareThreat;
    bool compareShared=true;
    void CompareView(){
        if(lib.builds.Count<2){
            Page(Stack(T("Сравнение",26,Ink,true),Gap(T("Нужно два билда. Создайте ещё один или скопируйте текущий.",15,Soft),20),
                Gap(B(b==null?"Выбрать героя":"Создать копию",()=>{
                    if(b==null){ChooseHero(false);return;}
                    string original=b.id;Copy();compareLeft=original;compareRight=b.id;CompareView();
                },true),20)));return;
        }
        string[] names=lib.builds.Select((x,i)=>(i+1)+". "+x.name).ToArray();
        int leftIndex=lib.builds.FindIndex(build=>build.id==compareLeft);
        if(leftIndex<0)leftIndex=lib.current;
        int rightIndex=lib.builds.FindIndex(build=>build.id==compareRight);
        if(rightIndex<0||rightIndex==leftIndex)rightIndex=leftIndex==0?1:0;
        var l=Combo(names,leftIndex);l.Tag="comparison-left";
        var r=Combo(names,rightIndex);r.Tag="comparison-right";
        var lines=Stack();
        var source=Combo(new[]{"Угроза левого билда","Угроза правого билда"},compareThreat);
        source.Tag="survival-comparison-threat";
        Action fill=null;
        var shared=DamageToggle("Общая защита цели для DPS",compareShared,v=>{compareShared=v;fill();});
        fill=()=>{
            lines.Children.Clear();
            if(l.SelectedIndex<0||r.SelectedIndex<0)return;
            var left=lib.builds[l.SelectedIndex];var right=lib.builds[r.SelectedIndex];
            if(left==right){lines.Children.Add(T("Выберите два разных билда.",14,Gold));return;}
            bool sameRules=BuildRules.Id(left)==BuildRules.Id(right);
            bool leftBlocked=BuildRules.CalculationIssue(left)!=null,rightBlocked=BuildRules.CalculationIssue(right)!=null;
            var budgets=TalentPlan.Evaluate(left,right);
            lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T("Распределено в плане",14,Soft),
                T(budgets[0].Spent.ToString()),T(budgets[1].Spent.ToString())),6));
            lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T("Лимит плана",14,Soft),
                T(left.talentBudget.ToString()),T(right.talentBudget.ToString())),6));
            int remainingDelta=budgets[1].Remaining-budgets[0].Remaining;
            lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T("Остаток плана",14,Soft),
                T(budgets[0].Remaining.ToString()),T(budgets[1].Remaining.ToString()),
                T(sameRules?(remainingDelta>0?"+":"")+remainingDelta:"—")),6));
            lines.Children.Add(Gap(T(TalentPointsHelp,12,Soft),8));
            lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T("Правила",14,Soft),
                T(BuildRules.Season(BuildRules.Id(left))),T(BuildRules.Season(BuildRules.Id(right)))),12));
            var scenario=source.SelectedIndex==0?left:right;
            var threat=scenario.survival==null?SurvivalCalculator.DefaultThreat:scenario.survival.threat;
            lines.Children.Add(Gap(T("Общая угроза  ·  "+scenario.name+"  ·  ур. "+Format(threat.enemyLevel)+
                "  ·  "+string.Join(" + ",threat.damage.Select((x,i)=>x==0?null:Format(x)+" "+DamageCalculator.Types[i]).Where(x=>x!=null))+
                (threat.dot?" ед./с":" ед. за удар"),13,Gold),12));
            AddSurvivalComparison(lines,SurvivalCalculator.Evaluate(db,threat,left,right));
            var common=shared.IsChecked==true?threat.targetResistance:null;
            var damage=DamageCalculator.EvaluateAgainst(db,common,left,right);
            bool hasScenario=left.scenario!=null||right.scenario!=null;
            string comparisonIssue=DamageComparison.Issue(left,right,damage[0],damage[1],common);
            if(hasScenario){
                lines.Children.Add(Gap(T("Боевые сценарии используют свои цели. Галочка общей защиты применяется к обычным профилям DPS.",13,Soft),10));
                lines.Children.Add(Gap(Col(new double[]{1,1},Gap(ScenarioComparison(left,damage[0],common),0,8),
                    ScenarioComparison(right,damage[1],common)),6));
            }
            if(comparisonIssue!=null)
                lines.Children.Add(Gap(T((hasScenario?"Условия сценариев несопоставимы или заполнены частично. ":"")+
                    comparisonIssue+" Показаны отдельные оценки.",13,Gold),12));
            lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T("Статус DPS",14,Soft),T(damage[0].Status),T(damage[1].Status)),12));
            var a=damage[0].Stats;var c=damage[1].Stats;
            bool cardMode=damage.Any(result=>result.CardMode);
            foreach(string k in new[]{"dps","flat"}.Concat(MainStats)){
                if(hasScenario&&(k=="flat"||k=="hit"||k=="rate"||k=="crit"||k=="multi"))continue;
                double delta=c.V(k)-a.V(k);
                bool derived=k=="dps"||k=="rate"||k=="hit"||k=="flat"||k=="crit"||k=="multi";
                bool showDelta=sameRules&&!leftBlocked&&!rightBlocked&&(comparisonIssue==null||!derived);
                var change=T(showDelta?(delta>0?"+":"")+Format(delta):"—",14,
                    showDelta&&delta>0?Green:showDelta&&delta<0?Red:Soft,true);
                var leftValue=T(leftBlocked||derived&&!damage[0].Dps.HasValue?"—":Format(a.V(k)));
                var rightValue=T(rightBlocked||derived&&!damage[1].Dps.HasValue?"—":Format(c.V(k)));
                if(k=="dps"){change.Tag="comparison-dps-delta";leftValue.Tag="comparison-dps-left";rightValue.Tag="comparison-dps-right";}
                lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T(DamageStatName(k,cardMode),14,Soft),leftValue,rightValue,change),12));
            }
        };
        Action remember=()=>{
            if(l.SelectedIndex>=0&&r.SelectedIndex>=0&&l.SelectedIndex!=r.SelectedIndex){
                compareLeft=lib.builds[l.SelectedIndex].id;compareRight=lib.builds[r.SelectedIndex].id;
            }
            fill();
        };
        l.SelectionChanged+=(s,e)=>remember();r.SelectionChanged+=(s,e)=>remember();
        source.SelectionChanged+=(s,e)=>{compareThreat=source.SelectedIndex;fill();};fill();
        Page(Stack(T("Сравнение",26,Ink,true),Gap(Box(Stack(Col(new double[]{1,1,1,.6},T("Показатель"),Gap(l,0,12),Gap(r,0,12),T("Разница")),
            Gap(Col(new double[]{1,1},Gap(source,0,10),shared)),lines)),20)));
    }
    FrameworkElement ScenarioComparison(Build build,DamageReport report,double[] common){
        var panel=Stack(T(build.name,14,Ink,true));
        if(build.scenario!=null){
            panel.Children.Add(Gap(ScenarioTarget(build.scenario),4));
            foreach(var source in report.Scenario.Sources){
                var stats=source.Damage==null?null:source.Damage.Stats;
                string text=stats==null?"Пропуск · "+source.Missing:Format(stats["dps"])+" DPS · "+
                    Format(stats["rate"])+"/с · "+Format(stats["hit"])+" за действие";
                panel.Children.Add(Gap(T(source.Title+" · "+text,12,Soft),4));
            }
        }else if(build.damage!=null){
            var profile=common==null?build.damage.resistance:common.Select(value=>(double?)value).ToArray();
            panel.Children.Add(Gap(T((common==null?"Защита профиля":"Общая защита цели")+" · "+
                string.Join(" · ",profile.Select((value,i)=>DamageCalculator.Types[i]+" "+
                    (value.HasValue?Format(value.Value)+"%":"?"))),12,Soft),4));
        }else panel.Children.Add(Gap(T("Сводная оценка без модели цели.",12,Soft),4));
        return Box(panel,12);
    }
    static string DamageStatName(string key,bool cardMode){
        if(cardMode&&key=="hit")return "Средний урон за действие";
        if(cardMode&&key=="rate")return "Действий в секунду";
        return Rules.Names[key];
    }

}
}
