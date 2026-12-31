using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static readonly string[] AdviceStages={"Кампания","Первые карты","Эндгейм"};

    void AdviceView(){
        var source=b;
        if(source==null)return;
        if(BuildRules.Id(source)==BuildRules.Ss13){HistoricalAdviceView(source);return;}
        var stage=Combo(AdviceStages);stage.Tag="advice-stage";
        var target=Combo(new[]{"По текущему этапу"}.Concat(AdviceStages));target.Tag="advice-target-stage";
        var goal=Combo(new[]{"Урон","Выживаемость","Зачистка"});goal.Tag="advice-goal";
        var mode=Combo(new[]{"Только свободные очки","Очки и свои компоненты"},1);mode.Tag="advice-mode";
        var free=Input("",10);free.Tag="advice-points";
        var budget=Input("0",10);budget.Tag="advice-budget";
        var mainLock=DamageToggle("Закрепить основной навык и его поддержки",false,value=>{});
        mainLock.Tag="advice-lock-skill";
        var slots=new WrapPanel();
        var locks=Rules.Slots.Select((name,index)=>{
            var toggle=DamageToggle(name,false,value=>{});toggle.Tag="advice-lock-gear-"+index;
            slots.Children.Add(Gap(toggle,0,13,5));return toggle;
        }).ToArray();
        var locked=new Expander{Header="Закрепить слоты снаряжения",Content=slots,Tag="advice-locks"};
        var supportDefinitions=db.mechanics.definitions.Where(definition=>definition.category=="support"&&definition.known)
            .OrderBy(definition=>definition.name).ToArray();
        var support=Combo(new[]{"Без поддержки"}.Concat(supportDefinitions.Select(value=>value.name)));
        support.Tag="advice-support";
        var activeSlots=Enumerable.Range(0,source.skills.Length).Where(slot=>source.skills[slot]!=null).ToArray();
        var skill=Combo(activeSlots.Select(slot=>(slot+1)+". "+source.skills[slot].name));skill.Tag="advice-support-skill";
        var level=Combo(Enumerable.Range(1,20).Select(value=>value.ToString(CultureInfo.InvariantCulture)),-1);
        level.Tag="advice-support-level";
        var items=lib.builds.SelectMany(build=>build.gear.Select((gear,slot)=>new{build,gear,slot}))
            .Where(item=>item.gear!=null&&item.gear.refId!=null&&
                (item.build.gearCoverage==null||item.build.gearCoverage[item.slot]==null))
            .GroupBy(item=>item.slot+":"+Storage.Json.Serialize(item.gear)).Select(group=>group.First())
            .OrderBy(item=>item.slot).ThenBy(item=>item.gear.name).ToArray();
        var gearChoice=Combo(new[]{"Без замены"}.Concat(items.Select(item=>
            Rules.Slots[item.slot]+" · "+item.gear.name+" · "+item.build.name)));
        gearChoice.Tag="advice-gear";
        var alternatives=DamageToggle("Другие предметы этого слота в библиотеке тоже доступны",false,value=>{});
        alternatives.Tag="advice-gear-alternatives";
        var pets=lib.builds.Where(build=>build.pacts!=null).SelectMany(build=>build.pacts.Take(3))
            .Where(pet=>pet!=null&&!pet.rankUnknown&&!pet.allocationUnknown&&pet.allocated>0)
            .GroupBy(pet=>Storage.Json.Serialize(pet)).Select(group=>group.First()).ToArray();
        var petChoice=Combo(new[]{"Без замены"}.Concat(pets.Select(pet=>db.pactspirits.Find(pet.id).name+" · "+
            Pactspirits.RankLabel(pet)+" · узлов "+pet.allocated)));
        petChoice.Tag="advice-pact";
        var petSlot=Combo(new[]{"Боевой слот 1","Боевой слот 2","Боевой слот 3"});
        var owned=DamageToggle("Подтверждаю наличие выбранных компонентов",false,value=>{});
        owned.Tag="advice-owned";
        var components=Stack(Sub("Свои компоненты"),Gap(Col(new double[]{1.4,1.3,0},
            Gap(Field("Камень поддержки",support),0,8),Gap(Field("Поддерживаемый навык",skill),0,8),
            Field("Уровень камня",level)),8),
            Gap(Field("Предмет с сохранёнными свойствами",gearChoice),8),Gap(alternatives,4),
            Gap(Col(new double[]{1.5,1},Gap(Field("Боевой питомец из библиотеки",petChoice),0,8),Field("Слот",petSlot)),8),Gap(owned,7));
        var outcome=Stack();
        string limitation=BuildRules.CalculationIssue(source);
        var sourceReserve=db.mechanics.CalculateReservation(source,db,Rules.Collect(source,db));
        var status=T(limitation??"",13,Gold);
        status.Tag="advice-status";
        var remaining=TalentPlan.Evaluate(source)[0].Remaining;
        var pointsStatus=T("",12,Soft);pointsStatus.Tag="advice-points-status";
        string pointRange="Укажите подтверждённые свободные очки от 0 до "+remaining+".";
        var check=B("Подобрать варианты",()=>{
            outcome.Children.Clear();status.Text="";
            int? points=ConfirmedAdvicePoints(free.Text,remaining);
            int cash=0;
            if(!points.HasValue&&!string.IsNullOrWhiteSpace(free.Text)){
                status.Text=pointRange;
                return;
            }
            if(budget.Text.Trim()!=""&&(!int.TryParse(budget.Text,out cash)||cash<0)){
                status.Text="Укажите неотрицательный бюджет.";
                return;
            }
            var options=new AdviceOptions{Stage=(AdviceStage)stage.SelectedIndex,Goal=(AdviceGoal)goal.SelectedIndex,
                TargetStage=target.SelectedIndex>0?(AdviceStage?)(target.SelectedIndex-1):null,
                UseOwned=mode.SelectedIndex==1,FreePoints=points??0,Budget=budget.Text.Trim()==""?(int?)null:cash,
                LockMain=mainLock.IsChecked==true,LockedSlots=locks.Select(toggle=>toggle.IsChecked==true).ToArray()};
            if(options.UseOwned&&(support.SelectedIndex>0||gearChoice.SelectedIndex>0||petChoice.SelectedIndex>0)&&owned.IsChecked!=true){
                status.Text="Подтвердите наличие выбранных компонентов.";return;
            }
            if(options.UseOwned&&support.SelectedIndex>0){
                if(skill.SelectedIndex<0||level.SelectedIndex<0){status.Text="Укажите навык и фактический уровень своей поддержки.";return;}
                options.OwnedSupport=new SupportLink{id=supportDefinitions[support.SelectedIndex-1].id,level=level.SelectedIndex+1};
                options.SupportSlot=activeSlots[skill.SelectedIndex];
            }
            if(options.UseOwned&&gearChoice.SelectedIndex>0){
                var picked=items[gearChoice.SelectedIndex-1];
                options.OwnedGear=picked.gear;options.GearSlot=picked.slot;
                if(alternatives.IsChecked==true)options.GearAlternatives=items.Where(item=>item.slot==picked.slot&&item!=picked)
                    .Select(item=>item.gear).ToArray();
            }
            if(options.UseOwned&&petChoice.SelectedIndex>0){
                options.OwnedPact=pets[petChoice.SelectedIndex-1];options.PactSlot=petSlot.SelectedIndex;
            }
            var result=BuildAdvisor.Evaluate(db,source,options);
            status.Text=string.Join("\n",result.Issues.Distinct());
            outcome.Children.Add(Gap(AdviceQualityPanel(source,options,result),10));
            if(result.Proposals.Length==0&&(!options.TargetStage.HasValue||options.TargetStage>=options.Stage))
                outcome.Children.Add(Gap(AdviceNextAction(source,options),8));
            for(int i=0;i<result.Proposals.Length;i++){
                var proposal=result.Proposals[i];
                var open=B("Предпросмотр",()=>{
                    var previous=Content;
                    AdvicePreview(source,options,proposal,()=>Content=previous);
                });
                open.Tag="advice-preview-"+i;
                var tile=Stack(Split(T(proposal.Group,17,Ink,true),open),Gap(T(proposal.Evidence,14,Gold),7),
                    Gap(T(string.Join("\n",proposal.Steps.Select(step=>step.Title)),13,Soft),6),
                    Gap(T(AdviceBudget(options,proposal),12,Soft),6));
                if(options.TargetStage.HasValue)tile.Children.Insert(1,Gap(T(AdviceStages[(int)options.Stage]+" → "+
                    AdviceStages[(int)options.TargetStage.Value],12,Soft),4));
                if(proposal.Uncertainty!=null)tile.Children.Add(Gap(T(proposal.Uncertainty,12,Soft),6));
                if(proposal.Tradeoff!=null)tile.Children.Add(Gap(T(proposal.Tradeoff,12,Soft),6));
                if((options.TargetStage??options.Stage)!=AdviceStage.Campaign)tile.Children.Add(Gap(T(proposal.Readiness,12,Soft),6));
                outcome.Children.Add(Gap(Box(tile,14),10));
            }
        },true);
        check.Tag="advice-evaluate";check.IsEnabled=limitation==null;
        Action invalidate=()=>{
            outcome.Children.Clear();status.Text=limitation??"";
            int? points=ConfirmedAdvicePoints(free.Text,remaining);
            pointsStatus.Text=points.HasValue?"Подтверждённые свободные очки: "+points.Value+".":
                string.IsNullOrWhiteSpace(free.Text)?"Свободные очки неизвестны. Для талантов используется 0.":pointRange;
            components.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;
        };
        foreach(var selector in new[]{stage,target,goal,mode,support,skill,level,gearChoice,petChoice,petSlot})
            selector.SelectionChanged+=(sender,args)=>invalidate();
        foreach(var input in new[]{free,budget})input.TextChanged+=(sender,args)=>invalidate();
        foreach(var toggle in locks.Concat(new[]{mainLock,owned,alternatives})){
            toggle.Checked+=(sender,args)=>invalidate();
            toggle.Unchecked+=(sender,args)=>invalidate();
        }
        var advanced=new Expander{Header="Расширенные параметры",Tag="advice-advanced",Foreground=Paint(Ink),
            Content=Stack(Gap(Col(new double[]{1,1,1},Gap(Field("Целевой этап",target),0,8),
                Gap(Field("Режим действий",mode),0,8),Field("Бюджет покупок, ед.",budget)),8),
                Gap(T("Пустой бюджет означает неизвестную сумму.",12,Soft),5),
                Gap(mainLock,9),Gap(locked,7),components)};
        var controls=Stack(Col(new double[]{1,1,1},Gap(Field("Текущий этап",stage),0,10),
            Gap(Field("Цель",goal),0,10),Field("Свободные очки из игры",free)),
            Gap(pointsStatus,6),Gap(T("Остаток плана — "+remaining+". Свободные очки сверяйте в игре.",12,Soft),4),
            Gap(check,10),Gap(advanced,10));
        invalidate();
        int cachedSlot=Array.FindIndex(source.gear,item=>item!=null&&item.cachedUnique!=null);
        var cacheLink=cachedSlot<0?null:Flat("Проверить справочный предмет #"+source.gear[cachedSlot].cachedUnique.id,
            ()=>ShowUniqueLookup(cachedSlot,AdviceView));
        if(cacheLink!=null)cacheLink.Tag="advice-unique-cache";
        var root=Stack(Split(T("Советы по билду",24,Ink,true),Flat("К билду",ShowMain)),
            Gap(T(source.name+" · "+BuildRules.Season(BuildRules.Id(source)),14,Soft),5),
            Gap(Box(controls,14),12),
            Gap(T(ManaReserveMeasurement.Status(source,sourceReserve),13,Soft),6),
            sourceReserve.CostIssue==null?null:Gap(T("Резерв жизни и полный состав пассивных эффектов не подтверждены. "+
                sourceReserve.CostIssue,13,Gold),5),
            Gap(status,8),outcome,Gap(PublicExamples(source,stage,goal,budget),12));
        if(cacheLink!=null)root.Children.Insert(3,Gap(cacheLink,6));
        Page(root);
    }

    static int? ConfirmedAdvicePoints(string input,int remaining){
        int value;
        return int.TryParse(input.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out value)&&value<=remaining?(int?)value:null;
    }

    FrameworkElement AdviceNextAction(Build source,AdviceOptions options){
        if(source.skills[0]==null&&options.Goal==AdviceGoal.Damage)
            return B("Выбрать основной навык",()=>EditSkill(0));
        if(source.passiveCoverage!=null&&source.passiveCoverage.Length>0)
            return B("Проверить пассивные навыки",()=>{tab=2;ShowMain();});
        if(options.Goal==AdviceGoal.Survival)return B("Настроить общую угрозу",EditSurvival);
        if(options.Goal==AdviceGoal.Clear)
            return B("Записать замер зачистки для этой сессии",ShowClearObservation);
        return B("Примерить сохранённый предмет или поддержку",ShowVariants);
    }

    void HistoricalAdviceView(Build source){
        var panel=Stack(Split(T("Исторический вариант развития",24,Ink,true),Flat("К билду",ShowMain)),
            Gap(T(source.name+" · SS13 → SS14",15,Soft),6));
        var date=new DatePicker{Tag="advice-patch-date",SelectedDate=DateTime.UtcNow.Date};
        try{
            using(var catalog=new PatchCatalog(PatchCatalog.DefaultPath)){
                var before=catalog.Read(BuildRules.Ss13);var after=catalog.Read(BuildRules.Ss14);
                var open=B("Предпросмотр адаптации",()=>ShowPatchCatalog(PatchCatalog.DefaultPath,BuildRules.Ss14,date.SelectedDate),true);
                open.Tag="advice-historical-transfer";
                var details=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
                Action render=()=>{
                    open.IsEnabled=date.SelectedDate.HasValue&&date.SelectedDate.Value<=DateTime.UtcNow.Date;
                    details.Content=open.IsEnabled?HistoricalDetails(PatchAdaptation.Adapt(db,source,before,after,date.SelectedDate.Value)):
                        (FrameworkElement)T("Укажите состоявшуюся дату для просмотра опубликованных изменений.",13,Soft);
                };
                date.SelectedDateChanged+=(sender,args)=>render();
                panel.Children.Add(Gap(Field("Состояние правил на дату UTC",date),8));
                panel.Children.Add(Gap(open,8));
                panel.Children.Add(Gap(details,7));
                render();
            }
        }catch(IOException error){panel.Children.Add(Gap(T(error.Message,14,Gold)));}
        catch(InvalidDataException error){panel.Children.Add(Gap(T(error.Message,14,Gold)));}
        catch(UnauthorizedAccessException error){panel.Children.Add(Gap(T(error.Message,14,Gold)));}
        catch(DllNotFoundException){panel.Children.Add(Gap(T("SQLite для каталога патчей недоступен.",14,Gold)));}
        Page(panel);
    }

    static string AdviceBudget(AdviceOptions options,AdviceProposal proposal){
        return "Очки "+proposal.Points+" из "+options.FreePoints+" · покупки 0"+
            (options.Budget.HasValue?" из "+options.Budget.Value+" ед.":" при неизвестном бюджете")+" · платные сбросы 0.";
    }

    void AdvicePreview(Build source,AdviceOptions options,AdviceProposal proposal,Action back){
        var status=T("",13,Gold);status.Tag="advice-save-status";
        var panel=Stack(T(proposal.Group,24,Ink,true),Gap(T(proposal.Evidence,16,Gold,true),7),
            Gap(T(BuildRules.Season(BuildRules.Id(source))+" · "+AdviceBudget(options,proposal),13,Soft),6));
        if(proposal.Uncertainty!=null)panel.Children.Add(Gap(T(proposal.Uncertainty,13,Gold),7));
        bool route=options.Stage==AdviceStage.Campaign;
        panel.Children.Add(Sub(options.TargetStage.HasValue?AdviceStages[(int)options.Stage]+" → "+AdviceStages[(int)options.TargetStage.Value]:
            route?"Кампания → первые карты":options.Stage==AdviceStage.Endgame?"План для эндгейма":"План для первых карт"));
        for(int i=0;i<proposal.Steps.Length;i++){
            var step=proposal.Steps[i];
            panel.Children.Add(Gap(T((i==0?"Сейчас · ":"Следом · ")+step.Title,15,Ink,true),7));
            panel.Children.Add(T("Условие · "+step.Requirement,13,Soft));
            panel.Children.Add(T("Правило · "+step.Rule,12,Soft));
            Build intermediate;
            Reservation costs;
            var problem=BuildAdvisor.Apply(db,source,options,proposal.Steps.Take(i+1).ToArray(),out intermediate,out costs);
            if(problem==null)panel.Children.Add(T((i+1<proposal.Steps.Length?"Промежуточный резерв":"Резерв после правок")+
                " · жизнь "+Format(costs.hp*100)+"% · мана номинально "+Format(costs.mana*100)+"%. "+
                ManaReserveMeasurement.Status(intermediate,costs),12,Soft));
            else status.Text=problem;
        }
        if(options.TargetStage.HasValue&&options.TargetStage>options.Stage)
            panel.Children.Add(Gap(T("Допуск к выбранному этапу не подтверждён. Перед переходом проверьте условия шагов, резерв и общую угрозу.",13,Soft),8));
        else if(route)panel.Children.Add(Gap(T("Допуск к первым картам не проверен. Перед переходом выполните условия шагов и сверьте резерв.",13,Soft),8));
        panel.Children.Add(Gap(T(proposal.Readiness,13,Soft),6));
        if(source.scenario!=null&&source.scenario.measurement!=null)
            panel.Children.Add(Gap(T("Замер останется в исходном билде.",13,Soft),6));
        panel.Children.Add(Gap(AdviceFeedbackPanel(source,options,proposal),8));
        var save=B("Сохранить копию",()=>{status.Text=SaveAdviceCopy(source,options,proposal)??"";},true);
        save.Tag="advice-save";save.IsEnabled=status.Text=="";
        var cancel=Flat("Назад",back);cancel.Tag="advice-back";
        panel.Children.Add(Gap(status,7));
        panel.Children.Add(Gap(Row(cancel,Gap(save,0,0,0,10)),12));
        Page(Box(panel,14));
    }

    string SaveAdviceCopy(Build source,AdviceOptions options,AdviceProposal proposal){
        if(b!=source)return "Исходный билд изменился. Подберите варианты заново.";
        Build copy;
        Reservation reserve;
        var issue=BuildAdvisor.Apply(db,source,options,proposal.Steps,out copy,out reserve);
        if(issue!=null)return issue;
        copy.id=Guid.NewGuid().ToString("N");
        copy.name=source.name.Substring(0,Math.Min(110,source.name.Length))+" · совет";
        return copy.Check(db)?SaveNewBuild(copy):"Копия не прошла проверку билда.";
    }

    FrameworkElement AdviceQualityPanel(Build source,AdviceOptions options,AdviceResult result){
        var local=new AdviceQualityStore(Storage.Folder);
        string scenarioKey=AdviceQuality.Scenario(source,options);
        var report=T("",13,Soft);report.Tag="advice-quality";
        try{
            var feedback=local.Read().Where(row=>row.scenario==scenarioKey).ToArray();
            string budget=options.Budget.HasValue?result.Proposals.Count(row=>AdviceQuality.BudgetConfirmed(options,row))+
                "/"+result.Proposals.Length:"лимит не задан";
            report.Text="Пригодны по отзывам: "+feedback.Count(row=>row.suitable)+"/"+feedback.Length+
                " · в заданном бюджете: "+budget+" · с указанием правила: "+
                result.Proposals.Count(row=>AdviceQuality.HasSource(source,row))+"/"+result.Proposals.Length;
        }catch(IOException error){report.Text=error.Message;}
        catch(InvalidDataException error){report.Text=error.Message;}
        catch(ArgumentException error){report.Text=error.Message;}
        catch(InvalidOperationException error){report.Text=error.Message;}
        catch(UnauthorizedAccessException error){report.Text=error.Message;}
        var ranking=T("",13,Soft);ranking.Tag="advice-ranking";
        var fixedBuild=Storage.Clone(source);
        var fixedOptions=Storage.Clone(options);
        var check=B("Проверить порядок на тех же входах",()=>{
            var repeated=BuildAdvisor.Evaluate(db,fixedBuild,fixedOptions);
            ranking.Text=AdviceQuality.Stable(result,repeated)?
                "Порядок совпал · "+result.Proposals.Length+" вариантов на фиксированных входах.":
                "Порядок или состав изменился на тех же входах.";
        });
        check.Tag="advice-check-ranking";
        return Box(Stack(Gap(report,4),Row(Gap(check,0,8),ranking)),10);
    }

    FrameworkElement AdviceFeedbackPanel(Build source,AdviceOptions options,AdviceProposal proposal){
        var local=new AdviceQualityStore(Storage.Folder);
        var budget=Combo(new[]{"Бюджет не проверен","Бюджет соблюдён","Бюджет превышен"});budget.Tag="advice-feedback-budget";
        var result=T("",13,Soft);result.Tag="advice-feedback-status";
        Action<bool> save=suitable=>{
            try{
                bool? within=budget.SelectedIndex==0?(bool?)null:budget.SelectedIndex==1;
                local.Record(source,options,proposal,suitable,within,DateTimeOffset.UtcNow);
                string scenarioKey=AdviceQuality.Scenario(source,options);
                var votes=local.Read().Where(row=>row.scenario==scenarioKey).ToArray();
                result.Text="Отзыв сохранён здесь · пригодны "+votes.Count(row=>row.suitable)+"/"+votes.Length+
                    " · в бюджете по отзывам "+votes.Count(row=>row.withinBudget==true)+"/"+votes.Count(row=>row.withinBudget.HasValue)+".";
            }catch(IOException error){result.Text=error.Message;}
            catch(InvalidDataException error){result.Text=error.Message;}
            catch(ArgumentException error){result.Text=error.Message;}
            catch(InvalidOperationException error){result.Text=error.Message;}
            catch(UnauthorizedAccessException error){result.Text=error.Message;}
        };
        var yes=B("Пригоден",()=>save(true));yes.Tag="advice-feedback-yes";
        var no=B("Не пригоден",()=>save(false));no.Tag="advice-feedback-no";
        return Box(Stack(T("Локальная оценка совета",14,Ink,true),Gap(Row(Gap(budget,0,8),Gap(yes,0,8),no),6),Gap(result,5)),10);
    }
}
}
