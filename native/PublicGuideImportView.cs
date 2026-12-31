using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    void ShowPublicGuideImport(Action back,Func<PublicGuideRequest,CancellationToken,Task<PublicGuideSnapshot>> load=null){
        load=load??PublicGuideImport.LoadAsync;
        var input=Input("");input.Tag="public-guide-input";input.MaxLength=2048;
        var status=T("",13,Gold);status.Tag="public-guide-status";
        var variants=new ComboBox{Tag="public-guide-variants",Visibility=Visibility.Collapsed};
        AutomationProperties.SetName(variants,"Открытые варианты публичного гайда");
        var details=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        PublicGuideSnapshot guide=null;
        Build draft=null;
        CancellationTokenSource pending=null;
        Button preview=null;
        var save=B("Сохранить отдельным билдом",()=>{
            if(draft==null||!draft.Check(db))return;
            status.Text=SaveNewBuild(draft)??"";
        },true);
        save.Tag="public-guide-save";save.IsEnabled=false;

        Action clear=()=>{
            guide=null;draft=null;
            variants.ItemsSource=null;
            variants.Visibility=Visibility.Collapsed;
            details.Content=null;status.Text="";
            save.IsEnabled=false;
        };
        Action stop=()=>{
            var request=pending;
            pending=null;
            if(request!=null)request.Cancel();
        };
        variants.SelectionChanged+=(sender,args)=>{
            draft=null;save.IsEnabled=false;
            details.Content=null;
            if(guide==null||variants.SelectedIndex<0)return;
            try{
                draft=guide.CreateBuild(db,guide.Variants[variants.SelectedIndex].Id);
                var sheet=Stack(T(guide.Title,17,Ink,true),
                    T(draft.Hero(db)[0]+" · "+draft.Hero(db)[2+draft.trait]+" · уровень "+draft.level,14,Ink),
                    T("Перенесено: навыки "+draft.skills.Count(skill=>skill!=null)+
                      " · поддержки "+draft.skills.Where(skill=>skill!=null).Sum(skill=>skill.links.Count(link=>link!=null))+
                      " · особые поддержки "+(draft.compendiumSupports==null?0:draft.compendiumSupports.Length)+
                      " · предметы "+draft.gear.Count(gear=>gear!=null)+
                      " · строки экипировки "+draft.gear.Where(gear=>gear!=null).Sum(gear=>gear.picks.Count+gear.rolls.Length+(gear.compendiumRolls==null?0:gear.compendiumRolls.Length))+
                      " · подтверждённые бонусы частичных уникальных "+draft.gear.Where(gear=>gear!=null).Sum(gear=>gear.mods.Count)+
                      " · питомцы "+(draft.pacts==null?0:draft.pacts.Count(pact=>pact!=null)),13,Soft));
                if(draft.damage!=null)
                    sheet.Children.Add(Gap(T("Основной навык откроется по карточке SS14 с частичным покрытием.",13,Soft),6));
                else if(DamageScenario.SkillId(db,draft.skills[0])==DamageCalculator.TrogMageId)
                    sheet.Children.Add(Gap(T(DamageCalculator.TrogMagePlayerIssue,13,Soft),6));
                else if(draft.skills[0]!=null)
                    sheet.Children.Add(Gap(T("Сводная оценка использует обобщённую базу билда. Механика выбранного навыка не подтверждена.",13,Soft),6));
                string target=PublicGuideImport.TargetReference(draft);
                if(target!=null)sheet.Children.Add(Gap(T(target,13,Soft),6));
                if(guide.AuthorDps.HasValue)sheet.Children.Add(Gap(T("DPS из публикации · "+Format(guide.AuthorDps.Value)+
                    " · число для гайда, условия и вариант замера не подтверждены.",13,Soft),6));
                if(draft.publicGuideCoverage.mainMissing!=null)
                    sheet.Children.Add(Gap(T(draft.publicGuideCoverage.mainMissing,13,Gold),7));
                sheet.Children.Add(Gap(T("Пропуски и ограничения расчёта",15,Ink,true),10));
                foreach(var gap in draft.publicGuideCoverage.missing)sheet.Children.Add(Gap(T(gap,13,Soft),3));
                details.Content=Box(sheet,12);
                save.IsEnabled=true;status.Text="";
            }catch(InvalidDataException ex){status.Text=ex.Message;}
        };

        Action read=async ()=>{
            stop();clear();
            PublicGuideRequest request;
            try{request=PublicGuideImport.ParseInput(input.Text);}
            catch(InvalidDataException ex){status.Text=ex.Message;return;}
            using(var query=new CancellationTokenSource()){
                pending=query;preview.IsEnabled=false;
                status.Text="Чтение публичного гайда…";
                try{
                    var found=await load(request,query.Token);
                    if(pending!=query)return;
                    int index=request.VariantId==null?0:Array.FindIndex(found.Variants,item=>item.Id==request.VariantId);
                    guide=found;
                    variants.ItemsSource=found.Variants.Select(item=>item.Name).ToArray();
                    variants.Visibility=Visibility.Visible;
                    if(index<0)status.Text="Вариант из ссылки недоступен. Выберите открытый вариант вручную.";
                    else variants.SelectedIndex=index;
                }catch(InvalidDataException ex){if(pending==query)status.Text=ex.Message;}
                catch(OperationCanceledException){if(pending==query)status.Text="Загрузка отменена.";}
                catch(HttpRequestException){if(pending==query)status.Text="Гайд недоступен. Проверьте подключение и повторите.";}
                catch(IOException){if(pending==query)status.Text="Не удалось прочитать ответ TLI Compendium.";}
                catch(DecoderFallbackException){if(pending==query)status.Text="Ответ TLI Compendium не содержит корректный UTF-8.";}
                finally{if(pending==query){pending=null;preview.IsEnabled=true;}}
            }
        };
        preview=B("Предпросмотр",read);preview.Tag="public-guide-preview";
        input.TextChanged+=(sender,args)=>{stop();clear();preview.IsEnabled=true;};
        var cancel=Flat("Назад к способам импорта",()=>{stop();back();});cancel.Tag="public-guide-back";
        var panel=Stack(Split(T("Публичный билд SS14",24,Ink,true),cancel),
            Gap(T("Введите ссылку на публичный гайд TLI Compendium или его slug. Предпросмотр покажет, что можно перенести.",13,Soft),8),
            Gap(Field("Ссылка или slug",input),8),Gap(preview,10),Gap(status,6),
            Gap(variants,8),Gap(details,10),Gap(save,10));
        panel.Unloaded+=(sender,args)=>stop();
        Page(Box(panel,14));
    }
}
}
