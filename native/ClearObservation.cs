using System;
using System.Globalization;
using System.Windows.Controls;

namespace TorchBuild {
static class ClearObservation {
    internal static double? PerMinute(string route,int count,double seconds){
        return Rules.Text(route,120)&&count>0&&count<=1000000&&
            DamageScenario.DurationValid(seconds)?(double?)count*60/seconds:null;
    }
}

partial class Planner {
    void ShowClearObservation(){
        var route=Input("",120);route.Tag="clear-route";
        var count=Input("",7);count.Tag="clear-count";
        var seconds=Input("",14);seconds.Tag="clear-seconds";
        var result=T("",15,Gold);result.Tag="clear-observation";
        var check=B("Рассчитать темп замера",()=>{
            int units;double interval=0;
            double? pace=int.TryParse(count.Text,out units)&&
                double.TryParse(seconds.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out interval)?
                ClearObservation.PerMinute(route.Text.Trim(),units,interval):null;
            result.Text=pace.HasValue?route.Text.Trim()+" · "+units+" противников за "+Format(interval)+" с · "+
                Format(pace.Value)+" противников/мин":"Укажите маршрут, положительное число побеждённых противников и время в секундах.";
        });check.Tag="clear-evaluate";
        foreach(var field in new[]{route,count,seconds})field.TextChanged+=(sender,args)=>result.Text="";
        Page(Box(Stack(Split(T("Замер зачистки",24,Ink,true),Flat("Назад",AdviceView)),
            Gap(T("Введите результат одного фактического прохода. Темп относится к этому проходу и составу противников.",13,Soft),6),
            Gap(Field("Карта и условия маршрута",route),8),
            Gap(Col(new double[]{1,1},Gap(Field("Побеждённых противников",count),0,8),Field("Длительность, с",seconds)),8),
            Gap(check,8),Gap(result,8)),14));
    }
}
}
