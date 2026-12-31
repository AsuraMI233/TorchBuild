#if TEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TorchBuild {
partial class Planner {
    static void CheckSteamImport(Catalog catalog,Planner plan,string mode){
        string folder=Path.Combine(Storage.Folder,"steam-import");
        Directory.CreateDirectory(folder);
        string log=Path.Combine(folder,"archive.log");
        string first=Login("8003","97")+Dressed("1","1","7349_item-a","20")+
            "+player+CharacterName [private-character]\n+player+AccountId [private-account]\n";
        string layout=Layout("1","1","7054_item-b")+Inventory("1","7054_item-b","18");
        string second=Login("15002","88")+layout;
        string carino=Login("2003","90")+Dressed("1","1","7173_item-c","17")+Dressed("2","2","7018","14");
        string seiki=Login("18001","55");
        File.WriteAllText(log,first+"end\n"+second+"end\n"+carino+"end\n"+seiki+"end\n");
        using(var open=new FileStream(log,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete)){
            var scan=SteamLogImport.Scan(catalog,log,false);
            var snaps=scan.Snapshots.ToArray();
            Assert(scan.Headers==4&&snaps.Length==4&&snaps[0].Stamp.HasValue&&snaps[0].Stamp.Value.Millisecond==456,
                "all login timestamps and isolated snapshots");
            Assert(snaps[0].HeroLabel(catalog).Contains("Последний")&&snaps[0].Level==97&&
                snaps[0].Skills[0].name=="Ищущая ледяная стрела"&&snaps[0].Skills[0].level==20,"Youga equipped skill");
            Assert(snaps[1].HeroLabel(catalog).Contains("Непорочный клинок")&&snaps[1].Skills[0].name=="Морозный шип"&&
                snaps[1].Skills[0].level==18,"Rosa layout and inventory resolution");
            var rosa=snaps[1].CreateBuild(catalog);
            Assert(rosa.damage.ss14.skillId==DamageSkills.FrostSpike&&rosa.damage.ss14.frostbite==null&&
                rosa.damage.ss14.hits==null&&rosa.Check(catalog)&&snaps[0].CreateBuild(catalog).damage==null,
                "only the verified imported Frost Spike receives an automatic partial profile");
            CheckSavedSteamProfile(catalog,folder,rosa);
            Assert(snaps[2].HeroLabel(catalog).Contains("Адепт боевого огня")&&snaps[2].Skills[0].name=="Пылающий снаряд"&&
                snaps[2].Skills[1].name=="Водоворот","Carino and Sweep IDs");
            Assert(snaps[3].HeroLabel(catalog).Contains("Верхняя нота лакрицы")&&snaps[3].CanImport&&
                snaps[3].Skills.All(skill=>skill==null),"Seiki does not inherit skills from a different snapshot");
        }

        string malformed=Path.Combine(folder,"incomplete.log");
        File.WriteAllText(malformed,Login("8003","97")+
            Dressed("1","1","7349_first","20")+Layout("1","1","7054_conflict")+
            Dressed("2","2","900000_uncatalogued","20")+Dressed("3","3","7018","21")+
            "+skills+skills+...\nend\n"+Login("8003",null)+"end\n"+Login("99999","90")+"end\n"+Login("8003","97"));
        var partial=SteamLogImport.Scan(catalog,malformed,true);
        var rows=partial.Snapshots.ToArray();
        Assert(partial.Headers==4&&partial.Incomplete==2&&rows.Length==2&&rows.All(snapshot=>!snapshot.CanImport),
            "live mode rejects truncated trees and the unfinished tail");
        var archive=SteamLogImport.Scan(catalog,malformed,false).Snapshots.First();
        Assert(archive.CanImport&&archive.Skills.All(skill=>skill==null)&&archive.Warnings.Any(warning=>warning.Contains("противоречивые"))&&
            archive.Warnings.Any(warning=>warning.Contains("неизвестный активный"))&&
            archive.Warnings.Any(warning=>warning.Contains("уровень навыка"))&&
            archive.Warnings.Any(warning=>warning.Contains("обрезанные ветки")),"archive surfaces partial fields with separate warnings");
        string utf16=Path.Combine(folder,"unicode.log");
        File.WriteAllText(utf16,first,Encoding.Unicode);
        Assert(SteamLogImport.Scan(catalog,utf16,false).Snapshots.Single().Skills[0].level==20,
            "complete archived UTF-16 dump at EOF");
        Assert(SteamLogImport.Scan(catalog,utf16,true).Incomplete==1,"same EOF in a live file remains pending");
        string tooLong=Path.Combine(folder,"large.log");
        File.WriteAllText(tooLong,Login("8003","97")+"+ignored ["+new string('x',SteamLogImport.SnapshotLimit)+"]\nend\n"+second+"end\n");
        var bounded=SteamLogImport.Scan(catalog,tooLong,false);
        Assert(bounded.Oversized==1&&bounded.Snapshots.Single().Skills[0].name=="Морозный шип",
            "oversized dump is skipped without losing the next dump");
        string empty=Path.Combine(folder,"no-snapshot.log");
        File.WriteAllText(empty,"LogInit: normal startup\n+player+HeroPurchaseId [8003]\n");
        Assert(SteamLogImport.Scan(catalog,empty,false).Headers==0,"tree without login header is not a snapshot");
        CheckSteamLocator(folder);
        CheckSteamExpansion(catalog,folder,plan);
        CheckSteamUniques(catalog,folder,plan);
        CheckSteamPacts(catalog,folder,plan);

        var before=File.ReadAllText(Storage.FileName);
        int count=plan.lib.builds.Count;
        plan.ShowSteamImport(empty);plan.UpdateLayout();
        ClickTag(plan,"steam-preview");
        WaitForSteamPreview(plan);
        Assert(!SteamButton(plan,"steam-save").IsEnabled&&Find<TextBlock>(plan)
            .Any(text=>text.Tag as string=="steam-import-status"&&text.Text.Contains("Enable Log"))&&
            plan.lib.builds.Count==count&&File.ReadAllText(Storage.FileName)==before,"missing snapshot shows guidance without saving");
        plan.ShowSteamImport(log);plan.UpdateLayout();
        ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
        var choices=Find<ComboBox>(plan).Single(control=>control.Tag as string=="steam-snapshots");
        choices.SelectedIndex=3;plan.UpdateLayout();
        Assert(SteamButton(plan,"steam-save").IsEnabled&&Find<TextBlock>(plan).Any(text=>text.Text.Contains("Ищущая ледяная стрела")),
            "preview lists selected snapshot skills");
        Press(plan,"Отмена");
        Assert(plan.lib.builds.Count==count&&File.ReadAllText(Storage.FileName)==before,"cancel does not create a build");
        plan.ShowSteamImport(log);plan.UpdateLayout();
        ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
        Find<ComboBox>(plan).Single(control=>control.Tag as string=="steam-snapshots").SelectedIndex=3;
        ClickTag(plan,"steam-save");
        var imported=plan.b;
        var after=Storage.Open(catalog);
        Assert(after.builds.Count==count+1&&after.builds[0].id==imported.id&&after.builds[0].version==6&&
            after.builds[0].skills[0].level==20,"confirmed import reopens as a separate build");
        string written=File.ReadAllText(Storage.FileName);
        // The compact library JSON has a single top-level array, followed by the current index.
        int oldStart=before.IndexOf('[')+1;
        string oldBuilds=before.Substring(oldStart,before.LastIndexOf(']')-oldStart);
        Assert(written.Substring(0,written.LastIndexOf(']')).EndsWith(","+oldBuilds,StringComparison.Ordinal),
            "previous build JSON is identical on disk after import");
        Assert(!written.Contains("private-account")&&!written.Contains("private-character")&&!written.Contains("7349_item-a")&&
            !written.Contains("archive.log"),"saved build omits journal, name, account and instance IDs");
        string oldFolder=Storage.Folder;
        var actualSelection=plan.b;
        try{
            Storage.Folder=empty; // A file cannot contain the library directory.
            Assert(plan.SaveSteamImport(SteamLogImport.Scan(catalog,log,false).Snapshots.First())!=null&&
                plan.lib.builds.Count==count+1&&plan.b==actualSelection,"write failure leaves in-memory library intact");
        }finally{Storage.Folder=oldFolder;}
        Assert(File.ReadAllText(Storage.FileName)==written,"write failure leaves existing disk library intact");
        Console.WriteLine("OK Steam import: VDF, isolated dumps, supported IDs, bounds, WPF preview, cancel, privacy and rollback ("+mode+")");
    }

