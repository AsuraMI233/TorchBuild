using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    void PatchView(){ShowPatches(PatchCatalog.DefaultPath);}

    void ShowPatches(string path){ShowPatchCatalog(path,null);}

    void ShowPatchCatalog(string path,string initialSnapshot,DateTime? initialDate=null){
        var source=b;
        var ids=new[]{BuildRules.Ss13,BuildRules.Ss14};
        var selected=Combo(ids.Select(BuildRules.Season),Array.IndexOf(ids,initialSnapshot??(source==null?BuildRules.Ss14:BuildRules.Id(source))));
        selected.Tag="patch-snapshot";
        DateTime savedDate;
        var date=new DatePicker{Tag="patch-date",SelectedDate=initialDate??(source!=null&&BuildRules.TryDate(source.rulesAsOf,out savedDate)?
            savedDate:DateTime.UtcNow.Date)};
        var status=T("",13,Gold);
        status.Tag="patch-status";
        var details=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var preview=B("Предпросмотр перехода",null);
        preview.Tag="patch-preview";
        var panel=Stack(Split(T("Снимки правил",24,Ink,true),Flat("К билду",ShowMain)),
            Gap(Col(new double[]{1,1,0},Gap(Field("Снимок",selected),0,10),Gap(Field("Состояние правил на дату",date),0,10),
                Gap(preview,18)),12),Gap(status,8),Gap(details,10));
        if(source!=null){
            panel.Children.Insert(1,Gap(T(source.name+" · "+BuildRules.Season(BuildRules.Id(source)),15,Soft),6));
            if(source.rulesSourceBuildId!=null){
                var original=lib.builds.FirstOrDefault(x=>x.id==source.rulesSourceBuildId);
                if(original!=null){
                    var open=Flat("Открыть исходный билд",()=>SelectBuild(original));
                    open.Tag="patch-original";
                    panel.Children.Insert(2,Gap(open,5));
                }else panel.Children.Insert(2,Gap(T("Исходный билд отсутствует в этой библиотеке.",13,Soft),5));
            }
        }
        Action show=()=>{
            details.Content=null;preview.IsEnabled=false;
            if(selected.SelectedIndex<0){status.Text="Выберите один из доступных снимков.";return;}
            try{
                using(var catalog=new PatchCatalog(path)){
                    var snapshot=catalog.Read(ids[selected.SelectedIndex]);
                    details.Content=PatchDetails(snapshot);
                    var active=catalog.ActiveId();
                    status.Text="Активирован в каталоге · "+(active==null?"—":BuildRules.Season(active));
                    preview.IsEnabled=source!=null&&snapshot.Id!=BuildRules.Id(source)&&date.SelectedDate.HasValue;
                }
            }catch(IOException error){status.Text=error.Message;}
            catch(InvalidDataException error){status.Text=error.Message;}
            catch(UnauthorizedAccessException error){status.Text=error.Message;}
            catch(DllNotFoundException){status.Text="SQLite для каталога патчей недоступен.";}
        };
        preview.Click+=(sender,args)=>{
            if(source==null||selected.SelectedIndex<0||!date.SelectedDate.HasValue)return;
            string target=ids[selected.SelectedIndex];
            try{
                using(var catalog=new PatchCatalog(path))
                    ShowPatchTransition(path,source,catalog.Read(BuildRules.Id(source)),catalog.Read(target),date.SelectedDate.Value);
            }catch(IOException error){status.Text=error.Message;}
            catch(InvalidDataException error){status.Text=error.Message;}
            catch(UnauthorizedAccessException error){status.Text=error.Message;}
        };
        selected.SelectionChanged+=(sender,args)=>show();
        date.SelectedDateChanged+=(sender,args)=>show();
        show();Page(panel);
    }

    FrameworkElement PatchDetails(PatchSnapshot snapshot){
        var panel=Stack(T(snapshot.season+" · "+snapshot.Id,18,Gold,true),Gap(T(snapshot.coverage,14,Soft),7),
            Gap(T("Действует с "+snapshot.effective,12,Soft),5));
        panel.ToolTip="SHA-256 · "+snapshot.Hash;
        var ordered=snapshot.Facts.OrderBy(row=>row.kind).ThenBy(row=>row.entityId)
            .ThenBy(row=>row.field).ThenBy(row=>row.level);
        foreach(var group in ordered.GroupBy(row=>snapshot.Entities.Single(entity=>entity.kind==row.kind&&entity.id==row.entityId))){
            var entity=group.Key;
            panel.Children.Add(Sub(entity.name));
            if(entity.damageRowId.HasValue)
                panel.Children.Add(T("ID камня "+entity.id+" · строка урона "+entity.damageRowId+" · ID предмета "+entity.skillItemId,12,Soft));
            foreach(var fact in group){
                var item=T(PatchFieldLabel(fact)+" · "+PatchValue(fact.value),13);
                item.ToolTip=fact.coverage+"\n"+fact.source;
                panel.Children.Add(item);
            }
        }
        if(snapshot.Changes.Length>0)panel.Children.Add(PatchChanges(snapshot,false));
        foreach(string url in snapshot.sources)panel.Children.Add(Gap(T(url,11,Soft),4));
        return Box(panel,14);
    }

    FrameworkElement PatchChanges(PatchSnapshot snapshot,bool returning){
        var panel=Stack(Sub(returning?"Различия при возврате":
            "Подтверждённые изменения "+BuildRules.Season(snapshot.previous)+" → "+snapshot.season));
        foreach(var change in snapshot.Changes.OrderBy(row=>row.entityId).ThenBy(row=>row.field).ThenBy(row=>row.level)){
            var entity=snapshot.Entities.Single(item=>item.kind==change.kind&&item.id==change.entityId);
            var line=T(entity.name+" · "+PatchFieldLabel(change)+" · "+
                PatchValue(returning?change.@new:change.old)+" → "+PatchValue(returning?change.old:change.@new),14,Ink,true);
            line.ToolTip=change.source+"\n"+(change.published==null?"Публикация без подтверждённой даты.":"Опубликовано "+change.published+".");
            panel.Children.Add(Gap(line,8));
            panel.Children.Add(T(change.coverage+" Действует с "+change.effective+".",12,Soft));
        }
        return panel;
    }

    void ShowPatchTransition(string path,Build source,PatchSnapshot before,PatchSnapshot after,DateTime asOf){
        var status=T("",13,Gold);
        status.Tag="patch-transition-status";
        var output=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var first=PatchAdaptation.Adapt(db,source,before,after,asOf);
        var required=first.Consequences.Where(row=>row.Replaceable&&row.Slot.HasValue).ToArray();
        var inventory=lib.builds.Where(build=>BuildRules.Id(build)==after.Id&&
            (build.rulesAsOf==null||string.CompareOrdinal(build.rulesAsOf,BuildRules.AsDate(asOf))<=0)).
            SelectMany(build=>required.Select(row=>new{build,Row=row,Slot=row.Slot.Value,Item=build.gear[row.Slot.Value]})).
            Where(entry=>entry.Item!=null&&!entry.Item.IsSteamReference()&&entry.Item.refId!=null&&
                (entry.build.gearCoverage==null||entry.build.gearCoverage[entry.Slot]==null)&&
                PatchAdaptation.ReplacementIssue(db,source,entry.Row,entry.Item)==null).
            GroupBy(entry=>entry.Slot+":"+Storage.Json.Serialize(entry.Item)).Select(group=>group.First()).ToArray();
        var pick=Combo(new[]{"Сохранить старые предметы справочно"}.Concat(inventory.Select(entry=>
            Rules.Slots[entry.Slot]+" · "+entry.Item.name+" · "+entry.build.name)));
        pick.Tag="patch-replacement";
        var owned=DamageToggle("Подтверждаю наличие выбранного предмета на эту дату",false,value=>{});
        owned.Tag="patch-owned";
        var lockedMain=DamageToggle("Закрепить основную руку",false,value=>{});
        var lockedOff=DamageToggle("Закрепить вторую руку",false,value=>{});
        lockedMain.Tag="patch-lock-main";lockedOff.Tag="patch-lock-off";
        Func<AdviceOptions> choice=()=>{
            if(pick.SelectedIndex<=0||owned.IsChecked!=true)return null;
            var entry=inventory[pick.SelectedIndex-1];
            var options=new AdviceOptions{OwnedGear=entry.Item,GearSlot=entry.Slot,Budget=0};
            options.LockedSlots[4]=lockedMain.IsChecked==true;options.LockedSlots[9]=lockedOff.IsChecked==true;
            return options;
        };
        var save=B("Сохранить копию",()=>{
            var issue=SavePatchAdaptation(path,source,after.Id,asOf,choice());
            if(issue!=null)status.Text=issue;
        },true);
        save.Tag="patch-save-copy";
        var cancel=Flat("Отмена",ShowMain);
        cancel.Tag="patch-cancel";
        var page=Stack(T("Переход "+before.season+" → "+after.season,24,Ink,true),
            Gap(T("Правила на "+BuildRules.AsDate(asOf)+" · дата UTC",14,Soft),7));
        if(source.scenario!=null){
            page.Children.Add(Gap(T("Проверьте условия сценария для выбранного сезона.",13,Soft),6));
            if(source.scenario.measurement!=null)
                page.Children.Add(Gap(T("Прежний замер сохранится отдельно от оценки по новым правилам.",13,Gold),6));
        }
        if(required.Length>0){
            var replacement=Stack(Sub("Проверить замену оружия"));
            if(inventory.Length>0){
                replacement.Children.Add(pick);
                replacement.Children.Add(Gap(owned,5));
                replacement.Children.Add(Gap(Row(Gap(lockedMain,0,10),lockedOff),5));
            }else replacement.Children.Add(T("В библиотеке нет подтверждённого предмета для замены в выбранном снимке.",13,Gold));
            page.Children.Add(Gap(replacement,9));
        }
        Action render=()=>{
            var options=choice();
            var report=options==null?first:PatchAdaptation.Adapt(db,source,before,after,asOf,options);
            output.Content=HistoricalDetails(report);
            save.IsEnabled=report.Copy!=null&&(pick.SelectedIndex<=0||options!=null)&&
                (options==null||report.Consequences.Any(row=>row.Status=="Заменён"&&row.Slot==options.GearSlot));
            status.Text=pick.SelectedIndex>0&&options==null?"Подтвердите, что предмет был в наличии на выбранную дату.":"";
        };
        pick.SelectionChanged+=(sender,args)=>render();
        foreach(var toggle in new[]{owned,lockedMain,lockedOff}){
            toggle.Checked+=(sender,args)=>render();
            toggle.Unchecked+=(sender,args)=>render();
        }
        render();page.Children.Add(Gap(output,9));
        page.Children.Add(Gap(status,6));page.Children.Add(Gap(Row(cancel,Gap(save,0,0,0,10)),12));
        Page(Box(page,14));
    }

    string SavePatchAdaptation(string path,Build source,string target,DateTime asOf,AdviceOptions replacement){
        try{
            if(source!=b||target==BuildRules.Id(source))return "Выберите другой снимок для текущего билда.";
            HistoricalTransfer report;
            using(var catalog=new PatchCatalog(path)){
                report=PatchAdaptation.Adapt(db,source,catalog.Read(BuildRules.Id(source)),catalog.Read(target),asOf,replacement);
            }
            if(report.Copy==null)return report.Error;
            if(replacement!=null&&!report.Consequences.Any(row=>row.Status=="Заменён"&&row.Slot==replacement.GearSlot))
                return report.Issues.Last();
            return SaveNewBuild(report.Copy);
        }catch(IOException error){return error.Message;}
        catch(InvalidDataException error){return error.Message;}
        catch(UnauthorizedAccessException error){return error.Message;}
    }

    FrameworkElement HistoricalDetails(HistoricalTransfer report){
        var panel=Stack();
        if(report.Error!=null)panel.Children.Add(Gap(T(report.Error,14,Red),6));
        foreach(var row in report.Consequences){
            string values=row.HasValues?" · "+(row.Before==null?"Неизвестно":PatchValue(row.Before))+" → "+
                (row.After==null?"Неизвестно":PatchValue(row.After)):"";
            var card=Stack(T(row.Status+" · "+row.Title+values,14,Gold,true),Gap(T(row.Reason,13,Soft),5));
            if(!string.IsNullOrEmpty(row.Source))card.Children.Add(Gap(T(row.Source,11,Soft),4));
            panel.Children.Add(Gap(Box(card,12),6));
        }
        foreach(var notice in report.Issues)panel.Children.Add(Gap(T(notice,13,Soft),5));
        if(report.DpsDelta.HasValue)panel.Children.Add(Gap(T("Разница DPS · "+Format(report.DpsDelta.Value),13,Gold),5));
        else if(report.DpsIssue!=null)panel.Children.Add(Gap(T(report.DpsIssue,13,Gold),5));
        return panel;
    }

    static string PatchFieldLabel(PatchField value){
        if(value.field=="basePhysicalDamage")return "Базовый физический урон · ур. "+value.level;
        if(value.field=="overlapPercent")return "Коэффициент повторных попаданий, %";
        if(value.field=="projectileCountBaseAffix")return "Базовый аффикс количества снарядов";
        return value.field;
    }

    static string PatchValue(object value){
        if(value==null)return "Удалён";
        if(value is bool)return (bool)value?"Есть":"Отсутствует";
        if(value is IList)return string.Join("–",((IList)value).Cast<object>().Select(PatchValue));
        return Convert.ToString(value,CultureInfo.InvariantCulture);
    }
}
}
