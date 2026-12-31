using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
namespace TorchBuild {
partial class Planner {
    FrameworkElement ResourceView(System.Collections.Generic.Dictionary<string,double> totals){
        var reserve=db.mechanics.CalculateReservation(b,db,totals);
        var p=Stack(T("Резерв ресурсов",17,Ink,true));
        if(reserve.warnings.Count>0)p.Children.Add(Gap(T("Расчёт неполный",12,Gold,true),4));
        foreach(bool life in new[]{false,true}){
            double f=life?reserve.hp:reserve.mana,max=totals.V(life?"hp":"mana");
            string resource=life?(reserve.CostIssue==null?"Жизнь":"Жизнь · известная часть"):"Мана · номинально";
            int state=Reservation.State(f);
            string color=state==2?Red:state==1||reserve.warnings.Count>0?Gold:Green;
            p.Children.Add(Gap(T(resource+"   "+Format(f*100)+"%",15,color,true)));
            p.Children.Add(T("Максимум "+Format(max)+"  ·  Резерв "+Format(max*f),12,Soft));
            p.Children.Add(T(f>1?"Превышение "+Format((f-1)*100)+"%  ·  "+Format(max*(f-1)): "Доступно "+Format(max*(1-f)),13,color));
            if(state==1&&life&&reserve.CostIssue==null)p.Children.Add(T("Вся жизнь запечатана. Боеспособность не подтверждена.",12,Gold));
        }
        var measured=reserve.MeasuredMana;
        if(measured!=null){
            var actual=T("Замер из игры · максимум "+measured.maximum+" · запечатано "+measured.sealedMana+
                " · доступно "+measured.Available,14,measured.Available>0?Green:Red,true);
            actual.Tag="mana-measured-values";
            p.Children.Add(Gap(actual,7));
            p.Children.Add(T(measured.source+" · "+DateTimeOffset.ParseExact(measured.date,"o",CultureInfo.InvariantCulture)
                .ToLocalTime().ToString("g"),12,Soft));
        }
        var status=T(ManaReserveMeasurement.Status(b,reserve),12,measured==null?Gold:Soft);status.Tag="mana-measure-status";
        p.Children.Add(Gap(status,5));
        var edit=B("Ввести замер маны",EditManaMeasurement);edit.Tag="mana-measure-edit";
        p.Children.Add(Gap(edit,6));
        foreach(string text in reserve.lines)p.Children.Add(Gap(T(text,12,Soft),5));
        foreach(string text in reserve.warnings.Distinct())p.Children.Add(Gap(T(text,12,Gold),5));
        p.Children.Add(Gap(T("Совместная формула компенсаций и игровое округление требуют сверки. Значения сравниваются до округления.",12,Soft)));
        p.Children.Add(Gap(B(b.baseMode=="automatic"?"База по уровню · настройки":"Старая ручная база · настройки",EditBaseMode)));
        return Box(p,12);
    }

    void EditManaMeasurement(){
        var target=b;
        var old=target.manaMeasurement;
        var maximum=Input(old==null?"":old.maximum.ToString(CultureInfo.InvariantCulture),10);maximum.Tag="mana-measure-max";
        var sealedMana=Input(old==null?"":old.sealedMana.ToString(CultureInfo.InvariantCulture),10);sealedMana.Tag="mana-measure-sealed";
        var status=T("",13,Soft);status.Tag="mana-measure-preview";
        int max=0,used=0;
        var save=B("Сохранить замер",()=>{
            if(target!=b)return;
            var totals=Rules.Collect(target,db);
            var reserve=db.mechanics.CalculateReservation(target,db,totals);
            target.manaMeasurement=ManaReserveMeasurement.Capture(target,db,totals,reserve,max,used,DateTimeOffset.UtcNow);
            Commit();
        },true);
        save.Tag="mana-measure-save";
        Action update=()=>{
            save.IsEnabled=int.TryParse(maximum.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out max)&&max>0&&
                int.TryParse(sealedMana.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out used)&&used>=0&&used<=max;
            status.Text=save.IsEnabled?"Доступно "+(max-used)+" маны.":
                "Введите целый максимум больше нуля. Запечатано должно быть от нуля до максимума.";
        };
        maximum.TextChanged+=(sender,args)=>update();
        sealedMana.TextChanged+=(sender,args)=>update();
        var cancel=Flat("Отмена",ShowMain);cancel.Tag="mana-measure-cancel";
        update();
        Page(Box(Stack(T("Замер маны",24,Ink,true),Gap(T("Перенесите числа с экрана игры для текущего билда.",13,Soft),7),
            Gap(Col(new double[]{1,1},Gap(Field("Максимум маны",maximum),0,8),Field("Запечатано",sealedMana)),10),
            Gap(status,8),Gap(Row(cancel,Gap(save,0,0,0,10)),10))));
    }

