using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace TorchBuild {
partial class Planner {
    FrameworkElement SurvivalCard(){
        var threat=b.survival==null?SurvivalCalculator.DefaultThreat:b.survival.threat;
        var report=SurvivalCalculator.Evaluate(db,threat,b)[0];
        string measure=threat.dot?"Порог сырого урона":"Максимальный целый удар";
        var card=Tile(Stack(T("Выживаемость  ·  "+report.Status,13,"#FFD2A6"),
            T(measure+"  "+SurvivalValue(report.Result==null?null:threat.dot?report.Result.Threshold:report.Result.SafeHit),16,Ink,true),
            T("Настроить защиту и угрозу  →",12,Soft)),EditSurvival);
        card.Tag="overview-survival";
        AutomationProperties.SetName(card,"Настроить защиту и угрозу");
        return card;
    }

    void EditSurvival(){
        var draft=b.survival==null?new SurvivalProfile():Storage.Clone(b.survival);
        var config=draft.threat;
        var fields=new List<Func<bool>>();
        var issue=T("",13,Red);
        var report=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var minimumBox=Input("",24);
        var checkResult=T("",13,Soft);
        var minimumKind=Combo(new[]{"EHP без барьера, ед.","Порог летальности, ед.","Целый выдерживаемый удар, ед.","Время стресса, с"});
        SurvivalReport latest=null;

        Func<SurvivalReport> preview=()=>{
            issue.Text="";checkResult.Text="";latest=null;
            if(!fields.Select(read=>read()).ToArray().All(ok=>ok)||!draft.Valid()){
                issue.Text="Проверьте диапазоны чисел. Нужен положительный входящий урон, для DoT шаг от 0,01 до 1 с.";
                return null;
            }
            var sample=Storage.Clone(b);
            sample.survival=draft;
            latest=SurvivalCalculator.Evaluate(db,config,sample)[0];
            report.Content=SurvivalDetails(latest,config);
            return latest;
        };
        Action save=()=>{
            if(preview()==null)return;
            b.survival=draft;
            Commit();
        };
        var scenario=Stack(T("Общая угроза",19,Ink,true));
        var defender=Stack(T("Защита этого билда",19,Ink,true));
        var form=Combo(new[]{"Попадания","Периодический урон (DoT)"},config.dot?1:0);
        form.Tag="survival-form";
        var branch=Combo(new[]{"Все попадания без блока","Все попадания с блоком"},config.blocked?1:0);
        branch.IsEnabled=!config.dot;
        form.SelectionChanged+=(sender,args)=>{
            config.dot=form.SelectedIndex==1;
            branch.IsEnabled=!config.dot;
            if(config.dot)branch.SelectedIndex=0;
        };
        branch.SelectionChanged+=(sender,args)=>config.blocked=branch.SelectedIndex==1;
        scenario.Children.Add(Gap(Field("Форма входящего урона",form)));
        scenario.Children.Add(Gap(Field("Ветка стресс-теста",branch)));
        var sNumbers=new UniformGrid{Columns=2};
        AddSurvivalNumber(sNumbers,fields,"Уровень противника","survival-level",config.enemyLevel,v=>config.enemyLevel=v);
        AddSurvivalNumber(sNumbers,fields,"Длительность, с","survival-duration",config.duration,v=>config.duration=v);
        AddSurvivalNumber(sNumbers,fields,"Интервал / шаг DoT, с","survival-interval",config.interval,v=>config.interval=v);
        scenario.Children.Add(sNumbers);
        scenario.Children.Add(Sub("Входящий урон и цель DPS"));
        scenario.Children.Add(Col(new double[]{1.12,1,1,1},T("Тип",12,Soft),T("Ед. за удар / ед./с",12,Soft),
            T("Вход. пробив., п. п.",12,Soft),T("Защита цели DPS, %",12,Soft)));
        defender.Children.Add(Gap(DamageToggle("Активный базовый барьер",draft.barrier,v=>draft.barrier=v)));
        var dNumbers=new UniformGrid{Columns=2};
        AddSurvivalNumber(dNumbers,fields,"Текущая доступная жизнь, %","survival-life",draft.life,v=>draft.life=v);
        AddSurvivalNumber(dNumbers,fields,"Текущий энергощит, %","survival-shield",draft.shield,v=>draft.shield=v);
        AddSurvivalNumber(dNumbers,fields,"Текущий барьер, %","survival-barrier-fill",draft.barrierFill,v=>draft.barrierFill=v);
        AddSurvivalNumber(dNumbers,fields,"Предел сопротивлений, %","survival-cap",draft.cap,v=>draft.cap=v);
        AddSurvivalNumber(dNumbers,fields,"Восстановление жизни, ед./с","survival-life-regen",draft.lifeRegen,v=>draft.lifeRegen=v);
        AddSurvivalNumber(dNumbers,fields,"Регенерация ЭЩ, ед./с","survival-shield-regen",draft.shieldRegen,v=>draft.shieldRegen=v);
        AddSurvivalNumber(dNumbers,fields,"Задержка заряда ЭЩ, с","survival-charge-delay",draft.chargeDelay,v=>draft.chargeDelay=v);
        AddSurvivalNumber(dNumbers,fields,"Заряд, % максимума ЭЩ/с","survival-charge-speed",draft.chargeSpeed,v=>draft.chargeSpeed=v);
        dNumbers.Children.Add(Gap(Field("Шанс уклонения, % (если известен)",
            DamageField(draft.evadeChance,"survival-evade",v=>draft.evadeChance=v,fields,true,true)),8,8));
        AddSurvivalNumber(dNumbers,fields,"Шанс избежать, %","survival-avoid",draft.avoidChance,v=>draft.avoidChance=v);
        AddSurvivalNumber(dNumbers,fields,"Шанс блока, %","survival-block",draft.blockChance,v=>draft.blockChance=v);
        AddSurvivalNumber(dNumbers,fields,"Снижение блоком, %","survival-block-ratio",draft.blockRatio,v=>draft.blockRatio=v);
        defender.Children.Add(dNumbers);
        defender.Children.Add(Sub("Дополнительная защита по типам"));
        defender.Children.Add(Col(new double[]{1.12,1,1},T("Тип",12,Soft),T("Обход ЭЩ, %",12,Soft),T("Получаемый урон, %",12,Soft)));
        for(int i=0;i<5;i++){
            int k=i;
            var damage=SurvivalField(config.damage[k],"survival-incoming-"+k,v=>config.damage[k]=v,fields);
            var target=SurvivalField(config.targetResistance[k],"survival-target-"+k,v=>config.targetResistance[k]=v,fields);
            var pen=k==0?(FrameworkElement)T("—",12,Soft):
                SurvivalField(config.penetration[k-1],"survival-pen-"+k,v=>config.penetration[k-1]=v,fields);
            scenario.Children.Add(Gap(Col(new double[]{1.12,1,1,1},T(DamageCalculator.Types[k],12),Gap(damage,0,5),Gap(pen,0,5),target),5));
            var bypass=SurvivalField(draft.bypass[k],"survival-bypass-"+k,v=>draft.bypass[k]=v,fields);
            var taken=SurvivalField(draft.taken[k],"survival-taken-"+k,v=>draft.taken[k]=v,fields);
            defender.Children.Add(Gap(Col(new double[]{1.12,1,1},T(DamageCalculator.Types[k],12),Gap(bypass,0,5),taken),5));
        }
        scenario.Children.Add(Gap(T("Пробивание угрозы применяется после предела. Защита цели DPS используется в совместном сравнении билдов.",12,Soft)));
        defender.Children.Add(Gap(T("По умолчанию выбран предел 60%. Барьер берёт максимум жизни до резерва. 100% получаемого урона означает отсутствие дополнительного множителя.",12,Soft)));

        var minimum=Stack(T("Проверить минимум",17,Ink,true),Gap(Col(new double[]{1.4,1,0},minimumKind,
            Gap(minimumBox,0,8,0,8),B("Проверить",()=>{
                double value;
                if(!double.TryParse(minimumBox.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out value)||
                    !SurvivalProfile.In(value,0,double.MaxValue)){checkResult.Text="Введите неотрицательное число.";return;}
                if(preview()==null)return;
                var status=latest.CheckMinimum((SurvivalMetric)minimumKind.SelectedIndex,value);
                checkResult.Text=status==MinimumStatus.Pass?"Минимум выполнен":status==MinimumStatus.Fail?"Минимум не выполнен":"Неизвестно · недостаточно подтверждённых данных";
            }))),Gap(checkResult));
        var actions=Row(B("Рассчитать защиту",()=>{if(preview()!=null)report.BringIntoView();},true),
            Gap(B("Сохранить защиту",save),0,0,0,8),Gap(Flat("Назад",ShowMain),0,0,0,8));
        preview();
        Page(Stack(T("Выживаемость",27,Ink,true),Gap(actions),issue,
            Gap(Col(new double[]{1,1},Gap(Box(scenario),0,8),Gap(Box(defender),0,0,0,8)),12),Gap(report),Gap(Box(minimum))));
    }

    static void AddSurvivalNumber(Panel panel,List<Func<bool>> fields,string label,string tag,double value,Action<double> apply){
        panel.Children.Add(Gap(Field(label,SurvivalField(value,tag,apply,fields)),8,8));
    }

    static TextBox SurvivalField(double value,string tag,Action<double> apply,List<Func<bool>> fields){
        return DamageField(value,tag,v=>apply(v.Value),fields,false,true);
    }

    static string SurvivalValue(double? x){return x.HasValue?Format(x.Value):"—";}
    static string SurvivalBoundary(double? x){
        if(!x.HasValue)return "—";
        double v=x.Value;
        if(v!=Math.Round(v)&&Math.Round(v,2)==Math.Round(v))return v.ToString("R",CultureInfo.GetCultureInfo("ru-RU"));
        return Format(v);
    }
    static string StressValue(SurvivalReport r){
        if(r.Result==null)return "—";
        return r.Result.Death.HasValue?"Гибель в "+Format(r.Result.Death.Value)+" с":"Выжил · "+Format(r.Input.Duration)+" с";
    }

    FrameworkElement SurvivalDetails(SurvivalReport report,SurvivalThreat threat){
        var body=Stack(T("Результат  ·  "+report.Status,19,Ink,true));
        if(report.Result!=null){
            var row=report.Input;
            var result=report.Result;
            var headline=Stack(T("Порог летальности  "+SurvivalBoundary(result.Threshold)+" ед.",17,Ink,true));
            if(!threat.dot)headline.Children.Add(Gap(T("Максимальный целый удар  "+SurvivalValue(result.SafeHit)+" ед.",17,Green,true),5));
            headline.Children.Add(Gap(T("EHP без барьера  "+SurvivalValue(result.Ehp)+" ед.  ·  Средний EHP  "+SurvivalValue(result.AverageEhp)+" ед.",14),6));
            headline.Children.Add(Gap(T(StressValue(report)+"  ·  Событий "+result.Events,15,Gold,true),5));
            body.Children.Add(Gap(headline));
            body.Children.Add(Gap(T("Жизнь "+Format(row.Life)+" / "+Format(row.MaxLife)+" · резерв "+Format(report.ReservedLife)+
                " из "+Format(report.TotalLife)+"  |  ЭЩ "+Format(row.Shield)+" / "+Format(row.MaxShield)+
                "  |  Барьер "+Format(row.Barrier)+" / "+Format(report.BarrierCapacity),14)));
            body.Children.Add(Gap(T("После стресса · жизнь "+Format(result.EndLife)+" · ЭЩ "+Format(result.EndShield)+
                " · барьер "+Format(result.EndBarrier),14)));
            if(!threat.dot)body.Children.Add(Gap(T("Первый удар без блока · после защиты "+Format(result.HitAfter)+
                " · поглощено барьером "+Format(result.Absorbed)+" · "+(result.HitLethal?"смертелен":"выдержан")+
                " · порог с блоком "+SurvivalValue(result.BlockedThreshold)+" · вероятность гибели за попытку "+
                SurvivalValue(result.LethalProbability*100)+"%",13,Soft)));
            body.Children.Add(Sub("Порог по чистому типу, ед. сырого урона"));
            body.Children.Add(Col(new double[]{1,1,1,1},T("Тип",12,Soft),T("Снижение бронёй",12,Soft),
                T("Эфф. сопротивление",12,Soft),T("Порог",12,Soft)));
            for(int i=0;i<5;i++)body.Children.Add(Gap(Col(new double[]{1,1,1,1},T(DamageCalculator.Types[i]),
                T(Format(report.ArmorReduction[i]*100)+"%"),T(i==0?"—":Format(report.EffectiveResistance[i])+"%"),
                T(SurvivalBoundary(result.ByType[i]))),4));
        }
        foreach(string issue in report.Unknown)body.Children.Add(Gap(T(issue,13,Gold),5));
        body.Children.Add(Gap(T(threat.dot?
            "Порог DoT — накопленный сырой урон без восстановления. В стрессе сначала проходит урон, затем регенерация. Время гибели зависит от шага.":
            "На пороге жизнь исчерпана. Стресс моделирует все попадания в выбранной ветке. Средний EHP учитывает заданные вероятности как независимые.",12,Soft)));
        body.Children.Add(Gap(T("Порядок блока → барьера → энергощита и пробивание после предела приняты для оценки. У барьера нет восстановления. «—» означает отсутствующую оценку.",12,Soft)));
        return Box(body);
    }

    void AddSurvivalComparison(Panel lines,SurvivalReport[] reports){
        var a=reports[0];
        var c=reports[1];
        lines.Children.Add(Sub("Защита от общей угрозы"));
        lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T("Статус защиты",14,Soft),T(a.Status),T(c.Status)),6));
        var metrics=new[]{
            new KeyValuePair<string,Func<SurvivalResult,double?>>("EHP без барьера, ед.",x=>x.Ehp),
            new KeyValuePair<string,Func<SurvivalResult,double?>>("Порог летальности, ед.",x=>x.Threshold),
            new KeyValuePair<string,Func<SurvivalResult,double?>>("Макс. целый удар, ед.",x=>x.SafeHit),
        };
        foreach(var metric in metrics){
            double? left=a.Result==null?null:metric.Value(a.Result),right=c.Result==null?null:metric.Value(c.Result);
            double? delta=a.Unknown.Count==0&&c.Unknown.Count==0?right-left:null;
            var difference=T(delta>0?"+"+SurvivalBoundary(delta):SurvivalBoundary(delta));
            difference.Tag="survival-comparison-delta";
            lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T(metric.Key,14,Soft),
                T(SurvivalBoundary(left)),T(SurvivalBoundary(right)),difference),6));
        }
        lines.Children.Add(Gap(Col(new double[]{1,1,1,.6},T("Стресс-тест",14,Soft),T(StressValue(a)),T(StressValue(c))),6));
        var unknown=a.Unknown.Concat(c.Unknown).Distinct().ToArray();
        if(unknown.Length>0)lines.Children.Add(Gap(T(string.Join(" ",unknown),12,Gold)));
    }
}
}
