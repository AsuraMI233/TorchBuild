using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TorchBuild {
partial class Planner {
    void EditScenario(DamageScenario draft=null){
        if(draft==null){
            draft=b.scenario==null?new DamageScenario():Storage.Clone(b.scenario);
            if(b.scenario==null&&b.damage!=null&&b.skills[0]!=null){
                draft.sources=new[]{new DamageSource{slot=0,mode=DamageSource.Rotation,amount=100,
                    skillId=DamageScenario.SkillId(db,b.skills[0])}};
                draft.resistance=(double?[])b.damage.resistance.Clone();
            }
        }
        var sources=Enumerable.Range(0,5).Select(slot=>draft.sources.FirstOrDefault(source=>source.slot==slot)
            ??new DamageSource{slot=slot}).ToArray();
        draft.sources=sources;
        var inputs=new List<Func<bool>>();
        var measureInputs=new List<Func<bool>>();
        var issue=T("",13,Red);
        var result=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        Func<bool> read=()=>{
            issue.Text="";
            if(!inputs.All(readField=>readField())||!draft.Valid()){
                issue.Text="Проверьте значения полей. Сумма долей ротации должна быть не выше 100%.";
                return false;
            }
            return true;
        };
        Action refresh=()=>{
            if(!read())return;
            var preview=Storage.Clone(b);
            preview.scenario=draft;
            result.Content=ScenarioTrace(DamageCalculator.Evaluate(db,preview)[0],draft);
        };

        var season=Input(draft.season,40);
        season.TextChanged+=(sender,args)=>draft.season=season.Text.Trim();
        var target=Input(draft.target,120);target.Tag="scenario-target";
        target.TextChanged+=(sender,args)=>draft.target=target.Text.Trim();
        var level=DamageField(draft.targetLevel,"scenario-level",value=>draft.targetLevel=!value.HasValue?(int?)null:
            value.Value==Math.Truncate(value.Value)&&value.Value>=1&&value.Value<=1000?(int)value.Value:0,inputs,true,true);
        var duration=DamageField(draft.duration,"scenario-duration",value=>draft.duration=value.Value,inputs,false,true);
        var conditions=Input(draft.conditions,2000);conditions.Tag="scenario-conditions";
        conditions.TextChanged+=(sender,args)=>draft.conditions=conditions.Text.Trim();
        var confirmed=DamageToggle("Условия и состав попаданий проверены",draft.conditionsConfirmed,v=>draft.conditionsConfirmed=v);
        confirmed.Tag="scenario-confirmed";
        var defense=new UniformGrid{Columns=5};
        for(int i=0;i<5;i++){
            int type=i;
            defense.Children.Add(Gap(Field(DamageCalculator.Types[i],
                DamageField(draft.resistance[i],"scenario-res-"+i,v=>draft.resistance[type]=v,inputs,true,true)),0,5));
        }
        var settings=Stack(T("Общая цель",17,Ink,true),Gap(Col(new double[]{.6,1.4,.65,.7},
            Gap(Field("Сезон",season),0,8),Gap(Field("ID цели",target),0,8),Gap(Field("Уровень",level),0,8),
            Field("Интервал, с",duration)),8),Sub("Защита цели, %"),defense,
            Gap(Field("Условия боя и какие попадания учитываются",conditions),9),
            Gap(confirmed,8));

        var list=Stack(T("Активные источники",17,Ink,true),
            Gap(T("Доли ротации суммируются до 100%. Для независимого источника задайте фактические срабатывания в секунду за весь интервал.",12,Soft),5));
        foreach(var source in sources){
            var skill=b.skills[source.slot];
            string id=DamageScenario.SkillId(db,skill);
            var mode=Combo(new[]{"Выключен","Ротация","Независимый"},source.mode);mode.Tag="scenario-mode-"+source.slot;
            var rateLabel=T("",13,Soft);
            var amount=DamageField(source.amount,"scenario-amount-"+source.slot,v=>source.amount=v,inputs,true,true);
            var bound=T("",12,Soft);
            Action update=()=>{
                var profile=source.slot==0?b.damage:source.profile;
                rateLabel.Text=source.mode==DamageSource.Rotation?"Доля времени, %":"Срабатывания/с";
                amount.IsEnabled=source.mode!=DamageSource.Off;
                bound.Text=skill==null?"Слот пуст":source.skillId!=id?"Профиль не привязан или устарел":
                    profile==null?"Нет подробного профиля":"Профиль · "+source.skillId;
            };
            mode.SelectionChanged+=(sender,args)=>{
                if(mode.SelectedIndex<0)return;
                source.mode=mode.SelectedIndex;
                if(source.mode!=DamageSource.Off){
                    amount.Text="";
                    if(source.slot==0&&source.skillId=="")source.skillId=id;
                }
                update();
            };
            var edit=Flat(source.slot==0?"Привязать основной профиль":"Настроить профиль",()=>{
                if(!read())return;
                if(source.slot==0){
                    source.skillId=id;
                    update();refresh();
                }else{
                    var profile=source.skillId==id?source.profile:null;
                    EditDamageProfile(source.slot,profile,updated=>{
                        source.profile=updated;
                        source.skillId=id;
                        EditScenario(draft);
                    },()=>EditScenario(draft),draft.resistance);
                }
            });
            edit.Tag="scenario-profile-"+source.slot;
            edit.IsEnabled=skill!=null&&(source.slot!=0||b.damage!=null);
            update();
            list.Children.Add(Gap(Box(Stack(T("Слот "+(source.slot+1)+(skill==null?" · пусто":" · "+skill.name),14,Ink,true),
                Gap(Col(new double[]{1,1,0},Gap(mode,20,7),Gap(Stack(rateLabel,Gap(amount,5)),0,7),Gap(edit,20)),6),Gap(bound,5)),10),6));
        }

        var measurement=draft.measurement;
        double? damage=measurement==null?(double?)null:measurement.damage;
        double? seconds=measurement==null?(double?)null:measurement.duration;
        var measuredDamage=DamageField(damage,"scenario-measure-damage",v=>damage=v,measureInputs,true,true);
        var measuredSeconds=DamageField(seconds,"scenario-measure-time",v=>seconds=v,measureInputs,true,true);
        var measureMode=Combo(new[]{"Общий урон","Средний DPS"},0);
        measureMode.Tag="scenario-measure-mode";
        var origin=Combo(new[]{"Игровой замер","Синтетический контроль"},measurement==null?-1:measurement.origin);
        origin.Tag="scenario-measure-origin";
        var scope=Combo(new[]{"Состав неизвестен или шире расчёта","Только рассчитанные попадания"},measurement==null?0:measurement.scope);
        scope.Tag="scenario-measure-scope";
        var capture=B("Зафиксировать замер",()=>{
            if(!read())return;
            bool valid=measureInputs.All(readField=>readField());
            double? total=measureMode.SelectedIndex==1?damage*seconds:damage;
            if(!valid||!total.HasValue||!DamageProfile.Between(total.Value,0,1e24)||
                !seconds.HasValue||!DamageScenario.DurationValid(seconds.Value)||origin.SelectedIndex<0||scope.SelectedIndex<0){
                issue.Text="Укажите общий урон или средний DPS, длительность, происхождение и состав замера.";
                return;
            }
            draft.measurement=draft.Capture(b,total.Value,seconds.Value,origin.SelectedIndex,scope.SelectedIndex);
            refresh();
        });
        capture.Tag="scenario-capture";
        var measurementPanel=Stack(T("Замер урона",17,Ink,true),
            Gap(Col(new double[]{1,1,1},Gap(Field("Формат",measureMode),0,8),Gap(Field("Значение",measuredDamage),0,8),
                Field("Длительность, с",measuredSeconds)),8),
            Gap(Col(new double[]{1,1},Gap(Field("Происхождение",origin),0,8),Field("Состав урона",scope)),8),
            Gap(Row(Gap(capture,0,8),Flat("Удалить замер",()=>{draft.measurement=null;refresh();})),8));
        var save=B("Сохранить сценарий",()=>{
            if(!read())return;
            b.scenario=draft;
            Commit();
        },true);save.Tag="scenario-save";
        var toolbar=new WrapPanel();
        toolbar.Children.Add(Gap(save,0,8,4));
        toolbar.Children.Add(Gap(B("Рассчитать",refresh),0,8,4));
        toolbar.Children.Add(Gap(Flat("К профилю DPS",EditDamage),0,8,4));
        if(b.scenario!=null)toolbar.Children.Add(Gap(Flat("Удалить сценарий",()=>{
            if(Confirm("Убрать сохранённый сценарий и замер?")){b.scenario=null;Commit();}
        }),0,8,4));
        refresh();
        Page(Stack(T("Боевой сценарий",24,Ink,true),Gap(toolbar,10),issue,Gap(Col(new double[]{1,1},
            Gap(Box(settings,14),0,12),Box(measurementPanel,14)),10),Gap(Box(list,14),12),Gap(result,12)));
    }

    FrameworkElement ScenarioTrace(DamageReport report,DamageScenario scenario){
        var panel=Stack(report.Dps.HasValue?T("≈ "+Format(report.Dps.Value)+" DPS · "+report.Status,19,Gold,true):
            report.Error!=null?(FrameworkElement)T(report.Error,14,Red):
            Stack(T("DPS недоступен",19,Gold,true),Gap(T(report.Unavailable,14,Soft),6)));
        panel.Children.Add(Gap(ScenarioTarget(scenario),6));
        if(scenario.measurement!=null){
            string label=scenario.measurement.origin==DamageMeasurement.Synthetic?"Синтетический замер":"Игровой замер (ручной ввод)";
            string scope=scenario.measurement.scope==DamageMeasurement.ModeledHits?"состав задан как рассчитанные попадания":"охват неизвестен";
            panel.Children.Add(Gap(T(label+" · "+scenario.measurement.date.Substring(0,10)+" · "+
                Format(scenario.measurement.damage)+" урона за "+Format(scenario.measurement.duration)+" с · "+
                Format(report.Scenario.MeasuredDps.Value)+" DPS · "+scope,14,Ink),6));
            if(report.Scenario.Deviation.HasValue){
                double deviation=report.Scenario.Deviation.Value;
                var line=T("Отклонение для сопоставимого снимка: "+(deviation>0?"+":"")+Format(deviation)+"%",14,Gold);
                line.Tag="scenario-deviation";
                panel.Children.Add(line);
            }else if(report.Scenario.MeasurementIssue!=null)panel.Children.Add(T(report.Scenario.MeasurementIssue,13,Soft));
        }else panel.Children.Add(Gap(T("Замера для сравнения нет.",12,Soft),6));
        if(report.Error!=null)return Box(panel,14);
        foreach(string limit in report.Limitations)panel.Children.Add(Gap(T(limit,12,Soft),6));
        if(report.Unknown.Count>0)panel.Children.Add(Gap(T(string.Join("\n",report.Unknown.Distinct()),12,Soft),6));
        if(report.Packets.Count==0)panel.Children.Add(Gap(T("Нет рассчитанных попаданий для разбивки.",12,Soft),6));
        else{
            panel.Children.Add(Gap(T("Вклад источников в итоговый DPS",14,Ink,true),10));
            foreach(var source in report.Scenario.Sources.Where(row=>row.Damage!=null)){
                var contribution=T(source.Title+" · "+Format(source.Damage.Stats["dps"])+" DPS",13,Soft);
                contribution.Tag="dps-source-contribution";
                panel.Children.Add(contribution);
            }
        }
        foreach(string trace in report.Trace.Distinct())panel.Children.Add(Gap(T(trace,12,Soft),6));
        foreach(var source in report.Scenario.Sources){
            var text=source.Damage==null?source.Title+" · пропуск":source.Title;
            panel.Children.Add(Gap(T(text,15,Ink,true),10));
            string amount=source.Amount.HasValue?Format(source.Amount.Value)+(source.Mode==DamageSource.Rotation?"%":"/с"):"не задано";
            panel.Children.Add(T((source.Mode==DamageSource.Rotation?"Доля ротации: ":"Фактические срабатывания: ")+amount,12,Soft));
            if(source.Damage!=null)panel.Children.Add(Gap(DamageTrace(source.Damage,false),4));
            else panel.Children.Add(T(source.Missing,12,Soft));
        }
        return Box(panel,14);
    }

    FrameworkElement ScenarioTarget(DamageScenario scenario){
        return Stack(T(scenario.season+" · "+(scenario.target==""?"цель не задана":scenario.target)+
            " · ур. "+(scenario.targetLevel.HasValue?scenario.targetLevel.ToString():"?")+" · "+Format(scenario.duration)+" с",13,Ink),
            T(DamageTargetResistance(scenario.resistance),12,Soft),
            T((scenario.conditions.Length==0?"Условия не заданы":scenario.conditions)+
                (scenario.conditionsConfirmed?"":" · условия не подтверждены"),12,Soft));
    }

    static string DamageTargetResistance(double?[] resistance){
        return string.Join(" · ",DamageCalculator.Types.Take(5).Select((type,i)=>type+" "+
            (resistance[i].HasValue?Format(resistance[i].Value)+"%":"?")));
    }
}
}