    static Button SteamButton(Planner plan,string tag){return Find<Button>(plan).Single(x=>x.Tag as string==tag);}

    static void CheckSteamPacts(Catalog catalog,string folder,Planner plan){
        const string slots="+ContractInfosV2+ContractDatas";
        const string ranks="+ServantInfos+servantData";
        const string points="+ContractInfosV2+pointDatas";
        var fixture=new StringBuilder();
        int index=0;
        Action<string,string,string> add=(path,key,value)=>fixture.Append(path).Append('+').Append(key)
            .Append(" [").Append(value).Append("]\n");
        Action<string,int,string,string> field=(path,row,key,value)=>add(path+"+"+row,key,value);
        Action<int,int> equip=(slot,id)=>{
            int row=++index;
            field(slots,row,"areaId",slot.ToString());field(slots,row,"servantId",id.ToString());
        };
        Action<int,string> rank=(id,star)=>{
            int row=++index;
            field(ranks,row,"servantId",id.ToString());
            if(star!=null)field(ranks,row,"starLevel",star);
        };
        Action<int,bool,string> point=(id,active,variant)=>{
            int row=++index;
            field(points,row,"contractPointId",id.ToString());
            field(points,row,"isActive",active?"true":"false");field(points,row,"selectContract",variant);
        };
        fixture.Append(Login("8003","97")).Append(Dressed("1","1","7349","20"));
        equip(1,21220);equip(2,21210);equip(3,1130);equip(4,21130);equip(5,19320);equip(6,0);
        rank(21220,"0");rank(21210,null);rank(1130,"1");rank(21130,"5");rank(19320,"6");
        point(101,true,"1");point(102,true,"1");point(107,true,"1");point(111,true,"2");
        point(201,true,"1");point(304,true,"1"); // A gap cannot confirm points for slot 3.
        fixture.Append("end\n").Append(Login("8003","97"));
        equip(1,21220);equip(2,21210);equip(3,1130);rank(21210,"2");
        point(101,true,"1");point(201,true,"1");fixture.Append(points).Append("+...\n");
        fixture.Append("end\n").Append(Login("8003","97"));
        equip(1,21220);equip(2,21220);equip(3,1130);equip(3,2330);equip(4,21210);equip(5,999999);equip(7,6320);
        fixture.Append("end\n").Append(Login("8003","97"));
        equip(1,21220);rank(21220,"2");rank(21220,"4");
        foreach(int node in catalog.pactspirits.Find(21220).order.Take(Pactspirits.CombatPoints))point(100+node,false,"0");
        fixture.Append("end\n").Append(Login("8003","97"));
        equip(1,21220);rank(21220,"2");point(101,true,"1");point(0,true,"1");
        fixture.Append("end\n").Append(Login("8003","97")).Append("end\n");
        string file=Path.Combine(folder,"pacts.log");
        File.WriteAllText(file,fixture.ToString());

        var snapshots=SteamLogImport.Scan(catalog,file,false).Snapshots.ToArray();
        var first=snapshots[0].CreateBuild(catalog);
        Assert(first.Check(catalog)&&first.pacts[0].rank==1&&!first.pacts[0].rankUnknown&&
            first.pacts[0].allocated==3&&!first.pacts[0].allocationUnknown&&first.pacts[1].rankUnknown&&
            first.pacts[1].allocated==1&&!first.pacts[1].allocationUnknown&&first.pacts[2].rank==2&&
            first.pacts[2].allocationUnknown&&first.pacts[3].rank==6&&!first.pacts[3].allocationUnknown&&
            first.pacts[4].rankUnknown&&first.pacts[5]==null&&snapshots[0].PactSlotIssues[5]=="пусто по журналу",
            "Steam pet slot, rank, active prefix, gaps, destiny exclusion and explicit empty slot");
        Assert(Pactspirits.CombatEffects(first,catalog.pactspirits).Select(x=>x.Pet.id).Distinct().SequenceEqual(new[]{21220}),
            "unknown rank or allocation prevents all combat bonuses for that pet");
        var cut=snapshots[1].CreateBuild(catalog);
        Assert(cut.pacts[0].rankUnknown&&cut.pacts[1].rank==3&&cut.pacts.Take(3).All(choice=>choice.allocationUnknown)&&
            !Pactspirits.CombatEffects(cut,catalog.pactspirits).Any(),"truncated points and no rank carried across sessions");
        Assert(snapshots[2].CreateBuild(catalog).pacts==null&&
            snapshots[2].PactSlotIssues[0].Contains("повторяется")&&snapshots[2].PactSlotIssues[2].Contains("несколько")&&
            snapshots[2].PactSlotIssues[3].Contains("категория")&&
            snapshots[2].PactSlotIssues[4].Contains("отсутствует в каталоге")&&
            snapshots[2].Warnings.Any(text=>text.Contains("номера слота 1–6")),"duplicates, category, unknown ID and invalid slot are reported");
        var zero=snapshots[3].CreateBuild(catalog).pacts[0];
        Assert(zero.rankUnknown&&zero.allocated==0&&!zero.allocationUnknown&&
            snapshots[4].CreateBuild(catalog).pacts[0].allocationUnknown&&snapshots[5].CreateBuild(catalog).pacts==null,
            "duplicate rank is unknown, explicit zero is known, malformed points block allocation and missing branch stays absent");
        first.pacts[1].rank=2;Assert(!first.Check(catalog),"unknown rank requires the technical rank 1");
        first.pacts[1].rank=1;first.pacts[2].allocated=1;Assert(!first.Check(catalog),"unknown points require the technical zero");

        plan.ShowSteamImport(file);plan.UpdateLayout();
        ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
        Find<ComboBox>(plan).Single(control=>control.Tag as string=="steam-snapshots").SelectedIndex=snapshots.Length-1;
        plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("ранг неизвестен"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("очки неизвестны"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("пусто по журналу")),"Steam preview makes unknowns and explicit empty slots visible");
        ClickTag(plan,"steam-save");
        var saved=Storage.Open(catalog).builds[0];
        string exported=Path.Combine(folder,"pacts-export.json");
        File.WriteAllText(exported,Storage.Json.Serialize(saved));
        var reopened=Storage.Import(exported,catalog);
        Assert(saved.id!=reopened.id&&reopened.pacts[1].rankUnknown&&reopened.pacts[2].allocationUnknown&&reopened.pacts[4].rankUnknown,
            "save, open and JSON import preserve unknown flags");
        ClickTag(plan,"nav-pacts");
        Assert(Find<TextBlock>(PactControl<Button>(plan,"pact-slot-2")).Any(text=>text.Text.Contains("ранг неизвестен"))&&
            Find<TextBlock>(PactControl<Button>(plan,"pact-slot-3")).Any(text=>text.Text.Contains("боевые очки неизвестны"))&&
            Find<TextBlock>(PactControl<Button>(plan,"pact-slot-5")).Any(text=>text.Text.Contains("ранг неизвестен")),
            "pet slot cards show unknown rank and points from a partial Steam import");
        ClickTag(plan,"pact-slot-5");
        Assert(Find<ComboBox>(plan).Single(control=>control.Tag as string=="pact-rank").SelectedIndex==-1&&
            !Find<TextBlock>(plan).Any(text=>(text.Tag as string??"").StartsWith("pact-effect-")),
            "unknown loot rank displays no effect values");
        ClickTag(plan,"pact-slot-2");
        Find<ComboBox>(plan).Single(control=>control.Tag as string=="pact-rank").SelectedIndex=0;
        ClickTag(plan,"pact-slot-3");ClickTag(plan,"pact-confirm-zero");
        ClickTag(plan,"pact-save");
        saved=Storage.Open(catalog).builds[0];
        Assert(!saved.pacts[1].rankUnknown&&saved.pacts[1].rank==1&&saved.pacts[1].allocated==1&&
            !saved.pacts[2].allocationUnknown&&saved.pacts[2].allocated==0&&saved.pacts[4].rankUnknown,
            "explicit C1 and zero confirm independently and leave other unknowns intact");
        Assert(plan.SaveSteamImport(snapshots[1])==null,"truncated pet data can still be saved");
        plan.UpdateLayout();
        ClickTag(plan,"nav-pacts");ClickTag(plan,"pact-node-1");ClickTag(plan,"pact-save");
        var afterAllocation=Storage.Open(catalog).builds[0].pacts[0];
        Assert(afterAllocation.allocated==1&&!afterAllocation.allocationUnknown&&afterAllocation.rankUnknown,
            "manually allocating a combat point confirms the chain without inventing a rank");
        Console.WriteLine("OK Steam pets: slots, complete prefix, partial ranks, truncation, isolation, flags, preview and manual confirmation");
    }

