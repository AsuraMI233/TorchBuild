#if TEST
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static DestinyChoice TestDestiny(int node,int id,params double[] rolls){
        return new DestinyChoice{node=node,id=id,rolls=rolls};
    }

    static void CheckDestinies(Catalog d,Planner plan){
        var catalog=d.pactspirits.Destinies;
        Assert(catalog.cards.GroupBy(card=>card.kind).OrderBy(group=>group.Key).Select(group=>group.Count())
            .SequenceEqual(new[]{51,42,46,53,1})&&catalog.sourceSha256.Length==64,"193 pinned Destiny cards");
        Assert(catalog.Find(100350025).ranges.Single().SequenceEqual(new[]{20d,25d})&&
            catalog.Find(100350325).ranges.Single().SequenceEqual(new[]{40d,50d})&&
            catalog.Find(100350006).ranges.Length==2&&catalog.Find(100350306).ranges.Length==2,
            "nested cards and exact ordered roll ranges");
        var build=new Build{hero=0,pacts=new PactSelection[Pactspirits.SlotCount]};
        build.skills[0]=new Skill{name="Ледяное кольцо"};
        var heart=new PactSelection{id=21220,allocated=1};
        build.pacts[0]=heart;
        double original=Rules.Collect(build,d).V("inc");
        PactDestinies.Set(heart,1,TestDestiny(1,100350006,16,18));
        Assert(build.Check(d),"exact Destiny on minor point passes schema 6 check");
        Near(Rules.Collect(build,d).V("inc")-original,4,"replace 12 with 16, minion roll excluded");
        heart.allocated=0;
        Near(Rules.Collect(build,d).V("inc"),original-12,"inactive Destiny gives no damage");
        heart.allocated=1;
        PactDestinies.Set(heart,1,TestDestiny(1,100350102,3));
        Near(Rules.Collect(build,d).V("inc"),original-12,"unsupported replacement suppresses the base node");
        PactDestinies.Set(heart,1,null);heart.destinyUnknown=new[]{1};
        Near(Rules.Collect(build,d).V("inc"),original-12,"unknown Steam node cannot contribute its base");
        PactDestinies.Set(heart,1,null);
        Near(Rules.Collect(build,d).V("inc"),original,"explicitly restored node gives its base");
        PactDestinies.Set(heart,1,TestDestiny(1,100350306,30,30));
        Assert(!build.Check(d),"Medium cannot occupy Micro");
        PactDestinies.Set(heart,1,TestDestiny(1,100350006,19,16));
        Assert(!build.Check(d),"out-of-range or invented rolls are rejected");
        PactDestinies.Set(heart,1,null);

        heart.allocated=3;
        var other=new PactSelection{id=21210,allocated=3};
        build.pacts[1]=other;
        const int dual=100350749;
        PactDestinies.Set(heart,7,TestDestiny(7,dual));
        Assert(!Pactspirits.CombatEffects(build,d.pactspirits).Any(effect=>effect.Effect.stat==dual),"unpaired Dual contributes nothing");
        var separate=Storage.Clone(build);PactDestinies.Set(separate.pacts[0],7,null);
        PactDestinies.Set(separate.pacts[1],7,TestDestiny(7,dual));
        Assert(!Pactspirits.CombatEffects(separate,d.pactspirits).Any(effect=>effect.Effect.stat==dual),"Dual does not pair across separate pages");
        PactDestinies.Set(other,7,TestDestiny(7,dual));
        Assert(Pactspirits.CombatEffects(build,d.pactspirits).Single(effect=>effect.Effect.stat==dual).Effect.kind==null,
            "two combat branches of one page form one informational Dual pair");
        other.allocated=1;
        Assert(!Pactspirits.CombatEffects(build,d.pactspirits).Any(effect=>effect.Effect.stat==dual),"inactive copy does not complete Dual");

        var layout=TestDestiny(11,350900);layout.slots=PactDestinies.Layouts[4];
        PactDestinies.Set(heart,11,layout);
        PactDestinies.Set(heart,16,TestDestiny(16,100350006,16,18));
        PactDestinies.Set(heart,12,TestDestiny(12,100350104,2));
        Assert(build.Check(d)&&!Pactspirits.CombatEffects(build,d.pactspirits).Any(effect=>effect.Effect.stat==100350006),
            "additional slots do not activate before the main node");
        heart.allocated=10;
        Assert(Pactspirits.CombatEffects(build,d.pactspirits).Any(effect=>effect.Effect.stat==100350006)&&
            Rules.Collect(build,d).V("sealComp")==2,"main node opens confirmed extra slots with ordinary supported effects");
        PactDestinies.Set(heart,10,TestDestiny(10,dual));
        Assert(!build.Check(d),"major node 10 cannot be replaced");
        PactDestinies.Set(heart,10,null);
        var badLayout=TestDestiny(11,350900);badLayout.slots=new[]{PactDestinies.Middle,PactDestinies.Middle,PactDestinies.Small};
        PactDestinies.Set(heart,11,badLayout);
        Assert(!build.Check(d),"unverified Undetermined layout is rejected");
        PactDestinies.Set(heart,11,null);
        Assert(PactDestinies.Find(heart,16)==null,"removing node 11 clears its dependent assignments");
        heart.allocated=3;
        var scenario=new DamageScenario();
        string before=scenario.Snapshot(build);
        PactDestinies.Set(heart,1,TestDestiny(1,100350006,16,18));
        Assert(before!=scenario.Snapshot(build)&&scenario.Snapshot(Storage.Clone(build))==scenario.Snapshot(build),
            "known Destiny changes the scenario fingerprint and survives JSON serialization");

        PactDestinies.Set(heart,1,null);
        plan.SelectBuild(build);plan.UpdateLayout();
        ClickTag(plan,"nav-pacts");
        Find<Expander>(plan).Single(x=>x.Tag as string=="pact-destinies").IsExpanded=true;plan.UpdateLayout();
        ScenarioText(plan,"destiny-search","100350006");
        Find<ComboBox>(plan).Single(x=>x.Tag as string=="destiny-card").SelectedIndex=0;plan.UpdateLayout();
        ScenarioText(plan,"destiny-roll-0","16");ScenarioText(plan,"destiny-roll-1","18");
        ClickTag(plan,"destiny-apply");ClickTag(plan,"pact-save");
        var saved=Storage.Open(d).builds[0];
        string file=Path.Combine(Storage.Folder,"destiny-export.json");
        File.WriteAllText(file,Storage.Json.Serialize(saved));
        var imported=Storage.Import(file,d);
        Assert(saved.version==6&&PactDestinies.Find(imported.pacts[0],1).rolls.SequenceEqual(new[]{16d,18d}),
            "WPF search, edit and save, Save/Open and exported Destiny round-trip");
        ClickTag(plan,"nav-pacts");
        Find<Expander>(plan).Single(x=>x.Tag as string=="pact-destinies").IsExpanded=true;plan.UpdateLayout();
        ClickTag(plan,"destiny-remove");ClickTag(plan,"pact-save");
        Assert(PactDestinies.Find(Storage.Open(d).builds[0].pacts[0],1)==null,"WPF remove restores the base node");
        CheckSteamDestinies(d);
        Console.WriteLine("OK Destiny: 193 entries, +4 replacement, active-page Dual, slots 11–16, WPF, JSON and exact Steam projection");
    }

    static void CheckSteamDestinies(Catalog d){
        const string points="+ContractInfosV2+pointDatas+";
        var fixture=new StringBuilder(Login("8003","97")+Dressed("1","1","7349","20"));
        Action<string,string> field=(path,value)=>fixture.Append(path).Append(" [").Append(value).Append("]\n");
        field("+ContractInfosV2+ContractDatas+1+areaId","1");field("+ContractInfosV2+ContractDatas+1+servantId","21220");
        field("+ServantInfos+servantData+1+servantId","21220");field("+ServantInfos+servantData+1+starLevel","0");
        Action<int,string,string,string> node=(index,id,variant,type)=>{
            var row=points+index;
            field(row+"+contractPointId",id);
            field(row+"+isActive","true");field(row+"+selectContract",variant);
            field(row+"+pointType",type);
        };
        Action<int,string,string[]> rolls=(index,branch,values)=>{
            for(int i=0;i<values.Length;i++)field(points+index+"+"+branch+"+1+DynArgs+"+(i+1),values[i]);
        };
        node(1,"101","2","CPT_SMALL");field(points+"1+tattoInfo+BaseAffix+1+Id","100350006");
        rolls(1,"tattoInfo+BaseAffix",new[]{"16","17"});
        field(points+"1+Modifiers+1+Id","100350006");rolls(1,"Modifiers",new[]{"16","17"});
        node(2,"102","1","CPT_SMALL");
        node(3,"107","2","CPT_MIDDLE");field(points+"3+tattoInfo+BaseAffix+1+Id","100350536");
        node(4,"103","2","CPT_SMALL");field(points+"4+tattoInfo+BaseAffix+1+Id","100350006");
        rolls(4,"tattoInfo+BaseAffix",new[]{"16","17"});
        field(points+"4+Modifiers+1+Id","100350006");rolls(4,"Modifiers",new[]{"17","17"});
        node(5,"104","2","CPT_MIDDLE");field(points+"5+tattoInfo+BaseAffix+1+Id","100350006");
        rolls(5,"tattoInfo+BaseAffix",new[]{"16","17"});
        node(6,"108","2","CPT_MIDDLE");field(points+"6+tattoInfo+BaseAffix+1+Id","100350306");
        field(points+"6+Modifiers+1+Id","100350306");rolls(6,"Modifiers",new[]{"30","31"});
        node(7,"111","2","CPT_MIDDLE");field(points+"7+tattoInfo+BaseId","350900");
        field(points+"7+tattoInfo+ExtraContractPoints+1","CPT_MIDDLE");
        field(points+"7+tattoInfo+ExtraContractPoints+2","CPT_MIDDLE");
        node(8,"112","2","CPT_MIDDLE");field(points+"8+tattoInfo+BaseAffix+1+Id","100350749");
        node(9,"113","2","CPT_MIDDLE");field(points+"9+tattoInfo+BaseAffix+1+Id","100350749");
        string file=Path.Combine(Storage.Folder,"destiny.log");
        File.WriteAllText(file,fixture.ToString()+"end\n");
        var build=SteamLogImport.Scan(d,file,false).Snapshots.Single().CreateBuild(d);
        var p=build.pacts[0];
        Assert(build.Check(d)&&p.allocated==6&&PactDestinies.Find(p,1).rolls.SequenceEqual(new[]{16d,17d})&&
            PactDestinies.Find(p,7).id==100350536&&PactDestinies.Find(p,8).rolls.SequenceEqual(new[]{30d,31d})&&
            PactDestinies.Find(p,11).slots.SequenceEqual(new[]{PactDestinies.Middle,PactDestinies.Middle})&&
            PactDestinies.Find(p,12).id==100350749&&PactDestinies.Find(p,13).id==100350749,
            "exact Steam identities, exact and equivalent matching rolls, fixed card and verified extra structure");
        Assert(!PactDestinies.Unknown(p,2)&&new[]{3,4}.All(point=>PactDestinies.Unknown(p,point)&&PactDestinies.Find(p,point)==null),
            "explicit baseline is known; conflicting arguments and type mismatch suppress the original node");
        Near(Rules.Collect(build,d).V("inc"),58,"exact imported damage and explicitly selected base node both apply");
        fixture.Clear();
        fixture.Append(Login("8003","97")+Dressed("1","1","7349","20"));
        field("+ContractInfosV2+ContractDatas+1+areaId","1");field("+ContractInfosV2+ContractDatas+1+servantId","21220");
        field("+ServantInfos+servantData+1+servantId","21220");field("+ServantInfos+servantData+1+starLevel","0");
        node(1,"101","1","CPT_SMALL");node(2,"102","1","CPT_SMALL");
        File.WriteAllText(file,fixture.ToString()+"end\n");
        var plain=SteamLogImport.Scan(d,file,false).Snapshots.Single().CreateBuild(d);
        Assert(plain.pacts[0].allocated==2&&!plain.pacts[0].allocationUnknown&&plain.pacts[0].rank==1&&
            !plain.pacts[0].rankUnknown&&plain.pacts[0].destinies==null&&PactDestinies.Unknown(plain.pacts[0],3),
            "complete log confirms base points and leaves unlisted nodes unknown");
        plain.@base["flat"]=100;
        var old=Storage.Clone(plain);old.pacts[0].destinyUnknown=null;
        Near(Rules.Collect(plain,d).V("inc"),24,"two proven base points retain the ordinary bonuses");
        Near(Rules.Totals(plain,d).V("dps"),Rules.Totals(old,d).V("dps"),"no-Fate Steam snapshot preserves old DPS");
        fixture.Clear();
        fixture.Append(Login("8003","97")+Dressed("1","1","7349","20")+"+bag+wearItems\n");
        field("+ContractInfosV2+ContractDatas+1+areaId","1");field("+ContractInfosV2+ContractDatas+1+servantId","21220");
        field("+ServantInfos+servantData+1+servantId","21220");field("+ServantInfos+servantData+1+starLevel","0");
        foreach(int point in d.pactspirits.Find(21220).order.Take(10)){
            string row=points+point;
            field(row+"+contractPointId",(100+point).ToString());
            field(row+"+isActive",point<=2?"true":"false");
            field(row+"+selectContract","1");
        }
        File.WriteAllText(file,fixture.ToString()+"end\n");
        var full=SteamLogImport.Scan(d,file,false).Snapshots.Single().CreateBuild(d);
        Assert(full.pacts[0].allocated==2&&full.pacts[0].destinyUnknown==null,
            "complete normal nodes and absent root are a known no-Fate page");
        Assert(full.gearCoverage==null,"explicit empty equipment list is complete");
        full.damage=new DamageProfile{weapon=false};
        full.damage.damage[2]=new DamageRange{min=100,max=100};
        full.scenario=new DamageScenario{target="neutral",targetLevel=90,duration=20,conditions="Прямой урон",
            conditionsConfirmed=true,resistance=new double?[]{0,0,0,0,0},sources=new[]{
                new DamageSource{slot=0,mode=DamageSource.Rotation,amount=100,skillId=DamageScenario.SkillId(d,full.skills[0])}}};
        full.scenario.measurement=full.scenario.Capture(full,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        Assert(DamageCalculator.Evaluate(d,full)[0].Scenario.Deviation.HasValue,
            "a known no-Fate Steam page permits comparison when all other inputs match");
    }
}
}
#endif
