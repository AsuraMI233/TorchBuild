using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Reflection;
using System.Globalization;
using Microsoft.Win32;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
partial class Planner : Window {

    readonly Catalog db;
    readonly Library lib;
    Build b;
    int tab,branch,node;
    bool ok=true;
    public Planner(Catalog database){
        db=database;lib=Storage.Open(db);
        FontFamily=new FontFamily("Segoe UI");FontSize=14;Background=Paint(Bg);Foreground=Paint(Ink);
        UseLayoutRounding=true;
        Title="TorchBuild 2.4   ·   Torchlight: Infinite";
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
    void Import(){
        var dialog=new OpenFileDialog{Title="Импорт билда TorchBuild",Filter="Билд TorchBuild|*.json"};
        if(dialog.ShowDialog(this)!=true)return;
        try{SelectBuild(Storage.Import(dialog.FileName,db));}
        catch{Tell("Не удалось прочитать билд. Выберите JSON, экспортированный из TorchBuild 1, 2.2, 2.3 или 2.4.");}
    }
    void Export(){
        var filename=b.name;
        foreach(var c in Path.GetInvalidFileNameChars())filename=filename.Replace(c,'-');
        var dialog=new SaveFileDialog{Title="Экспорт билда",FileName=filename.Trim().TrimEnd('.')+".json",Filter="Билд TorchBuild|*.json",DefaultExt=".json"};
        if(dialog.ShowDialog(this)!=true)return;
        try{File.WriteAllText(dialog.FileName,Storage.Json.Serialize(b));}catch(Exception e){Tell(e.Message);}
    }
    void Copy(){
        var copy=Storage.Clone(b);copy.id=Guid.NewGuid().ToString("N");copy.name=b.name.Substring(0,Math.Min(95,b.name.Length))+" · копия";SelectBuild(copy);
    }
    FrameworkElement Header(){
        var mark=new System.Windows.Shapes.Path{Data=Geometry.Parse("M26,0 L21,16 36,8 32,19 40,16 33,34 19,45 25,31 15,35 24,21 10,30 12,38 2,29 7,9 11,19 Z"),
            Width=28,Height=33,Stretch=Stretch.Fill,Fill=new LinearGradientBrush(Color.FromRgb(255,209,90),Color.FromRgb(255,92,17),90)};
        var logo=Row(mark,Gap(T("Torch",23,Ink,true),0,0,0,9),T("Build",23,Gold,true),Gap(T("2.4",14,Soft,true),0,0,0,5));
        var nav=Row(Flat("Конструктор",ShowMain),Flat("Мои билды  ·  "+lib.builds.Count,LibraryView),Flat("Сравнение",CompareView));
        var actions=Row(B("Импорт",Import),Gap(B("＋  Новый билд",()=>ChooseHero(false),true),0,0,0,10));
        return new Border{Background=Paint("#151922"),Padding=new Thickness(25,13,25,13),BorderBrush=Paint(Line),BorderThickness=new Thickness(0,0,0,1),
            Child=Col(new double[]{0,1,0},logo,Gap(nav,0,0,0,19),actions)};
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
                item.Padding=new Thickness(7);tiles.Children.Add(Gap(item,0,11,11));
            }
            if(x.hero<0){
                side.Content=Stack(T("Выберите героя",19,Ink,true),Gap(T("Нажмите на портрет, чтобы выбрать характеристику героя. Снаряжение, навыки и таланты останутся пустыми.",14,Soft)));
            }else{
                var h=x.Hero(db);var trait=Combo(h.Skip(2),x.trait);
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
        }
        if(tab==5){
            var shell=Frame(Stack(title,Gap(tabs,9,0,13)),HeroView());
            Content=Frame(Header(),new Border{Padding=new Thickness(24,16,24,18),MaxWidth=1490,Child=shell});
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
            default:body=Col(new double[]{1.14,1},Gap(Character(),0,15),Skills(false));break;
        }
        Page(Stack(title,Gap(tabs,9,0,13),Col(new double[]{2.22,1},Gap(body,0,15),StatsView())));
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
                var slot=B(g==null?(object)T("+",27,Soft):GearPic(g,51),()=>EditGear(pos));
                slot.Tag="gear-slot-"+pos;
                slot.Width=slot.Height=57;slot.Padding=new Thickness(2);slot.VerticalAlignment=VerticalAlignment.Center;
                slot.Background=Paint("#141923");slot.Opacity=g==null?.91:1;
                slot.BorderBrush=Paint(g==null?"#62697A":g.Source(db)!=null&&g.Source(db).gold?Gold:"#AB8AEE");
                slot.ToolTip=Rules.Slots[pos]+(g==null?"  ·  Выбрать предмет":"\n"+g.name+"\n"+string.Join("\n",g.Lines(db)));
                rack.Children.Add(slot);
            }
            stage.Children.Add(rack);
        }
        var hero=Stack(T(h[0]+"  ·  "+b.level,21,Ink,true),T(h[b.trait+2],13,Gold,true));
        foreach(TextBlock text in hero.Children)text.TextAlignment=TextAlignment.Center;
        var name=Flat(Stack(Pic(Avatar(b.hero,b.trait),54,Gold),hero),()=>ChooseHero(true));name.Margin=new Thickness(70,0,70,12);name.VerticalAlignment=VerticalAlignment.Bottom;stage.Children.Add(name);
        return Box(Frame(Stack(Gap(Split(T("Персонаж",18,Ink,true),Flat("Изменить",()=>ChooseHero(true))),5,8,5,17),
                Gap(OriginShortcut(),0,12,8,12)),stage,
            Gap(Flat("Снаряжение     "+b.gear.Count(v=>v!=null)+" / 10      →",()=>{tab=1;ShowMain();}),5,6,6,6)),0);
    }
    FrameworkElement GearList(){
        var grid=new UniformGrid{Columns=2};
        for(int j=0;j<10;j++){
            int i=GearDisplayOrder[j];var g=b.gear[i];
            var left=g==null?(FrameworkElement)Box(T("+",20,Soft),12):GearPic(g,59);
            var info=Stack(T(Rules.Slots[i],12,Soft),T(g==null?"Выбрать предмет":g.name,15,g==null?Ink:Gold,true),
                g==null?null:T(string.Join("  ·  ",g.Lines(db).Take(2)),12,Soft));
            var btn=Tile(Col(new double[]{0,1},left,Gap(info,0,0,0,10)),()=>EditGear(i));
            btn.MinHeight=94;
            if(g!=null)btn.ToolTip=string.Join("\n",g.Lines(db));
            grid.Children.Add(Gap(btn,0,9,9));
        }
        return Box(Stack(T("Снаряжение",19,Ink,true),Gap(grid,16)));
    }
    static string[] MainStats={"hit","rate","crit","multi","hp","mana","armor","es","evade","fire","cold","light","decay","str","dex","int","critRating"};
    FrameworkElement StatsView(){
        var s=Rules.Totals(b,db);
        var p=Stack(Split(T(tab==5?"Итоги":"Характеристики",17,Ink,true),Flat("База",()=>EditNumbers(b.@base,true,this,Commit))));
        var dps=Tile(Stack(T("Урон в секунду  ·  оценка",13,"#FFD2A6"),T("≈ "+Format(s["dps"]),26,Gold,true)),Help,true);
        p.Children.Add(Gap(dps,10));
        if(b.skills[0]!=null&&s.V("flat")==0)p.Children.Add(Gap(B("Задать базовый урон",()=>EditNumbers(b.@base,true,this,Commit))));
        foreach(string k in MainStats.Take(9)){
            if(k=="hit"||k=="hp")p.Children.Add(Sub(k=="hp"?"Защита и ресурсы":"Атака"));
            p.Children.Add(Gap(Split(T(Rules.Names[k],14,Soft),T(Format(s.V(k)),14,k=="hp"?"#FF9394":k=="mana"?"#87BDFD":Ink,true)),0,0,5));
        }
        p.Children.Add(Sub("Сопротивления"));
        var res=new UniformGrid{Columns=2};
        foreach(string k in MainStats.Skip(9).Take(4))res.Children.Add(Gap(T(Rules.Names[k].Split(',')[0]+"  "+Format(s.V(k))+"%",13,Gold,true),0,0,5));
        p.Children.Add(res);
        p.Children.Add(Gap(T("СИЛ  "+Format(s.V("str"))+"     ПРВ  "+Format(s.V("dex"))+"     ИНТ  "+Format(s.V("int")),13,Soft),12));
        p.Children.Add(Gap(Flat("Как считается урон?",Help)));
        return tab==2?Stack(ResourceView(s),Gap(Box(p,15))):Stack(Box(p,15),Gap(ResourceView(s)));
    }
    void Help(){
        Tell("Приближённый DPS = средний удар × частота. В ударе учитываются базовый урон, коэффициент навыка, суммарный бонус урона и средний эффект критов. Для Водоворота учтена двойная частота обычных ударов.\n\nПростые бонусы к жизни, защите, сопротивлениям, урону и скорости учитываются автоматически. Рейтинг крита, атрибуты, условные эффекты, синергии, поддержки, сложные черты героя и защита цели не переводятся автоматически в урон. Учтённые бонусы черт и воспоминаний показаны на их вкладке. Для поправок используйте ручные бонусы. Сопротивления показаны до ограничения.\n\nСправочные данные TLIDB, SS14. Сезонные правила, требования героя и специальные условия крафта проверяйте в игре.\n\nСохранения: "+Storage.FileName);
    }
    void LibraryView(){
        var p=Stack(Split(T("Мои билды",26,Ink,true),B("Создать с нуля",()=>ChooseHero(false),true)));
        if(lib.builds.Count==0)p.Children.Add(Gap(T("Коллекция пуста. Создайте билд или импортируйте JSON.",16,Soft),25));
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
    void CompareView(){
        if(lib.builds.Count<2){
            Page(Stack(T("Сравнение",26,Ink,true),Gap(T("Нужно два билда. Создайте ещё один или скопируйте текущий.",15,Soft),20),
                Gap(B(b==null?"Выбрать героя":"Создать копию",()=>{if(b==null)ChooseHero(false);else Copy();},true),20)));return;
        }
        string[] names=lib.builds.Select((x,i)=>(i+1)+". "+x.name).ToArray();
        var l=Combo(names,lib.current);var r=Combo(names,lib.current==0?1:0);
        var lines=Stack();
        Action fill=()=>{
            lines.Children.Clear();
            var a=Rules.Totals(lib.builds[l.SelectedIndex],db);var c=Rules.Totals(lib.builds[r.SelectedIndex],db);
            foreach(string k in new[]{"dps","flat"}.Concat(MainStats)){
                double delta=c.V(k)-a.V(k);
                lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T(Rules.Names[k],14,Soft),T(Format(a.V(k))),T(Format(c.V(k))),T((delta>0?"+":"")+Format(delta),14,delta>0?Green:delta<0?Red:Soft,true)),12));
            }
        };
        l.SelectionChanged+=(s,e)=>fill();r.SelectionChanged+=(s,e)=>fill();fill();
        Page(Stack(T("Сравнение",26,Ink,true),Gap(Box(Stack(Col(new double[]{1,1,1,.6},T("Показатель"),Gap(l,0,12),Gap(r,0,12),T("Разница")),lines)),20)));
    }

}
}
