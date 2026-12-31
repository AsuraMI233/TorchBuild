using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    FrameworkElement PublicExamples(Build source,ComboBox stage,ComboBox goal,TextBox budget){
        var region=Input("",32);region.Tag="public-region";
        var mode=Combo(new[]{"Все режимы","Обычный","Хардкор"});mode.Tag="public-mode";
        var cutoff=Input("",27);cutoff.Tag="public-as-of";
        var early=Input("5",4);early.Tag="public-threshold-48";
        var established=Input("20",4);established.Tag="public-threshold-72";
        var status=T("",13,Soft);status.Tag="public-status";
        var message=T("",13,Gold);message.Tag="public-update-status";
        var cards=Stack();
        var archive=lib.builds.FirstOrDefault(build=>build.id==source.rulesSourceBuildId&&
            BuildRules.Id(build)==BuildRules.Ss13&&BuildRules.Id(source)==BuildRules.Ss14);
        var impact=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var showImpact=archive==null?null:DamageToggle("Изменения патча для исходного билда",false,value=>{});
        if(showImpact!=null)showImpact.Tag="advice-dated-changes";
        var update=B("Обновить публичный индекс",null);update.Tag="public-update";
        var docs=Flat("Документация TLI Companion",()=>OpenCompanion(UniqueCatalog.Docs,message));
        var effective=PublicPatchEffective(BuildRules.Id(source));
        bool refreshing=false;
        Action render=()=>{
            cards.Children.Clear();
            impact.Content=null;
            DateTimeOffset when;
            string dateText=cutoff.Text.Trim();
            update.IsEnabled=dateText==""&&!refreshing;
            if(dateText=="")when=DateTimeOffset.UtcNow;
            else{
                DateTime date;
                if(DateTime.TryParseExact(dateText,new[]{"yyyy-MM-dd HH:mm","yyyy-MM-dd HH:mm:ss","yyyy-MM-dd HH:mm:ss.FFFFFFF"},
                    CultureInfo.InvariantCulture,DateTimeStyles.None,out date))
                    when=new DateTimeOffset(date,TimeSpan.Zero);
                else if(BuildRules.TryDate(dateText,out date))
                    when=new DateTimeOffset(date.AddTicks(TimeSpan.TicksPerDay-1),TimeSpan.Zero);
                else{status.Text="Введите дату ГГГГ-ММ-ДД или дату и время ГГГГ-ММ-ДД ЧЧ:ММ (UTC).";return;}
                if(when>DateTimeOffset.UtcNow){status.Text="Этот момент ещё не наступил. Для текущего состояния очистите дату.";return;}
            }
            int low,high,cost;
            if(!int.TryParse(early.Text,out low)||!int.TryParse(established.Text,out high)||low<1||high<low||high>1000){
                status.Text="Укажите пороги от 1 до 1000. Порог 72 ч должен быть не ниже порога 48 ч.";return;
            }
            if(showImpact!=null&&showImpact.IsChecked==true)impact.Content=DatedAdviceImpact(archive,when);
            var rules=BuildRules.Id(source);
            var skill=DamageScenario.SkillId(db,source.skills[0]);
            DateTime transferred;
            var query=new SeasonAdviceQuery{Tree=source.PathFor(db).source,Skill=skill,RulesId=rules,
                PatchEffective=effective,BuildAsOf=BuildRules.TryDate(source.rulesAsOf,out transferred)?
                    (DateTimeOffset?)new DateTimeOffset(transferred,TimeSpan.Zero):null,
                Stage=stage.SelectedIndex==2?"endgame":stage.SelectedIndex==1?"first maps":"campaign",
                Goal=goal.SelectedIndex==1?"survival":goal.SelectedIndex==2?"clear":"damage",
                Archetype=skill,Region=region.Text.Trim(),Mode=mode.SelectedIndex==1?"standard":mode.SelectedIndex==2?"hardcore":null,
                Budget=int.TryParse(budget.Text,out cost)&&cost>=0?(int?)cost:null,Early=low,Established=high};
            var current=publicBuilds.Current;
            var snapshot=dateText==""&&current!=null&&current.Observed()<=when?current:publicBuilds.At(when);
            var report=SeasonAdvice.Replay(snapshot,when,query);
            if(!report.Observed.HasValue){
                status.Text=report.Issue+" Доступны локальные варианты по модели текущей версии.";
                return;
            }
            string confidence=report.Confidence==SeasonConfidence.Sustained?"устойчивая":
                report.Confidence==SeasonConfidence.Preliminary?"предварительная":"низкая";
            status.Text="TLI Companion · срез "+Stamp(when)+" · наблюдение "+Stamp(report.Observed.Value)+
                Environment.NewLine+"Снимок "+rules+(effective.HasValue?" с "+Stamp(effective.Value):" · дата действия не подтверждена")+
                " · записей в индексе "+report.PublishedRows+" · подходящих ссылок "+report.References.Length+
                " · сопоставимых независимых "+report.Comparable+" · 48 ч: "+report.Last48+"/"+low+
                " · 72 ч: "+report.Last72+"/"+high+" · уверенность по размеру и свежести выборки: "+confidence+
                (report.First.HasValue?Environment.NewLine+"Даты публикаций в окне 72 ч: "+Stamp(report.First.Value)+" — "+Stamp(report.Last.Value)+".":"")+
                (snapshot.absent.Length==0?"":" · снято при этом обходе: "+snapshot.absent.Length)+
                (report.Issue==null?"":Environment.NewLine+report.Issue);
            cards.Children.Add(Gap(T(report.Priority.Length==0?
                "Приоритет у локальных вариантов и проверенных исторических изменений, если они доступны. Свежих сопоставимых публикаций недостаточно.":
                "Приоритетные публичные примеры: "+report.Priority.Length+". Локальный расчёт и его исходные условия сохраняются.",13,Soft),6));
            foreach(var match in report.Priority)cards.Children.Add(PublicCard(match,true,when,message));
            var priorityIds=new HashSet<string>(report.Priority.Select(item=>item.Row.id),StringComparer.Ordinal);
            var others=report.References.Where(match=>!priorityIds.Contains(match.Row.id)).Take(3-report.Priority.Length).ToArray();
            if(others.Length>0)cards.Children.Add(Gap(T("Справочные примеры",14,Ink,true),6));
            foreach(var match in others)cards.Children.Add(PublicCard(match,false,when,message));
        };
        update.Click+=async(sender,args)=>{
            refreshing=true;update.IsEnabled=false;message.Text="Чтение публичного индекса…";
            try{message.Text=await publicBuilds.Refresh();}
            finally{refreshing=false;render();}
        };
        foreach(var field in new[]{region,cutoff,early,established,budget})field.TextChanged+=(sender,args)=>render();
        foreach(var field in new[]{mode,stage,goal})field.SelectionChanged+=(sender,args)=>render();
        if(showImpact!=null){showImpact.Checked+=(sender,args)=>render();showImpact.Unchecked+=(sender,args)=>render();}
        render();
        return Box(Stack(Split(T("Публичные примеры и история",18,Ink,true),docs),
            Gap(Col(new double[]{1,1,1,0},Gap(Field("Регион · пусто для всех",region),0,8),
                Gap(Field("Режим публикаций",mode),0,8),Gap(Field("Срез UTC · пусто для текущего",cutoff),0,8),Gap(update,18)),8),
            Gap(Col(new double[]{1,1,2},Gap(Field("Порог за 48 ч",early),0,8),Gap(Field("Порог за 72 ч",established),0,8),
                Gap(T("Этап, цель и бюджет берутся из полей советника.",12,Soft),18)),6),
            showImpact==null?null:Gap(showImpact,8),impact,Gap(status,8),Gap(message,4),cards),14);
    }

    FrameworkElement DatedAdviceImpact(Build source,DateTimeOffset when){
        try{
            using(var catalog=new PatchCatalog(PatchCatalog.DefaultPath)){
                var report=PatchAdaptation.Adapt(db,source,catalog.Read(BuildRules.Ss13),catalog.Read(BuildRules.Ss14),when.UtcDateTime);
                return Stack(T(source.name+" · правки к "+Stamp(when),13,Ink,true),HistoricalDetails(report));
            }
        }catch(IOException){return T("Не удалось прочитать закреплённый архив патчей.",13,Gold);}
        catch(InvalidDataException){return T("Не удалось проверить закреплённый архив патчей.",13,Gold);}
        catch(UnauthorizedAccessException){return T("Нет доступа к архиву патчей.",13,Gold);}
        catch(DllNotFoundException){return T("На этой машине недоступен SQLite для архива патчей.",13,Gold);}
    }

    FrameworkElement PublicCard(SeasonReference match,bool priority,DateTimeOffset when,TextBlock message){
        var row=match.Row;
        var open=Flat("Открыть на tlicompanion.com",()=>OpenCompanion(row.Link(),message));open.Tag="public-open-"+row.id;
        string date=match.Published.HasValue?Stamp(match.Published.Value):"не указана";
        string title=row.title??row.skill??("Публичный билд "+row.id);
        string reason=priority?"Сопоставимая свежая публикация.":match.Gaps.Length>0?"Справочно · "+string.Join(", ",match.Gaps)+".":
            when-match.Published.Value>TimeSpan.FromHours(72)?"Справочно · публикация старше 72 ч.":"Справочно · подходит по метаданным.";
        var card=Stack(Split(T(title,15,Ink,true),open),
            Gap(T("Автор: "+(row.author??"не указан")+" · публикация: "+date+" · "+(row.season.HasValue?"SS"+row.season:"сезон неизвестен")+
                " · патч: "+(row.patch??"не указан"),12,Soft),4),
            Gap(T("Этап: "+(row.stage??"не указан")+" · регион: "+(row.region??"не указан")+" · режим: "+(row.mode??"не указан")+
                " · цель: "+(row.goal??row.archetype??"не указана")+" · бюджет: "+(row.budget??"не указан"),12,Soft),4),
            Gap(T("В индексе · уникальные предметы "+CoverageCount(row.items)+" · навыки "+CoverageCount(row.skills)+
                " · черты "+CoverageCount(row.traits),12,Soft),4),
            Gap(T(reason+" "+TobEvidence(row),12,Soft),4));
        if(row.views.HasValue)card.Children.Add(Gap(T("Популярность · просмотры: "+row.views.Value,12,Soft),4));
        if(row.updated.HasValue)card.Children.Add(Gap(T("Датированная правка · "+
            Stamp(DateTimeOffset.FromUnixTimeMilliseconds(row.updated.Value)),12,Soft),4));
        if(row.dps.HasValue)card.Children.Add(Gap(T("DPS из публикации: "+row.dps.Value.ToString("N0",CultureInfo.CurrentCulture)+
            " · для собственного расчёта или прироста не используется.",12,Soft),4));
        return Gap(Box(card,12),6);
    }

    static DateTimeOffset? PublicPatchEffective(string rules){
        try{
            using(var catalog=new PatchCatalog(PatchCatalog.DefaultPath)){
                DateTime effective;
                return BuildRules.TryDate(catalog.Read(rules).effective,out effective)?
                    (DateTimeOffset?)new DateTimeOffset(effective,TimeSpan.Zero):null;
            }
        }catch(IOException){return null;}
        catch(InvalidDataException){return null;}
        catch(UnauthorizedAccessException){return null;}
        catch(DllNotFoundException){return null;}
    }

    static string Stamp(DateTimeOffset date){return date.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'",CultureInfo.InvariantCulture);}

    static string TobEvidence(PublicBuildEntry row){
        return row.tobStatus=="verified"?"TOB1 проверен, состав не переносится.":
            row.tobStatus=="missing"?"TOB1 недоступен. Запись есть в публичном индексе.":"TOB1 не объявлен.";
    }

    static string CoverageCount(string[] names){
        return names==null?"не указаны":names.Length.ToString(CultureInfo.CurrentCulture);
    }

    static void OpenCompanion(string url,TextBlock message){
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch(Win32Exception error){message.Text=error.Message;}
        catch(InvalidOperationException error){message.Text=error.Message;}
    }
}
}
