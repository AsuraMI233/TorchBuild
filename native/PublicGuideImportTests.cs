#if TEST
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    const string GuideTestSlug="d38-fixture";
    const string GuideIris="d397380a-d947-5f11-b25e-381cf6311f04";
    const string GuideRehan="1a3e0c2c-aecd-5a05-8808-bd44324fb946";
    const string GuideFrostSpike="e5bd5a80-cefe-50a5-a499-ce6fb70e4845";
    const string GuideTrogMage="30c42fcb-0364-5545-861f-8294f2903950";
    const string GuideErosionMagus="95109085-5149-578b-b165-e38facc3cbaa";

    static string GuideFixture(int schema=2,string patch="SS14",bool draft=false,int level=94,object equipment=null,string mainSkillGuid=GuideFrostSpike,object target=null,object[] erosionSupports=null,object[] activeSupports=null){
        var frost=new {skillGuid=mainSkillGuid,enabled=true,level=20,supports=activeSupports??new object[]{
            new{supportGuid="63df58bc-a5b9-541a-8c57-993f05d59190",type="support",level=20}}};
        var trog=new {skillGuid=GuideTrogMage,enabled=true,level=20,supports=new object[0]};
        var erosion=new{skillGuid=GuideErosionMagus,enabled=true,level=20,supports=erosionSupports??new object[0]};
        var variation=new[]{
            new{id="base",name="Frost",hiddenInGuide=false,
                hero=(object)new{heroGuid=GuideRehan,heroId="Rehan: Seething Silhouette",traits=new[]{1}},
                config=new{characterLevel=95,enemyDummy=target},pactspirits=(object)new[]{new{guid="13fee19e-150c-579c-b9ea-8dde86732403",level=4,allocatedNodes=new[]{1,2}}},
                skills=(object)new{activeSkills=new object[]{frost,null,null,null,null},passiveSkills=new object[4]},
                gear=equipment??(object)new{equipped=new{helmet="equipped-1",mainHand="absent-base",offHand=(string)null},
                    inventory=new[]{new{id="equipped-1",rarity="Rare",gearCategory="helmet",gearSubType="str_helmet",
                        baseItem=new{name="Footman Helmet"},itemLevel=85,prefixes=new[]{new{value=9999}}}}}},
            new{id="iris",name="Profound",hiddenInGuide=false,
                hero=(object)new{heroGuid=GuideIris,heroId="Iris: Vigilant Breeze",traits=new int[0]},
                config=new{characterLevel=level,enemyDummy=target},pactspirits=(object)null,
                skills=(object)new{activeSkills=new object[]{trog,null,null,null,null},passiveSkills=new object[]{erosion,null,null,null}},
                gear=(object)null},
            new{id="private",name="Hidden",hiddenInGuide=true,hero=(object)null,
                config=new{characterLevel=100,enemyDummy=target},pactspirits=(object)null,skills=(object)null,gear=(object)null}
        };
        var body=Storage.Json.Serialize(new{patch,loadouts=new{loadouts=variation}});
        return Storage.Json.Serialize(new{slug=GuideTestSlug,title="Guide fixture",patchVersion="SS14",
            schemaVersion=schema,isDraft=draft,damage="123456789",compressedBuildData=GuideLiteralFixture(body)});
    }

    // Literal-only stream for synthetic fixtures, including non-ASCII UTF-16 code units.
    static string GuideLiteralFixture(string data){
        const string alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+-";
        var output=new StringBuilder();
        int word=0,position=0;
        Action<int,int> write=(value,bits)=>{
            for(int bit=0;bit<bits;bit++){
                word=(word<<1)|((value>>bit)&1);
                if(++position==6){output.Append(alphabet[word]);position=word=0;}
            }
        };
        write(data[0]<=255?0:1,2);
        write(data[0],data[0]<=255?8:16);
        int width=3,remaining=4;
        for(int i=1;i<data.Length;i++){
            int length=data[i]<=255?8:16;
            write(length==8?0:1,width);write(data[i],length);
            remaining-=2;
            if(remaining==0){remaining=1<<width;width++;}
        }
        write(2,width);write(0,6-position);
        return output.ToString();
    }

    static void GuideReject(Action action,string cause){
        try{action();}catch(InvalidDataException){return;}
        throw new Exception(cause);
    }

    static void CheckPublicGuideImport(Catalog catalog){
        string fixture=GuideFixture();
        var request=PublicGuideImport.ParseInput("https://tlicompendium.com/en/build-guides/d38-fixture?build=iris");
        Assert(request.Slug==GuideTestSlug&&request.VariantId=="iris"&&PublicGuideImport.ParseInput(GuideTestSlug).VariantId==null,
            "guide input selects the exact public variant");
        foreach(var url in new[]{"http://tlicompendium.com/en/build-guides/d38-fixture",
            "https://tlicompendium.com.evil.example/en/build-guides/d38-fixture",
            "https://other.example@tlicompendium.com/en/build-guides/d38-fixture",
            "https://tlicompendium.com:444/en/build-guides/d38-fixture",
            "https://tlicompendium.com/en/build-guides/d38-fixture?build=iris&build=base",
            "https://tlicompendium.com/en/build-guides/d38-fixture?build=%2fhidden"})
            GuideReject(()=>PublicGuideImport.ParseInput(url),"guide route rejects "+url);
        Assert(PublicGuideCompression.Decode("IIo",CancellationToken.None)=="AAA"&&
            PublicGuideCompression.Decode(GuideLiteralFixture("Мороз•"),CancellationToken.None)=="Мороз•",
            "decode extends a forward dictionary entry and handles 16-bit literals");
        foreach(var bad in new[]{"II","IIoA","II$","IIp","?","",new string('A',PublicGuideCompression.InputLimit+1)})
            GuideReject(()=>PublicGuideCompression.Decode(bad,CancellationToken.None),"corrupt stream must fail");
        GuideReject(()=>PublicGuideCompression.Decode("IIo",CancellationToken.None,2),"decompressed cap enforced");
        GuideReject(()=>PublicGuideImport.Read(new string('x',PublicGuideImport.ResponseBytes+1),GuideTestSlug),"response cap enforced");
        var token=new CancellationToken(true);
        try{
            PublicGuideCompression.Decode("IIo",token);
            throw new Exception("decoder ignores cancellation");
        }catch(OperationCanceledException){}
        GuideReject(()=>PublicGuideImport.Read(fixture,"wrong-slug"),"wrong guide slug rejected");
        GuideReject(()=>PublicGuideImport.Read(GuideFixture(schema:3),GuideTestSlug),"unknown guide schema rejected");
        GuideReject(()=>PublicGuideImport.Read(GuideFixture(patch:"SS13"),GuideTestSlug),"wrong decoded patch rejected");
        GuideReject(()=>PublicGuideImport.Read(GuideFixture(draft:true),GuideTestSlug),"draft rejected");
        Assert(PublicGuideImport.Read(GuideFixture(schema:1),GuideTestSlug).Variants.Length==2,"schema 1 supported independently");
        var guide=PublicGuideImport.Read(fixture,GuideTestSlug);
        Assert(guide.AuthorDps==123456789&&guide.Variants.Select(loadout=>loadout.Id).SequenceEqual(new[]{"base","iris"}),
            "visible variants only and guide DPS remains separate");
        GuideReject(()=>guide.CreateBuild(catalog,"private"),"hidden variant cannot be imported");
        GuideReject(()=>PublicGuideImport.Read(GuideFixture(level:101),GuideTestSlug).CreateBuild(catalog,"iris"),"invalid level rejected");
        var frost=guide.CreateBuild(catalog,"base");
        var iris=guide.CreateBuild(catalog,"iris");
        Assert(frost.Check(catalog)&&frost.level==95&&frost.skills[0].links[0].id=="Haunt"&&
            frost.gear[0]!=null&&frost.gear[0].refId=="Footman_Helmet"&&frost.gear[0].ilvl==85&&frost.gear[0].picks.Count==0&&
            frost.gear[4]==null&&frost.gearCoverage[4].Single().weaponInput&&frost.scenario==null&&
            frost.pacts[0].id==2330&&frost.pacts[0].rank==4&&frost.pacts[0].allocationUnknown&&
            !Pactspirits.CombatEffects(frost,catalog.pactspirits).Any(),"proven SS14 fields only");
        Assert(iris.Check(catalog)&&DamageScenario.SkillId(catalog,iris.skills[0])==DamageCalculator.TrogMageId&&
            catalog.mechanics.Find(iris.skills[5].name).id=="Summon_Erosion_Magus"&&iris.publicGuideCoverage.mainMissing==null&&
            !DamageCalculator.Evaluate(catalog,iris)[0].Dps.HasValue&&guide.CreateBuild(catalog,"iris").id!=iris.id,
            "Trog Mage is recognized independently and the passive summon remains passive");
        var scenario=ScenarioTestBuild(catalog);
        scenario.publicGuideCoverage=frost.publicGuideCoverage;
        scenario.scenario.measurement=scenario.scenario.Capture(scenario,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        var report=DamageCalculator.Evaluate(catalog,scenario)[0];
        Assert(report.Dps==140&&!report.Scenario.Deviation.HasValue&&DamageComparison.CoverageIssue(report)!=null,
            "guide coverage survives a synthetically matched measurement without hiding known DPS");
        Assert(SurvivalCalculator.Evaluate(catalog,SurvivalCalculator.DefaultThreat,frost)[0].Unknown
            .Any(warning=>warning.Contains("публичного гайда")),"survival carries the imported coverage");

        string folder=Storage.Folder;
        Storage.Folder=Path.Combine(folder,"public-guide");
        Directory.CreateDirectory(Storage.Folder);
        var plan=new Planner(catalog){ShowInTaskbar=false,Opacity=0,WindowState=WindowState.Normal,Width=900,Height=690};
        try{
            plan.Show();plan.LibraryView();plan.UpdateLayout();
            ClickTag(plan,"library-import");ClickTag(plan,"import-public-guide");
            var input=Find<TextBox>(plan).Single(box=>box.Tag as string=="public-guide-input");
            input.Text="https://other.example/";ClickTag(plan,"public-guide-preview");
            Assert(!SteamButton(plan,"public-guide-save").IsEnabled&&Find<TextBlock>(plan)
                .Single(x=>x.Tag as string=="public-guide-status").Text.Contains("HTTPS"),"fourth entry explains invalid link");
            ClickTag(plan,"public-guide-back");ClickTag(plan,"import-cancel");
            Assert(!File.Exists(Storage.FileName)&&plan.lib.builds.Count==0,"cancel leaves empty library untouched");

            var waiting=new TaskCompletionSource<PublicGuideSnapshot>();
            bool canceled=false;
            plan.ShowPublicGuideImport(plan.ShowMain,(wanted,ct)=>{
                ct.Register(()=>canceled=true);
                return waiting.Task;
            });
            plan.UpdateLayout();
            Find<TextBox>(plan).Single(box=>box.Tag as string=="public-guide-input").Text=GuideTestSlug;
            ClickTag(plan,"public-guide-preview");ClickTag(plan,"public-guide-back");
            waiting.SetResult(guide);
            Assert(canceled&&!File.Exists(Storage.FileName)&&plan.lib.builds.Count==0,"back cancels an outstanding request");

            plan.SelectBuild(ScenarioTestBuild(catalog));
            string sourceId=plan.b.id,sourceNotes=plan.b.notes,sourceFile=File.ReadAllText(Storage.FileName);
            plan.ShowPublicGuideImport(plan.ShowMain,(wanted,ct)=>Task.FromResult(guide));plan.UpdateLayout();
            input=Find<TextBox>(plan).Single(box=>box.Tag as string=="public-guide-input");
            input.Text="https://tlicompendium.com/en/build-guides/d38-fixture?build=iris";
            ClickTag(plan,"public-guide-preview");
            var picker=Find<ComboBox>(plan).Single(box=>box.Tag as string=="public-guide-variants");
            Assert(picker.SelectedIndex==1&&picker.Items.Count==2&&Find<TextBlock>(plan).Any(t=>t.Text.Contains("Module: Trog Mage"))&&
                Find<TextBlock>(plan).Any(t=>t.Text.Contains("DPS из публикации"))&&sourceFile==File.ReadAllText(Storage.FileName),
                "preview selects the linked variant, shows the gap and saves nothing");
            picker.SelectedIndex=0;plan.UpdateLayout();
            Assert(Find<TextBlock>(plan).Any(t=>t.Text.Contains("перенесена основа")),"changing variant updates visible transfers");
            var newGuide=PublicGuideImport.Read(GuideFixture(equipment:GuideRollEquipment()),GuideTestSlug);
            CheckPublicGuideRolls(catalog,newGuide);
            plan.ShowPublicGuideImport(plan.ShowMain,(wanted,ct)=>Task.FromResult(newGuide));plan.UpdateLayout();
            Find<TextBox>(plan).Single(box=>box.Tag as string=="public-guide-input").Text=GuideTestSlug;
            ClickTag(plan,"public-guide-preview");
            Assert(Find<TextBlock>(plan).Any(t=>t.Text.Contains("подтверждённых свойств: 2"))&&
                Find<TextBlock>(plan).Any(t=>t.Text.Contains("строки экипировки 11"))&&
                Storage.Open(catalog).builds.Count==1,"public guide previews exact rows, partial unique and skips without saving");
            ClickTag(plan,"public-guide-save");
            var rolled=Storage.Open(catalog).builds.First();
            Assert(rolled.gear[2].picks.Count==6&&rolled.gear[1].mods.V("hp")==200&&
                rolled.gear[1].rolls.Length==0&&rolled.gearCoverage[1].Length==1,
                "known rolls and individual coverage survive WPF Save/Open");
            plan.ShowPublicGuideImport(plan.ShowMain,(wanted,ct)=>Task.FromResult(guide));plan.UpdateLayout();
            Find<TextBox>(plan).Single(box=>box.Tag as string=="public-guide-input").Text=
                "https://tlicompendium.com/en/build-guides/d38-fixture?build=iris";
            ClickTag(plan,"public-guide-preview");
            var priorFile=File.ReadAllText(Storage.FileName);
            string goodFolder=Storage.Folder;
            string obstruction=Path.Combine(goodFolder,"write-blocked");
            File.WriteAllText(obstruction,"fixture");
            Storage.Folder=obstruction;
            try{
                ClickTag(plan,"public-guide-save");
                Assert(plan.lib.builds.Count==2&&plan.b.id==rolled.id&&Find<TextBlock>(plan)
                    .Single(x=>x.Tag as string=="public-guide-status").Text.Contains("Не удалось"),"save failure leaves the source selected");
            }finally{Storage.Folder=goodFolder;}
            Assert(File.ReadAllText(Storage.FileName)==priorFile,"save failure preserves existing library bytes");
            ClickTag(plan,"public-guide-save");
            var reopened=Storage.Open(catalog);
            var saved=reopened.builds.First();
            Assert(reopened.builds.Count==3&&reopened.builds[2].id==sourceId&&reopened.builds[2].notes==sourceNotes&&
                saved.id!=sourceId&&saved.publicGuideCoverage.variantId=="iris"&&saved.scenario==null&&
                DamageCalculator.Evaluate(catalog,saved)[0].Unavailable.Contains("Module: Trog Mage"),
                "separate copy preserves unsupported coverage after Save/Open");
            string export=Path.Combine(goodFolder,"guide-export.json");
            Storage.ExportBuild(export,saved);
            Assert(Storage.Import(export,catalog).publicGuideCoverage.missing.SequenceEqual(saved.publicGuideCoverage.missing),
                "standalone JSON keeps guide coverage");
        }finally{plan.Close();Storage.Folder=folder;}
        Console.WriteLine("OK D38 public SS14 guide: schemas 1/2, LZ bounds, hidden variants, coverage, WPF cancellation and Save/Open");
        CheckPublicGuideDpsAndOathkeeper(catalog);
    }
    static object GuideRollValue(double value,double min,double max,string sign=null,string unit=null){
        return new{value,minValue=min,maxValue=max,sign,unit};
    }
    static object GuideAffix(string modifierDescription,string tier,params object[] rolledValues){
        return new{modifierDescription,tier,rolledValues};
    }
    static object GuideUniqueLine(string description,string variant,params object[] rolledValues){
        return new{description,variant,rolledValues};
    }

    static object GuideRollEquipment(){
        // Public examples: Rehan Profound (gloves and chest), Erika Icy Blade (blade).
        // Cold on the sword uses the same canonical T1 weapon pool as the public Rehan claw.
        var gloves=new{id="gloves",rarity="Rare",gearCategory="gloves",gearSubType="int_gloves",
            baseItem=new{name="Long Night Sorcerer's Wristband"},itemLevel=100,
            prefixes=new[]{GuideAffix("+# gear Energy Shield","1",GuideRollValue(273,239,340,"+")),
                GuideAffix("+#% gear Energy Shield","1",GuideRollValue(60,47,66,"+","%")),
                GuideAffix("+#% damage","1",GuideRollValue(62,51,72,"+","%"))},
            suffixes=new[]{GuideAffix("+#% Critical Strike Rating","1",GuideRollValue(100,85,120,"+","%")),
                GuideAffix("+#% Critical Strike Damage","1",GuideRollValue(54,44,60,"+","%")),
                GuideAffix("+#% Fire Resistance","1",GuideRollValue(25,19,27,"+","%"))}};
        var armor=new{id="armor",rarity="Legendary",gearCategory="chest_armor",gearSubType="str_chest_armor",
            legendaryItem=new{name="Varagon's Lament"},legendaryMods=new[]{
                GuideUniqueLine("+20% Cold Resistance","normal",GuideRollValue(20,10,20,"+","%")),
                GuideUniqueLine("+30 to Max Frostbite Rating","normal",GuideRollValue(30,20,30,"+")),
                GuideUniqueLine("+200 Max Life","normal",GuideRollValue(200,150,200,"+")),
                GuideUniqueLine("+190 Max Life","corroded",GuideRollValue(190,150,200,"+"))}};
        var sword=new{id="sword",rarity="Rare",gearCategory="one_handed",gearSubType="one-handed_sword",
            baseItem=new{name="Shadowless Swordsman's Blade"},itemLevel=100,
            prefixes=new[]{GuideAffix("+#% Gear Physical Damage","1",GuideRollValue(80,56,100,"+","%")),
                GuideAffix("Adds # - # Physical Damage to the gear","1",GuideRollValue(37,36,38),GuideRollValue(45,44,46)),
                GuideAffix("Adds # - # Cold Damage to the gear","1",GuideRollValue(126,125,127),GuideRollValue(166,165,167))},
            suffixes=new[]{GuideAffix("+#% gear Attack Speed","1",GuideRollValue(30,23,32,"+","%")),
                GuideAffix("+#% Critical Strike Rating","1",GuideRollValue(130,128,180,"+","%")),
                GuideAffix("+#% Fire Resistance","1",GuideRollValue(25,19,27,"+","%"))}};
        var helmet=new{id="helm",rarity="Rare",gearCategory="helmet",gearSubType="str_helmet",
            baseItem=new{name="Footman Helmet"},itemLevel=85,
            prefixes=new[]{GuideAffix("+# Max Life","1",GuideRollValue(170,154,220,"+")),
                GuideAffix("+# Max Life","2",GuideRollValue(155,129,154,"+"))},
            suffixes=new[]{GuideAffix("+# Max Life","2",GuideRollValue(150,129,154,"+"))}};
        return new{equipped=new{helmet="helm",chest="armor",gloves="gloves",mainHand="sword",boots=(string)null,
            necklace=(string)null,ring1=(string)null,ring2=(string)null,belt=(string)null,offHand=(string)null},
            inventory=new object[]{gloves,armor,sword,helmet}};
    }

    static void CheckPublicGuideRolls(Catalog catalog,PublicGuideSnapshot guide){
        var build=guide.CreateBuild(catalog,"base");
        var gloves=build.gear[2];
        var armor=build.gear[1];
        var sword=build.gear[4];
        Assert(gloves.picks.Count==6&&gloves.picks.Single(pick=>pick.id=="105420001").values.Single()==273&&
            gloves.mods.Count==0&&build.gearCoverage[2]==null,"proven SS14 suffixes and prefixes use canonical choices once");
        Assert(armor.refId=="Divine_Arbiters_Defense"&&armor.mods.Count==2&&armor.mods.V("hp")==200&&armor.mods.V("cold")==20&&
            armor.rolls.Length==0&&build.gearCoverage[1].Length==1,"unique match uses semantics and exact rolls, partial line gaps remain");
        Assert(build.gear[0].picks.Count==0&&build.gearCoverage[0].Length==1&&sword.picks.Count==5&&
            build.gearCoverage[4].Length==1&&sword.mods.Count==0,"wrong item level, range, side and pool are skipped");
        var totals=Rules.Collect(build,catalog);
        Near(totals.V("es"),(146+273)*1.6,"local shield applies once");
        Near(totals.V("inc"),62,"increased damage applies once");
        Near(totals.V("critInc"),230,"global crit adds once");
        Near(totals.V("multi"),204,"global critical damage adds once");
        Near(totals.V("fire"),25,"fire resistance applies once");
        Near(totals.V("cold"),20,"unique resistance applies once");
        var clone=Storage.Clone(build);
        clone.gear[1].mods.Clear();
        var defense=SurvivalCalculator.Evaluate(catalog,SurvivalCalculator.DefaultThreat,clone,build);
        Near(defense[1].TotalLife-defense[0].TotalLife,200,"unique life adds once");
        Assert(defense[1].Unknown.Count>0,"partial public gear never proves defense parity");
        build.damage=DamageSkills.ImportedSpikeProfile(catalog,build);
        build.damage.weaponCrit=false;build.damage.crit=0;
        var report=DamageCalculator.Evaluate(catalog,build)[0];
        Near(report.Stats.V("rate"),1.5*1.3,"weapon speed modifies its base once");
        double hit=(((178+37)*1.8+126)+((178+45)*1.8+166))/2;
        Near(report.Dps.Value,hit*2.01*1.008*1.62*1.5*1.3,"typed local rolls enter weapon packets once");
        Assert(DamageComparison.CoverageIssue(report)!=null,"verified rolls retain partial guide coverage");
        Console.WriteLine("OK D39 rolls: public rare/unique values, local ranges, crit, resistance, one contribution and slot gaps");
    }

    static void CheckPublicGuideDpsAndOathkeeper(Catalog catalog){
        var target=new{level=85,armorMitPct=50,fireRes=30,coldRes=30,lightningRes=30,erosionRes=30,rarity="boss"};
        var equipment=GuideOathkeeper();
        Func<string,Build> build=guid=>PublicGuideImport.Read(GuideFixture(equipment:equipment,mainSkillGuid:guid,target:target),GuideTestSlug)
            .CreateBuild(catalog,"base");
        var spike=build(GuideFrostSpike);
        var bolt=build("c38652aa-adcc-5fd3-93c8-7f7d598276a4");
        var summary=build("2164818f-5aee-5327-b9d3-b30520ccd7a9");
        Assert(spike.damage.ss14.skillId==DamageSkills.FrostSpike&&bolt.damage.ss14.skillId==DamageSkills.FrostBolt&&
            spike.damage.weapon&&spike.damage.weaponCrit&&!bolt.damage.weapon&&!bolt.damage.weaponCrit&&
            spike.damage.ss14.hits==null&&bolt.damage.ss14.hits==null&&bolt.damage.resistance.All(x=>!x.HasValue)&&spike.scenario==null,
            "known public cards open with the existing neutral partial inputs");
        var weapon=spike.gear[4];
        var lines=PublicGuideImport.CompendiumRollLines(weapon).ToArray();
        Assert(spike.Check(catalog)&&weapon.compendiumRolls.Length==2&&lines.Any(line=>line.Contains("26 - 36"))&&
            lines.Any(line=>line.StartsWith("+13%"))&&weapon.mods.Count==0&&spike.gearCoverage[4].Length==1,
            "Oathkeeper keeps exactly the verified locally scoped fire and speed");
        var original=DamageCalculator.Evaluate(catalog,spike)[0];
        var clone=Storage.Clone(spike);
        clone.gear[4].compendiumRolls=null;
        var baseOnly=DamageCalculator.Evaluate(catalog,clone)[0];
        Near(original.Stats.V("rate"),baseOnly.Stats.V("rate")*1.13,"confirmed Oathkeeper local speed applies once");
        Assert(original.Packets.Any(packet=>packet.Path.Last()==DamageType.Fire&&packet.Input.Min==26&&packet.Input.Max==36)&&
            !baseOnly.Packets.Any(packet=>packet.Path.Last()==DamageType.Fire),"Oathkeeper fire stays in its own damage type");
        Assert(PublicGuideImport.TargetReference(spike).Contains("снижение физического урона 50%")&&
            PublicGuideImport.TargetReference(Storage.Clone(spike)).Contains("30 / 30 / 30 / 30"),"source target remains informational after cloning");
        var invalid=PublicGuideImport.Read(GuideFixture(target:new{level=85,armorMitPct="50",fireRes=30,coldRes=30,lightningRes=30,erosionRes=30,rarity="boss"}),
            GuideTestSlug).CreateBuild(catalog,"base");
        Assert(PublicGuideImport.TargetReference(invalid)==null,"invalid target type is not projected");
        var supportBuild=new Build{hero=0};
        foreach(string id in new[]{"Bulls_Rage","Timid","Thirst_Dew","Nourishment_of_Life"})
            Assert(catalog.mechanics.CanSupport(new Skill{name=catalog.mechanics.Find(id).name},"Extended_Duration",0,supportBuild),
                "SS14 numeric tag confirms Extended Duration for "+id);
        Assert(!catalog.mechanics.CanSupport(new Skill{name=catalog.mechanics.Find("Frost_Spike").name},"Extended_Duration",0,supportBuild)&&
            summary.damage==null&&DamageCalculator.Evaluate(catalog,summary)[0].Dps>0,"unrelated supports and summary arithmetic stay unchanged");

        var plan=new Planner(catalog){ShowInTaskbar=false,Opacity=0,WindowState=WindowState.Normal,Width=900,Height=690};
        string folder=Storage.Folder;
        Storage.Folder=Path.Combine(folder,"public-dps-and-oathkeeper");
        Directory.CreateDirectory(Storage.Folder);
        try{
            plan.Show();plan.SelectBuild(summary);plan.UpdateLayout();
            Assert(Find<TextBlock>(plan).Any(line=>line.Text.StartsWith("Сводная оценка"))&&
                Find<TextBlock>(plan).Any(line=>line.Text.Contains("без подтверждённой механики")),"overview labels the imported fallback");
            ClickTag(plan,"dps-open-report");
            Assert(Find<TextBlock>(plan).Any(line=>line.Text.Contains("Настройки цели калькулятора гайда"))&&
                Find<TextBlock>(plan).Any(line=>line.Text.Contains("без применения к расчёту")),"report shows referenced target without applying it");
            plan.SelectBuild(spike);
            var saved=Storage.Open(catalog).builds.Single(item=>item.id==spike.id);
            Assert(saved.damage.ss14.skillId==DamageSkills.FrostSpike&&saved.gear[4].compendiumRolls.Length==2,"card and scoped gear survive Save/Open");
        }finally{plan.Close();Storage.Folder=folder;}
        Console.WriteLine("OK D41 public DPS: card defaults, labelled summaries, Oathkeeper, verified support pairs and informational target");
    }

    static object GuideOathkeeper(){
        var sword=new{id="oathkeeper",rarity="Legendary",gearCategory="one_handed",gearSubType="one-handed_sword",
            legendaryItem=new{name="Oathkeeper"},legendaryMods=new[]{
                new{modId="5b495ac5-8f70-5630-af3c-d0dfb1d009cd",variant="normal",description="Adds 26 - 36 Fire Damage to the gear",
                    rolledValues=new[]{GuideRollValue(26,25,26),GuideRollValue(36,33,36)}},
                new{modId="32d1df76-e938-508e-9dc6-d1b0c2fc65e9",variant="normal",description="+13% gear Attack Speed",
                    rolledValues=new[]{GuideRollValue(13,11,13,"+","%")}}
            }};
        return new{equipped=new{mainHand="oathkeeper",offHand=(string)null},inventory=new[]{sword}};
    }

}
}
#endif
