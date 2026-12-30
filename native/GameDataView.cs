using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
#pragma warning disable 0649
    class TraitRecord { public int[] requires,levels; }
    class MemoryRecord { public MemoryGrade[] levels; public MemoryPool[] basePools; }
    class MemoryGrade { public int rarity,cap; public MemoryMilestone[] milestones; }
    class MemoryMilestone { public int level,trait,random; }
    class MemoryPool { public int[] rarities,dropLevel,groups; }
#pragma warning restore 0649

    void GameDataView(){
        var categories=Combo(new[]{"Все виды","Черты","Воспоминания"});
        var query=Input("",10);
        query.Tag="hero-catalog-query";
        var overview=T("",14,Gold,true);
        var status=T("",13,Soft);
        var results=new ListBox{MaxHeight=320,Tag="hero-catalog-results"};
        var details=Stack();
        var attribution=T("",13,Soft);
        var source=T("",12,Soft);
        var refresh=B("Перечитать",null);
        var metadata=Box(Stack(overview,Gap(attribution),Gap(source,6)),14);
        var patches=Flat("Снимки правил",PatchView);
        patches.Tag="nav-patches";
        var unique=Flat("Уникальные предметы",UniqueItemsView);unique.Tag="nav-unique-cache";
        var lookup=Stack(Split(T("Каталог героев",24,Ink,true),Row(patches,Gap(unique,0,0,0,8),Gap(Flat("К билду",ShowMain),0,0,0,8))),Gap(metadata,12),
            Gap(Col(new double[]{1,1,0},Gap(Field("ID записи, дерева или семейства",query),0,12),
                Field("Вид записи",categories),Gap(refresh,19,0,0,10)),12),
            Gap(status,8),Gap(results,6),Gap(Box(details,14),10));

        Action reload=()=>{
            results.Items.Clear();details.Children.Clear();
            if(categories.SelectedIndex<0)return;
            overview.Text="Локальный каталог героев";attribution.Text="";source.Text="";
            try{
                using(var reader=new GameDataReader(GameDataReader.DefaultPath)){
                    var s=reader.Active();
                    overview.Text=s.Patch+"  ·  ревизия "+s.Revision+"  ·  "+s.Lang.ToUpperInvariant()+
                        "  ·  "+s.Traits+" черт  ·  "+s.Memories+" воспоминания";
                    attribution.Text="Данные TLI Companion и SheF1k  ·  "+s.License;
                    attribution.ToolTip=s.Notice;
                    source.Text=s.Source;
                    metadata.ToolTip="Снимок "+s.Id+"\nSHA-256 ответа "+s.RawHash;
                    string kind=new[]{"","hero-traits","memories"}[categories.SelectedIndex];
                    foreach(var entry in reader.Search(s.Id,kind,query.Text.Trim())){
                        bool trait=entry.Kind=="hero-traits";
                        string subtitle=trait?"Дерево "+entry.GroupId+"  ·  открытие на уровне "+entry.Unlock:"Семейство "+entry.GroupId;
                        results.Items.Add(new ListBoxItem{Tag=entry,Content=Stack(T((trait?"Черта":"Воспоминание")+" "+entry.Id,15,Ink,true),
                            T(subtitle,12,Soft))});
                    }
                    status.Text=results.Items.Count==0?"По этому ID ничего не найдено.":
                        results.Items.Count==80?"Показаны первые 80 записей. Уточните ID или выберите вид.":"Найдено "+results.Items.Count;
                    if(results.Items.Count>0)results.SelectedIndex=0;
                }
            }catch(FileNotFoundException){
                status.Text="Файл data/heroes.sqlite не найден. Встроенный каталог и билды доступны.";
                source.Text=GameDataReader.DefaultPath;
            }catch(ArgumentException error){status.Text=error.Message;}
            catch(Exception error){status.Text="Не удалось открыть каталог героев. "+error.Message;}
        };
        results.SelectionChanged+=(sender,args)=>{
            details.Children.Clear();
            var item=results.SelectedItem as ListBoxItem;
            if(item==null)return;
            var entry=(GameDataEntry)item.Tag;
            try{
                if(entry.Kind=="hero-traits"){
                    var record=Storage.Json.Deserialize<TraitRecord>(entry.Data);
                    details.Children.Add(T("Черта "+entry.Id+"  ·  ранги "+string.Join(", ",record.levels)));
                    details.Children.Add(Gap(T(record.requires.Length==0?"Предшественников нет.":"Требуются ID "+string.Join(", ",record.requires),13,Soft),5));
                }else{
                    var record=Storage.Json.Deserialize<MemoryRecord>(entry.Data);
                    details.Children.Add(T("Воспоминание "+entry.Id+"  ·  семейство "+entry.GroupId));
                    foreach(var grade in record.levels){
                        string pools=string.Join("  ·  ",record.basePools.Where(p=>p.rarities.Contains(grade.rarity))
                            .Select(p=>p.dropLevel[0]+"–"+p.dropLevel[1]+", группы "+string.Join(", ",p.groups)));
                        string milestones=string.Join(", ",grade.milestones.Select(m=>"ур. "+m.level+
                            (m.trait>0?" +"+m.trait+" к рангу":"")+(m.random>0?" +"+m.random+" случайный аффикс":"")));
                        details.Children.Add(Gap(Stack(T("Редкость "+grade.rarity+"  ·  предел "+grade.cap,13,Gold,true),
                            T(pools,12,Soft),T(milestones,12,Soft)),6));
                    }
                }
            }catch(Exception error){details.Children.Add(T("Не удалось прочитать запись. "+error.Message,13,Red));}
        };
        refresh.Click+=(sender,args)=>reload();
        categories.SelectionChanged+=(sender,args)=>reload();
        query.TextChanged+=(sender,args)=>reload();
        reload();
        Page(lookup);
    }
}
}
