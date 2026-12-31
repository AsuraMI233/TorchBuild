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

    bool Allowed(Item x,int pos){
        return x.Fits(pos)&&!x.id.StartsWith("@");
    }
    void EditGear(int pos){
        var orig=b.gear[pos];
        var notices=T("",13,Red,true);
        var mainPanel=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var toolbar=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var editors=new Dictionary<string,Gear>();
        var changeSlot=Combo(Rules.Slots,pos);
        changeSlot.Width=194;
        changeSlot.SelectionChanged+=(sender,args)=>{if(changeSlot.SelectedIndex>=0)EditGear(changeSlot.SelectedIndex);};
        var breadcrumb=Row(Flat("←  К билду",ShowMain),Gap(T("Снаряжение",20,Ink,true),0,18,0,9),changeSlot);
        var coverage=b.gearCoverage==null?null:b.gearCoverage[pos];
        var spike=pos==4?b.skills.Take(5).FirstOrDefault(skill=>DamageSkills.Id(db,skill)==DamageSkills.FrostSpike):null;
        var weaponNotice=spike==null?null:T(DamageCalculator.SpikeWeaponRequirement,13,Soft);
        var heading=Gap(Stack(Split(breadcrumb,Row(T(b.Hero(db)[0]+"   ·   Ур. "+b.level,14,Soft),Gap(Pic(Avatar(b.hero,b.trait),40),0,0,0,12))),
            weaponNotice==null?null:Gap(weaponNotice,7),
            coverage==null?null:Gap(T("Пропуски импорта · "+coverage.Length+
                ". При установке выбранного предмета его характеристики считаются подтверждёнными.",12,Gold),7)),0,0,14);
        if(coverage!=null)heading.ToolTip=string.Join("\n",coverage.Select(issue=>GearCoverage.Describe(pos,issue)).Distinct());
        var container=new Border{Child=Frame(heading,mainPanel,toolbar),Padding=new Thickness(22,14,22,17),MaxWidth=1490};
        var root=Frame(Header(),container);
        root.Background=Paint(Bg);Content=root;
        if(pos==9&&b.gear[4]!=null&&b.gear[4].IsTwoHanded(db)){
            mainPanel.Content=Box(Stack(T("Вторая рука занята",22,Ink,true),Gap(T("Чтобы выбрать предмет для второй руки, смените двуручное оружие.",15,Soft)),
                Gap(B("Перейти к оружию",()=>EditGear(4),true),18)));
            return;
        }
        Gear draft=orig==null?null:Storage.Clone(orig);
        bool gold=draft!=null&&(draft.IsSteamReference()||draft.Source(db)!=null&&draft.Source(db).gold);
        var search=Input("");
        var category=Combo(new[]{"Все типы"});
        var found=new ListBox();
        var summary=T("",13,Soft);
        var filterBar=new Grid();
        var details=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var scroller=Scroll(details);
        var difference=T("",13,Green,true);
        var fields=new List<TextBox>();
        var saved=DamageCalculator.Evaluate(db,b)[0];
        string savedWeaponIssue=DamageCalculator.SpikeWeaponIssue(db,spike,orig);
        bool busy=false;
        if(draft!=null&&draft.refId!=null)editors[draft.refId]=draft;
        var panel=new ContentControl{Content=scroller,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var panelBox=Box(panel,15);
        var leftPane=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        mainPanel.Content=Col(new double[]{1,1.66},Gap(leftPane,0,14),panelBox);
        var primaryBar=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        toolbar.Content=Gap(Stack(notices,primaryBar),10);
        Action<string> warn=msg=>{notices.Text=msg;notices.Margin=new Thickness(0,0,0,string.IsNullOrEmpty(msg)?0:6);};
        Action<FrameworkElement> subpage=view=>{
            panel.Content=view??scroller;
            leftPane.IsEnabled=view==null;
            changeSlot.IsEnabled=view==null;
            primaryBar.Visibility=view==null?Visibility.Visible:Visibility.Collapsed;
            warn("");
        };
        Action compare=()=>{
            string weaponIssue=DamageCalculator.SpikeWeaponIssue(db,spike,draft);
            if(weaponNotice!=null){
                weaponNotice.Text=weaponIssue??DamageCalculator.SpikeWeaponRequirement;
                weaponNotice.Foreground=Paint(weaponIssue==null?Soft:Red);
            }
            string rulesIssue=BuildRules.CalculationIssue(b);
            if(rulesIssue!=null){difference.Text=rulesIssue;return;}
            var plan=Storage.Clone(b);plan.SetGear(pos,draft);
            if(draft!=null&&draft.IsTwoHanded(db))plan.SetGear(9,null);
            var next=DamageCalculator.Evaluate(db,plan)[0];
            var changes=new List<string>();
            foreach(string k in new[]{"dps","flat","hp","armor","es","evade","mana","fire","cold","light","decay","str","dex","int","rate","multi","critRating","inc"}){
                if(k=="dps"&&(!next.Dps.HasValue||!saved.Dps.HasValue||weaponIssue!=null||savedWeaponIssue!=null))continue;
                double delta=next.Stats.V(k)-saved.Stats.V(k);
                if(Math.Abs(delta)>.001)changes.Add(Rules.Names[k]+" "+(delta>0?"+":"")+Format(delta));
            }
            difference.Text=changes.Count>0?string.Join("    ·    ",changes.Take(5)):"Без изменений в расчётных показателях";
        };
        Action render=null;
        render=()=>{
            subpage(null);
            fields.Clear();
            compare();
            if(draft==null){
                difference.Text="";
                details.Content=Gap(Stack(T("Предмет не выбран",22,Ink,true),Gap(T("Проверьте название, выберите другой тип или сбросьте фильтры.",14,Soft)),
                    Gap(B("Сбросить фильтры",()=>{category.SelectedIndex=0;search.Text="";}))),14);
                return;
            }
            var item=draft.Source(db);
            var page=Stack();details.Content=Gap(page,0,10);
            Action extra=()=>{
                var mods=new Stats(draft.mods);
                var inputs=Numbers(mods);
                subpage(Frame(Gap(T("Дополнительные бонусы",19,Ink,true),0,0,10),Scroll(inputs),
                    InlineFoot(()=>subpage(null),()=>{
                        if(!Rules.Mods(mods)){warn("Проверьте выделенные значения.");return;}
                        draft.mods=mods.Where(kv=>kv.Value!=0).ToDictionary(kv=>kv.Key,kv=>kv.Value);
                        render();
                    },"Применить")));
            };
            if(item==null){
                page.Children.Add(T(draft.name,22,Gold,true));
                if(draft.IsSteamReference()){
                    page.Children.Add(Gap(T(draft.ReferenceNotice(),14,Soft)));
                    if(draft.cachedUnique!=null)page.Children.Add(Gap(UniqueRollDetails(draft.cachedUnique),6));
                    foreach(var line in draft.Lines(db))page.Children.Add(Gap(T(line,13,Soft),5));
                    return;
                }
                page.Children.Add(Gap(T("Предмет перенесён из первой версии. Его ручные бонусы сохранены. Выберите базу слева, чтобы собрать новый предмет.",14,Soft)));
                page.Children.Add(Gap(B("Изменить бонусы",extra)));return;
            }
            var basis=draft.Basis(db);
            page.Children.Add(Col(new double[]{0,1},ItemPic(item,79),Gap(Stack(
                T(gold?"ЛЕГЕНДАРНЫЙ ПРЕДМЕТ":"СОЗДАНИЕ ПРЕДМЕТА",11,gold?Gold:"#C4A0FF",true),
                T(item.name,21,Ink,true),T(item.type+"   ·   Требуется ур. "+item.req,13,b.level<item.req?Gold:Soft)),0,0,0,14)));
            if(draft.IsTwoHanded(db)&&b.gear[9]!=null)page.Children.Add(Gap(T("Двуручное оружие снимет предмет из второй руки.",13,Gold)));
            var basePanel=Stack(T("База   ·   "+basis.name,15,Ink,true));
            foreach(string line in basis.lines)basePanel.Children.Add(Gap(T(line,14,"#91C6FC"),3));
            if(draft.compendiumRolls!=null){
                basePanel.Children.Add(Gap(T("Подтверждённые свойства Oathkeeper из публичного гайда",13,Gold),7));
                foreach(var line in PublicGuideImport.CompendiumRollLines(draft))basePanel.Children.Add(Gap(T(line,14,"#91C6FC"),3));
                page.Children.Add(basePanel);
                return;
            }
            if(basis.lines.Length==0)basePanel.Children.Add(T("Нет встроенных числовых свойств",13,Soft));
            if(BuildRules.Id(b)==BuildRules.Ss13&&basis.slot==4&&!item.gold){
                var rarity=Combo(new[]{"Неизвестна","Редкое (фиолетовое)","Другая редкость"},
                    !draft.recordedRareWeapon.HasValue?0:draft.recordedRareWeapon.Value?1:2);
                rarity.Tag="gear-archive-rarity";
                rarity.SelectionChanged+=(s,e)=>draft.recordedRareWeapon=rarity.SelectedIndex==0?(bool?)null:rarity.SelectedIndex==1;
                var projectiles=Input(draft.recordedBaseProjectileCount.HasValue?draft.recordedBaseProjectileCount.Value.ToString():"",3);
                projectiles.Tag=null;
                projectiles.TextChanged+=(s,e)=>{
                    int count;
                    if(projectiles.Text.Trim()==""){draft.recordedBaseProjectileCount=null;projectiles.Tag=null;}
                    else if(int.TryParse(projectiles.Text,out count)&&count>=0&&count<=100){
                        draft.recordedBaseProjectileCount=count;projectiles.Tag=null;
                    }else projectiles.Tag="invalid";
                };
                fields.Add(projectiles);
                var required=DamageToggle("Базовый бонус обязателен для этого билда",draft.recordedBaseProjectilesRequired,
                    value=>draft.recordedBaseProjectilesRequired=value);
                basePanel.Children.Add(Gap(T("Сверьте редкость и встроенную строку со старой карточкой оружия.",13,Soft),7));
                basePanel.Children.Add(Gap(Col(new double[]{1,1},Gap(Field("Редкость в архиве",rarity),0,8),
                    Field("Базовый бонус снарядов · пусто, если неизвестен",projectiles)),5));
                basePanel.Children.Add(Gap(required,5));
            }else if(draft.recordedBaseProjectileCount.HasValue)
                basePanel.Children.Add(Gap(T("Базовый бонус снарядов по архивным данным · "+draft.recordedBaseProjectileCount,13,Soft),7));
            page.Children.Add(Gap(Box(basePanel,13,"#111722"),14));
            if(item.gold){
                page.Children.Add(Sub("Свойства предмета"));
                if(item.variants!=null)page.Children.Add(Gap(T(Gear.SteamUniqueNotice,13,Soft),0,0,7));
                for(int i=0;i<item.lines.Length;i++){
                    int slot=i;
                    if(item.choices!=null&&item.choices.ContainsKey(item.lines[i])){
                        page.Children.Add(Gap(B("Выбрать  ·  "+item.lines[i].Trim('<','>'),()=>PickUnique(subpage,item,draft,slot,render)),0,0,6));
                        if(item.variants==null&&string.IsNullOrEmpty(draft.rolls[i].id))continue;
                    }
                    page.Children.Add(Gap(RollCard(draft.RollText(item,i),draft.rolls[i],compare,fields),0,0,7));
                }
                page.Children.Add(T("Меняйте числа в диапазонах. У случайных свойств можно выбрать вариант.",13,Soft));
            }else{
                var name=Input(draft.name);
                name.TextChanged+=(s,e)=>draft.name=name.Text.Trim();
                var level=Combo(Enumerable.Range(1,100).Select(n=>n.ToString()),draft.ilvl-1);
                level.SelectionChanged+=(s,e)=>{
                    var lv=level.SelectedIndex+1;
                    if(lv==draft.ilvl)return;
                    if(draft.picks.Any(p=>draft.Find(db,p).ilvl>lv)){
                        warn("Сначала снимите свойства, требующие более высокого уровня предмета.");
                        level.SelectedIndex=draft.ilvl-1;return;
                    }
                    draft.ilvl=lv;render();
                };
                page.Children.Add(Gap(Col(new double[]{2,1},Gap(Field("Название предмета",name),0,12),Field("Уровень предмета",level))));
                if(item.pool.Contains("Vorax"))page.Children.Add(Gap(T("Сшивание органов не моделируется. Для таких предметов учитывайте специальные условия игры.",13,Gold)));
                foreach(bool pre in new[]{true,false}){
                    var current=draft.picks.Where(c=>draft.Find(db,c).pre==pre).ToList();
                    string label=pre?"Префиксы":"Суффиксы";
                    page.Children.Add(Sub(label+"   "+current.Count+" / 3"));
                    foreach(var choice in current){
                        var a=draft.Find(db,choice);
                        var edit=B("Т"+a.tier,()=>PickAffix(subpage,draft,pre,choice,render));
                        edit.ToolTip="Изменить свойство или ранг";
                        var remove=Flat("×",()=>{draft.picks.Remove(choice);render();});
                        remove.ToolTip="Убрать свойство";
                        page.Children.Add(Gap(Col(new double[]{0,1,0},Gap(edit,0,7),RollCard(a.desc,choice,compare,fields),remove),0,0,6));
                    }
                    if(current.Count<3)page.Children.Add(B(pre?"＋  Добавить префикс":"＋  Добавить суффикс",()=>PickAffix(subpage,draft,pre,null,render)));
                }
            }
            page.Children.Add(Gap(T("Пометка «вручную» означает, что эффект сохранён в плане, но автоматически не рассчитан.",12,Soft),14));
            page.Children.Add(Gap(Flat("Дополнительные бонусы вручную",extra),5));
            if(draft.mods.Any())page.Children.Add(T(string.Join("  ·  ",draft.mods.Select(k=>Rules.Names[k.Key]+" "+Format(k.Value))),13,Gold));
        };
        Action filter=()=>{
            busy=true;
            var choices=(gold?db.unique:db.bases).Where(x=>Allowed(x,pos)&&(category.SelectedIndex<=0||x.type==(string)category.SelectedItem)&&
                Match(x.name+" "+x.type+" "+string.Join(" ",x.lines),search.Text)).OrderBy(x=>x.type).ThenBy(x=>x.req).ToList();
            found.Items.Clear();
            foreach(var x in choices){
                var label=Stack(T(x.name,14,gold?"#FFB670":Ink,true),Gap(T(x.type+"   ·   Ур. "+x.req,12,Soft),3));
                label.VerticalAlignment=VerticalAlignment.Center;
                var li=new ListBoxItem{Content=Col(new double[]{0,1},ItemPic(x,51),Gap(label,0,0,0,11)),Tag=x,Padding=new Thickness(8,6,8,6)};
                li.ToolTip=string.Join("\n",x.lines);
                found.Items.Add(li);
                if(draft!=null&&x.id==draft.refId)found.SelectedItem=li;
            }
            if(found.SelectedItem!=null)found.ScrollIntoView(found.SelectedItem);
            summary.Text=choices.Count>0?"Найдено  ·  "+choices.Count:"Нет совпадений";
            busy=false;
            if(found.SelectedItem==null&&(draft==null||draft.refId!=null||search.Text!=""||category.SelectedIndex>0)){
                if(found.Items.Count>0)found.SelectedIndex=0;
                else {draft=null;render();}
            }
        };
        Action<bool> mode=null;
        mode=isGold=>{
            if(gold!=isGold){busy=true;draft=null;gold=isGold;search.Text="";render();}
            filterBar.Children.Clear();
            filterBar.Children.Add(Col(new double[]{1,1},Gap(B("Базы",()=>mode(false),false,!gold),0,6),B("Уникальные",()=>mode(true),false,gold)));
            busy=true;category.ItemsSource=new[]{"Все типы"}.Concat((gold?db.unique:db.bases).Where(x=>Allowed(x,pos)).Select(x=>x.type).Distinct().OrderBy(x=>x)).ToArray();
            category.SelectedIndex=0;busy=false;filter();
        };
        search.TextChanged+=(s,e)=>{if(!busy)filter();};
        category.SelectionChanged+=(s,e)=>{if(!busy)filter();};
        found.SelectionChanged+=(s,e)=>{
            if(busy||found.SelectedItem==null)return;
            var x=(Item)((ListBoxItem)found.SelectedItem).Tag;
            if(!editors.TryGetValue(x.id,out draft))editors[x.id]=draft=Gear.From(x);
            render();scroller.ScrollToHome();
        };
        mode(gold);render();
        var clear=Flat("×",()=>{search.Text="";search.Focus();});
        clear.ToolTip="Очистить поиск";
        var external=Flat("Проверить уникальный ID",()=>ShowUniqueLookup(pos,()=>EditGear(pos)));
        external.Tag="gear-unique-cache";
        var left=Frame(Stack(filterBar,Gap(Field("Поиск по названию или свойству",Split(search,clear))),Gap(category),
            Gap(external,5),Gap(summary,10,0,6)),found);
        leftPane.Content=Box(left,13);
        Action equip=()=>{
            warn("");
            if(fields.Any(input=>input.Tag!=null)){warn("Введите значения в пределах отмеченных диапазонов.");return;}
            if(draft==null||!draft.IsValid(db,pos)){warn("Выберите предмет и проверьте название и значения.");return;}
            if(draft.IsTwoHanded(db)&&b.gear[9]!=null){
                subpage(Stack(T("Снять предмет из второй руки?",21,Ink,true),
                    Gap(T("Двуручное оружие займёт обе руки. Будет снят предмет «"+b.gear[9].name+"».",14,Soft)),
                    InlineFoot(()=>subpage(null),()=>{b.SetGear(9,null);b.SetGear(pos,draft);Commit();},"Снять и надеть")));
                return;
            }
            if(draft.IsTwoHanded(db))b.SetGear(9,null);
            b.SetGear(pos,draft);Commit();
        };
        primaryBar.Content=Col(new double[]{0,1,0},orig==null&&coverage==null?null:Gap(B(orig==null?"Подтвердить пустой слот":"Снять",
            ()=>{b.SetGear(pos,null);Commit();}),0,14),
            Gap(difference,0,14),Row(B("Отмена",ShowMain),Gap(B("Надеть",equip,true),0,0,0,10)));
        root.KeyDown+=(s,e)=>{
            if(e.Key!=System.Windows.Input.Key.Escape)return;
            if(panel.Content!=scroller)subpage(null);
            else if(search.IsKeyboardFocusWithin&&search.Text!="")search.Text="";
            else ShowMain();
            e.Handled=true;
        };
    }
    FrameworkElement InlineFoot(Action back,Action apply,string title){
        return Gap(Split(Flat("←  К предмету",back),B(title,apply,true)),13);
    }
    void PickUnique(Action<FrameworkElement> subpage,Item item,Gear draft,int slot,Action refresh){
        string title=item.lines[slot];
        var panel=Stack();
        foreach(var id in item.choices[title]){
            var line=item.ChoiceText(id);
            var button=Tile(T(line),()=>{
                if(draft.rolls[slot].id!=id)draft.rolls[slot]=Choice.Make(id,line);
                refresh();
            },draft.rolls[slot].id==id);
            panel.Children.Add(Gap(button,0,0,8));
        }
        subpage(Frame(Gap(T(title.Trim('<','>'),18,Gold,true),0,0,14),Scroll(panel),
            InlineFoot(()=>subpage(null),()=>{
                if(!string.IsNullOrEmpty(draft.rolls[slot].id))draft.rolls[slot]=Choice.Make("",title);
                refresh();
            },item.variants==null?"Очистить выбор":"Вернуть обычное свойство")));
    }
    FrameworkElement RollCard(string line,Choice roll,Action update,List<TextBox> fields,MemoryMod memory=null){
        var label=T(roll.Apply(line),14,Ink,true);
        var p=Stack(label);
        var tags=b.skills[0]==null?"":db.active.First(skill=>skill.name==b.skills[0].name).tags;
        var calculated=new Stats();
        if(memory==null)Rules.Effect(calculated,label.Text,tags,1);
        else calculated=HeroPlan.ModStats(memory,roll,tags);
        if(calculated.Count==0&&(memory==null||memory.kind!=3&&!line.Contains("к уровню характеристик героя")))
            p.Children.Add(Gap(T(memory==null?"Вручную":"Вне текущего расчёта",12,Soft),3));
        var matches=Choice.Range.Matches(line);
        for(int i=0;i<matches.Count;i++){
            int index=i;
            var m=matches[i];
            double a=Choice.Num(m.Groups[1].Value),z=Choice.Num(m.Groups[2].Value);
            double min=Math.Min(a,z),max=Math.Max(a,z);
            int precision=Math.Max((m.Groups[1].Value.Split('.').Skip(1).FirstOrDefault()??"").Length,(m.Groups[2].Value.Split('.').Skip(1).FirstOrDefault()??"").Length);
            var slider=new Slider{Minimum=min,Maximum=max,TickFrequency=Math.Pow(10,-precision),IsSnapToTickEnabled=true,
                Value=roll.values[i],IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center};
            slider.SmallChange=slider.TickFrequency;
            var value=Input(Choice.Str(roll.values[i]),12);
            value.Foreground=Paint(Gold);value.Padding=new Thickness(4);value.FontSize=13;
            fields.Add(value);
            bool typing=false;
            value.TextChanged+=(s,e)=>{
                double x;
                bool valid=double.TryParse(value.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out x)&&
                    x>=min&&x<=max&&Math.Round(x,precision)==x;
                value.Tag=valid?null:"invalid";
                value.BorderBrush=Paint(valid?Line:Red);
                if(valid){typing=true;slider.Value=x;typing=false;}
                if(memory!=null)update();
            };
            slider.ValueChanged+=(s,e)=>{
                roll.values[index]=Math.Round(slider.Value,precision);
                label.Text=roll.Apply(line);
                if(!typing)value.Text=Choice.Str(roll.values[index]);
                update();
            };
            p.Children.Add(Gap(Col(new double[]{0,1,0,-66},T(Choice.Str(min),12,Soft),Gap(slider,0,10,0,10),T(Choice.Str(max),12,Soft),Gap(value,0,0,0,12)),6));
        }
        return Box(p,10,"#141924",8);
    }
    void PickAffix(Action<FrameworkElement> subpage,Gear draft,bool pre,Choice old,Action refresh){

        var blocked=new HashSet<string>(draft.picks.Where(c=>c!=old).Select(c=>draft.Find(db,c).family));
        var all=db.pools[draft.Source(db).pool].Where(a=>a.pre==pre&&a.ilvl<=draft.ilvl&&!blocked.Contains(a.family)).ToArray();
        var search=Input("");
        var list=new ListBox();
        var grade=Combo(new[]{"Все ранги"}.Concat(all.Select(a=>"T"+a.tier).Distinct()));
        var kind=Combo(new[]{"Все группы"}.Concat(all.Select(a=>a.kind).Distinct()));
        var header=T("",13,Soft);
        Action fill=()=>{
            list.Items.Clear();
            foreach(var affix in all.Where(a=>Match(a.desc,search.Text)&&(grade.SelectedIndex==0||"T"+a.tier==(string)grade.SelectedItem)&&
                (kind.SelectedIndex==0||a.kind==(string)kind.SelectedItem))){
                var option=new ListBoxItem{Content=Col(new double[]{-54,1,-65},T("T"+affix.tier,15,Gold,true),Stack(T(affix.desc,14),T(affix.kind,12,Soft)),T("Ур. "+affix.ilvl,13,Soft)),Tag=affix};
                list.Items.Add(option);if(old!=null&&old.id==affix.id)list.SelectedItem=option;
            }
            header.Text="Доступно вариантов  ·  "+list.Items.Count+"     Уровень предмета  ·  "+draft.ilvl;
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
        };
        Action add=()=>{
            if(list.SelectedItem==null){header.Text="Сначала выберите свойство в списке.";return;}
            var a=(Affix)((ListBoxItem)list.SelectedItem).Tag;
            var pick=Choice.Make(a.id,a.desc);
            if(old==null)draft.picks.Add(pick);
            else if(old.id!=a.id)draft.picks[draft.picks.IndexOf(old)]=pick;
            refresh();
        };
        search.TextChanged+=(s,e)=>fill();grade.SelectionChanged+=(s,e)=>fill();kind.SelectionChanged+=(s,e)=>fill();
        list.MouseDoubleClick+=(s,e)=>{if(list.SelectedItem!=null)add();};
        fill();
        var head=Stack(T(pre?"Выбор префикса":"Выбор суффикса",21,Ink,true),
            Gap(Col(new double[]{1.5,-120,1},Gap(Field("Поиск свойства",search),0,8),Gap(Field("Ранг",grade),0,8),Field("Тип аффикса",kind))),
            Gap(header,14,0,8));
        subpage(Frame(head,list,InlineFoot(()=>subpage(null),add,"Выбрать")));
    }

}
}
