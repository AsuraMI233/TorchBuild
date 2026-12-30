using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    void UniqueItemsView(){ShowUniqueLookup(-1,GameDataView);}

    void ShowUniqueLookup(int slot,Action back){
        var target=b;
        var original=slot>=0&&target!=null?target.gear[slot]:null;
        var recorded=original==null?null:original.cachedUnique;
        var query=Input(recorded==null?"":recorded.id.ToString(CultureInfo.InvariantCulture),180);
        var baseQuery=Input(recorded==null?"":recorded.baseId.ToString(CultureInfo.InvariantCulture),10);
        var level=Input(recorded==null?"":original.ilvl.ToString(CultureInfo.InvariantCulture),3);
        query.Tag="unique-query";baseQuery.Tag="unique-base";level.Tag="unique-ilvl";
        var auto=DamageToggle("Автопроверка при запуске и при неизвестном ID",itemCache.Enabled,value=>{});
        auto.Tag="unique-auto";
        var header=T("",14,Gold,true);header.Tag="unique-status";
        var notice=T(itemCache.LoadMessage??"",13,Soft);notice.Tag="unique-notice";
        var details=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        UniqueCatalogItem found=null;
        UniqueCatalogBase basis=null;
        UniqueCatalogSnapshot resolvedIn=null;
        string validation=null;
        var install=B("Установить справочно",()=>{
            if(target==null||target!=b||resolvedIn!=itemCache.Current||found==null||basis==null)return;
            if(BuildRules.Id(target)!=BuildRules.Ss14||target.rulesAsOf!=null){
                notice.Text="Обновляемый кэш предназначен для текущего SS14. Исторический билд сохранён.";return;
            }
            int ilvl;
            if(!int.TryParse(level.Text,NumberStyles.None,CultureInfo.InvariantCulture,out ilvl)||ilvl<1||ilvl>100){
                notice.Text="Укажите фактический уровень предмета от 1 до 100.";return;
            }
            var item=recorded!=null&&recorded.id==found.id&&recorded.baseId==basis.id&&ilvl==original.ilvl?
                SteamLogImport.ResolveReferenceAgain(db,resolvedIn,found,basis,original):
                SteamLogImport.UniqueReferenceGear(db,resolvedIn,found,basis,found.id,basis.id,slot,ilvl);
            if(!item.cachedUnique.Resolved){notice.Text="Основа не подходит к слоту или уровню предмета.";return;}
            var plan=Storage.Clone(target);
            plan.SetGear(slot,null);plan.SetGear(slot,item);
            if(!plan.Check(db)){notice.Text="Предмет конфликтует с текущей экипировкой. Проверьте обе руки.";return;}
            target.SetGear(slot,null);target.SetGear(slot,item);
            Commit();
        },true);
        install.Tag="unique-install";
        var rollback=B("Предыдущий снимок",null);rollback.Tag="unique-rollback";
        var update=B("Обновить кэш",null);update.Tag="unique-update";
        var search=B("Найти",null,true);search.Tag="unique-search";
        Action metadata=()=>{
            var data=itemCache.Current;
            header.Text=data==null?"Проверенный кэш ещё не загружен.":
                data.uniques.patch+" · рев. "+data.uniques.revision+" · "+data.uniques.rows.Length+" уникальных · "+data.bases.rows.Length+" основ";
            header.ToolTip=data==null?null:"Версии "+data.uniques.version+" / "+data.bases.version+" · "+data.checkedAt;
            rollback.IsEnabled=itemCache.HasBackup;
        };
        Action lookup=()=>{
            metadata();found=null;basis=null;resolvedIn=itemCache.Current;validation=null;install.IsEnabled=false;details.Content=null;
            string value=query.Text.Trim();
            if(value.Length==0)return;
            if(resolvedIn==null){validation="Проверенный кэш отсутствует.";return;}
            int id,baseId;
            if(int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out id)&&id>0)
                found=resolvedIn.Find(id);
            else{
                if(!int.TryParse(baseQuery.Text,NumberStyles.None,CultureInfo.InvariantCulture,out baseId)||
                    (basis=resolvedIn.Basis(baseId))==null){
                    validation="Для точного поиска по имени укажите известный ID основы.";return;
                }
                found=resolvedIn.ByName(value,basis.types,resolvedIn.uniques.patch,resolvedIn.uniques.version);
            }
            if(found==null){validation="В этой ревизии нет однозначного совпадения.";return;}
            basis=resolvedIn.Basis(found.baseId);
            var panel=Stack(T("Уникальный предмет #"+found.id,18,Gold,true),
                Gap(T("Основа "+basis.id+" · требования героя "+basis.requiredLevel+
                    " · слоты "+string.Join(", ",basis.slots.Select(index=>Rules.Slots[SteamLogImport.ModelGearSlot(index)])),13,Soft),6),
                Gap(T("ID строк свойств · "+string.Join(", ",found.lines.SelectMany(line=>line).SelectMany(group=>group.tiers).Distinct()),12,Soft),6),
                Gap(T("Каталог подтверждает идентификаторы. Значения уникальных эффектов требуют отдельного подтверждения.",13,Soft),7));
            if(recorded!=null&&recorded.id==found.id)
                panel.Children.Add(Gap(UniqueRollDetails(recorded),7));
            details.Content=Box(panel,14);
            install.IsEnabled=slot>=0&&target!=null&&BuildRules.Id(target)==BuildRules.Ss14&&target.rulesAsOf==null&&
                basis.slots.Any(index=>SteamLogImport.ModelGearSlot(index)==slot);
            if(slot>=0&&!install.IsEnabled)validation="Эта запись не подходит для выбранного слота или снимка билда.";
        };
        Func<bool,Task> refresh=async manual=>{
            update.IsEnabled=false;search.IsEnabled=false;rollback.IsEnabled=false;install.IsEnabled=false;
            var result=await itemCache.Refresh(manual);
            lookup();notice.Text=result.Message+(validation==null?"":" "+validation);
            update.IsEnabled=true;search.IsEnabled=true;
        };
        search.Click+=async(sender,args)=>{
            lookup();
            if(found==null&&query.Text.Trim()!=""&&itemCache.Enabled)await refresh(false);
            else notice.Text=validation??"";
        };
        foreach(var input in new[]{query,baseQuery})input.TextChanged+=(sender,args)=>{
            install.IsEnabled=false;found=null;details.Content=null;
        };
        update.Click+=async(sender,args)=>await refresh(true);
        rollback.Click+=(sender,args)=>{var result=itemCache.Rollback();lookup();notice.Text=result.Message;};
        Action changeAuto=()=>{
            try{itemCache.SetEnabled(auto.IsChecked==true);}
            catch(IOException error){notice.Text=error.Message;}
            catch(UnauthorizedAccessException error){notice.Text=error.Message;}
        };
        auto.Checked+=(sender,args)=>changeAuto();auto.Unchecked+=(sender,args)=>changeAuto();
        lookup();
        var panelRoot=Stack(Split(T("Кэш уникальных предметов",24,Ink,true),Flat("Назад",back)),
            Gap(header,9),Gap(T("Числовые данные TLI Companion · CC0-1.0 · "+UniqueCatalog.Docs,12,Soft),6),
            Gap(T("Официальные изменения сезона · "+UniqueCatalog.Official,12,Soft),4),
            Gap(Row(Gap(update,0,8),Gap(rollback,0,12),auto),9),
            Gap(Col(new double[]{1.5,1,0},Gap(Field("Уникальный ID или точное имя",query),0,10),
                Gap(Field("ID основы для поиска по имени",baseQuery),0,10),Gap(search,18)),10),
            Gap(notice,7),Gap(details,7));
        if(slot>=0)panelRoot.Children.Add(Gap(Row(Gap(Field("Фактический уровень предмета",level),0,10),Gap(install,18)),9));
        Page(panelRoot);
    }

    FrameworkElement UniqueRollDetails(UniqueItemReference reference){
        var lines=reference.observed.Select(roll=>roll.id+
            (roll.values.Length==0?"":": "+string.Join(" / ",roll.values.Select(Format))));
        return T(reference.observed.Length==0?"Подтверждённых числовых строк из журнала нет.":
            "Строки журнала справочно · "+string.Join(" · ",lines),12,Soft);
    }
}
}
