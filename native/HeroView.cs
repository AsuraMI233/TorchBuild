using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
partial class Planner {
    int heroSlot;
    static readonly Lazy<EquipmentIcons> TraitIcons=new Lazy<EquipmentIcons>(()=>new EquipmentIcons("traits.zip"));
    static Border TraitPic(string id,int size,string color=Line){
        var icon=new Image{Source=TraitIcons.Value.Get(id),Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.HighQuality);
        return new Border{Child=icon,BorderBrush=Paint(color),Background=Paint(Bg),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(7),Padding=new Thickness(2),Height=size,Width=size,VerticalAlignment=VerticalAlignment.Center};
    }
    static string BonusText(Stats stats){
        return string.Join("\n",stats.Where(p=>p.Value!=0).Select(p=>
            (p.Key=="moreHp"?"Жизнь, доп. %":Rules.Names[p.Key])+"   "+(p.Value>0?"+":"")+Format(p.Value)));
    }
    string MainTags(){
        return b.skills[0]==null?"":db.active.First(x=>x.name==b.skills[0].name).tags;
    }
    FrameworkElement HeroView(){
        var data=db.traits;
        var path=b.PathFor(db);
        var plan=b.progress;
        var special=plan.Special(data);
        int slot=heroSlot;
        var h=b.Hero(db);
        var info=Col(new double[]{0,1},Pic(Avatar(b.hero,b.trait),54,Gold),
            Gap(Stack(T(h[0]+"  ·  Ур. "+b.level,17,Ink,true),T(h[b.trait+2],14,Gold)),0,0,0,11));
        var left=Stack(Tile(info,()=>ChooseHero(true)),Sub("Развитие героя"));
        for(int i=0;i<4;i++){
            int pos=i;
            var choices=plan.At(path,pos).ToArray();
            var m=plan.memories[pos];
            bool open=b.level>=HeroPlan.Levels[pos];
            bool active=choices.Any(n=>plan.Active(path,n));
            string state=!open?"Закрыто":active?"Активно":choices.Length>0?"В плане":"Нет выбора";
            string text=pos==0?"База":"Ур. "+HeroPlan.Levels[pos];
            string id=choices.Length>0?choices[0].id:"m"+pos;
            var content=Stack(Split(T(text,13,Soft,true),T(state,12,active?Green:Soft)),
                Gap(T(choices.Length==0?data.types[pos-1]:string.Join("  /  ",choices.Select(n=>n.name)),14,pos==slot?Gold:Ink,true),4),
                Gap(T(m!=null?data.types[m.type-1]+"  ·  Ранг "+plan.EffectiveRank(path,data,pos):
                    pos==0?(special==null?"Особый слот закрыт":"Особый слот открыт"):open?"Нет памяти":"Нужен уровень "+HeroPlan.Levels[pos],12,Soft),3));
            var btn=Tile(Col(new double[]{0,1},TraitPic(id,42,pos==slot?Gold:Line),Gap(content,0,0,0,10)),
                ()=>{heroSlot=pos;ShowMain();},pos==slot);
            btn.Tag="slot"+pos;
            left.Children.Add(Gap(btn,0,0,8));
        }
        left.Children.Add(Flat("Изменить героя и уровень",()=>ChooseHero(true)));
        var bonuses=BonusText(plan.Bonuses(b,db,MainTags()));
        var summary=Stack(Sub("Учтено в характеристиках"),T(bonuses==""?"Пока нет числовых бонусов":bonuses,14,bonuses==""?Soft:Green,true),
            Gap(T("Условные эффекты, прислужники и особые механики не входят в оценку DPS. Бонусы атак и заклинаний зависят от основного навыка.",12,Soft)));
        var middle=Stack();
        int req=HeroPlan.Levels[slot];
        int type=slot==0?(special==null?0:special.opens):slot;
        int actual=plan.EffectiveRank(path,data,slot);
        var memory=plan.memories[slot];
        if(type==0){
            middle.Children.Add(Box(Stack(T("Особый слот базовой черты",16,Gold,true),
                Gap(T("Откройте воспоминание в одном из трёх обычных слотов и добавьте аффикс возвращения, который даёт особый слот.",13,Soft),6)),14));
        }else{
            bool unlocked=b.level>=req;
            var action=B(memory==null?"Установить":"Настроить",()=>EditMemory(slot),true);
            action.IsEnabled=unlocked;action.VerticalAlignment=VerticalAlignment.Center;action.Padding=new Thickness(9,9,9,9);
            var status=memory!=null?HeroMemory.Grades[memory.grade]+"  ·  Ранг черты "+actual:
                !unlocked?"Откроется на уровне "+req:"Для активации черты";
            var card=Stack(Col(new double[]{0,1,0},TraitPic("m"+type,48),
                Gap(Stack(T(data.types[type-1],16,Gold,true),T(status,13,Soft)),0,8,0,10),action));
            if(slot==0)card.Children.Add(Gap(T("Предел качества — "+HeroMemory.Grades[special.cap]+". База и случайные свойства −"+Format(100-plan.Scale()*100)+"%.",13,Soft)));
            if(memory!=null){
                foreach(var c in memory.rolls.Where(x=>x!=null)){
                    var mod=data.byId[c.id];
                    card.Children.Add(Gap(T(mod.kind==3?"Особый слот  ·  "+data.types[mod.opens-1]:c.Apply(mod.desc),13,mod.kind==0?Ink:Soft),4));
                }
            }
            middle.Children.Add(Box(card,14));
        }
        var preview=Combo(Enumerable.Range(1,path.nodes.First(n=>n.req==req).rank.Length).Select(i=>"Ранг "+i),actual-1);
        preview.Width=114;
        var notice=T("",13,Soft);
        var cards=Stack();
        Action redraw=()=>{
            int rank=preview.SelectedIndex+1;
            if(rank<1)return;
            cards.Children.Clear();
            notice.Text=rank!=actual?"Предпросмотр. Установленный ранг не меняется.":slot==0?"Базовая черта действует с 1-го уровня.":
                b.level<req?"Для выбора нужен уровень "+req+".":memory==null?"Выбор сохранится в плане. Для активации установите воспоминание.":
                path.Limit==2?"Выберите по одной черте каждой группы.":
                plan.At(path,slot).Any(n=>plan.Active(path,n))?"Ранг активной черты задаёт воспоминание.":
                "Выберите черту, чтобы применить её эффект.";
            int group=-1;
            foreach(var n in path.nodes.Where(x=>x.req==req)){
                if(slot>0&&path.Limit==2&&group!=path.Group(n)){
                    group=path.Group(n);cards.Children.Add(Sub(group==0?"Задумчивость":"Фантазия"));
                }
                bool chosen=slot==0||plan.selected.Contains(n.id);
                bool allowed=plan.ParentChosen(path,n);
                bool active=plan.Active(path,n);
                string mark=slot==0?"Базовая":chosen?(active?"✓ Активна":"✓ В плане"):"Выбрать";
                var name=Col(new double[]{0,1,0},TraitPic(n.id,42,chosen?Gold:Line),Gap(T(n.name,16,chosen?Gold:Ink,true),0,8,0,10),
                    T(allowed&&b.level>=req?mark:"Закрыто",12,active?Green:Soft,true));
                var lines=Stack(name);
                if(n.parent!=null&&n.parent!=path.nodes[0].id){
                    var parent=path.Find(n.parent);
                    lines.Children.Add(Gap(T("Требуется «"+parent.name+"»"+(allowed&&!plan.Active(path,parent)?" и её воспоминание":""),13,plan.Active(path,parent)?Green:Gold)));
                }
                string body=n.rank[rank-1];
                if(slot==0&&(special==null||special.cap!=4||memory==null||actual<5))
                    body=body.Replace("Искусственная Луна:","Только с «Искусственной Луной» при ранге 5:");
                lines.Children.Add(Gap(T(body,14,Ink),8));
                if(active)lines.Children.Add(Gap(T(HeroPlan.HasNumericEffect(n.id)?"Часть численных эффектов включена в расчёт":"Черта активна, эффект не включён в расчёт",12,Gold)));
                if(chosen&&slot!=0)lines.Children.Add(Gap(T("Нажмите ещё раз, чтобы сбросить выбор",12,Soft)));
                if(slot==0||!allowed||b.level<req)cards.Children.Add(Gap(Box(lines,13,"#151B25"),9));
                else{
                    var button=Tile(lines,()=>{plan.Toggle(b,db,n);Commit();},chosen);
                    button.Tag=n.id;
                    cards.Children.Add(Gap(button,9));
                }
            }
        };
        preview.SelectionChanged+=(s,e)=>redraw();redraw();
        middle.Children.Add(Gap(Split(T(slot==0?"Базовая черта":"Черты  ·  Ур. "+req,18,Ink,true),preview),16));
        middle.Children.Add(Gap(notice,7));middle.Children.Add(cards);
        middle.Children.Add(Gap(Box(summary,13),12));
        return Col(new double[]{1.04,1.9,1.04},Gap(Scroll(left),0,14),Gap(Scroll(middle),0,14),Scroll(StatsView()));
    }
}
}
