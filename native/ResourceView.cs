using System;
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
            string resource=life?"Жизнь":"Мана";
            int state=Reservation.State(f);
            string color=state==2?Red:state==1||reserve.warnings.Count>0?Gold:Green;
            p.Children.Add(Gap(T(resource+"   "+Format(f*100)+"%",15,color,true)));
            p.Children.Add(T("Максимум "+Format(max)+"  ·  Резерв "+Format(max*f),12,Soft));
            p.Children.Add(T(f>1?"Превышение "+Format((f-1)*100)+"%  ·  "+Format(max*(f-1)): "Доступно "+Format(max*(1-f)),13,color));
            if(state==1)p.Children.Add(T(life?"Вся жизнь запечатана. Боеспособность не подтверждена.":"Вся мана запечатана.",12,Gold));
        }
        foreach(string text in reserve.lines)p.Children.Add(Gap(T(text,12,Soft),5));
        foreach(string text in reserve.warnings.Distinct())p.Children.Add(Gap(T(text,12,Gold),5));
        p.Children.Add(Gap(T("Совместная формула компенсаций и игровое округление требуют сверки. Значения сравниваются до округления.",12,Soft)));
        p.Children.Add(Gap(B(b.baseMode=="automatic"?"База по уровню · настройки":"Старая ручная база · настройки",EditBaseMode)));
        return Box(p,12);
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
