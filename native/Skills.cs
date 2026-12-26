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

    BitmapSource Ability(string name,bool passive){
        return Portraits.Value.Get((passive?"passive":"active")+name);
    }
    public sealed class SupportArt : System.Windows.Data.IValueConverter {
        public object Convert(object value,Type type,object parameter,CultureInfo culture){
            string key="support"+value;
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
    FrameworkElement Skills(bool full){
        var p=Stack(Split(T("Навыки",18,Ink,true),full?null:Flat("Все  ↗",()=>{tab=2;ShowMain();})));
        var slots=full?new[]{5,6,7,8,0,1,2,3,4}:Enumerable.Range(0,9);
        foreach(int i in slots){
            var skill=b.skills[i];
            if(i==0||i==1||i==5)p.Children.Add(Sub(i==0?"Основной навык":i==1?"Активные навыки":"Пассивные навыки"));
            if(i==5&&!full){
                var row=new UniformGrid{Columns=4};
                for(int n=5;n<9;n++){
                    int slot=n;var passive=b.skills[slot];
                    var small=B(passive==null?(object)T("+",20,Soft):Pic(Ability(passive.name,true),42),()=>EditSkill(slot));
                    small.Height=58;small.Padding=new Thickness(3);
                    small.ToolTip=passive==null?"Добавить навык":passive.name;
                    row.Children.Add(Gap(small,0,6));
                }
                p.Children.Add(row);break;
            }
            UIElement img=skill==null?(UIElement)T("+",20,Soft):Pic(Ability(skill.name,i>=5),42);
            var info=skill==null?T(i==0?"Выбрать навык":"Добавить навык",14,i==0?Gold:Soft):
                (FrameworkElement)Stack(T(skill.name,14,i==0?Gold:Ink,true),T(full?string.Join("  ·  ",skill.links.Where(l=>l!=null).Select(l=>db.mechanics.Find(l.id).name+" "+(l.level.HasValue?l.level.ToString():"?"))):"Поддержка  "+skill.links.Count(l=>l!=null)+" / 5",12,Soft));
            var btn=Tile(Col(new double[]{0,1,0},img,Gap(info,0,4,0,11),skill==null?null:T("Ур. "+skill.level,12,Soft)),()=>EditSkill(i),i==0);
            btn.MinHeight=59;
            p.Children.Add(Gap(btn,0,0,6));
        }
        return Box(p,15);
    }
    void EditSkill(int pos){
        var w=Popup(pos==0?"Основной навык":pos<5?"Активный навык":"Пассивный навык",945,720);
        var source=pos<5?db.active:db.passive;
        var old=b.skills[pos];Skill draft=null;
        var search=Input("");
        var list=new ListBox();
        var side=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var support=new[]{ "Без поддержки" }.Concat(db.support.Select(a=>a.name).OrderBy(n=>n)).ToArray();
        TextBox factor=null;
        Action paint=null;paint=()=>{
            if(draft==null){side.Content=T("Выберите навык слева.",15,Soft);return;}
            var def=source.First(s=>s.name==draft.name);
            var p=Stack(Col(new double[]{0,1},Pic(Ability(def.name,pos>=5),61),Gap(Stack(T(def.name,18,Gold,true),T(def.tags,13,Soft)),0,0,0,13)));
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
                    draft.links[k]=c.SelectedIndex<=0?null:new SupportLink{id=db.mechanics.Find((string)c.SelectedItem).id,level=1};paint();
                };
                lvSupport.SelectionChanged+=(sender,e)=>{if(draft.links[k]!=null)draft.links[k].level=lvSupport.SelectedIndex==0?(int?)null:lvSupport.SelectedIndex;};
                p.Children.Add(Gap(Col(new double[]{1,-100},Gap(c,0,8),lvSupport),0,0,7));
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
            draft=old!=null&&old.name==x.name?Storage.Clone(old):new Skill{name=x.name};paint();
        };
        search.TextChanged+=(s,e)=>fill();fill();paint();
        var body=Col(new double[]{1,1.4},Gap(Box(Frame(Gap(Field("Поиск по названию и метке",search),0,0,10),list),14),0,14),Box(Scroll(side)));
        w.Content=Gap(Frame(null,body,Foot(w,()=>{
            double v;
            if(draft==null){Tell("Выберите навык.",w);return;}
            if(!double.TryParse(factor.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out v)||v<0||!Rules.Real(v)){Tell("Проверьте коэффициент урона.",w);return;}
            if(draft.links.Where(l=>l!=null).Select(l=>l.id).Distinct().Count()!=draft.links.Count(l=>l!=null)){Tell("Повторяющиеся поддержки нужно убрать.",w);return;}
            draft.factor=v;b.skills[pos]=draft;w.Close();Commit();
        },"Сохранить",old==null?null:B("Снять",()=>{b.skills[pos]=null;w.Close();Commit();}))),20,20,20,20);
        w.ShowDialog();
    }
    FrameworkElement Talents(){
        var t=b.trees[branch];
        var bar=new UniformGrid{Columns=3};
        for(int j=0;j<3;j++){
            int k=j;var a=b.trees[k];
            string text=a.id<0?"Ветка "+(k+1):db.trees[a.id].name+" · "+a.Points();
            bar.Children.Add(Gap(B(T(text,14,k==branch?Gold:Ink,true),()=>{branch=k;node=0;ShowMain();},false,branch==k),0,7));
        }
        var p=Stack(Split(T("Таланты",19,Ink,true),T(b.trees.Sum(a=>a.Points())+" очк.",14,Gold)),Gap(bar,14));
        var ids=Enumerable.Range(branch==0?0:6,branch==0?6:24).Where(i=>i==t.id||!b.trees.Any(a=>a.id==i)).ToList();
        var options=Combo(new[]{"Выберите дерево"}.Concat(ids.Select(i=>db.trees[i].name)),ids.IndexOf(t.id)+1);
        options.SelectionChanged+=(s,e)=>{
            if(t.Points()>0&&!Confirm("Сбросить выбранные таланты этой ветки?")){ShowMain();return;}
            int id=options.SelectedIndex==0?-1:ids[options.SelectedIndex-1];
            b.trees[branch]=new Tree{id=id,ranks=id<0?new int[0]:new int[db.trees[id].nodes.Length]};node=0;Commit();
        };
        p.Children.Add(Gap(Split(options,Flat("Сбросить",()=>{
            if(t.id<0||!Confirm("Снять все очки этой ветки?"))return;
            b.trees[branch]=new Tree{id=t.id,ranks=new int[t.ranks.Length]};node=0;Commit();
        })),13));
        if(t.id<0){p.Children.Add(Gap(T("Выберите дерево, затем узел. Очки распределяются кнопками «+» и «−».",14,Soft),28));return Box(p);}
        var tree=db.trees[t.id];
        var graph=new Grid{Height=295,Background=Paint("#11161F")};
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
        p.Children.Add(Gap(graph,14));
        var selected=tree.nodes[node];
        Action<int> allocate=delta=>{
            t.ranks[node]+=delta;
            if(!t.Valid(db)){t.ranks[node]-=delta;Tell(delta<0?"Снимите очки с зависимых узлов.":"Проверьте порог очков и заполните предыдущий узел.");return;}
            if(t.Points()<24)t.major[branch==0?1:0]="";
            if(t.Points()<12)t.major[0]="";
            Commit();
        };
        var plus=B("＋",()=>allocate(1),true);plus.IsEnabled=t.ranks[node]<selected.max;
        var minus=B("−",()=>allocate(-1));minus.IsEnabled=t.ranks[node]>0;
        var description=Stack(T(selected.desc,15,Ink,true),Gap(T("Для открытия  ·  "+3*selected.x+" очк."+(selected.parent>=0?" и полный предыдущий узел":""),13,Soft),4));
        p.Children.Add(Gap(Split(description,Row(minus,Gap(T(t.ranks[node]+" / "+selected.max),0,10,0,10),plus)),14));
        var majors=new UniformGrid{Columns=branch==0?2:1};
        for(int j=0;j<(branch==0?2:1);j++){
            int k=j,req=branch==0&&k==0?12:24;
            var names=new[]{"Не выбран"}.Concat(tree.major.Skip(3*k).Take(branch==0?3:4)).ToArray();
            var select=Combo(names,Math.Max(0,Array.IndexOf(names,t.major[k])));
            select.IsEnabled=t.Points()>=req;
            select.SelectionChanged+=(s,e)=>{t.major[k]=select.SelectedIndex==0?"":(string)select.SelectedItem;Save();};
            majors.Children.Add(Gap(Field("Основной талант · "+req+" очк.",select),15,8));
        }
        p.Children.Add(majors);return Box(p);
    }

}
}