    static void CheckSavedSteamProfile(Catalog catalog,string folder,Build current){
        current.gear[4]=Gear.From(catalog.items["Rusted_Bronze_Sword"]);
        current.gear[9]=Gear.From(catalog.items["Rusted_Bronze_Sword"]);
        current.@base["multi"]=319;
        current.damage=DamageSkills.ImportedSpikeProfile(catalog,current);
        var old=Storage.Clone(current);
        old.damage=null;
        old.name="Переименованный импорт";
        old.notes=SteamLogSnapshot.NotesMarker+"\r\nСобственные заметки";
        var manual=Storage.Clone(old);manual.damage=new DamageProfile{weapon=false,critMultiplier=250};
        var similar=Storage.Clone(old);similar.notes=SteamLogSnapshot.NotesMarker+" Текст на той же строке.";
        var unmarked=Storage.Clone(old);unmarked.notes="Мои заметки без исходного маркера";
        var different=Storage.Clone(old);different.skills[0]=new Skill{name="Водоворот",level=20};
        var originalSchema=Storage.Clone(old);originalSchema.version=5;
        var manualSnapshot=Storage.Clone(old);manualSnapshot.baseMode="legacyManual";
        var builds=new List<Build>{old,manual,similar,unmarked,different,originalSchema,manualSnapshot};
        foreach(var build in builds.Skip(1))build.id=Guid.NewGuid().ToString("N");
        var previousFolder=Storage.Folder;
        try{
            Storage.Folder=Path.Combine(folder,"saved-spike");
            Storage.Save(new Library{builds=builds});
            byte[] before=File.ReadAllBytes(Storage.FileName);
            var library=Storage.Open(catalog);
            Assert(library.builds.Select(b=>b.id).SequenceEqual(builds.Select(b=>b.id)),"opening creates no duplicate or replacement ID");
            Assert(library.builds[0].damage.ss14.skillId==DamageSkills.FrostSpike&&library.builds[0].damage.critMultiplier==319&&
                library.builds[0].damage.autoCritMultiplier,
                "schema-6 Steam marker restores D25 profile even after rename or appended notes");
            var expected=DamageCalculator.Evaluate(catalog,current)[0];
            var actual=DamageCalculator.Evaluate(catalog,library.builds[0])[0];
            Assert(actual.CardMode&&actual.Stats["dps"]>0,"old Steam import has a working card calculation");
            Near(actual.Stats["dps"],expected.Stats["dps"],"old Steam import uses the current D25 calculation");
            Assert(Storage.Json.Serialize(library.builds[1].damage)==Storage.Json.Serialize(manual.damage)&&
                library.builds.Skip(2).All(b=>b.damage==null),"explicit profile, non-marker notes, other skill, original v5 and legacy mode are preserved");
            Assert(File.ReadAllBytes(Storage.FileName).SequenceEqual(before)&&!File.Exists(Storage.FileName+".bak"),
                "schema-6 open performs no writes");
        }finally{Storage.Folder=previousFolder;}
    }

