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
using System.Globalization;
using Microsoft.Win32;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
partial class Planner : Window {

    BitmapSource Ability(string name,bool passive){
        string key=(passive?"passive":"active")+name;
        return name==DamageCalculator.TrogMageName&&!Portraits.Value.Map.ContainsKey(key)?null:Portraits.Value.Get(key);
    }
    static string SupportIconKey(string name){
        return name==DamageSkills.ResonanceName?"activeПылающий снаряд":"support"+name;
    }
    public sealed class SupportArt : System.Windows.Data.IValueConverter {
        public object Convert(object value,Type type,object parameter,CultureInfo culture){
            string key=SupportIconKey(value as string);
            return Portraits.Value.Map.ContainsKey(key)?Portraits.Value.Get(key):null;
        }
        public object ConvertBack(object value,Type type,object parameter,CultureInfo culture){throw new NotSupportedException();}
    }
    static DataTemplate SupportTemplate(){
        var row=new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
        var icon=new FrameworkElementFactory(typeof(Image));
        icon.SetValue(Image.WidthProperty,24.0);
        icon.SetValue(Image.HeightProperty,24.0);
        icon.SetValue(Image.MarginProperty,new Thickness(0,0,8,0));
        icon.SetBinding(Image.SourceProperty,new System.Windows.Data.Binding("."){Converter=new SupportArt()});
        row.AppendChild(icon);
        var text=new FrameworkElementFactory(typeof(TextBlock));
        text.SetValue(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center);
        text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("."));
        row.AppendChild(text);
        return new DataTemplate{VisualTree=row};
    }
    FrameworkElement Skills(bool full,bool includeMain=true){
        var p=Stack(Split(T("Навыки",18,Ink,true),full?null:Flat("Все  ↗",()=>{tab=2;ShowMain();})));
        if(b.passiveCoverage!=null&&b.passiveCoverage.Length>0)
            p.Children.Add(Gap(T("Проверьте пассивные слоты: "+string.Join(", ",b.passiveCoverage.Select(issue=>issue.slot-4).Distinct()),12,Gold),5));
        var slots=full?new[]{5,6,7,8,0,1,2,3,4}:Enumerable.Range(0,9);
        foreach(int i in slots){
            if(i==0&&!includeMain)continue;
            if(i==0||i==1||i==5)p.Children.Add(Sub(i==0?"Основной навык":i==1?"Активные навыки":"Пассивные навыки"));
            if(i==5&&!full){
                var row=new UniformGrid{Columns=4};
                for(int n=5;n<9;n++){
                    int slot=n;var passive=b.skills[slot];
                    var small=B(passive==null?(object)T("+",20,Soft):Pic(Ability(passive.name,true),42),()=>EditSkill(slot));
                    small.Height=58;small.Padding=new Thickness(3);
                    small.ToolTip=passive==null?"Добавить навык":passive.name;
                    AutomationProperties.SetName(small,"Пассивный слот "+(n-4)+": "+(passive==null?"добавить навык":passive.name));
                    row.Children.Add(Gap(small,0,6));
                }
                p.Children.Add(row);break;
            }
            p.Children.Add(Gap(SkillTile(i,full),0,0,6));
        }
        return Box(p,15);
    }
    Button SkillTile(int slot,bool full){
        var skill=b.skills[slot];
        bool main=slot==0;
        UIElement img=skill==null?(UIElement)T("+",20,Soft):Pic(Ability(skill.name,slot>=5),42);
        var info=skill==null?T(main?"Выбрать навык":"Добавить навык",14,main?Gold:Soft):
            (FrameworkElement)Stack(T(skill.name,14,main?Gold:Ink,true),T(full?string.Join("  ·  ",skill.links.Where(l=>l!=null)
                .Select(l=>db.mechanics.Find(l.id).name+" "+(l.level.HasValue?l.level.ToString():"?"))):
                "Поддержка  "+skill.links.Count(l=>l!=null)+" / 5",12,Soft));
        var button=Tile(Col(new double[]{0,1,0},img,Gap(info,0,4,0,11),skill==null?null:T("Ур. "+skill.level,12,Soft)),
            ()=>EditSkill(slot),main);
        button.MinHeight=59;
        button.Tag="skill-slot-"+slot;
        string label=main?"Основной навык":slot<5?"Активный слот "+(slot+1):"Пассивный слот "+(slot-4);
        AutomationProperties.SetName(button,label+": "+(skill==null?"выбрать навык":skill.name));
        return button;
    }
    void EditSkill(int pos){
        var w=Popup(pos==0?"Основной навык":pos<5?"Активный навык":"Пассивный навык",945,720);
        var source=pos<5?db.active:db.passive;
        var old=b.skills[pos];Skill draft=null;
        var gaps=(b.passiveCoverage??new PassiveCoverageIssue[0]).Where(issue=>issue.slot==pos).ToArray();
        var confirmedEmpty=new System.Collections.Generic.HashSet<int>();
        var search=Input("");
        var list=new ListBox();
        var side=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var support=new[]{ "Без поддержки" }.Concat(db.support.Select(a=>a.name).OrderBy(n=>n)).ToArray();
        TextBox factor=null;
        Action paint=null;paint=()=>{
            if(draft==null){side.Content=T("Выберите навык слева.",15,Soft);return;}
            var def=source.First(s=>s.name==draft.name);
            var p=Stack(Col(new double[]{0,1},Pic(Ability(def.name,pos>=5),61),Gap(Stack(T(def.name,18,Gold,true),T(def.tags,13,Soft)),0,0,0,13)));
            if(DamageSkills.Id(db,draft)==DamageSkills.FrostSpike){
                string weaponIssue=DamageCalculator.SpikeWeaponIssue(db,draft,b.gear[4]);
                p.Children.Add(Gap(T(weaponIssue??DamageCalculator.SpikeWeaponRequirement,13,weaponIssue==null?Soft:Red),8));
            }
            var lv=Combo(Enumerable.Range(1,20).Select(n=>n.ToString()),draft.level-1);
            bool whirl=draft.name=="Водоворот"&&pos==0;
            if(whirl)draft.factor=Rules.Whirl[draft.level-1];
            factor=Input(Choice.Str(draft.factor));
            factor.IsReadOnly=whirl;
            lv.SelectionChanged+=(s,e)=>{draft.level=lv.SelectedIndex+1;if(whirl)factor.Text=Rules.Whirl[lv.SelectedIndex].ToString();};
            p.Children.Add(Gap(Col(new double[]{1,1.5},Gap(Field("Уровень",lv),0,12),pos==0?Field("Коэффициент урона, %",factor):null),15));
            p.Children.Add(Sub("Поддержка"));
            for(int j=0;j<5;j++){
                int k=j;
                var current=draft.links[k];
                var allowed=db.support.Where(a=>db.mechanics.CanSupport(draft,db.mechanics.Find(a.name).id,k,b,pos))
                    .Select(a=>a.name).OrderBy(n=>n).ToList();
                if(current!=null&&!allowed.Contains(db.mechanics.Find(current.id).name))allowed.Insert(0,db.mechanics.Find(current.id).name);
                var names=new[]{"Без поддержки"}.Concat(allowed).ToArray();
                var c=Combo(names,current==null?0:Array.IndexOf(names,db.mechanics.Find(current.id).name));
                c.ItemTemplate=SupportTemplate();
                var lvSupport=Combo(new[]{"Ур. ?"}.Concat(Enumerable.Range(1,20).Select(v=>"Ур. "+v)),current==null||!current.level.HasValue?0:current.level.Value);
                lvSupport.IsEnabled=current!=null;
                c.SelectionChanged+=(sender,e)=>{
                    double parsed;
                    if(double.TryParse(factor.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out parsed)&&Rules.Real(parsed)&&parsed>=0)
                        draft.factor=parsed;
                    var selected=c.SelectedIndex<=0?null:db.mechanics.Find((string)c.SelectedItem);
                    draft.links[k]=selected==null?null:new SupportLink{id=selected.id,level=selected.id==DamageSkills.Resonance?5:1};paint();
                };
                lvSupport.SelectionChanged+=(sender,e)=>{if(draft.links[k]!=null)draft.links[k].level=lvSupport.SelectedIndex==0?(int?)null:lvSupport.SelectedIndex;};
                p.Children.Add(Gap(Col(new double[]{1,-100},Gap(c,0,8),lvSupport),0,0,7));
                var special=old!=null&&old.name==draft.name?GuideSupports.For(b,pos).FirstOrDefault(link=>link.position==k):null;
                if(special!=null&&current==null&&!confirmedEmpty.Contains(k)){
                    p.Children.Add(T("Особая поддержка "+(k+1)+" · "+GuideSupports.Describe(special),12,Gold));
                    p.Children.Add(Gap(Flat("Снять особую поддержку",()=>{confirmedEmpty.Add(k);paint();}),0,0,7));
                }
                var gap=gaps.FirstOrDefault(issue=>issue.support==k);
                if(gap!=null&&old!=null&&old.name==draft.name&&
                    (current==null||old.links[k]!=null&&old.links[k].id==current.id)){
                    if(!confirmedEmpty.Contains(k))p.Children.Add(T(gap.Describe(),12,Gold));
                    if(current==null&&!confirmedEmpty.Contains(k)){
                        var confirm=B("Подтвердить пустую поддержку "+(k+1),()=>{confirmedEmpty.Add(k);paint();});
                        confirm.Tag="passive-confirm-support-"+k;
                        p.Children.Add(Gap(confirm,0,0,7));
                    }
                }
                if(current!=null&&!db.mechanics.CanSupport(draft,current.id,k,b,pos))p.Children.Add(T("Сохранённая связь несовместима или не проверена.",12,Red));
            }
            p.Children.Add(Gap(T("Показаны проверенные совместимые поддержки. Уровень каждой задаётся отдельно. Неизвестный уровень исключает точный расчёт резерва.",13,Soft)));
            p.Children.Add(Gap(B("Настроить бонусы",()=>EditNumbers(draft.mods,false,w,()=>{}))));
            side.Content=p;
        };
        Action fill=()=>{
            list.Items.Clear();
            foreach(var x in source.Where(s=>Match(s.name+" "+s.tags,search.Text))){
                var option=new ListBoxItem{Tag=x,Content=Col(new double[]{0,1},Pic(Ability(x.name,pos>=5),32),Gap(T(x.name),4,0,0,9))};
                list.Items.Add(option);if(draft!=null&&x.name==draft.name||draft==null&&old!=null&&x.name==old.name)list.SelectedItem=option;
            }
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
        };
        list.SelectionChanged+=(s,e)=>{
            if(list.SelectedItem==null)return;
            var x=(SkillInfo)((ListBoxItem)list.SelectedItem).Tag;
            if(draft!=null&&draft.name==x.name)return;
            confirmedEmpty.Clear();
            draft=old!=null&&old.name==x.name?Storage.Clone(old):new Skill{name=x.name};paint();
        };
        search.TextChanged+=(s,e)=>fill();fill();paint();
        var body=Col(new double[]{1,1.4},Gap(Box(Frame(Gap(Field("Поиск по названию и метке",search),0,0,10),list),14),0,14),Box(Scroll(side)));
        var clear=old==null&&gaps.Length==0?null:B(old==null?"Подтвердить пустой слот":"Снять",()=>{
            PassiveCoverage.SaveSkill(b,pos,null,new int[0]);w.Close();Commit();
        });
        w.Content=Gap(Frame(null,body,Foot(w,()=>{
            double v;
            if(draft==null){Tell("Выберите навык.",w);return;}
            if(!double.TryParse(factor.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out v)||v<0||!Rules.Real(v)){Tell("Проверьте коэффициент урона.",w);return;}
            if(draft.links.Where(l=>l!=null).Select(l=>l.id).Distinct().Count()!=draft.links.Count(l=>l!=null)){Tell("Повторяющиеся поддержки нужно убрать.",w);return;}
            draft.factor=v;PassiveCoverage.SaveSkill(b,pos,draft,confirmedEmpty.ToArray());w.Close();Commit();
        },"Сохранить",clear)),20,20,20,20);
        w.ShowDialog();
    }
    const string TalentPointsHelp="Лимит плана задаётся в TorchBuild. Остаток плана равен лимиту минус распределённые очки. Свободные очки сверяйте в игре.";

    FrameworkElement Talents(){
        var t=b.trees[branch];
        var bar=new UniformGrid{Columns=4};
        for(int j=0;j<TalentPlan.Slots;j++){
            int k=j;var a=b.trees[k];
            string text=a.id<0?"Панель "+(k+1):(k+1)+". "+db.trees[a.id].name+" · "+a.Points();
            var button=B(T(text,13,k==branch?Gold:Ink,true),()=>{branch=k;node=0;ShowMain();},false,branch==k);
            button.Tag="talent-panel-"+k;
            button.Padding=new Thickness(7,8,7,8);
            bar.Children.Add(Gap(button,0,7));
        }
        var evaluated=TalentPlan.Evaluate(b)[0];
        int spent=evaluated.Spent,remaining=evaluated.Remaining;
        var budget=Input(b.talentBudget.ToString(CultureInfo.InvariantCulture),10);
        budget.Width=82;
        budget.Tag="talent-budget";
        var budgetMessage=T("",12,Red);
        budgetMessage.Visibility=Visibility.Collapsed;
        Action applyBudget=()=>{
            int amount;
            if(!int.TryParse(budget.Text,NumberStyles.None,CultureInfo.InvariantCulture,out amount)||
                !TalentPlan.TrySetBudget(b,amount)){
                budgetMessage.Text="Укажите целое число от "+spent+" до "+int.MaxValue+".";
                budgetMessage.Visibility=Visibility.Visible;
                return;
            }
            Commit();
        };
        budget.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;applyBudget();}};
        var limits=Stack(T("Распределено "+spent+" · Остаток плана "+remaining,14,Gold,true),
            Gap(Row(T("Лимит плана",13,Soft),Gap(budget,0,8,0,10),B("Применить",applyBudget)),8),
            budgetMessage,Gap(T(TalentPointsHelp,12,Soft),6));
        var p=Stack(T("Таланты",19,Ink,true),Gap(Box(limits,11),10),Gap(bar,14));
        if(TalentPlan.HasLegacySelection(b))
            p.Children.Add(Gap(T("Выбор панелей перенесён из старого билда. При замене действуют текущие правила.",12,Gold),7));
        var ids=TalentPlan.PanelOptions(b,db,branch).ToList();
        var options=Combo(new[]{"Выберите дерево"}.Concat(ids.Select(i=>db.trees[i].name)),ids.IndexOf(t.id)+1);
        options.SelectionChanged+=(s,e)=>{
            if(options.SelectedIndex<0)return;
            int id=options.SelectedIndex==0?-1:ids[options.SelectedIndex-1];
            if(t.id==id)return;
            bool clearsSecond=TalentPlan.ClearsSecond(b,branch,id);
            if(clearsSecond){
                if(!Confirm("При смене первой панели будут сброшены её таланты и снята вторая панель «"+
                    db.trees[b.trees[1].id].name+"» вместе с её очками. Продолжить?")){ShowMain();return;}
            }else if(t.id>=0&&(t.Points()>0||t.major.Any(m=>!string.IsNullOrEmpty(m)))&&
                !Confirm("Сбросить выбранные таланты этой панели?")){ShowMain();return;}
            if(TalentPlan.TrySetPanel(b,db,branch,id)){node=0;Commit();}
        };
        p.Children.Add(Gap(Split(options,Flat("Сбросить",()=>{
            if(t.id<0||!Confirm("Снять все очки этой ветки?"))return;
            b.trees[branch]=new Tree{id=t.id,ranks=new int[t.ranks.Length]};node=0;Commit();
        })),13));
        if(t.id<0){
            string hint=branch==1&&ids.Count==0&&b.trees[0].id<0?"Сначала выберите первую панель.":
                "Выберите дерево, затем узел. Очки распределяются кнопками «+» и «−».";
            p.Children.Add(Gap(T(hint,14,Soft),20));return Box(p);
        }
        var tree=db.trees[t.id];
        var graph=new Grid{Height=240,Background=Paint("#11161F")};
        var links=new Canvas();graph.Children.Add(links);
        var grid=new Grid();
        for(int n=0;n<7;n++)grid.ColumnDefinitions.Add(new ColumnDefinition());
        for(int n=0;n<5;n++)grid.RowDefinitions.Add(new RowDefinition());
        graph.Children.Add(grid);
        links.SizeChanged+=(s,e)=>{
            links.Children.Clear();
            foreach(var n in tree.nodes.Where(x=>x.parent>=0)){
                var from=tree.nodes[n.parent];double dx=links.ActualWidth/7,dy=links.ActualHeight/5;
                links.Children.Add(new System.Windows.Shapes.Line{X1=(from.x+.5)*dx,Y1=(from.y+.5)*dy,X2=(n.x+.5)*dx,Y2=(n.y+.5)*dy,
                    StrokeThickness=2,Stroke=Paint(t.ranks[n.parent]==from.max?Gold:"#454E5E")});
            }
        };
        for(int j=0;j<t.ranks.Length;j++){
            int k=j;var n=tree.nodes[k];
            var button=B(t.ranks[k]+" / "+n.max,()=>{node=k;ShowMain();},k==node,t.ranks[k]>0);
            button.Width=49;button.Height=39;button.Padding=new Thickness(2);button.ToolTip=n.desc;
            Grid.SetRow(button,n.y);Grid.SetColumn(button,n.x);grid.Children.Add(button);
        }
        var selected=tree.nodes[node];
        Action<int> allocate=delta=>{
            if(!TalentPlan.TryAllocate(b,db,branch,node,delta)){
                Tell(delta<0?"Снимите очки с зависимых узлов.":remaining==0?"Лимит плана исчерпан.":
                    "Проверьте порог очков и заполните предыдущий узел.");return;
            }
            Commit();
        };
        var plus=B("＋",()=>allocate(1),true);plus.IsEnabled=evaluated.CanAdd&&t.ranks[node]<selected.max;
        var minus=B("−",()=>allocate(-1));minus.IsEnabled=t.ranks[node]>0;
        var description=Stack(T(selected.desc,15,Ink,true),Gap(T("Для открытия  ·  "+3*selected.x+" очк."+(selected.parent>=0?" и полный предыдущий узел":""),13,Soft),4));
        p.Children.Add(Gap(Split(description,Row(minus,Gap(T(t.ranks[node]+" / "+selected.max),0,10,0,10),plus)),14));
        p.Children.Add(Gap(graph,10));
        int majorCount=TalentPlan.MajorCount(t.id);
        var majors=new UniformGrid{Columns=majorCount};
        for(int j=0;j<majorCount;j++){
            int k=j,req=TalentPlan.MajorThreshold(t.id,k);
            var names=new[]{"Не выбран"}.Concat(TalentPlan.MajorOptions(db,t.id,k)).ToArray();
            var select=Combo(names,Math.Max(0,Array.IndexOf(names,t.major[k])));
            select.IsEnabled=t.Points()>=req;
            select.SelectionChanged+=(s,e)=>{t.major[k]=select.SelectedIndex==0?"":(string)select.SelectedItem;Save();};
            majors.Children.Add(Gap(Field("Основной талант · "+req+" очк.",select),15,8));
        }
        p.Children.Add(majors);return Box(p);
    }

}
}
