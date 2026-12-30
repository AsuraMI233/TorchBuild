#if TEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    sealed class UniqueFixture {
        public string Mode="ok";
        public int Revision=515,Calls;
        public DateTimeOffset Now=new DateTimeOffset(2026,12,30,12,0,0,TimeSpan.Zero);
        public readonly List<string> Tags=new List<string>();
        public Task<CompanionReply> Request(string url,string tag,CancellationToken cancel){
            Calls++;Tags.Add(tag);
            Assert(url==UniqueCatalog.Legendaries||url==UniqueCatalog.Items,"HTTP transport receives only fixed public GETs");
            bool legendary=url==UniqueCatalog.Legendaries;
            if(Mode=="offline")throw new IOException("Synthetic connection failure.");
            if(Mode=="304"||Mode=="mixed"&&legendary)
                return Task.FromResult(new CompanionReply{Status=304});
            if(Mode=="429")return Task.FromResult(new CompanionReply{Status=429,RetryAt=Now.AddHours(2)});
            string patch=Mode=="patch"?"SS15":UniqueCatalog.Patch;
            int revision=Mode=="mismatch"&&!legendary?Revision+1:Revision;
            string version=(legendary?"leg-":"bases-")+revision+(Mode=="mixed"?"b":"");
            string body=Feed(legendary,revision,patch,version,Mode=="truncated",Mode=="duplicate");
            return Task.FromResult(new CompanionReply{Status=200,Body=body,ETag="W/\""+version+"\""});
        }

        static string Feed(bool legendary,int revision,string patch,string version,bool truncated,bool duplicate){
            string table=legendary?"legendaries":"item-bases";
            var rows=new List<object>();
            int count=legendary?686:1174;
            object[] groups=Enumerable.Range(0,8).Select(i=>i==0?
                new[]{new{group=3001101,tiers=new[]{300110100,300110101}}}:new object[0]).Cast<object>().ToArray();
            for(int i=0;i<count-(truncated?1:0);i++){
                int id=legendary?30011+i:3010+i;
                if(duplicate&&i==1)id--;
                object data=legendary?(object)new{id,baseId=3010,lines=groups}:
                    new{id,requiredLevel=76,types=new[]{1,2,14,60},slots=new[]{4},implicitRefs=new int[0],baseAttributes=new[]{550010}};
                string name=i<2?"Synthetic duplicate":i==2?"Synthetic unique":null;
                rows.Add(new{id=id.ToString(),version=1,name,data,description="Fixture prose outside numeric projection."});
            }
            return UniqueCatalog.Json.Serialize(new{format="tlicompanion-gamedata-category",formatVersion=1,
                category=new{id=legendary?"legendaries":"items"},lang="ru",patch,revision,version,license="CC0-1.0",
                tables=new[]{new{id=table,patch,version=1,rowCount=count,rows}}});
        }
    }

    static UniqueCacheResult RefreshCache(UniqueCache cache,bool manual=true){return cache.Refresh(manual).GetAwaiter().GetResult();}

    static void CheckUniqueCache(Catalog catalog){
        string parent=Storage.Folder;
        string isolated=Path.Combine(parent,"unique-cache-scenario");
        Directory.CreateDirectory(isolated);
        Storage.Folder=isolated;
        try{
            string folder=Path.Combine(isolated,"cache");
            var fixture=new UniqueFixture();
            var cache=new UniqueCache(folder,fixture.Request,()=>fixture.Now);
            Assert(!RefreshCache(cache,false).Changed&&fixture.Calls==0&&cache.Current==null,"network updates default off");
            Assert(RefreshCache(cache).Changed&&fixture.Calls==2&&cache.Current.uniques.rows.Length==686&&cache.Current.bases.rows.Length==1174,
                "two public endpoint responses activate one verified offline snapshot");
            string path=Path.Combine(folder,"uniques-v1.json");
            string first=File.ReadAllText(path);
            Assert(!first.Contains("Fixture prose")&&!first.Contains("Synthetic duplicate")&&!first.Contains("Synthetic unique"),
                "persistence stores numerical data and name keys without game text or art");
            int[] type={1,2,14,60};
            Assert(cache.Current.ByName("Synthetic duplicate",type,"SS14","leg-515")==null&&
                cache.Current.ByName("synthetic unique",type,"SS14","leg-515").id==30013&&
                cache.Current.ByName("Synthetic unique",new[]{1,2,14,73},"SS14","leg-515")==null&&
                cache.Current.ByName("Synthetic unique",type,"SS14","another")==null,
                "name lookup requires one matching ID in the selected type and version");
            cache.SetEnabled(true);
            Assert(!RefreshCache(cache,false).Changed&&fixture.Calls==2,"automatic refresh is at most once per 24 hours");
            fixture.Mode="304";fixture.Now=fixture.Now.AddHours(24);
            Assert(RefreshCache(cache,false).Message.Contains("304")&&fixture.Calls==4&&
                fixture.Tags.Skip(2).SequenceEqual(new[]{"W/\"leg-515\"","W/\"bases-515\""})&&File.ReadAllText(path)==first,
                "ETags yield 304 without rewriting the verified snapshot");
            fixture.Mode="mixed";
            Assert(RefreshCache(cache).Changed&&cache.Current.uniques.version=="leg-515"&&cache.Current.bases.version=="bases-515b",
                "mixed 304/200 is published only as a verified pair");
            fixture.Mode="ok";fixture.Revision=516;
            Assert(RefreshCache(cache).Changed&&cache.HasBackup&&cache.Current.uniques.revision==516,
                "a verified refresh preserves a previous snapshot");
            string latest=File.ReadAllText(path);
            foreach(string failure in new[]{"patch","mismatch","truncated","duplicate","offline"}){
                fixture.Mode=failure;
                Assert(!RefreshCache(cache).Changed&&File.ReadAllText(path)==latest&&cache.Current.uniques.revision==516,
                    failure+" preserves the verified active cache");
            }
            fixture.Mode="429";
            Assert(RefreshCache(cache).Message.Contains("429"),"rate limit is surfaced");
            int requests=fixture.Calls;
            Assert(!RefreshCache(cache).Changed&&fixture.Calls==requests,"manual requests also respect the retry time");
            var reopened=new UniqueCache(folder,fixture.Request,()=>fixture.Now);
            Assert(reopened.Enabled&&reopened.Current.Find(30011).baseId==3010&&!RefreshCache(reopened).Changed&&fixture.Calls==requests,
                "offline reopen preserves lookup, setting and rate-limit deadline");
            Assert(reopened.Rollback().Changed&&reopened.Current.uniques.revision==515,"rollback activates a verified previous revision");
            File.WriteAllText(path,"corrupt active snapshot");
            var recovered=new UniqueCache(folder,fixture.Request,()=>fixture.Now);
            Assert(recovered.Current.uniques.revision==516&&recovered.LoadMessage.Contains("предыдущая"),
                "broken active cache is isolated and previous verified snapshot remains readable");

            const string row="+bag+wearItems+1+Item";
            string journal=Path.Combine(isolated,"gear.log");
            string login=Login("8003","97")+Dressed("1","1","7349","20");
            string item="+bag+wearItems+1+Index [4]\n"+row+"+BaseId [3010]\n"+row+"+UniqueItmId [30011]\n"+row+"+Level [85]\n"+
                row+"+BaseAttrAffix+1+Id [550010]\n"+row+"+BaseAttrAffix+1+DynArgs+1 [2073]\n"+
                row+"+Prefix+1+Id [300110100]\n"+row+"+Prefix+1+DynArgs+1 [42]\n";
            File.WriteAllText(journal,login+item+"end\n");
            var unavailable=SteamLogImport.Scan(catalog,journal,false).Snapshots.Single();
            var unknown=unavailable.CreateBuild(catalog);
            Assert(unavailable.MissingUniqueIds&&unknown.gear[1].cachedUnique.id==30011&&unknown.gear[1].cachedUnique.observedBase.Length==1&&
                unknown.gear[1].Basis(catalog)==null&&Rules.Collect(unknown,catalog).V("armor")==0,
                "offline unknown unique preserves slot, ID and recorded evidence without activating bonuses");
            var available=SteamLogImport.ScanWithCache(catalog,journal,false,reopened.Current).Snapshots.Single();
            var identified=available.CreateBuild(catalog);
            Assert(identified.Check(catalog)&&!available.MissingUniqueIds&&identified.gear[1].cachedUnique.Resolved&&
                identified.gear[1].cachedUnique.observed.Single().values.Single()==42&&identified.gear[1].cachedUnique.baseRolls.Length==1,
                "verified ID, slot and exact base roll are distinguished from unsupported unique effects");
            Near(Rules.Collect(identified,catalog).V("armor"),2073,"only the proven base is active");
            File.WriteAllText(journal,login+item.Replace("[2073]","[2973]")+"end\n");
            var conflict=SteamLogImport.ScanWithCache(catalog,journal,false,reopened.Current).Snapshots.Single().CreateBuild(catalog);
            Assert(conflict.gear[1].cachedUnique.baseRolls==null&&Rules.Collect(conflict,catalog).V("armor")==0,
                "mismatched base roll stays reference-only");
            File.WriteAllText(journal,login+item.Replace("[300110100]","[99999999]")+"end\n");
            Assert(SteamLogImport.ScanWithCache(catalog,journal,false,reopened.Current).Snapshots.Single().Gear[1].cachedUnique.baseRolls==null,
                "conflicting tier does not activate the base");
            File.WriteAllText(journal,login+item.Replace("Index [4]","Index [1]")+"end\n");
            Assert(!SteamLogImport.ScanWithCache(catalog,journal,false,reopened.Current).Snapshots.Single().Gear[0].cachedUnique.Resolved,
                "wrong equipment slot remains an unresolved reference");
            Assert(SurvivalCalculator.Evaluate(catalog,SurvivalCalculator.DefaultThreat,identified)[0].Unknown
                .Any(text=>text.Contains("предмета #30011")),"unknown unique effects qualify the dependent survival estimate");
            var advice=BuildAdvisor.Evaluate(catalog,identified,new AdviceOptions{OwnedGear=Gear.From(catalog.items["Footman_Helmet"]),GearSlot=0});
            Assert(advice.Proposals.Length==0&&advice.Issues.Any(text=>text.Contains("уникальных свойств")),"advisor excludes dependent damage recommendations");

            Storage.Save(new Library{builds={unknown}});
            var window=new Planner(catalog,reopened);window.Show();window.EditGear(1);window.UpdateLayout();
            ClickTag(window,"gear-unique-cache");
            Assert(Find<TextBlock>(window).Any(text=>text.Text=="Уникальный предмет #30011"),"editor normal entry resolves the exact cached ID");
            ClickTag(window,"unique-install");
            var frozen=Storage.Open(catalog).builds[0];
            Assert(frozen.gear[1].cachedUnique.revision==515&&frozen.gear[1].cachedUnique.baseRolls.Length==1,
                "explicit editor confirmation can verify previously stored base rolls without re-reading Steam");
            Near(Rules.Collect(frozen,catalog).V("armor"),2073,"reopened build retains pinned base effect independently of cache activation");
            window.AdviceView();window.UpdateLayout();ClickTag(window,"advice-unique-cache");
            Assert(Find<TextBlock>(window).Any(text=>text.Text=="Уникальный предмет #30011"),"advisor routes to the same offline lookup");
            window.Close();
        }finally{Storage.Folder=parent;}
        Console.WriteLine("OK D30.5: versioned unique cache, offline lookup, 304/429, verification and rollback, exact base, Steam/editor/advisor");
    }
}
}
#endif
