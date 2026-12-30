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
    const string ValidPublicTob="TOB1:AAAAI3icq1YqTs5IzU1UsjLUUSrOzszJKVayqq7VUcosSc0tVrKKjq0FANKXC9E";
    const string TrailingPublicTob="TOB1:AAAAI3icq1YqTs5IzU1UsjLUUSrOzszJKVayqq7VUcosSc0tVrKKjq0FAADSlwvR";
    sealed class PublicFixture {
        public readonly List<string> Calls=new List<string>();
        public string Error;
        public int IndexStatus=200,TobStatus=200;
        public DateTimeOffset Now=new DateTimeOffset(2026,12,29,7,0,0,TimeSpan.Zero);
        public Dictionary<string,object>[] Rows=new Dictionary<string,object>[0];

        public Task<CompanionReply> Request(string url,string tag,int max,CancellationToken cancel){
            Calls.Add(url+" "+tag);
            if(Error=="offline")throw new IOException("Synthetic network failure.");
            if(url==PublicBuildCache.Host+"/b/pub00001.tob1"){
                Assert(max==TobPublicCode.MaxCode,"TOB network payload has its own byte limit");
                return Task.FromResult(new CompanionReply{Status=TobStatus,ETag="\"tob-1\"",MediaType="text/plain",
                    RetryAt=Now.AddMinutes(2),Body=Error=="TOB"?TrailingPublicTob:ValidPublicTob});
            }
            const string page="?sort=date&dir=desc&limit=200&offset=";
            string start=PublicBuildCache.Index+page;
            Assert(url.StartsWith(start,StringComparison.Ordinal),"only the publisher public index and announced TOB1 are fetched");
            int offset=int.Parse(url.Substring(start.Length));
            int total=Rows.Length;
            var slice=Rows.Skip(offset).Take(200).ToArray();
            if(offset>0&&Error=="partial")slice=new Dictionary<string,object>[0];
            if(offset>0&&Error=="inconsistent")total++;
            var body=Storage.Json.Serialize(new{total,all=total,offset,limit=200,season=14,builds=slice});
            return Task.FromResult(new CompanionReply{Status=IndexStatus,Body=body,ETag="\"index-1\"",RetryAt=Now.AddMinutes(2)});
        }

        public static Dictionary<string,object> Row(int number,string author,string region=null,string mode=null,string patch=null,bool tob=false){
            string id="pub"+number.ToString("D5");
            return new Dictionary<string,object>{{"id",id},{"url","/b/"+id},{"title","Synthetic "+id},{"author",author},
                {"tree","Unsullied_Blade"},{"hero","Rosa"},{"skill","Frost Spike"},{"date",1796566243621L+number},
                {"created",1796566226532L+number},{"season",14},{"patch",patch},{"stage","campaign"},{"region",region},{"mode",mode},
                {"dps",9800000000L},{"tob",tob?"declared":""},{"items",new[]{"A","b"}},
                {"skills",new[]{"Frost Spike"}},{"traits",new[]{"T"}}};
        }
    }

    static string Observe(PublicBuildCache cache,PublicFixture fixture){
        fixture.Now=fixture.Now.AddMinutes(1);
        return cache.Refresh().GetAwaiter().GetResult();
    }

    static void CheckPublicBuilds(Catalog catalog){
        string[] fields;
        var good=TobPublicCode.Read(ValidPublicTob,out fields);
        Assert(good.Length==64&&fields.SequenceEqual(new[]{"skills","items"}),"TOB1 validated using documented packing and build fields");
        foreach(string bad in new[]{TrailingPublicTob,ValidPublicTob.Replace("AAAAI3","AAAAJH"),
            ValidPublicTob.Substring(0,ValidPublicTob.Length-1)+"A","TOB1:AAAAA3icMzQyBgABLQCX",
            "TOB1:AAAADHjaq1bKS8xNVbJSqlCqBQAZxQPU",ValidPublicTob+"\n",new string('A',TobPublicCode.MaxCode+1)}){
            bool rejected=false;
            try{TobPublicCode.Read(bad,out fields);}
            catch(InvalidDataException){rejected=true;}
            Assert(rejected,"malformed, oversized or non-build TOB1 is rejected");
        }
        string parent=Storage.Folder;
        string isolated=Path.Combine(parent,"public-builds-scenario");
        Directory.CreateDirectory(isolated);
        Storage.Folder=isolated;
        try{
            string folder=Path.Combine(isolated,"observations");
            var fixture=new PublicFixture();
            var cache=new PublicBuildCache(folder,fixture.Request,()=>fixture.Now);
            Assert(cache.Current==null&&fixture.Calls.Count==0,"offline start performs no GET");
            Observe(cache,fixture);
            var empty=cache.Current;
            Assert(empty!=null&&empty.rows.Length==0,"empty complete public index is retained");
            var row=PublicFixture.Row(1,"Author",tob:true);
            fixture.Rows=new[]{row};
            Observe(cache,fixture);
            var one=cache.Current;
            Assert(one.rows.Length==1&&one.rows[0].tobSha256==good&&one.rows[0].date!=one.rows[0].created&&
                cache.At(empty.Observed()).rows.Length==0&&cache.At(one.Observed()).rows.Single().id=="pub00001",
                "two independently timestamped index observations and optional TOB remain reproducible");
            fixture.IndexStatus=304;fixture.TobStatus=304;
            Observe(cache,fixture);
            Assert(cache.Current.Observed()>one.Observed()&&cache.Current.rows[0].tobSha256==good&&
                fixture.Calls.Skip(fixture.Calls.Count-2).Select(call=>call.Split(' ').Last()).SequenceEqual(new[]{"\"index-1\"","\"tob-1\""}),
                "304 only reuses an entire verified index and the exact verified TOB1");
            fixture.IndexStatus=200;fixture.TobStatus=404;
            Observe(cache,fixture);
            Assert(cache.Current.rows.Length==1&&cache.Current.rows[0].tobStatus=="missing"&&cache.Current.absent.Length==0,
                "missing TOB1 is separate from index withdrawal");
            fixture.TobStatus=200;
            var duplicate=PublicFixture.Row(3," AUTHOR ",null,null,BuildRules.Ss14);
            duplicate["items"]=new[]{"B","a"};
            var thinned=PublicFixture.Row(5,"Unknown author",null,null,null);
            thinned.Remove("skills");
            fixture.Rows=new[]{PublicFixture.Row(2,"Author",null,null,BuildRules.Ss14),duplicate,thinned,
                PublicFixture.Row(4,"Another author","EU","hardcore","different"),
                PublicFixture.Row(6,"Third author","NA","standard",BuildRules.Ss14)};
            Observe(cache,fixture);
            var observations=cache.Current;
            Func<string,string,SeasonReference[]> find=(region,mode)=>SeasonAdvice.Replay(observations,fixture.Now,
                new SeasonAdviceQuery{Tree="Unsullied Blade",Skill="Frost_Spike",RulesId=BuildRules.Ss14,Stage="campaign",
                    Region=region,Mode=mode,PatchEffective=new DateTimeOffset(2026,10,16,0,0,0,TimeSpan.Zero),Budget=0}).References;
            Assert(observations.rows.Length==5&&observations.absent.SequenceEqual(new[]{"pub00001"})&&
                find(null,null).Length==4,
                "withdrawal follows the complete walk and normalized composition plus authorship deduplicates results");
            var eu=find("eu","hardcore");
            Assert(eu.Length==3&&eu.All(match=>match.Gaps.Length>0)&&eu.Any(match=>match.Gaps.Contains("другой патч"))&&
                eu.Any(match=>match.Gaps.Contains("состав известен частично")&&match.Gaps.Contains("регион не указан")),
                "region/mode are opt-in and retain unknowns only as references");
            var previous=cache.Current;
            fixture.Rows=Enumerable.Range(1,201).Select(i=>PublicFixture.Row(i,"Page")).ToArray();
            foreach(string failure in new[]{"partial","inconsistent","offline"}){
                fixture.Error=failure;
                Assert(Observe(cache,fixture).Contains("не завершена")&&cache.Current==previous,"failed page walk leaves prior snapshot active");
            }
            fixture.Error=null;
            Observe(cache,fixture);
            Assert(cache.Current.rows.Length==201&&cache.Current.indexEtag==null,"successfully followed multiple pages");
            previous=cache.Current;
            fixture.Rows=new[]{row};fixture.Error="TOB";
            Assert(Observe(cache,fixture).Contains("не завершена")&&cache.Current==previous,"invalid announced TOB1 leaves previous observation active");
            fixture.Error=null;fixture.TobStatus=429;
            Assert(Observe(cache,fixture).Contains("429")&&cache.Current==previous,"rate-limited TOB1 cannot withdraw index entries");
            var reopened=new PublicBuildCache(folder,fixture.Request,()=>fixture.Now);
            int calls=fixture.Calls.Count;
            Assert(reopened.At(observations.Observed()).rows.Length==5&&reopened.Current.rows.Length==201&&
                reopened.Refresh().GetAwaiter().GetResult().Contains("отложил")&&fixture.Calls.Count==calls,"reopen works offline and honors Retry-After");
            fixture.TobStatus=200;
            fixture.Now=fixture.Now.AddMinutes(3);
            fixture.Rows=observations.rows.Select(reference=>reference.id=="pub00004"?
                PublicFixture.Row(4,"Another author","EU","hardcore","different"):
                PublicFixture.Row(int.Parse(reference.id.Substring(3)),reference.author,reference.region,reference.mode,reference.patch)).ToArray();
            Observe(reopened,fixture);
            var build=new Build{name="Локальный исходный билд"};
            bool heroFound=false;
            for(int hero=0;hero<catalog.heroes.Length&&!heroFound;hero++)
                for(int trait=0;trait<catalog.heroes[hero].Length-2&&!heroFound;trait++){
                    build.hero=hero;build.trait=trait;heroFound=build.PathFor(catalog).source=="Unsullied_Blade";
                }
            Assert(heroFound,"published specialization fixture uses an existing local specialization");
            build.skills[0]=new Skill{name=catalog.mechanics.Find("Frost_Spike").name};
            Storage.Save(new Library{builds={build}});
            string libraryFile=Path.Combine(isolated,"builds-v6.json");
            string old=File.ReadAllText(libraryFile);
            var plan=new Planner(catalog,new UniqueCache(Path.Combine(isolated,"unique")),reopened);plan.Show();plan.UpdateLayout();
            calls=fixture.Calls.Count;
            ClickTag(plan,"nav-advice");ClickTag(plan,"advice-evaluate");
            Assert(fixture.Calls.Count==calls&&Find<TextBlock>(plan).Any(text=>text.Text.Contains("подходящих ссылок 4")),
                "opening and evaluating advice consumes only cached references");
            Find<TextBox>(plan).Single(field=>field.Tag as string=="public-region").Text="EU";
            Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("сопоставимых независимых 0"))&&File.ReadAllText(libraryFile)==old,
                "region invalidates the comparable publication count without modifying the build");
            var history=Find<TextBox>(plan).Single(field=>field.Tag as string=="public-as-of");
            history.Text="2026-12-28";
            Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("нет сохранённого наблюдения"))&&
                !SteamButton(plan,"public-update").IsEnabled&&fixture.Calls.Count==calls,"replay before acquisition is offline and unavailable");
            history.Text="";
            Assert(SteamButton(plan,"public-update").IsEnabled,"return to current mode enables the explicit update");
            plan.Close();
        }finally{Storage.Folder=parent;}
        Console.WriteLine("OK D30.6: two dated observations, pagination, missing index rows, offline advice, filters, deduplication, TOB1, 304/404/429");
    }
}
}
#endif
