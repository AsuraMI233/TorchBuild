using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static readonly string[] PropertySlots={"Базовый параметр","Присущий аффикс I","Присущий аффикс II",
        "Случайный аффикс I","Случайный аффикс II","Возвращение  ·  Особый слот"};
    static string ModTitle(MemoryMod m,HeroData data){
        if(m.kind==0)return m.desc;
        if(m.kind==3)return (m.cap==4?"Искусственная Луна":"До качества «"+HeroMemory.Grades[m.cap]+"»")+"  ·  "+data.types[m.opens-1];
        return "Т"+m.tier+"   "+m.desc;
    }
    void EditMemory(int slot){
        var data=db.traits;
        var path=b.PathFor(db);
        var original=b.progress.memories[slot];
        var special=b.progress.Special(data);
        if(b.level<HeroPlan.Levels[slot]||slot==0&&special==null)return;
        int type=slot==0?special.opens:slot;
        int cap=slot==0?special.cap:4;
        bool canRevive=slot>0&&(special==null||original!=null&&original.rolls[5]!=null);
        var draft=original==null?new HeroMemory{type=type,grade=Math.Min(3,cap)}:Storage.Clone(original);
        int target=0;
        var fields=new List<TextBox>();
        var status=T("",13,Gold,true);
        var effect=T("",14,Green,true);
        var properties=Stack();
        var selector=Stack();
        var entries=new ListBox();
        var listTitle=T("",16,Ink,true);
        var search=Input("");
        var empty=T("",13,Soft);
        var actual=T("",14,Gold,true);
        var rank=Combo(Enumerable.Range(1,HeroPlan.MaxRank(path,slot)).Select(i=>i.ToString()),draft.rank-1);
        var ilvl=Combo(Enumerable.Range(1,100).Select(i=>i.ToString()),draft.ilvl-1);
        var quality=Combo(HeroMemory.Grades.Take(cap+1),draft.grade);
        var message=T("",13,Soft);
        var accept=B(original==null?"Установить":"Сохранить",null,true);
        Action validate=()=>{
            int final=draft.Rank(data);
            actual.Text="Итоговый ранг  "+final;
            status.Text="";
            effect.Text="";
            if(draft.rolls[0]==null)status.Text="Выберите базовый параметр.";
            else if(fields.Any(x=>x.Tag!=null))status.Text="Проверьте выделенные значения.";
            else if(final>HeroPlan.MaxRank(path,slot))status.Text="С учётом аффиксов ранг выше 5. Уменьшите ранг памяти.";
            else if(!draft.Valid(data,HeroPlan.MaxRank(path,slot)))status.Text="Проверьте уровень предмета и свойства.";
            accept.IsEnabled=status.Text=="";
            if(!accept.IsEnabled)return;
            var preview=Storage.Clone(b.progress);
            preview.memories[slot]=draft;
            preview.Trim(b,db);
            actual.Text="Итоговый ранг  "+preview.EffectiveRank(path,data,slot);
            if(b.progress.memories[0]!=null&&preview.memories[0]==null)
                status.Text="При сохранении будет снята память из особого слота.";
            var bonuses=BonusText(preview.Bonuses(b,db,MainTags()));
            effect.Text=bonuses==""?"Нет числовых бонусов":bonuses;
        };
        Action render=null,filter=null;
        Action<int> select=pos=>{
            target=pos;search.Text="";render();
        };
        Action<int,MemoryMod> put=(pos,mod)=>{
            draft.rolls[pos]=mod==null?null:Choice.Make(mod.id,mod.desc);
            render();
        };
        filter=()=>{
            entries.Items.Clear();
            listTitle.Text=PropertySlots[target];
            var available=data.mods.Where(m=>draft.Fits(target,m,data));
            if(target==0)available=available.Where(m=>m.tier==1);
            foreach(var mod in available.Where(m=>Match(ModTitle(m,data),search.Text))){
                var chosen=draft.rolls[target];
                bool current=chosen!=null&&(chosen.id==mod.id||target==0&&data.byId[chosen.id].Family==mod.Family);
                var item=new ListBoxItem{Tag=mod,Content=T(ModTitle(mod,data),14,current?Gold:Ink,current)};
                item.ToolTip=mod.kind==3?mod.desc:mod.kind==0?"Точное значение настраивается после выбора":"Уровень предмета от "+mod.ilvl;
                entries.Items.Add(item);
            }
            empty.Text=entries.Items.Count==0?"Совпадений нет. Измените запрос или уровень предмета.":"Вариантов  ·  "+entries.Items.Count;
            if(entries.Items.Count>0)entries.ScrollIntoView(entries.Items[0]);
        };
        entries.SelectionChanged+=(s,e)=>{
            var item=entries.SelectedItem as ListBoxItem;
            if(item==null)return;
            var mod=(MemoryMod)item.Tag;
            if(target==0&&draft.rolls[0]!=null){
                int tier=data.byId[draft.rolls[0].id].tier;
                mod=data.mods.First(m=>m.Family==mod.Family&&m.tier==tier);
            }
            if(draft.rolls[target]==null||draft.rolls[target].id!=mod.id)put(target,mod);
        };
        search.TextChanged+=(s,e)=>filter();
        render=()=>{
            properties.Children.Clear();fields.Clear();
            for(int j=0;j<(canRevive?6:5);j++){
                int pos=j;
                var c=draft.rolls[pos];
                var mod=c==null?null:data.byId[c.id];
                var button=Tile(Split(T(PropertySlots[pos],14,target==pos?Gold:Ink,true),
                    T(c==null?"＋":mod.kind==1||mod.kind==2?"Т"+mod.tier:"›",14,Gold,true)),()=>select(pos),target==pos);
                button.Padding=new Thickness(10,8,10,8);
                button.Tag="prop"+pos;
                var clear=c!=null&&pos>0?Gap(B("×",()=>put(pos,null)),0,0,0,5):null;
                if(clear!=null)clear.ToolTip="Убрать свойство";
                properties.Children.Add(Gap(Split(button,clear),0,0,5));
                if(c!=null){
                    if(pos==0){
                        var options=data.mods.Where(m=>m.Family==mod.Family).OrderBy(m=>m.tier).ToArray();
                        var value=Combo(options.Select(m=>m.desc),mod.tier-1);
                        value.SelectionChanged+=(s,e)=>{if(value.SelectedIndex>=0)put(0,options[value.SelectedIndex]);};
                        properties.Children.Add(Gap(value,0,0,9));
                    }else{
                        var detail=RollCard(mod.desc,c,validate,fields,mod);
                        properties.Children.Add(Gap(detail,0,0,9));
                    }
                }
            }
            if(!canRevive)properties.Children.Add(Gap(T(slot==0?"Особый слот не открывает другие слоты.":
                "Аффикс возвращения уже установлен в другом слоте.",13,Soft)));
            message.Text=target==0?"Указаны максимумы. После выбора задайте точное значение в средней колонке.":
                target==5?"Можно открыть один особый слот. Предел качества и снижение бонусов указаны в описании.":
                "Доступны свойства выбранного типа и уровня предмета. Повторять свойство в той же группе нельзя.";
            filter();validate();
        };
        ilvl.SelectionChanged+=(s,e)=>{if(ilvl.SelectedIndex>=0){draft.ilvl=ilvl.SelectedIndex+1;filter();validate();}};
        rank.SelectionChanged+=(s,e)=>{if(rank.SelectedIndex>=0){draft.rank=rank.SelectedIndex+1;validate();}};
        quality.SelectionChanged+=(s,e)=>{if(quality.SelectedIndex>=0){draft.grade=quality.SelectedIndex;validate();}};
        Action<HeroMemory> save=value=>{
            var next=Storage.Clone(b.progress);
            next.memories[slot]=value;
            next.Trim(b,db);
            if(!next.Valid(b,db)){status.Text="Несовместимый набор свойств.";return;}
            b.progress=next;Commit();
        };
        accept.Click+=(s,e)=>{validate();if(accept.IsEnabled)save(draft);};
        var remove=original==null?null:B("Снять",()=>save(null));
        if(remove!=null&&slot!=0&&original.rolls[5]!=null&&b.progress.memories[0]!=null)
            remove.Content="Снять обе памяти";
        var title=Split(Row(Flat("←  К чертам",ShowMain),Gap(T(data.types[type-1],21,Gold,true),0,0,0,12)),
            T(slot==0?"Особый слот":"Слот "+slot+"   ·   Ур. "+HeroPlan.Levels[slot],15,Soft,true));
        var settings=Stack(Col(new double[]{0,1},TraitPic("m"+type,60,Gold),Gap(Stack(T(b.Hero(db)[0],18,Ink,true),T(b.Hero(db)[2+b.trait],13,Soft)),0,0,0,12)),
            Gap(Field("Качество",quality),16),
            Gap(Col(new double[]{1,1},Gap(Field("Ур. вещи",ilvl),0,8),Field("Ранг черты",rank)),12),Gap(actual),
            Gap(T("Укажите ранг до бонуса +2. Усиление и доступность свойств по качеству сверяйте в игре.",12,Soft)),
            slot==0?Gap(T("База и случайные свойства −"+Format(100-b.progress.Scale()*100)+"%.",13,Gold)):null,
            Sub("Итог всех слотов"),effect,Gap(T("Здесь показаны только учтённые бонусы. Некоторые свойства действуют лишь с подходящим навыком.",12,Soft)));
        selector.Children.Add(listTitle);
        selector.Children.Add(Gap(Field("Поиск по свойствам",search)));
        selector.Children.Add(Gap(message));
        selector.Children.Add(Gap(empty,10,0,7));
        var body=Col(new double[]{1.02,1.52,1.4},Gap(Box(Scroll(settings),14),0,12),
            Gap(Box(Scroll(properties),12),0,12),Box(Frame(selector,entries),14));
        var footer=Col(new double[]{0,1,0},remove,Gap(status,0,10,0,12),Row(B("Отмена",ShowMain),Gap(accept,0,0,0,10)));
        render();
        Content=Frame(Header(),new Border{Padding=new Thickness(22,14,22,17),MaxWidth=1490,
            Child=Frame(Gap(title,0,0,12),body,Gap(footer,13))});
    }
}
}
