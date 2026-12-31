using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace TorchBuild {
partial class Planner {
    const string SteamLogInstructions="В игре откройте Esc → Настройки → Другое → Enable Log. Затем выйдите к выбору персонажа и зайдите снова, не закрывая игру.";
    void ImportSteam(Action back){ShowSteamJournal(SteamLogLocator.Find(),true,back);}
    void ShowSteamImport(string path){ShowSteamJournal(path,false);}

    void ShowSteamJournal(string path,bool liveSource,Action back=null){
        var label=T("",14,Soft);
        var readMode=Combo(new[]{"Архивная копия","Активный журнал"},liveSource&&path!=null?1:0);
        readMode.Tag="steam-read-mode";
        bool previewed=false;
        var issue=T("",13,Gold);
        var details=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var list=new ComboBox{Tag="steam-snapshots",Visibility=Visibility.Collapsed};
        SteamLogSnapshot[] snapshots=new SteamLogSnapshot[0];
        var save=B("Сохранить отдельным билдом",()=>{
            int index=list.SelectedIndex;
            if(index<0||index>=snapshots.Length||!snapshots[index].CanImport)return;
            issue.Text=SaveSteamImport(snapshots[index])??"";
        },true);
        save.Tag="steam-save";save.IsEnabled=false;
        var repeat=B("Сравнить с текущим билдом",()=>{
            int index=list.SelectedIndex;
            if(b!=null&&index>=0&&index<snapshots.Length)ShowSteamReimport(b,snapshots[index],Content);
        });
        repeat.Tag="steam-repeat";repeat.IsEnabled=false;
        Action<string> clear=message=>{
            snapshots=new SteamLogSnapshot[0];
            list.ItemsSource=null;
            list.Visibility=Visibility.Collapsed;
            save.IsEnabled=false;
            repeat.IsEnabled=false;
            details.Content=null;
            issue.Text=message;
        };
        list.SelectionChanged+=(sender,args)=>{
            int index=list.SelectedIndex;
            if(index<0||index>=snapshots.Length)return;
            var selected=snapshots[index];
            save.IsEnabled=selected.CanImport;
            repeat.IsEnabled=selected.CanImport&&b!=null;
            details.Content=SteamSnapshotDetails(selected);
        };
        Button preview=null;
        Button refreshCache=null;
        string manualLookup=null;
        var browse=B("Выбрать журнал .log",()=>{
            var dialog=new OpenFileDialog{Title="Выбрать локальный журнал Torchlight: Infinite",Filter="Журнал игры (*.log)|*.log",
                CheckFileExists=true,Multiselect=false};
            if(dialog.ShowDialog(this)!=true)return;
            path=dialog.FileName;
            previewed=false;
            readMode.SelectedIndex=0;
            label.Text="Выбранный журнал · "+Path.GetFileName(path);
            preview.IsEnabled=true;
            clear("");
        });
        browse.Tag="steam-browse";
        Action load=async ()=>{
            if(path==null)return;
            string requested=path;
            bool live=readMode.SelectedIndex==1;
            previewed=true;
            clear("Чтение журнала…");
            preview.IsEnabled=false;browse.IsEnabled=false;readMode.IsEnabled=false;refreshCache.IsEnabled=false;
            SteamLogScan scan=null;
            string error=null,lookup=manualLookup;
            manualLookup=null;
            try{
                var cached=itemCache.Current;
                scan=await Task.Run(()=>SteamLogImport.ScanWithCache(db,requested,live,cached)).ConfigureAwait(false);
                if(lookup==null&&scan.Snapshots.Any(snapshot=>snapshot.MissingUniqueIds)&&itemCache.Enabled){
                    var refreshed=await itemCache.Refresh(false).ConfigureAwait(false);
                    lookup=refreshed.Message;
                    if(itemCache.Current!=cached)
                        scan=await Task.Run(()=>SteamLogImport.ScanWithCache(db,requested,live,itemCache.Current)).ConfigureAwait(false);
                }
            }catch(IOException){
                error="Журнал недоступен. Выберите локальный файл .log и повторите.";
            }catch(UnauthorizedAccessException){
                error="Нет доступа к журналу. Выберите доступный локальный файл .log.";
            }catch(SecurityException){
                error="Нет доступа к журналу. Выберите доступный локальный файл .log.";
            }catch(InvalidDataException){
                error="Выберите локальный файл с расширением .log.";
            }
            if(Dispatcher.HasShutdownStarted)return;
            Dispatcher.Invoke(()=>{
                preview.IsEnabled=true;browse.IsEnabled=true;readMode.IsEnabled=true;refreshCache.IsEnabled=true;
                if(error!=null){issue.Text=error;return;}
                var summary=new List<string>();
                if(scan.Headers==0)summary.Add("В журнале нет снимка персонажа (GetPlayerData).");
                else if(scan.Snapshots.Count==0)summary.Add("В журнале нет завершённого снимка персонажа.");
                else if(!scan.Snapshots.Any(snapshot=>snapshot.CanImport))summary.Add("Ни один снимок не содержит подтверждённые специализацию и уровень.");
                if(scan.Incomplete>0)summary.Add("Незавершённые снимки: "+scan.Incomplete+".");
                if(scan.Oversized>0)summary.Add("Снимки сверх предела 8 МиБ: "+scan.Oversized+".");
                if(scan.TailOnly)summary.Add("Проверены последние 64 МиБ журнала.");
                if(scan.Hidden>0)summary.Add("Показаны 200 последних завершённых снимков.");
                if(lookup!=null)summary.Add(lookup);
                if(scan.Snapshots.Count==0)summary.Add(SteamLogInstructions);
                issue.Text=string.Join("\n",summary);
                snapshots=scan.Snapshots.Reverse().ToArray();
                if(snapshots.Length==0)return;
                list.ItemsSource=snapshots.Select(snapshot=>(snapshot.Stamp.HasValue?
                    snapshot.Stamp.Value.ToString("dd.MM.yyyy HH:mm:ss",CultureInfo.InvariantCulture):"Время не указано")+
                    " · "+snapshot.HeroLabel(db)+(snapshot.CanImport?"":" · неполный")).ToArray();
                list.Visibility=Visibility.Visible;
                int firstValid=Array.FindIndex(snapshots,snapshot=>snapshot.CanImport);
                list.SelectedIndex=Math.Max(0,firstValid);
            });
        };
        preview=B("Предпросмотр",load);
        refreshCache=Flat("Обновить кэш предметов",async ()=>{
            refreshCache.IsEnabled=false;preview.IsEnabled=false;browse.IsEnabled=false;readMode.IsEnabled=false;
            clear("Проверка каталога TLI Companion…");
            var result=await itemCache.Refresh(true);
            if(path!=null){manualLookup=result.Message;load();}
            else{
                issue.Text=result.Message;refreshCache.IsEnabled=true;browse.IsEnabled=true;readMode.IsEnabled=true;
            }
        });
        refreshCache.Tag="steam-unique-refresh";
        readMode.SelectionChanged+=(sender,args)=>{
            clear("");
            if(previewed&&preview.IsEnabled)load();
        };
        preview.Tag="steam-preview";preview.IsEnabled=path!=null;
        label.Text=path==null?"Автоматически журнал Steam не найден. Выберите текущий или архивный .log.":
            (liveSource?"Журнал установленной Steam-версии · ":"Выбранный журнал · ")+Path.GetFileName(path);
        issue.Tag="steam-import-status";
        var cancel=Flat(back==null?"Отмена":"Назад к способам импорта",back??ShowMain);cancel.Tag="steam-import-back";
        var instructions=T(SteamLogInstructions,13,Soft);instructions.Tag="steam-log-instructions";
        Page(Stack(Split(T("Импорт из Steam",24,Ink,true),cancel),Gap(instructions,8),Gap(label,8),
            Gap(Row(Gap(browse,0,8),Gap(readMode,0,8),Gap(preview,0,8),save),12),Gap(Row(Gap(refreshCache,0,8),repeat),6),
            Gap(issue,10),Gap(list,8),Gap(details,10)));
    }

    FrameworkElement SteamSnapshotDetails(SteamLogSnapshot selected){
        var panel=Stack(T(selected.HeroLabel(db),18,Ink,true),
            Gap(T(selected.Level>0?"Уровень "+selected.Level:"Уровень не подтверждён",13,Soft),5),Sub("Покрытие"));
        for(int i=0;i<SteamReimport.Sections.Length;i++)panel.Children.Add(T(SteamReimport.Sections[i]+" · "+SteamSectionStatus(selected.Coverage[i]),12,Soft));
        panel.Children.Add(Sub("Навыки и поддержки"));
        for(int i=0;i<selected.Skills.Length;i++){
            var skill=selected.Skills[i];
            if(i==5)panel.Children.Add(Sub("Пассивные навыки"));
            panel.Children.Add(T((i+1)+". "+(skill==null?"Нет подтверждённых данных":skill.name+" · ур. "+skill.level),13));
            if(skill!=null)foreach(var link in skill.links.Where(value=>value!=null))
                panel.Children.Add(T("    "+db.mechanics.Find(link.id).name+" · ур. "+link.level,12,Soft));
            foreach(var gap in selected.PassiveGaps.Where(issue=>issue.slot==i))
                panel.Children.Add(T("    "+gap.Describe(),12,Gold));
        }
        panel.Children.Add(Sub("Экипировка"));
        for(int position=0;position<selected.Gear.Length;position++){
            string item=selected.GearLabels[position];
            if(item==null)continue;
            var gear=selected.Gear[position];
            string status=gear==null?"пропущен":gear.IsSteamReference()?gear.ReferenceNotice():
                "ур. предмета "+gear.ilvl+(gear.picks.Count>0?" · аффиксов "+gear.picks.Count:"");
            panel.Children.Add(T(Rules.Slots[position]+" · "+item+" · "+status,13));
            var source=gear==null?null:gear.Source(db);
            if(source!=null&&source.variants!=null)
                foreach(string line in gear.Lines(db))panel.Children.Add(T("    "+line,12,Soft));
        }
        panel.Children.Add(Sub("Питомцы"));
        for(int position=0;position<selected.Pacts.Length;position++){
            var choice=selected.Pacts[position];
            string status;
            if(choice==null)status=selected.PactSlotIssues[position]??"нет подтверждённых данных";
            else{
                var pet=db.pactspirits.Find(choice.id);
                status=pet.name+" · "+Pactspirits.RankLabel(choice)+" · "+
                    (pet.category==Pactspirits.Loot?"трофейные узлы активны":
                        choice.allocationUnknown?"очки неизвестны":"боевые очки "+choice.allocated);
                if(selected.PactPointBounds[position]!=null)
                    status+=" · подтверждённая граница активных узлов "+selected.PactPointBounds[position];
                if(choice.destinies!=null)status+=" · Судеб распознано: "+choice.destinies.Length;
                if(choice.destinyUnknown!=null)status+=" · Судьбы части узлов неизвестны";
            }
            panel.Children.Add(T((position<3?"Боевой":"Трофейный")+" слот "+(position+1)+" · "+status,13));
        }
        panel.Children.Add(Sub("Черты и воспоминания"));
        if(selected.CanImport){
            var path=db.traits.paths[db.heroes[selected.Hero][selected.Trait+2]];
            foreach(var id in selected.Progress.selected)panel.Children.Add(T(path.Find(id).name,13));
            for(int i=1;i<selected.Progress.memories.Length;i++){
                var memory=selected.Progress.memories[i];
                if(memory==null)continue;
                panel.Children.Add(T("Воспоминание "+i+" · "+HeroMemory.Grades[memory.grade]+" · ур. "+memory.ilvl+
                    " · ранг черты "+memory.Rank(db.traits),13));
                foreach(var roll in memory.rolls.Where(value=>value!=null))
                    panel.Children.Add(T("    "+roll.Apply(db.traits.byId[roll.id].desc),12,Soft));
            }
        }
        panel.Children.Add(Sub("Таланты · "+selected.Trees.Sum(tree=>tree.Points())+" / "+TalentPlan.DefaultBudget));
        foreach(var tree in selected.Trees.Where(value=>value.id>=0)){
            panel.Children.Add(T(db.trees[tree.id].name+" · "+tree.Points()+" очков",13));
            foreach(var major in tree.major.Where(value=>value!=""))panel.Children.Add(T("    "+major,12,Soft));
        }
        if(selected.Warnings.Count>0)panel.Children.Add(Gap(T(string.Join("\n",selected.Warnings),13,Gold),8));
        panel.Children.Add(Sub("Вне пилота"));
        panel.Children.Add(T("Отдельные сезонные эффекты, ручные профили DPS и боевые сценарии пока не переносятся.",13,Soft));
        return Box(panel,14);
    }

    string SaveSteamImport(SteamLogSnapshot snapshot){
        try{return SaveNewBuild(snapshot.CreateBuild(db));}
        catch(InvalidDataException){return "Этот снимок не прошёл проверку билда.";}
    }

    static string SteamSectionStatus(SteamCoverage state){
        return state==SteamCoverage.Supported?"подтверждено":state==SteamCoverage.Partial?"частично":"нет сведений";
    }

    FrameworkElement SteamSectionDifference(Build source,Build incoming,SteamLogSnapshot snapshot,int section,bool manual){
        bool complete=snapshot.Coverage[section]==SteamCoverage.Supported;
        var labels=SteamReimport.Slots(section);
        var before=SteamReimport.Describe(source,section,db);
        var after=SteamReimport.Describe(incoming,section,db);
        var panel=Stack();
        if(manual){
            var note=T("Ручные изменения: раздел отличается от предыдущего импорта. По умолчанию сохраняется текущий раздел.",12,Gold);
            note.Tag="steam-repeat-manual-"+section;
            panel.Children.Add(Gap(note,5));
        }
        if(complete){
            var equal=Enumerable.Range(0,labels.Length).Where(slot=>before[slot]==after[slot]).ToArray();
            foreach(int slot in Enumerable.Range(0,labels.Length).Except(equal)){
                var change=T(labels[slot]+"\nТекущий билд: "+(before[slot]??"пусто")+
                    "\nНовый снимок: "+(after[slot]??"пусто"),12,Soft);
                change.Tag="steam-repeat-change-"+section;
                panel.Children.Add(Gap(change,6));
            }
            if(equal.Length==labels.Length&&SteamReimport.Hash(source,section)!=SteamReimport.Hash(incoming,section)){
                var detail=T("Отображаемые значения совпадают. Служебные данные раздела различаются.",12,Soft);
                detail.Tag="steam-repeat-change-"+section;panel.Children.Add(Gap(detail,6));
            }else if(equal.Length>0){
                var note=T("Без изменений: "+string.Join(", ",equal.Select(slot=>labels[slot]))+".",12,Soft);
                note.Tag="steam-repeat-unchanged-"+section;panel.Children.Add(Gap(note,6));
            }
        }else{
            var unknown=T("Неизвестно или пропущено: раздел не подтверждён целиком. Текущие данные сохранятся.",12,Gold);
            unknown.Tag="steam-repeat-unknown-"+section;panel.Children.Add(Gap(unknown,6));
            for(int slot=0;slot<labels.Length;slot++)if(after[slot]!=null)
                panel.Children.Add(Gap(T("Доступно для сверки · "+labels[slot]+"\nТекущий билд: "+(before[slot]??"пусто")+
                    "\nИз журнала: "+after[slot],12,Soft),5));
        }
        IEnumerable<string> gaps=Enumerable.Empty<string>();
        if(section==1)gaps=snapshot.PassiveGaps.Select(gap=>gap.Describe());
        if(section==2)gaps=snapshot.GearCoverage.SelectMany((slot,index)=>(slot??new GearCoverageIssue[0])
            .Select(gap=>GearCoverage.Describe(index,gap)));
        if(section==5)gaps=snapshot.PactSlotIssues.Select((issue,index)=>issue==null?null:labels[index]+" · "+issue)
            .Where(issue=>issue!=null);
        foreach(string gap in gaps)panel.Children.Add(Gap(T(gap,12,Gold),4));
        return panel;
    }

    void ShowSteamReimport(Build source,SteamLogSnapshot snapshot,object back){
        Build incoming;
        try{incoming=snapshot.CreateBuild(db);}
        catch(InvalidDataException){return;}
        var rows=Stack(T("Повторный импорт Steam",24,Ink,true),
            Gap(T("Сравните разделы. Выбранные данные сохранятся отдельной копией текущего билда.",13,Soft),6));
        var issue=T("",13,Gold);
        var choices=new CheckBox[SteamReimport.Sections.Length];
        var save=B("Сохранить копию с выбранными разделами",()=>{
            var candidate=SteamReimport.Merge(source,incoming,choices.Select(choice=>choice.IsChecked==true).ToArray(),db);
            issue.Text=candidate!=null?SaveNewBuild(candidate)??"": "Выбранные разделы несовместимы друг с другом. Уточните выбор.";
        },true);
        save.Tag="steam-repeat-save";
        bool same=SteamReimport.Matches(source,incoming);
        if(!same)issue.Text="Специализация или правила различаются. Снимок можно сохранить отдельным билдом из окна импорта.";
        Action available=()=>save.IsEnabled=same&&choices.Any(choice=>choice!=null&&choice.IsChecked==true);
        for(int i=0;i<choices.Length;i++){
            string prior=source.steamBaseline==null?null:source.steamBaseline[i];
            bool conflict=prior!=null&&prior!=SteamReimport.Hash(source,i);
            bool complete=snapshot.Coverage[i]==SteamCoverage.Supported;
            choices[i]=DamageToggle(SteamReimport.Sections[i]+" · "+SteamSectionStatus(snapshot.Coverage[i])+
                (conflict?" · есть ручные изменения":prior==null?" · нет предыдущего импорта":""),same&&complete&&prior!=null&&!conflict,
                _=>available());
            choices[i].Tag="steam-repeat-section-"+i;choices[i].IsEnabled=same&&complete;
            rows.Children.Add(Gap(Box(Stack(choices[i],SteamSectionDifference(source,incoming,snapshot,i,conflict)),10),6));
        }
        available();
        var cancel=Flat("Назад",()=>Content=back);cancel.Tag="steam-repeat-back";
        if(snapshot.Warnings.Count>0)rows.Children.Add(Gap(Box(Stack(T("Пропуски и предупреждения журнала",14,Gold,true),
            Gap(T(string.Join("\n",snapshot.Warnings.Distinct()),12,Soft),6)),10),6));
        rows.Children.Add(Gap(issue,7));rows.Children.Add(Gap(Row(Gap(cancel,0,8),save),10));
        Page(rows);
    }
}
}