    void EditBaseMode(){
        var draft=Storage.Clone(b);draft.baseMode=b.baseMode=="automatic"?"legacyManual":"automatic";
        var old=Rules.Totals(b,db);var next=Rules.Totals(draft,db);
        var profile=Storage.Clone(b.profile);
        var inputs=Stack(T("Стартовые атрибуты из игры · пусто означает неизвестно",14,Gold));
        var boxes=new TextBox[3];
        double?[] values={profile.str,profile.dex,profile.intelligence};
        for(int i=0;i<3;i++){boxes[i]=Input(values[i].HasValue?Choice.Str(values[i].Value):"",12);inputs.Children.Add(Field(new[]{"Сила","Проворство","Интеллект"}[i],boxes[i]));}
        inputs.Children.Add(Gap(B("Сохранить стартовые атрибуты",()=>{
            double?[] result=new double?[3];
            for(int i=0;i<3;i++){
                double v;
                if(string.IsNullOrWhiteSpace(boxes[i].Text))continue;
                if(!double.TryParse(boxes[i].Text.Replace(',','.'),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out v)||!Rules.Real(v)||v<0){Tell("Укажите неотрицательные числа или оставьте поле пустым.");return;}
                result[i]=v;
            }
            b.profile.str=result[0];b.profile.dex=result[1];b.profile.intelligence=result[2];Commit();
        })));
        var p=Stack(inputs,Gap(T("Основа характеристик",23,Ink,true)),
            Gap(T(b.baseMode=="automatic"?"Сейчас добавляется документированная база по уровню.":"Сейчас используется прежняя арифметика ручной базы.",14,Soft)),
            Gap(T("Стартовые СИЛ, ПРВ и ИНТ отсутствуют в справочнике. Вклад этих атрибутов в здоровье и ману требует сверки в SS14.",14,Gold)),
            Gap(T("При переключении ручные числа сохранятся. Если они уже содержат базу, исправьте их отдельно.",14,Soft)),
            Gap(T("Жизнь  "+Format(old["hp"])+" → "+Format(next["hp"])+"\nМана  "+Format(old["mana"])+" → "+Format(next["mana"]),17,Ink,true)),
            Gap(B(draft.baseMode=="automatic"?"Включить базу по уровню":"Включить прежнюю ручную базу",()=>{b.baseMode=draft.baseMode;Commit();},true)),
            Gap(B("Редактировать ручные поправки",()=>EditNumbers(b.@base,true,this,Commit))),Gap(B("Отмена",ShowMain)));
        Page(Box(p));
    }
    FrameworkElement OriginShortcut(){
        bool installed=b.progress.memories[1]!=null;
        var button=B(installed?"Настроить память источника":"Установить память источника",()=>{tab=5;heroSlot=1;EditMemory(1);},true);
        button.IsEnabled=b.level>=45;
        var p=Stack(button);
        if(b.level<45)p.Children.Add(T("Откроется на уровне 45",12,Soft));
        else if(installed&&!b.progress.At(b.PathFor(db),1).Any())
            p.Children.Add(Flat("Выбрать черту  →",()=>{tab=5;heroSlot=1;ShowMain();}));
        return p;
    }
}
}
