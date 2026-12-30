#if TEST
using System;
using System.IO;
using System.Linq;

namespace TorchBuild {
partial class Planner {
    static void CheckSeasonAdvice(){
        var cut=new DateTimeOffset(2026,12,29,12,0,0,TimeSpan.Zero);
        var start=new DateTimeOffset(2026,10,16,0,0,0,TimeSpan.Zero);
        var query=new SeasonAdviceQuery{Tree="Unsullied_Blade",Skill="Frost_Spike",RulesId=BuildRules.Ss14,
            Stage="campaign",Mode="standard",Goal="damage",Archetype="Frost Spike",Budget=10,PatchEffective=start};
        Func<int,DateTimeOffset,PublicBuildEntry> row=(i,date)=>new PublicBuildEntry{id="pub"+i.ToString("D5"),author="Author"+i,
            tree="Unsullied Blade",skill="Frost Spike",season=14,patch=BuildRules.Ss14,stage="campaign",mode="standard",
            goal="damage",budget="10",region="EU",date=date.ToUnixTimeMilliseconds(),items=new[]{"Item "+i},
            skills=new[]{"Frost Spike"},traits=new[]{"Trait"}};
        Func<PublicBuildEntry[],DateTimeOffset,PublicBuildObservation> snapshot=(rows,time)=>new PublicBuildObservation{
            rows=rows,observedUtcTicks=time.UtcTicks,absent=new string[0]};
        Func<PublicBuildEntry[],SeasonAdviceReport> replay=rows=>SeasonAdvice.Replay(snapshot(rows,cut),cut,query);

        var four=Enumerable.Range(1,4).Select(i=>row(i,cut.AddHours(-i))).ToArray();
        var fifth=row(5,cut.AddHours(-48));
        Assert(replay(four).Last48==4&&replay(four).Confidence==SeasonConfidence.Sparse&&replay(four).Priority.Length==0,
            "four independent early votes do not cross threshold");
        var five=four.Concat(new[]{fifth}).ToArray();
        Assert(replay(five).Last48==5&&replay(five).Confidence==SeasonConfidence.Preliminary&&replay(five).Priority.Length==1,
            "exactly 48 hours is included and the first fresh publication gains priority at five votes");
        fifth.date=cut.AddHours(-48).AddMilliseconds(-1).ToUnixTimeMilliseconds();
        Assert(replay(five).Last48==4&&replay(five).Confidence==SeasonConfidence.Sparse,"just beyond 48 hours is excluded");
        fifth.date=cut.AddHours(-48).AddMilliseconds(1).ToUnixTimeMilliseconds();
        Assert(replay(five).Last48==5,"just inside 48 hours is included");
        query.Early=6;
        Assert(replay(five).Confidence==SeasonConfidence.Sparse,"early threshold is configurable");
        query.Early=5;

        var nineteen=Enumerable.Range(1,19).Select(i=>row(i,cut.AddHours(-50).AddMinutes(-i))).ToArray();
        var twentieth=row(20,cut.AddHours(-72));
        Assert(replay(nineteen).Last72==19&&replay(nineteen).Confidence==SeasonConfidence.Sparse,"19 votes are below sustained");
        var twenty=nineteen.Concat(new[]{twentieth}).ToArray();
        Assert(replay(twenty).Last72==20&&replay(twenty).Confidence==SeasonConfidence.Sustained&&replay(twenty).Priority.Length==3,
            "20 votes including exactly 72 hours prioritize three fresh publications");
        Assert(replay(twenty).Priority.Select(x=>x.Row.id).SequenceEqual(replay(twenty.Reverse().ToArray()).Priority.Select(x=>x.Row.id)),
            "priority order does not depend on feed order");
        twentieth.date=cut.AddHours(-72).AddMilliseconds(-1).ToUnixTimeMilliseconds();
        Assert(replay(twenty).Last72==19,"just beyond 72 hours is excluded");
        twentieth.date=cut.AddHours(-72).AddMilliseconds(1).ToUnixTimeMilliseconds();
        Assert(replay(twenty).Last72==20,"just inside 72 hours is included");
        query.Established=21;
        Assert(replay(twenty).Confidence==SeasonConfidence.Sparse,"sustained threshold is configurable");
        query.Established=20;
        var expired=SeasonAdvice.Replay(snapshot(twenty,cut),cut.AddHours(73),query);
        Assert(expired.Confidence==SeasonConfidence.Sparse&&expired.Last48==0&&expired.Last72==0&&expired.Priority.Length==0&&
            expired.Comparable==20,"old comparable publications lose their priority without a live refresh");

        var a=row(101,cut.AddHours(-1));var b=row(102,cut.AddHours(-2));var c=row(103,cut.AddHours(-3));
        var d=row(104,cut.AddHours(-4));var e=row(105,cut.AddHours(-5));var f=row(106,cut.AddHours(-6));
        a.author="Alice";b.author=" ALICE ";b.items=new[]{"Shared"};
        c.author="Bob";c.items=a.items;d.author="Someone else";d.items=new[]{"shared"};
        e.author=null;
        f.author="Bob";f.items=a.items;f.views=long.MaxValue;f.dps=9e18;
        Assert(replay(new[]{a,b,c,d,e,f}).Last48==2,"distinct authors and configurations admit two independent votes; popularity and DPS add none");
        Assert(replay(new[]{a,b,c}).Last48==2,"augmenting path pairs Alice's alternative with Bob's sole configuration");
        Assert(replay(new[]{e}).Last48==0&&replay(new[]{e}).References.Length==1,"missing author never votes");

        var variants=Enumerable.Range(201,14).Select(i=>row(i,cut.AddHours(-1))).ToArray();
        variants[0].patch="ss14-other";variants[1].mode="hardcore";variants[2].stage="first maps";
        variants[3].region="NA";variants[4].region=null;variants[5].mode=null;variants[6].goal="survival";
        variants[7].goal=null;variants[8].budget="11";variants[9].budget=null;variants[10].patch=null;
        variants[11].goal=null;variants[11].archetype="Frost Spike";variants[12].season=13;
        variants[13].date=start.AddMilliseconds(-1).ToUnixTimeMilliseconds();
        query.Region="EU";
        var filtered=replay(variants);
        Assert(filtered.Last48==1&&filtered.References.Single(item=>item.Gaps.Length==0).Row==variants[11]&&
            !filtered.References.Any(item=>item.Row==variants[1]||item.Row==variants[3]),
            "patch, league, stage, region, goal or explicit archetype and budget gate comparison");
        query.Region=null;
        Assert(replay(variants).Last48==3,"all regions defaults to one group without guessing a filtered region");
        query.Mode=null;
        Assert(replay(variants).Last48==0,"selection without a league does not pool Standard and Hardcore");
        query.Mode="standard";
        query.PatchEffective=cut.AddMinutes(1);
        Assert(replay(twenty).Last72==0&&replay(twenty).Issue.Contains("ещё не действовали"),"rules from the future cannot be used");
        query.PatchEffective=start;query.BuildAsOf=cut.AddDays(1);
        Assert(replay(twenty).Last72==0,"a later historical transfer cannot validate an earlier cut");
        query.BuildAsOf=null;
        Assert(SeasonAdvice.Replay(snapshot(five,cut.AddSeconds(1)),cut,query).Confidence==SeasonConfidence.Unavailable,
            "an acquisition from the future cannot fill a historical gap");
        var late=row(300,cut.AddMinutes(1));var edited=row(301,cut.AddHours(-2));
        edited.updated=cut.AddMinutes(1).ToUnixTimeMilliseconds();
        Assert(replay(new[]{late,edited}).PublishedRows==0&&replay(new[]{late,edited}).References.Length==0,
            "future publication or edit within a saved feed is excluded altogether");

        var cacheFixture=new PublicFixture();
        cacheFixture.Now=cut.AddHours(-3);
        var firstRow=PublicFixture.Row(1,"Writer","EU","standard",BuildRules.Ss14);
        var original=cacheFixture.Now.AddDays(-4).ToUnixTimeMilliseconds();
        firstRow["date"]=original;firstRow["created"]=original;firstRow["goal"]="damage";firstRow["budget"]=0;
        cacheFixture.Rows=new[]{firstRow};
        var cache=new PublicBuildCache(Path.Combine(Storage.Folder,"season-history-test"),cacheFixture.Request,()=>cacheFixture.Now);
        Observe(cache,cacheFixture);
        var before=cache.Current;
        var laterTime=cacheFixture.Now.AddMinutes(1);
        firstRow["date"]=laterTime.ToUnixTimeMilliseconds();firstRow["updatedAt"]=laterTime.ToString("o");
        firstRow["budget"]=1;
        Observe(cache,cacheFixture);
        Assert(cache.Current.rows[0].published==original&&cache.Current.rows[0].updated==laterTime.ToUnixTimeMilliseconds()&&
            SeasonAdvice.Replay(cache.Current,cut,query).Last72==0&&cache.At(before.Observed()).rows[0].budget=="0",
            "edit preserves the old publication age and does not backfill the earlier budget");
        cacheFixture.Rows=new System.Collections.Generic.Dictionary<string,object>[0];
        Observe(cache,cacheFixture);
        Assert(cache.Current.absent.SequenceEqual(new[]{"pub00001"})&&
            SeasonAdvice.Replay(cache.At(before.Observed()),before.Observed(),query).References.Length==1&&
            SeasonAdvice.Replay(cache.At(cut),cut,query).References.Length==0,
            "withdrawal is visible prospectively and does not remove previously observed history");
        Console.WriteLine("OK D30.7: dated observation, publication and edits, exact boundaries, independent votes, confidence, withdrawal and replay");
    }
}
}
#endif