    static void CheckSteamUniques(Catalog catalog,string folder,Planner plan){
        const string item="+bag+wearItems+1+Item";
        const string necklace="+bag+wearItems+1+Index [5]\n"+item+"+BaseId [4532]\n"+
            item+"+UniqueItmId [113281]\n"+item+"+Level [85]\n";
        Func<int,string,int,string> affix=(index,id,value)=>item+"+Prefix+"+index+"+Id ["+id+"]\n"+
            item+"+Prefix+"+index+"+DynArgs+1 ["+value+"]\n";
        string prefix=Login("15002","97");
        string file=Path.Combine(folder,"unique.log");
        string ordinary=necklace+affix(1,"51528111",40)+affix(2,"51528121",1)+affix(3,"51528131",1);
        string enhanced=ordinary.Replace("51528111","51528110").Replace(affix(3,"51528131",1),affix(3,"51528130",2));
        string unverified="+bag+wearItems+1+Index [1]\n"+item+"+BaseId [3709]\n"+
            item+"+UniqueItmId [112206]\n"+item+"+Level [85]\n"+affix(1,"51420611",600)+
            affix(2,"51420630",91)+item+"+Prefix+3+Id [52420650]\n"+affix(4,"52420661",12)+
            item+"+Prefix+4+DynArgs+2 [25]\n";
        var fixtures=new[]{ordinary,enhanced,enhanced.Replace("[40]","[39]"),
            enhanced.Replace("51528110","51420630").Replace("[40]","[91]"),unverified};
        File.WriteAllText(file,string.Concat(fixtures.Select(fixture=>prefix+fixture+"end\n")));
        var snapshots=SteamLogImport.Scan(catalog,file,false).Snapshots.ToArray();
        var builds=snapshots.Select(s=>s.CreateBuild(catalog)).ToArray();
        var normal=builds[0].gear[5];var upgraded=builds[1].gear[5];
        const string fixedEffect="На каждый пустой слот для пассивного навыка дает +2 к уровню основного навыка";
        Assert(normal.rolls.All(roll=>roll.id=="")&&normal.Lines(catalog).Contains("+40 ко всем параметрам")&&
            upgraded.rolls[0].id=="51528110"&&upgraded.rolls[0].values.Single()==40&&
            upgraded.rolls[2].id=="51528130"&&upgraded.rolls[2].values.Length==0&&upgraded.Lines(catalog).Contains(fixedEffect),
            "same roll under distinct normal and enhanced IDs, fixed enhanced template");
        Assert(builds[2].gear[5].IsSteamReference()&&builds[3].gear[5].IsSteamReference()&&builds[4].gear[0].IsSteamReference()&&
            builds[4].notes.Contains("52420650")&&builds[4].notes.Contains("+91 к максимальной жизни"),
            "wrong roll, wrong item and unverified Fervor ID cannot fall back to normal");
        var excluded=Storage.Clone(builds[1]);excluded.gear[5]=null;
        var totals=Rules.Collect(builds[1],catalog);var baseline=Rules.Collect(excluded,catalog);
        Assert(totals.V("str")-baseline.V("str")==40&&totals.V("dex")-baseline.V("dex")==40&&
            totals.V("int")-baseline.V("int")==43,"exact all-stat suffix adds strength, dexterity and intelligence");

        plan.ShowSteamImport(file);plan.UpdateLayout();
        ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
        Find<ComboBox>(plan).Single(control=>control.Tag as string=="steam-snapshots").SelectedIndex=3;
        plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Trim()==fixedEffect)&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains(Gear.SteamUniqueNotice)),"enhanced tooltip and user-visible calculation limitation");
        Press(plan,"Отмена");
        Assert(plan.SaveSteamImport(snapshots[1])==null,"enhanced equipment saves with the build");
        var saved=Storage.Open(catalog).builds[0];
        string exported=Path.Combine(folder,"enhanced.json");
        File.WriteAllText(exported,Storage.Json.Serialize(saved));
        var imported=Storage.Import(exported,catalog);
        Assert(saved.id!=imported.id&&Storage.Json.Serialize(upgraded)==Storage.Json.Serialize(imported.gear[5]),
            "enhanced choices survive schema 6 save, open and import");
        plan.EditGear(5);plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text==fixedEffect)&&
            Find<TextBlock>(plan).Any(text=>text.Text==Gear.SteamUniqueNotice),"gear editor renders resolved enhanced line and limitation");
        Console.WriteLine("OK Steam unique modifiers: exact normal and enhanced IDs, safe rejection, stats, preview and schema-6 round-trip");
    }

    static void CheckSteamExpansion(Catalog catalog,string folder,Planner plan){
        const string gear="+bag+wearItems+1";
        const string unique="+bag+wearItems+2";
        const string item="+Item";
        const string memory="+heroCharacterv3OverView+reminiscenceOverView+reminiscence+1";
        const string detail="+detail";
        const string tree="+geniusInfos+info+1";
        const string node="+geniusList+1";
        var fixture=new System.Text.StringBuilder(Login("15002","97"));
        Action<string,string,int> field=(path,key,value)=>fixture.Append(path).Append('+').Append(key)
            .Append(" [").Append(value).Append("]\n");
        field(gear,"Index",6);field(gear+item,"BaseId",4630);field(gear+item,"UniqueItmId",0);field(gear+item,"Level",84);
        field(gear+item+"+FixedBaseAffix+1","Id",690004);field(gear+item+"+FixedBaseAffix+1+DynArgs","1",11);
        field(gear+item+"+Prefix+1","Id",140210302);field(gear+item+"+Prefix+1+DynArgs","1",43);
        field(unique,"Index",5);field(unique+item,"BaseId",4532);field(unique+item,"UniqueItmId",113281);field(unique+item,"Level",85);
        field(unique+item+"+Prefix+1","Id",51528111);field(unique+item+"+Prefix+1+DynArgs","1",37);
        field(unique+item+"+Prefix+2","Id",51528130);field(unique+item+"+Prefix+2+DynArgs","1",2);
        fixture.Append(Dressed("1","3","7031","20")).Append(Dressed("2","303","7416","20"))
            .Append(Dressed("3","1001","7101","20")).Append(Dressed("4","1002","7606","20"));
        field("+heroCharacterv3OverView+pointOverView+activeId","1",1510011);
        field(memory,"index",1);field(memory+detail,"BaseId",71001);field(memory+detail,"Level",86);
        field(memory+detail,"RareValue",4);field(memory+detail,"ReminiscenceLevel",40);
        field(memory+detail+"+BaseAttrAffix+1","Id",403102411);field(memory+detail+"+BaseAttrAffix+1+DynArgs","1",90);
        field(memory+detail+"+BaseAffix+1","Id",402152201);field(memory+detail+"+BaseAffix+1+DynArgs","1",16);
        field(tree,"geniusCareerId",3);field(tree+node,"geniusId",30010300);
        field(tree+node+"+position","x",3);field(tree+node+"+position","y",1);field(tree+node,"point",3);
        string file=Path.Combine(folder,"extension.log");
        File.WriteAllText(file,fixture.ToString()+"end\n");
        var snapshot=SteamLogImport.Scan(catalog,file,false).Snapshots.Single();
        var build=snapshot.CreateBuild(catalog);
        Assert(build.Check(catalog)&&build.gear[6].picks.Single().values.Single()==43&&
            build.gear[5].IsSteamReference()&&build.gear[5].ilvl==85&&
            build.gear[5].art==catalog.items["Necklace_of_Inverse"].art&&build.gear[5].rolls.Length==0&&
            build.gear[5].picks.Count==0&&build.gear[5].mods.Count==0&&
            build.notes.Contains(Gear.SteamReferenceNotice)&&build.notes.Contains("Подтверждённые строки"),"safe rare roll and no fabricated unique rolls");
        var noReference=Storage.Clone(build);
        noReference.gear[5]=null;
        Assert(Rules.Totals(build,catalog).OrderBy(pair=>pair.Key).SequenceEqual(
            Rules.Totals(noReference,catalog).OrderBy(pair=>pair.Key)),"reference item is absent from calculations");
        Assert(build.skills[2].links[2].id=="Extended_Duration"&&build.skills[5].links[0]!=null&&
            catalog.mechanics.CanSupport(build.skills[2],"Extended_Duration",2,build,2)&&
            !build.notes.Contains("Проверка тегов её не подтверждает"),"SS14 duration compatibility confirms the imported link");
        var installed=build.progress.memories[1];
        Assert(build.progress.selected.SequenceEqual(new[]{"1510011"})&&installed.rank==2&&
            installed.rolls[0].id=="402150201"&&installed.rolls[1].values.Length==0,"memory base, fixed numeric roll and threshold");
        Assert(build.trees[0].id==2&&build.trees[0].Points()==3&&build.talentBudget==115,"full talent ID and coordinates");
        field(tree+"+bonusGeniusInfo+1+value","geniusId",30001200);
        File.WriteAllText(file,fixture.ToString()+"end\n");
        var rejected=SteamLogImport.Scan(catalog,file,false).Snapshots.Single().CreateBuild(catalog);
        Assert(rejected.trees[0].id==2&&rejected.trees[0].Points()==3&&rejected.trees[0].major[0]==""&&
            rejected.gear[6]!=null&&rejected.notes.Contains("нужно 12 очков, распределено 3"),
            "insufficient core threshold rejects the key with a reason and keeps proven ordinary nodes");

        const string mainHand="+bag+wearItems+3+Item", offHand="+bag+wearItems+4+Item";
        field("+bag+wearItems+3","Index",2);field(mainHand,"BaseId",1118);
        field(mainHand,"UniqueItmId",110101);field(mainHand,"Level",85);
        field("+bag+wearItems+4","Index",3);field(offHand,"BaseId",121);
        field(offHand,"UniqueItmId",0);field(offHand,"Level",85);
        File.WriteAllText(file,fixture.ToString()+"end\n");
        var twoHanded=SteamLogImport.Scan(catalog,file,false).Snapshots.Single().CreateBuild(catalog);
        Assert(twoHanded.gear[4].IsSteamReference()&&twoHanded.gear[4].referenceTwoHanded==true&&twoHanded.gear[9]==null&&
            twoHanded.notes.Contains("конфликт с двуручным оружием"),"confirmed two-handed base excludes off-hand before creating reference");
        var impossible=Storage.Clone(twoHanded);
        impossible.gear[9]=Gear.From(catalog.bases.First(basis=>basis.slot==9));
        Assert(!impossible.Check(catalog),"confirmed reference two-hander blocks a shield after save/load");
        plan.SelectBuild(twoHanded);plan.EditGear(9);plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text=="Вторая рука занята"),"reference two-hander blocks the offhand editor");
        plan.EditGear(4);plan.UpdateLayout();Press(plan,"Снять");
        plan.EditGear(9);plan.UpdateLayout();
        Assert(twoHanded.gear[4]==null&&Find<ListBox>(plan).Any(),"removing the reference releases the offhand editor");

        plan.SelectBuild(build);
        plan.tab=1;plan.ShowMain();plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text==Gear.SteamReferenceNotice),"reference status on the equipment list");
        plan.EditGear(5);plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text==Gear.SteamReferenceNotice)&&
            !Find<TextBlock>(plan).Any(text=>text.Text.Contains("перенесён из первой версии")||text.Text=="Изменить бонусы"),
            "reference does not offer legacy guidance or manual bonus editor");
        Press(plan,"Снять");
        Assert(build.gear[5]==null,"reference item can be removed");
        build.gear[5]=snapshot.CreateBuild(catalog).gear[5];
        plan.EditGear(5);plan.UpdateLayout();
        Find<ListBox>(plan).Single().SelectedIndex=0;
        Press(plan,"Надеть");
        Assert(build.gear[5]!=null&&build.gear[5].refId!=null&&!build.gear[5].IsSteamReference(),"reference can be replaced");
    }

    static void WaitForSteamPreview(Planner plan){
        var button=SteamButton(plan,"steam-preview");
        if(!button.IsEnabled){
            var deadline=DateTime.UtcNow.AddSeconds(15);
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
            timer.Tick+=(sender,args)=>{if(button.IsEnabled||DateTime.UtcNow>=deadline)frame.Continue=false;};
            timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
        }
        plan.UpdateLayout();
        Assert(button.IsEnabled,"asynchronous Steam preview completed");
    }

    static string Login(string hero,string level){
        const string player="+player";
        return "[2026.12.29-09.10.11:456]LogSocket: "+SteamLogImport.Header+"\n"+
            player+"+HeroPurchaseId ["+hero+"]\n"+(level==null?"":ContinueTree(player.Length,"+Level ["+level+"]"));
    }
    static string ContinueTree(int column,string text){return "|"+new string(' ',column-1)+text+"\n";}
    static string Dressed(string entry,string slot,string item,string level){
        string row="+bag+dressSkillItems+"+entry;
        return row+"+Index ["+slot+"]\n"+ContinueTree(row.Length,"+Item+Id ["+item+"]")+
            ContinueTree(row.Length+5,"+Level ["+level+"]");
    }
    static string Layout(string entry,string slot,string item){
        string row="+skillLayout+slots+"+entry;
        return row+"+key ["+slot+"]\n"+ContinueTree(row.Length,"+value+skillId ["+item+"]");
    }
    static string Inventory(string entry,string item,string level){
        string row="+skills+skills+"+entry;
        return row+"+Id ["+item+"]\n"+ContinueTree(row.Length,"+Level ["+level+"]");
    }
    static void CheckSteamLocator(string folder){
        string root=Path.Combine(folder,"steam"),library=Path.Combine(folder,"Steam Library");
        Directory.CreateDirectory(Path.Combine(root,"steamapps"));
        string apps=Path.Combine(library,"steamapps");
        string installed=Path.Combine(apps,"common","Torchlight Infinite");
        string expected=Path.Combine(installed,SteamLogLocator.LogRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(expected));
        File.WriteAllText(expected,"fixture");
        File.WriteAllText(Path.Combine(root,"steamapps","libraryfolders.vdf"),"\"libraryfolders\" { // test\n"+
            "\"1\" { \"path\" \""+library.Replace("\\","\\\\")+"\" \"apps\" { \"1974050\" \"1\" } } }");
        string manifest=Path.Combine(apps,"appmanifest_1974050.acf");
        File.WriteAllText(manifest,"\"AppState\" { \"appid\" \"1974051\" \"installdir\" \"Torchlight Infinite\" }");
        Assert(SteamLogLocator.Find(new[]{root})==null,"manifest app ID is verified");
        File.WriteAllText(manifest,"\"AppState\" { \"appid\" \"1974050\" \"installdir\" \"..\\\\Torchlight Infinite\" }");
        Assert(SteamLogLocator.Find(new[]{root})==null,"nonlocal manifest directory component is rejected");
        File.WriteAllText(manifest,"\"AppState\" { \"appid\" \"1974050\" \"installdir\" \"Torchlight Infinite\" }");
        Assert(SteamLogLocator.Find(new[]{root})==expected,"escaped secondary Steam library and app manifest locator");
    }
}
}
#endif
