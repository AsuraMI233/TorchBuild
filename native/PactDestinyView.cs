using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

namespace TorchBuild {
partial class Planner {
    FrameworkElement PactDestinyEditor(PactSelection choice,PactSelection[] page,Action refreshNodes){
        var catalog=db.pactspirits.Destinies;
        var node=new ComboBox{Tag="destiny-node"};
        var search=Input("");search.Tag="destiny-search";
        var cards=new ComboBox{Tag="destiny-card"};
        AutomationProperties.SetName(node,"Узел Судьбы");
        AutomationProperties.SetName(search,"Поиск Судьбы по названию или ID");
        AutomationProperties.SetName(cards,"Карточка Судьбы");
        var issue=T("",12,Red);
        var details=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        DestinyCard[] matches=new DestinyCard[0];
        int[] points=new int[0];
        bool changing=false;
        Action rebuild=null, show=null;
        Action<bool> list=null;
        Action renderNodes=null;

        renderNodes=()=>{
            int current=node.SelectedIndex<0?1:points[node.SelectedIndex];
            var root=PactDestinies.Find(choice,PactDestinies.Root);
            points=Enumerable.Range(1,9).Concat(new[]{PactDestinies.Root})
                .Concat(Enumerable.Range(PactDestinies.FirstExtra,root==null?0:root.slots.Length)).ToArray();
            changing=true;
            node.ItemsSource=points.Select(point=>{
                var placed=PactDestinies.Find(choice,point);
                return "№"+point+" · "+(placed!=null?catalog.Find(placed.id).name:
                    PactDestinies.Unknown(choice,point)?"не подтверждён":"без Судьбы");
            }).ToArray();
            node.SelectedIndex=Math.Max(0,Array.IndexOf(points,current));
            changing=false;
            list(true);
        };
        list=selectInstalled=>{
            if(node.SelectedIndex<0)return;
            int point=points[node.SelectedIndex];
            var placed=PactDestinies.Find(choice,point);
            int previous=selectInstalled?(placed==null?0:placed.id):
                cards.SelectedIndex<0?0:matches[cards.SelectedIndex].id;
            matches=catalog.cards.Where(card=>PactDestinies.Fits(choice,point,card)&&
                (Match(card.name,search.Text)||card.id.ToString().Contains(search.Text.Trim())||
                    Match(card.slug,search.Text))).OrderBy(card=>card.name).ToArray();
            changing=true;
            cards.ItemsSource=matches.Select(card=>card.name+" · "+card.id).ToArray();
            cards.SelectedIndex=Array.FindIndex(matches,card=>card.id==previous);
            changing=false;
            show();
        };
        rebuild=()=>{refreshNodes();renderNodes();};
        show=()=>{
            if(node.SelectedIndex<0)return;
            issue.Text="";
            int point=points[node.SelectedIndex];
            var placed=PactDestinies.Find(choice,point);
            bool unknown=PactDestinies.Unknown(choice,point);
            var card=cards.SelectedIndex<0?null:matches[cards.SelectedIndex];
            var panel=Stack();
            if(point==PactDestinies.Root||point>=PactDestinies.FirstExtra)
                panel.Children.Add(T("Дополнительные слоты действуют при активном основном узле.",12,Soft));
            else if(!PactDestinies.Active(db.pactspirits.Find(choice.id),choice,point))
                panel.Children.Add(T("Узел пока вне расчёта.",12,Soft));
            if(unknown)panel.Children.Add(Gap(T("Замена не подтверждена. Исходный бонус этого узла пропущен.",12,Soft),5));
            if(placed!=null||unknown){
                var remove=Flat(placed==null?(point==PactDestinies.Root?"Подтвердить пустой слот":"Подтвердить исходный узел"):
                    "Снять Судьбу",()=>{PactDestinies.Set(choice,point,null);rebuild();});
                remove.Tag="destiny-remove";
                panel.Children.Add(Gap(remove,4));
            }
            if(card==null){details.Content=panel;return;}
            bool installed=placed!=null&&placed.id==card.id;
            var fields=new List<Func<bool>>();
            var rolls=new double?[card.ranges.Length];
            ComboBox layouts=null;
            if(card.kind==DestinyCard.Undetermined){
                int layout=installed?Array.FindIndex(PactDestinies.Layouts,row=>placed.slots.SequenceEqual(row)):-1;
                layouts=Combo(PactDestinies.Layouts.Select(slots=>"Средние: "+slots.Count(type=>type==PactDestinies.Middle)+
                    " · малые: "+slots.Count(type=>type==PactDestinies.Small)),layout);
                layouts.Tag="destiny-layout";
                AutomationProperties.SetName(layouts,"Структура дополнительных слотов Судьбы");
                panel.Children.Add(Gap(Field("Дополнительные слоты",layouts),6));
                if(installed)panel.Children.Add(T("Смена структуры снимает назначения дополнительных узлов.",12,Soft));
            }else{
                for(int i=0;i<rolls.Length;i++){
                    int index=i;
                    if(installed)rolls[i]=placed.rolls[i];
                    var range=card.ranges[i];
                    string label=(card.pool!=null&&i==0?Rules.Names[card.pool]:"Параметр "+(i+1))+
                        " · "+Format(range[0])+"–"+Format(range[1]);
                    var input=DamageField(rolls[i],"destiny-roll-"+i,v=>rolls[index]=v,fields,true,false);
                    AutomationProperties.SetName(input,label);
                    panel.Children.Add(Gap(Field(label,input),6));
                }
                if(card.kind==DestinyCard.Dual){
                    int copies=PactDestinies.ActiveCopies(db.pactspirits,page,card.id);
                    panel.Children.Add(T(copies>=2?"Пара активна на этой странице. Эффект показан справочно.":
                        "Для эффекта нужны две одинаковые активные Судьбы на этой странице.",12,Soft));
                }else if(card.pool==null)panel.Children.Add(T("Эффект показан справочно в карточке источника.",12,Soft));
            }
            var link=new Hyperlink(new Run("Карточка TLIDB"));
            link.Click+=(sender,args)=>{
                try{Process.Start(card.Source);}catch(System.ComponentModel.Win32Exception){Tell(card.Source);}
            };
            var source=T("",12,Soft);source.Inlines.Add(link);
            panel.Children.Add(Gap(source,5));
            var apply=B("Назначить Судьбу",()=>{
                if(!fields.All(read=>read())||rolls.Any(value=>!value.HasValue)||layouts!=null&&layouts.SelectedIndex<0){
                    issue.Text="Укажите подтверждённые параметры или структуру дополнительных слотов.";
                    return;
                }
                var values=rolls.Select(value=>value.Value).ToArray();
                if(!card.ValidRolls(values)){issue.Text="Проверьте диапазоны параметров.";return;}
                PactDestinies.Set(choice,point,new DestinyChoice{node=point,id=card.id,rolls=values,
                    slots=layouts==null?null:PactDestinies.Layouts[layouts.SelectedIndex].ToArray()});
                rebuild();
            });
            apply.Tag="destiny-apply";
            panel.Children.Add(Gap(apply,6));
            details.Content=panel;
        };
        node.SelectionChanged+=(sender,args)=>{if(!changing)list(true);};
        cards.SelectionChanged+=(sender,args)=>{if(!changing)show();};
        search.TextChanged+=(sender,args)=>list(false);
        renderNodes();
        return new Expander{Header="Судьбы · "+catalog.cards.Length,Tag="pact-destinies",Content=
            Stack(Gap(Field("Узел",node),6),Gap(Field("Поиск по названию или ID",search),6),
                Gap(Field("Карточка",cards),6),details,issue)};
    }
}
}
