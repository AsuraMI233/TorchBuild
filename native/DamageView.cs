using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    void EditDamage(){EditMainDamage(ShowMain);}

    void EditMainDamage(Action back){
        EditDamageProfile(0,b.damage,profile=>{SetMainDamageProfile(profile);Commit();},back,null);
    }

    void ShowDamageReport(DamageReport report){
        var back=Flat("К билду",ShowMain);back.Tag="dps-report-back";
        Action restore=()=>ShowDamageReport(report);
        var settings=B("Настройки DPS",()=>EditMainDamage(restore));settings.Tag="dps-report-settings";
        var controls=Stack(Split(T("Подробный расчёт DPS",24,Ink,true),back),
            Gap(T(b.name+" · "+BuildRules.Season(BuildRules.Id(b)),13,Soft),5));
        if(report.Error==null||BuildRules.CalculationIssue(b)==null)controls.Children.Add(Gap(settings,8));
        if(b.scenario!=null){
            controls.Children.Add(Gap(ScenarioTrace(report,b.scenario),12));
        }else{
            var skill=b.skills[0];
            string mode=b.damage==null?"Сводная оценка":report.CardMode?"Профиль по карточке навыка":"Ручной профиль DPS";
            controls.Children.Add(Gap(T(mode+" · "+(skill==null?"основной навык не выбран":skill.name+" · ур. "+skill.level),14,Ink),8));
            if(b.damage!=null){
                controls.Children.Add(Gap(T("Защита цели из профиля · "+DamageTargetResistance(b.damage.resistance),12,Soft),5));
                controls.Children.Add(Gap(T("Профиль оценивает DPS при заданной частоте. Цель, интервал и замер задаются в боевом сценарии.",12,Soft),5));
            }
            controls.Children.Add(Gap(DamageTrace(report,true,b.damage!=null),10));
        }
        Page(controls);
    }
    void SetMainDamageProfile(DamageProfile profile){b.damage=profile;b.summaryExplicit=profile==null;}

    void EditDamageProfile(int slot,DamageProfile current,Action<DamageProfile> save,Action back,double?[] scenarioTarget){
        var skill=b.skills[slot];
        var old=DamageCalculator.EvaluateSource(db,b,slot,current,scenarioTarget);
        bool preferWeapon=skill!=null&&b.gear[4]!=null&&db.active.First(s=>s.name==skill.name).tags.Contains("Атака");
        var draft=current==null?new DamageProfile{weapon=preferWeapon,weaponCrit=preferWeapon,
            rate=old.Stats.V("aps"),crit=old.Stats.V("crit"),critMultiplier=old.Stats.V("multi"),factor=skill==null?100:skill.factor}:Storage.Clone(current);
        int cardId=DamageSkills.Id(db,skill);
        bool supported=DamageSkills.Supported(cardId);
        bool cardEnabled=supported&&draft.ss14!=null&&draft.ss14.skillId==cardId;
        var card=cardEnabled?draft.ss14:new DamageSs14{skillId=cardId};
        var body=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var report=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=DamageTrace(old)};
        var issue=T("",13,Red);
        var readFields=new List<Func<bool>>();
        Func<bool> read=()=>{
            issue.Text="";
            if(!readFields.Select(readField=>readField()).ToArray().All(ok=>ok)||!draft.Valid()){
                issue.Text="Проверьте числа, диапазоны, группы и направления конверсии.";
                return false;
            }
            return true;
        };
        Func<DamageReport> preview=()=>{
            if(!read())return null;
            var outcome=DamageCalculator.EvaluateSource(db,b,slot,draft,scenarioTarget);
            report.Content=DamageTrace(outcome);
            if(outcome.Error!=null){issue.Text=outcome.Error;return null;}
            return outcome;
        };
        Action paint=null;
        paint=()=>{
            readFields.Clear();
            bool spell=cardEnabled&&cardId==DamageSkills.FrostBolt;
            var mode=Combo(new[]{"Диапазоны вручную","Оружие и распознанные плоские прибавки"},draft.weapon?1:0);
            mode.Tag="dps-base-source";
            mode.SelectionChanged+=(sender,args)=>{if(mode.SelectedIndex>=0)draft.weapon=mode.SelectedIndex==1;};
            var buildBonuses=DamageToggle("Учитывать суммируемый урон и скорость из билда",draft.buildBonuses,v=>draft.buildBonuses=v);
            var weaponCrit=DamageToggle("Брать шанс крита из базового рейтинга оружия",draft.weaponCrit,v=>draft.weaponCrit=v);
            var options=Stack(T("Основа попадания",17,Ink,true),spell?null:Gap(mode),Gap(buildBonuses),
                Gap(T(spell?"База холода и частота взяты из карточки. Введите добавленный урон до эффективности навыка.":
                    "Вводите диапазоны до коэффициента навыка, бонусов и крита. Ручная база заменяет весь плоский урон.",12,Soft)),
                spell?null:Gap(weaponCrit,7),Gap(T("При ручной базе используется итоговый шанс из поля ниже.",12,Soft),5));
            var numbers=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            Action<string,string,double,Action<double>> number=(label,tag,value,apply)=>
                numbers.Children.Add(Gap(Field(label,DamageField(value,tag,v=>apply(v.Value),readFields)),8,8));
            if(!cardEnabled)number("Множитель навыка, %","dps-factor",draft.factor,v=>draft.factor=v);
            if(!spell)number("Базовая частота вручную, /с","dps-rate",draft.rate,v=>draft.rate=v);
            number("Шанс крита вручную, %","dps-crit",draft.crit,v=>draft.crit=v);
            var multiplier=DamageField(draft.critMultiplier,"dps-multiplier",v=>draft.critMultiplier=v.Value,readFields);
            multiplier.IsEnabled=!draft.autoCritMultiplier;
            var autoMultiplier=DamageToggle("Брать множитель крита из текущего билда",draft.autoCritMultiplier,v=>{
                draft.autoCritMultiplier=v;multiplier.IsEnabled=!v;
            });
            autoMultiplier.Tag="dps-crit-multiplier-auto";
            numbers.Children.Add(Gap(Field("Ручной крит. урон, %",multiplier),8,8));
            number("Суммируемая скорость, %","dps-speed",draft.speed,v=>draft.speed=v);
            number("Доп. скорость, %","dps-speed-more",draft.speedMore,v=>draft.speedMore=v);
            options.Children.Add(numbers);
            options.Children.Add(Gap(autoMultiplier,7));
            options.Children.Add(Gap(T("Ручное значение заменяет бонусы к крит. урону, включая Судьбы. При отключённых бонусах авто берёт базовую характеристику.",12,Soft),5));
            if(cardEnabled)options.Children.Add(DamageCardFields(card,skill,readFields));
            if(skill!=null&&skill.name=="Водоворот")
                options.Children.Add(Gap(T("Обычный удар Водоворота использует свой ранг и удвоенную скорость по карточке SS14.",12,Soft),8));
            options.Children.Add(Sub(spell?"Добавленный урон и защита цели":"Ручные диапазоны и защита цели"));
            options.Children.Add(Col(new double[]{1.12,1,1,1,1},T("Тип",12,Soft),T("Мин.",12,Soft),T("Макс.",12,Soft),
                T("Защита, %",12,Soft),T("Пробив., %",12,Soft)));
            for(int i=0;i<5;i++){
                int k=i;
                var range=(spell?card.added:draft.damage)[k];
                var min=DamageField(range.min,"dps-min-"+k,v=>range.min=v.Value,readFields);
                var max=DamageField(range.max,"dps-max-"+k,v=>range.max=v.Value,readFields);
                var resist=DamageField(scenarioTarget==null?draft.resistance[k]:scenarioTarget[k],"dps-res-"+k,
                    v=>{if(scenarioTarget==null)draft.resistance[k]=v;},readFields,true);
                var pen=DamageField(draft.penetration[k],"dps-pen-"+k,v=>draft.penetration[k]=v.Value,readFields);
                pen.IsEnabled=k!=0;
                resist.IsEnabled=scenarioTarget==null;
                options.Children.Add(Gap(Col(new double[]{1.12,1,1,1,1},T(DamageCalculator.Types[k],12),Gap(min,0,4),
                    Gap(max,0,4),Gap(resist,0,4),pen),5));
            }
            options.Children.Add(Gap(T("Введите эффективное сопротивление до пробивания. Для физического типа укажите известное снижение вручную. Пустое поле отмечается как неизвестное.",12,Soft),8));

            var settings=Stack(T("Конверсия и бонусы",17,Ink,true),
                Gap(T("При сумме выше 100% выходы одного типа распределяются пропорционально.",12,Soft),6));
            Button addConversion=null;
            for(int i=0;i<draft.conversions.Length;i++){
                var row=draft.conversions[i];
                var rowFields=new List<Func<bool>>();
                var from=DamageTypeCombo(row.from,v=>row.from=v);
                var to=DamageTypeCombo(row.to,v=>row.to=v);
                var percent=DamageField(row.percent,"dps-conversion-"+i,v=>row.percent=v.Value,rowFields);
                readFields.AddRange(rowFields);
                FrameworkElement rowView=null;
                var remove=Flat("×",()=>{
                    draft.conversions=draft.conversions.Where(x=>x!=row).ToArray();
                    foreach(var field in rowFields)readFields.Remove(field);
                    settings.Children.Remove(rowView);
                    addConversion.IsEnabled=true;
                });
                remove.Tag="dps-remove-conversion-"+i;
                remove.ToolTip="Удалить конверсию";
                rowView=Gap(Col(new double[]{1,1,.65,0},Gap(Field("Из типа",from),0,5),
                    Gap(Field("В тип",to),0,5),Field("%",percent),Gap(remove,17)),8);
                settings.Children.Add(rowView);
            }
            addConversion=B("Добавить конверсию",()=>{
                if(!read())return;
                var row=Enumerable.Range(0,4).SelectMany(f=>Enumerable.Range(f+1,4-f)
                    .Select(t=>new DamageConversion{from=f,to=t}))
                    .FirstOrDefault(candidate=>!draft.conversions.Any(c=>c.from==candidate.from&&c.to==candidate.to));
                if(row!=null){draft.conversions=draft.conversions.Concat(new[]{row}).ToArray();paint();}
            });
            addConversion.IsEnabled=draft.conversions.Length<10;
            settings.Children.Add(Gap(addConversion,8));
            settings.Children.Add(Sub("Модификаторы урона"));
            settings.Children.Add(T("Обычные бонусы суммируются. Дополнительные суммируются внутри одной группы. Разные группы перемножаются.",12,Soft));
            Button addModifier=null,addExternal=null;
            for(int i=0;i<draft.modifiers.Length;i++){
                var mod=draft.modifiers[i];
                var rowFields=new List<Func<bool>>();
                var title=Input(mod.name,100);
                title.TextChanged+=(sender,args)=>mod.name=title.Text;
                var kind=Combo(new[]{"Обычный","Дополнительный"},mod.more?1:0);
                kind.SelectionChanged+=(sender,args)=>mod.more=kind.SelectedIndex==1;
                var condition=Combo(new[]{"Неизвестно","Выключен","Активен"},mod.condition+1);
                condition.SelectionChanged+=(sender,args)=>mod.condition=condition.SelectedIndex-1;
                var group=DamageField(mod.group,"dps-group-"+i,v=>{mod.group=v.Value>=0&&v.Value<=1000&&v.Value==Math.Truncate(v.Value)?(int)v.Value:-1;},rowFields);
                var amount=DamageField(mod.percent,"dps-mod-"+i,v=>mod.percent=v.Value,rowFields);
                readFields.AddRange(rowFields);
                var typeBits=new WrapPanel();
                for(int bit=0;bit<5;bit++){
                    int flag=1<<bit;
                    var check=DamageToggle(DamageCalculator.Types[bit],(mod.types&flag)!=0,
                        v=>mod.types=v?(mod.types|flag):(mod.types&~flag));
                    typeBits.Children.Add(Gap(check,4,8));
                }
                FrameworkElement rowView=null;
                var remove=Flat("×",()=>{
                    draft.modifiers=draft.modifiers.Where(x=>x!=mod).ToArray();
                    foreach(var field in rowFields)readFields.Remove(field);
                    settings.Children.Remove(rowView);
                    addModifier.IsEnabled=true;
                    addExternal.IsEnabled=true;
                });
                remove.Tag="dps-remove-modifier-"+i;
                remove.ToolTip="Удалить модификатор";
                rowView=Gap(Box(Stack(Split(title,remove),
                    Gap(Col(new double[]{1,1,.65,.65},Gap(Field("Вид",kind),0,5),Gap(Field("Условие",condition),0,5),
                        Gap(Field("Группа",group),0,5),Field("%",amount)),5),
                    Gap(T("Типы до и после конверсии. Без отметок действует на все.",11,Soft),5),typeBits),9),8);
                settings.Children.Add(rowView);
            }
            addModifier=B("Добавить бонус",()=>{
                if(!read())return;
                int group=draft.modifiers.Length==0?1:Enumerable.Range(1,1000).FirstOrDefault(n=>!draft.modifiers.Any(m=>m.group==n));
                draft.modifiers=draft.modifiers.Concat(new[]{new DamageModifier{name="Бонус",group=group}}).ToArray();paint();
            });
            addModifier.IsEnabled=draft.modifiers.Length<32;
            addExternal=B("Внешний бонус",()=>{
                if(!read())return;
                draft.modifiers=draft.modifiers.Concat(new[]{DamageModifier.External()}).ToArray();paint();
            });
            addExternal.Tag="dps-add-external";
            addExternal.IsEnabled=draft.modifiers.Length<32;
            settings.Children.Add(Gap(Row(Gap(addModifier,0,8),addExternal),8));
            settings.Children.Add(Gap(T("Для внешнего бонуса укажите источник, значение и применимые типы. Включите строку, когда условие подтверждено.",12,Soft),5));
            body.Content=Col(new double[]{1.03,1},Gap(Box(options,14),0,12),Box(settings,14));
        };
        var buttons=new WrapPanel();
        buttons.Children.Add(Gap(B("Проверить DPS",()=>preview()),0,8,4));
        buttons.Children.Add(Gap(B("Сохранить профиль DPS",()=>{
            if(preview()==null)return;
            save(draft);
        },true),0,8,4));
        if(slot==0)buttons.Children.Add(Gap(Flat("Боевой сценарий",()=>EditScenario()),0,8,4));
        if(slot==0&&current!=null){
            var summary=Flat("Вернуться к сводной оценке",()=>{
                var previous=Content;
                var cancel=Flat("Отмена",()=>Content=previous);cancel.Tag="dps-summary-cancel";
                var apply=B("Сохранить сводную оценку",()=>save(null),true);apply.Tag="dps-summary-apply";
                Page(Box(Stack(T("Перейти к сводной оценке?",22,Ink,true),
                    Gap(T("Подробный профиль текущего билда будет снят.",14,Soft),8),
                    Gap(Row(cancel,Gap(apply,0,0,0,8)),12))));
            });
            summary.Tag="dps-summary";
            buttons.Children.Add(Gap(summary,0,8,4));
        }
        CheckBox cardToggle=null;
        if(supported){
            cardToggle=DamageToggle("По карточке SS14",cardEnabled,enabled=>{
                cardEnabled=enabled;
                draft.ss14=cardEnabled?card:null;
                paint();
            });
            cardToggle.Tag="dps-ss14";
        }else if(draft.ss14!=null){
            buttons.Children.Add(Gap(Flat("Удалить условия SS14",()=>{
                draft.ss14=null;
                preview();
            }),0,8,4));
        }
        paint();
        Page(Stack(Split(T("Расчёт попадания",24,Ink,true),Flat(slot==0?"К билду":"К сценарию",back)),
            Gap(T(skill==null?"Сначала выберите основной навык.":
                (slot==0?"Основной навык":"Активный слот "+(slot+1))+" • "+skill.name+" · ур. "+skill.level,14,Soft),5),
            scenarioTarget==null?null:Gap(T("Защита берётся из общей цели. Режим частоты задаётся в сценарии.",12,Soft),5),
            cardToggle==null?null:Gap(cardToggle,10),Gap(buttons,12),issue,Gap(report,8),Gap(body,12)));
    }

    FrameworkElement DamageCardFields(DamageSs14 card,Skill skill,List<Func<bool>> fields){
        var panel=Stack(Sub("Условия SS14"),T("Пустые поля означают неизвестные условия.",12,Soft));
        Action<string,string,double?,Action<double?>> number=(label,tag,value,apply)=>
            panel.Children.Add(Gap(Field(label,DamageField(value,"ss14-"+tag,apply,fields,true)),6));
        Action<string,string,int?,Action<int?>> whole=(label,tag,value,apply)=>
            number(label,tag,value,v=>apply(!v.HasValue?(int?)null:
                v.Value>=0&&v.Value<=1000&&v.Value==Math.Truncate(v.Value)?(int)v.Value:-1));
        if(card.skillId==DamageSkills.FrostBolt){
            whole("Бонус количества снарядов (Q)","projectiles",card.projectileBonus,v=>card.projectileBonus=v);
            whole("Невыпущенные стрелы","unfired",card.unfired,v=>card.unfired=v);
            whole("Попадания стрел за одно применение","hits",card.hits,v=>card.hits=v);
        }else if(card.skillId==DamageSkills.FrostSpike){
            whole("Frostbite цели","frostbite",card.frostbite,v=>card.frostbite=v);
            whole("Попадания лезвий после укола","hits",card.hits,v=>card.hits=v);
            number("Вес попадания лезвия относительно укола, %","weight",card.hitWeight,v=>card.hitWeight=v);
        }else{
            bool resonance=skill.links[4]!=null&&skill.links[4].id==DamageSkills.Resonance;
            if(!resonance)whole("Бонус количества снарядов","projectiles",card.projectileBonus,v=>card.projectileBonus=v);
            whole("Дополнительные пробития сверх двух встроенных","pierces",card.extraPierces,v=>card.extraPierces=v);
            whole("Прямые попадания за действие","direct",card.directHits,v=>card.directHits=v);
            number("Вес повторного прямого попадания, %","direct-weight",card.directWeight,v=>card.directWeight=v);
            whole("Попадания взрывов при пробитии","hits",card.hits,v=>card.hits=v);
            number("Вес попадания взрыва относительно снаряда, %","weight",card.hitWeight,v=>card.hitWeight=v);
            if(resonance){
                whole("Тир Dual Resonance (0, 1 или 2)","tier",card.resonanceTier,v=>card.resonanceTier=v);
                number("Фактический шанс вторичного взрыва, %","chance",card.resonanceChance,v=>card.resonanceChance=v);
            }
        }
        return panel;
    }

    static CheckBox DamageToggle(string name,bool value,Action<bool> apply){
        var box=new CheckBox{Content=T(name,12),IsChecked=value,VerticalContentAlignment=VerticalAlignment.Center};
        box.Checked+=(sender,args)=>apply(true);
        box.Unchecked+=(sender,args)=>apply(false);
        return box;
    }
    static ComboBox DamageTypeCombo(int index,Action<int> apply){
        var choice=Combo(DamageCalculator.Types.Take(5),index);
        choice.SelectionChanged+=(sender,args)=>{if(choice.SelectedIndex>=0)apply(choice.SelectedIndex);};
        return choice;
    }
    static TextBox DamageField(double? value,string tag,Action<double?> assign,List<Func<bool>> fields,bool optional=false,bool roundTrip=false){
        string text=value.HasValue?(roundTrip?value.Value.ToString("R",CultureInfo.InvariantCulture):Choice.Str(value.Value)):"";
        var input=Input(text,24);
        input.Tag=tag;
        Func<bool> parse=()=>{
            double n;
            if(optional&&string.IsNullOrWhiteSpace(input.Text)){assign(null);input.BorderBrush=Paint(Line);return true;}
            if(double.TryParse(input.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out n)&&!double.IsNaN(n)&&!double.IsInfinity(n)){
                assign(n);input.BorderBrush=Paint(Line);return true;
            }
            input.BorderBrush=Paint(Red);return false;
        };
        fields.Add(parse);
        input.TextChanged+=(sender,args)=>parse();
        return input;
    }

    FrameworkElement DamageTrace(DamageReport report,bool standalone=true,bool showPackets=true){
        if(report.Error!=null)return Box(T(report.Error,14,Red));
        var lines=Stack(T("≈ "+Format(report.Stats["dps"])+" DPS  ·  "+
            (standalone?report.Status:report.Unknown.Count>0?"Частичная оценка":"Оценка"),19,Gold,true),
            Gap(T((report.CardMode?"Средний урон за действие ":"Средний удар ")+
                Format(report.Stats["hit"])+"  ·  Частота "+Format(report.Stats["rate"])+"/с",13,Soft),6));
        if(report.Packets.Any(packet=>packet.Phase>=0)){
            double first=report.Packets.Where(packet=>packet.Phase==0).Sum(packet=>packet.Result.Dps);
            double second=report.Packets.Where(packet=>packet.Phase==1).Sum(packet=>packet.Result.Dps);
            lines.Children.Add(Gap(T("Dual Onslaught · вклад фазы с основной руки: "+Format(first)+
                " DPS · вклад фазы со второй руки: "+Format(second)+" DPS",12,Soft),8));
        }
        if(report.Unknown.Count>0)lines.Children.Add(Gap(T(string.Join("\n",report.Unknown.Distinct()),12,Soft),8));
        if(report.Limitations.Count>0)lines.Children.Add(Gap(T(string.Join("\n",report.Limitations.Distinct()),12,Soft),8));
        if(report.Trace.Count>0)lines.Children.Add(Gap(T(string.Join("\n",report.Trace.Distinct()),12,Soft),8));
        if(!showPackets||report.Packets.Count==0){
            lines.Children.Add(Gap(T(report.Packets.Count==0?"Нет рассчитанных попаданий для разбивки.":
                "Сводная оценка объединяет урон в один нетипизированный вклад. Для разбивки нужен подробный профиль DPS.",12,Soft),8));
            return Box(lines,14);
        }
        foreach(var part in report.Packets){
            var i=part.Input;
            string info="База "+Format(i.Min)+"–"+Format(i.Max)+"  ·  Навык ×"+Format(i.Factor)+"  ·  Обычные ×"+Format(1+i.Increased)+
                "  ·  Доп. ×"+Format(i.More)+"  ·  Защита ×"+Format(i.Mitigation)+"  ·  Крит "+
                Format(i.Crit*100)+"% при "+Format(i.CritMultiplier*100)+"%";
            if(part.ActionShare!=1)info+="  ·  Доля действий "+Format(part.ActionShare*100)+"%";
            string title=(part.HitName==null?"":part.HitName+" · ")+DamageCalculator.PathText(part.Path);
            if(part.HitName!=null)info+="  ·  Попадания ×"+Format(i.Hits)+"  ·  Шанс "+Format(i.HitChance*100)+
                "%  ·  Вес "+Format(i.Overlap*100)+"%";
            info+="  ·  Действий "+Format(i.Actions)+"/с  ·  Доля интервала "+Format(i.Uptime*100)+"%";
            lines.Children.Add(Gap(Box(Stack(T(title+"  ·  "+Format(part.Result.Dps)+" DPS",14,Ink,true),
                T(info,12,Soft),T(part.Defense,12,Soft),
                part.Modifiers.Length==0?null:T(string.Join("  ·  ",part.Modifiers),12,Soft)),9),6));
        }
        return Box(lines,14);
    }
}
}
