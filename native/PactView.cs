using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TorchBuild {
partial class Planner {
    void EditPacts(){
        var catalog=db.pactspirits;
        var draft=b.pacts==null?new PactSelection[Pactspirits.SlotCount]:Storage.Clone(b.pacts);
        int slot=0;
        var search=Input("");search.Tag="pact-search";
        var category=Combo(new[]{"Все категории","Боевые","Трофейные"},1);category.Tag="pact-category";
        var rarity=Combo(new[]{"Любая редкость","Магические","Редкие","Легендарные"});rarity.Tag="pact-rarity";
        int[] rarities={0,2,3,100};
        var results=new ListBox{Height=260,Tag="pact-catalog"};
        var slots=new StackPanel();
        var detail=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var found=T("",12,Soft);
        PactDefinition[] visible=new PactDefinition[0];
        bool listing=false;
        Action fillSlots=null,fillDetail=null;

        Action<int?> fillList=selected=>{
            listing=true;
            try{
                visible=catalog.pets.Where(pet=>(category.SelectedIndex==0||pet.category==category.SelectedIndex)&&
                    (rarity.SelectedIndex==0||pet.rarity==rarities[rarity.SelectedIndex])&&
                    (Match(pet.name,search.Text)||pet.id.ToString().Contains(search.Text.Trim())))
                    .OrderBy(pet=>pet.name).ThenBy(pet=>pet.id).ToArray();
                results.ItemsSource=visible.Select(pet=>pet.name+" · "+pet.id).ToArray();
                results.SelectedIndex=Array.FindIndex(visible,pet=>pet.id==selected);
                found.Text="Найдено "+visible.Length+" из "+catalog.pets.Length;
            }finally{listing=false;}
            fillDetail();
        };
        fillSlots=()=>{
            slots.Children.Clear();
            for(int group=0;group<2;group++){
                slots.Children.Add(Sub(group==0?"Боевые слоты":"Трофейные слоты"));
                var row=new UniformGrid{Columns=3};
                for(int pos=group*3;pos<group*3+3;pos++){
                    int target=pos;
                    var choice=draft[pos];
                    var button=Tile(Stack(T("Слот "+(pos+1)+(choice==null?"":" · "+Pactspirits.RankLabel(choice)),12,Soft),
                        Gap(T(choice==null?"Пусто":catalog.Find(choice.id).name,13),4)),()=>{
                        slot=target;
                        if(category.SelectedIndex!=Pactspirits.Category(slot))category.SelectedIndex=Pactspirits.Category(slot);
                        fillSlots();
                        fillList(draft[slot]==null?(int?)null:draft[slot].id);
                    },slot==pos);
                    button.Tag="pact-slot-"+(pos+1);
                    row.Children.Add(Gap(button,0,6));
                }
                slots.Children.Add(row);
            }
        };
        fillDetail=()=>{
            var installed=draft[slot];
            var selected=results.SelectedIndex<0?null:visible[results.SelectedIndex];
            var pet=selected??(installed==null?null:catalog.Find(installed.id));
            if(pet==null){
                detail.Content=Box(T("Выберите питомца для слота "+(slot+1)+".",14,Soft),14);
                return;
            }
            bool equipped=installed!=null&&installed.id==pet.id;
            var shown=equipped?installed:new PactSelection{id=pet.id};
            bool duplicate=draft.Any(choice=>choice!=null&&choice.id==pet.id)&&!equipped;
            bool fits=pet.category==Pactspirits.Category(slot);
            var title=Stack(T(pet.name,20,Ink,true),Gap(T("#"+pet.id+" · "+
                (pet.category==Pactspirits.Combat?"Боевой":"Трофейный")+" · "+PactRarity(pet.rarity),13,Soft),4));
            var actions=new WrapPanel();
            if(!equipped){
                var equip=B("Установить в слот "+(slot+1),()=>{
                    if(!fits||draft.Any(choice=>choice!=null&&choice.id==pet.id))return;
                    draft[slot]=new PactSelection{id=pet.id};
                    fillSlots();fillDetail();
                },true);
                equip.Tag="pact-equip";equip.IsEnabled=fits&&!duplicate;
                actions.Children.Add(Gap(equip,0,8));
                if(!fits||duplicate)title.Children.Add(Gap(T(duplicate?"Питомец уже установлен в другом слоте.":
                    "Для этого питомца выберите слот его категории.",12,Soft),5));
            }
            if(installed!=null){
                var remove=Flat("Снять из слота "+(slot+1),()=>{
                    draft[slot]=null;
                    fillSlots();fillList(null);
                });
                remove.Tag="pact-remove";
                actions.Children.Add(remove);
            }
            title.Children.Add(Gap(actions,8));
            string tags=b.skills[0]==null?"":db.active.First(skill=>skill.name==b.skills[0].name).tags;
            var nodes=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
            Action refreshNodes=null;
            refreshNodes=()=>nodes.Content=PactNodes(pet,shown,equipped,tags,refreshNodes);
            if(equipped){
                var rank=Combo(Enumerable.Range(1,6).Select(i=>"C"+i),installed.rankUnknown?-1:installed.rank-1);
                rank.Tag="pact-rank";rank.Width=100;rank.HorizontalAlignment=HorizontalAlignment.Left;
                rank.SelectionChanged+=(sender,args)=>{
                    if(rank.SelectedIndex<0)return;
                    installed.rank=rank.SelectedIndex+1;
                    installed.rankUnknown=false;
                    fillSlots();refreshNodes();
                };
                title.Children.Add(Gap(Field("Ранг",rank),8));
            }else title.Children.Add(Gap(T("Предпросмотр C1",12,Soft),6));
            refreshNodes();
            title.Children.Add(nodes);
            if(equipped&&pet.category==Pactspirits.Combat)
                title.Children.Add(Gap(PactDestinyEditor(installed,draft,refreshNodes),12));
            detail.Content=Box(title,14);
        };
        category.SelectionChanged+=(sender,args)=>fillList(null);
        rarity.SelectionChanged+=(sender,args)=>fillList(null);
        search.TextChanged+=(sender,args)=>fillList(null);
        results.SelectionChanged+=(sender,args)=>{if(!listing)fillDetail();};
        var save=B("Сохранить питомцев",()=>{
            if(!Pactspirits.Valid(draft,catalog))return;
            b.pacts=draft.Any(choice=>choice!=null)?draft:null;
            Commit();
        },true);
        save.Tag="pact-save";
        fillSlots();fillList(draft[0]==null?(int?)null:draft[0].id);
        var picker=Stack(T("Каталог",17,Ink,true),Gap(Field("Имя или ID",search),8),
            Gap(Col(new double[]{1,1},Gap(category,0,6),rarity),8),Gap(found,6),Gap(results,6));
        var source=T("Каталог TLI Companion · "+catalog.patch+" rev "+catalog.revision+" · "+catalog.license,12,Soft);
        source.ToolTip=catalog.namesNotice;
        Page(Stack(Split(T("Питомцы",24,Ink,true),Row(Gap(save,0,6),Flat("Отмена",ShowMain))),
            Gap(source,6),Gap(slots,8),Gap(Col(new double[]{1,1.55},Gap(Box(picker,14),0,12),detail),14)));
    }

    FrameworkElement PactNodes(PactDefinition pet,PactSelection choice,bool equipped,string tags,Action refresh){
        var panel=new StackPanel();
        int active=equipped?Pactspirits.ActivePoints(pet,choice):0;
        if(pet.category==Pactspirits.Combat){
            panel.Children.Add(Sub(choice.allocationUnknown?"Боевые узлы · очки неизвестны":
                "Боевые узлы · "+active+" / "+Pactspirits.CombatPoints));
            if(equipped&&choice.allocationUnknown){
                var confirm=Flat("Подтвердить 0 очков",()=>{choice.allocationUnknown=false;refresh();});
                confirm.Tag="pact-confirm-zero";
                panel.Children.Add(Gap(confirm,0,0,5));
            }
            var nodes=new UniformGrid{Columns=5};
            for(int index=0;index<Pactspirits.CombatPoints;index++){
                int order=index;
                int point=pet.order[index];
                string state=choice.allocationUnknown?index==0?"Назначить":"Неизвестен":
                    index<active?"Вложен":index==active?"Открыт":"Закрыт";
                var tile=B(T("№"+point+"\n"+state,12,index<active?Green:Ink),()=>{
                    choice.allocated=order<choice.allocated?order:order+1;
                    choice.allocationUnknown=false;
                    refresh();
                },false,index<active);
                tile.Tag="pact-node-"+point;
                tile.IsEnabled=equipped&&index<=active;
                if(index<active)tile.ToolTip="Снять очки с этого узла и следующих по цепочке";
                nodes.Children.Add(Gap(tile,0,4,4));
            }
            panel.Children.Add(nodes);
        }else panel.Children.Add(Sub(equipped?"Трофейные узлы · 10 активны":"Трофейные узлы · активируются при установке"));
        if(choice.rankUnknown||choice.allocationUnknown){
            panel.Children.Add(Gap(T(choice.rankUnknown?"Ранг неизвестен. Выберите C1–C6, чтобы увидеть эффекты.":
                "Подтвердите ноль или распределите очки по цепочке, чтобы учесть боевые эффекты.",12,Soft),6));
            return panel;
        }
        var known=Stack(Sub("Подтверждённые эффекты"));
        var other=Stack(Sub("Неподдержанные и справочные"));
        for(int i=0;i<pet.order.Length;i++){
            int point=pet.order[i];
            if(PactDestinies.Find(choice,point)!=null||PactDestinies.Unknown(choice,point))continue;
            string state=i<active?"активен":i>=Pactspirits.CombatPoints?"судьба":"не активен";
            foreach(var effect in pet.Node(choice.rank,point)){
                string prefix="№"+point+" · "+state+" · ";
                if(effect.kind==null||i>=Pactspirits.CombatPoints){
                    var reference=T(prefix+effect.Name+PactParameters(effect),12,Soft);
                    reference.ToolTip=effect.reason??"Эффект вне расчёта питомца";
                    other.Children.Add(reference);
                    continue;
                }
                string source=effect.kind=="lootCopy"?"XD · SS14":
                    effect.source.Contains("tlidb.com")?"TLIDB":"TLI Companion";
                string context=!effect.AppliesToSkill(tags)?" · вне тегов основного навыка":
                    pet.category==Pactspirits.Loot?" · добыча":"";
                var line=T(prefix+effect.Name+" +"+Format(effect.Value)+"%"+context+" · "+source,12,Ink);
                line.ToolTip=effect.source;
                line.Tag="pact-effect-"+effect.stat;
                known.Children.Add(line);
                if(effect.kind=="playerAndMinionMore")
                    other.Children.Add(T(prefix+"Дополнительный урон приспешников +"+Format(effect.values[1])+"% · справочно",12,Soft));
            }
        }
        if(known.Children.Count==1)known.Children.Add(T("Нет подтверждённых эффектов для этого ранга.",12,Soft));
        if(other.Children.Count==1)other.Children.Add(T("Нет.",12,Soft));
        panel.Children.Add(known);panel.Children.Add(other);
        return panel;
    }

    static string PactRarity(int rarity){
        return rarity==100?"Легендарный":rarity==3?"Редкий":"Магический";
    }
    static string PactParameters(PactEffect effect){
        return effect.values.Length==0?"": " · параметры "+string.Join(", ",effect.values.Select(Format));
    }
}
}
