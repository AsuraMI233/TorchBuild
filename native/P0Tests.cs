#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckP0(Catalog catalog,Planner plan,string mode){
        CheckLibraryRecovery(catalog);
        CheckDpsCoverage(catalog,plan);
        CheckAutomaticCrit(catalog,plan);
        CheckEquipmentCoverage(catalog,plan);
        Console.WriteLine("OK D30: library recovery, comparable DPS, automatic critical multiplier, per-slot equipment coverage ("+mode+")");
    }

    static void CheckLibraryRecovery(Catalog catalog){
        string originalFolder=Storage.Folder;
        const string itemId="Rusted_Bronze_Sword";
        var item=catalog.items[itemId];
        try{
            Storage.Folder=Path.Combine(originalFolder,"recovery");
            var good=new Build{hero=0,name="Доступный"};
            var missing=new Build{hero=0,name="Временный каталог"};
            missing.gear[4]=Gear.From(item);
            var prior=new Library{builds={good,missing},current=1};
            Storage.Save(prior);Storage.Save(prior);
            string source=Storage.FileName, backup=source+".bak";
            string original=File.ReadAllText(source), backupText=File.ReadAllText(backup);
            string mixed=original.Insert(original.LastIndexOf(']'),",{\"version\":99},null");
            File.WriteAllText(source,mixed);
            catalog.items.Remove(itemId);
            var library=Storage.Open(catalog);
            Assert(library.builds.Single().id==good.id&&library.current==0&&library.Recovery.rejected.Length==3&&
                library.Recovery.rejected[0].json.Contains(itemId)&&library.Recovery.rejected[1].reason.Contains("версия")&&
                library.Recovery.rejected[2].json=="null","per-row catalog, schema and null rejection");
            string sidecar=library.Recovery.Sidecar;
            Assert(File.Exists(sidecar)&&sidecar.Contains(library.Recovery.sha256)&&
                File.ReadAllText(sidecar).Contains("rejected"),"sidecar stores rejected JSON and is bound to the initial source");
            var window=new Planner(catalog);
            window.Show();window.LibraryView();window.UpdateLayout();
            Assert(Find<TextBlock>(window).Any(t=>t.Text.Contains("Запись 3")&&t.Text.Contains("версия")),
                "recovery panel describes rejected rows");
            window.Close();
            library=Storage.Open(catalog);
            library.builds[0].name="Сохранено в восстановлении";
            Storage.Save(library);
            Assert(File.ReadAllText(source)==mixed&&File.ReadAllText(backup)==backupText,"autosave keeps original and backup");
            catalog.items.Add(itemId,item);
            library=Storage.Open(catalog);
            Assert(library.Recovery.rejected.Length==2&&library.builds.Count==2&&library.builds.Any(b=>b.id==missing.id)&&
                library.builds[0].name=="Сохранено в восстановлении","catalog return recovers the original data and keeps edits");
            RecoveryMustFail(()=>Storage.Restore(library),"explicit restore refuses unresolved entries");
            File.AppendAllText(source,"\n");
            RecoveryMustFail(()=>Storage.Save(library),"stale sidecar cannot overwrite a changed source");
            File.WriteAllText(source,mixed);
            string state=File.ReadAllText(sidecar);
            File.WriteAllText(sidecar,"broken recovery file");
            library=Storage.Open(catalog);
            Assert(library.Recovery.Blocked&&library.builds.Count==2,"corrupted sidecar preserves available source entries");
            RecoveryMustFail(()=>Storage.Save(library),"corrupted sidecar protected from autosave");
            File.WriteAllText(sidecar,state);
            Assert(File.ReadAllText(source)==mixed&&File.ReadAllText(backup)==backupText,"all refused operations preserve the primary and backup");

            Storage.Folder=Path.Combine(originalFolder,"recoverable-catalog");
            Storage.Save(prior);Storage.Save(prior);
            source=Storage.FileName;backup=source+".bak";
            original=File.ReadAllText(source);backupText=File.ReadAllText(backup);
            catalog.items.Remove(itemId);
            library=Storage.Open(catalog);
            Assert(library.Recovery.rejected.Length==1,"catalog-only quarantine");
            catalog.items.Add(itemId,item);
            library=Storage.Open(catalog);
            Assert(library.Recovery.rejected.Length==0&&library.builds.Count==2,"catalog recovery is ready for publication");
            Storage.Restore(library);
            Assert(library.Recovery==null&&Storage.Open(catalog).Recovery==null&&
                File.ReadAllText(Directory.GetFiles(Storage.Folder,"*.before-recovery-*.json").Single())==original&&
                File.ReadAllText(backup)==backupText,"explicit recovery archives the exact primary and keeps the backup");

            File.WriteAllText(source,"{bad");
            library=Storage.Open(catalog);
            Assert(library.builds.Count==2&&library.Recovery.rootIssue.Contains("Корневой JSON")&&
                library.Recovery.rootIssue.Contains("резервная копия"),"broken root opens backup under protection");
            Storage.Save(library);
            Assert(File.ReadAllText(source)=="{bad"&&File.ReadAllText(backup)==backupText,"broken primary and backup remain intact");
        }finally{
            catalog.items[itemId]=item;
            Storage.Folder=originalFolder;
        }
    }

    static void RecoveryMustFail(Action operation,string message){
        bool refused=false;
        try{operation();}catch(IOException){refused=true;}
        Assert(refused,message);
    }

    static void CheckDpsCoverage(Catalog catalog,Planner plan){
        var first=ScenarioTestBuild(catalog);first.scenario=null;first.name="Сопоставимый левый";
        var second=Storage.Clone(first);second.name="Сопоставимый правый";second.id=Guid.NewGuid().ToString("N");
        first.damage.resistance=new double?[]{0,0,0,0,0};second.damage.resistance=new double?[]{0,0,0,0,0};
        second.damage.damage[2]=new DamageRange{min=120,max=120};
        var reports=DamageCalculator.Evaluate(catalog,first,second);
        Assert(DamageComparison.Issue(first,second,reports[0],reports[1],null)==null,"complete detailed profiles can be compared");
        plan.SelectBuild(first);plan.SelectBuild(second);
        plan.CompareView();plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Single(x=>x.Tag as string=="comparison-dps-delta").Text!="—","complete WPF pair displays DPS difference");
        second.damage.modifiers=new[]{new DamageModifier{name="Проверка покрытия",condition=-1}};
        plan.CompareView();plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Single(x=>x.Tag as string=="comparison-dps-delta").Text=="—"&&
            Find<TextBlock>(plan).Any(x=>x.Text.Contains("Проверка покрытия")),"partial WPF pair hides delta and gives the specific reason");
        second.damage.modifiers=new DamageModifier[0];second.damage.resistance[2]=null;
        reports=DamageCalculator.Evaluate(catalog,first,second);
        Assert(DamageComparison.Issue(first,second,reports[0],reports[1],null).Contains("защита цели"),"unknown independent defense blocks delta");
        var common=new[]{0d,0d,0d,0d,0d};
        reports=DamageCalculator.EvaluateAgainst(catalog,common,first,second);
        Assert(DamageComparison.Issue(first,second,reports[0],reports[1],common)==null,"explicit common defense supplies the missing input");
        second.damage.resistance[2]=20;
        reports=DamageCalculator.Evaluate(catalog,first,second);
        Assert(DamageComparison.Issue(first,second,reports[0],reports[1],null).Contains("различаются"),"different known target defense blocks delta");
        second.damage.factor=-1;
        reports=DamageCalculator.Evaluate(catalog,first,second);
        Assert(reports[1].Error!=null&&DamageComparison.Issue(first,second,reports[0],reports[1],null)==reports[1].Error,
            "calculation errors participate in the common comparison gate");
        second.damage.factor=100;
    }

    static void CheckAutomaticCrit(Catalog catalog,Planner plan){
        var b=new Build{hero=0,name="Критический множитель"};
        b.skills[0]=new Skill{name="Морозный шип",level=20};
        b.gear[4]=Gear.From(catalog.items["Rusted_Bronze_Sword"]);
        b.@base["multi"]=319;
        b.damage=DamageSkills.ImportedSpikeProfile(catalog,b);
        b.damage.weaponCrit=false;b.damage.crit=100;
        Near(DamageCalculator.Evaluate(catalog,b)[0].Stats["multi"],319,"initial automatic critical multiplier");
        b.@base["multi"]=339;
        plan.SelectBuild(b);
        var reopened=Storage.Open(catalog).builds.First();
        var automatic=DamageCalculator.Evaluate(catalog,reopened)[0];
        Assert(reopened.damage.autoCritMultiplier,"automatic mode survives Save/Open");
        Near(automatic.Stats["multi"],339,"automatic multiplier updates to 339 after reopen");
        plan.EditDamage();plan.UpdateLayout();
        Find<CheckBox>(plan).Single(toggle=>toggle.Tag as string=="dps-crit-multiplier-auto").IsChecked=false;
        Press(plan,"Сохранить профиль DPS");
        reopened=Storage.Open(catalog).builds.First();
        var manual=DamageCalculator.Evaluate(catalog,reopened)[0];
        Assert(!reopened.damage.autoCritMultiplier&&automatic.Stats["dps"]>manual.Stats["dps"],"manual WPF switch survives reopen and changes critical hit damage");
        Near(manual.Stats["multi"],319,"manual override stays 319");
        string old=Storage.Json.Serialize(reopened).Replace("\"autoCritMultiplier\":false,","");
        Assert(!old.Contains("autoCritMultiplier")&&!BuildMigration.UpgradeBuild(Storage.Json.DeserializeObject(old),catalog)
            .damage.autoCritMultiplier,"saved profiles without a mode stay manual");
        var card=catalog.pactspirits.Destinies.cards.First(c=>c.kind==DestinyCard.Micro&&c.pool=="multi");
        double roll=card.ranges[0][0];
        reopened.pacts=new PactSelection[6];reopened.pacts[0]=new PactSelection{id=21220,allocated=1};
        PactDestinies.Set(reopened.pacts[0],1,TestDestiny(1,card.id,roll));
        manual=DamageCalculator.Evaluate(catalog,reopened)[0];
        Assert(manual.Trace.Any(line=>line.Contains(card.name)&&line.Contains("перекрыт ручным")),"manual override names the ignored Destiny bonus");
        Near(manual.Stats["multi"],319,"manual multiplier excludes Destiny");
        reopened.damage.autoCritMultiplier=true;
        Near(DamageCalculator.Evaluate(catalog,reopened)[0].Stats["multi"],339+roll,"automatic multiplier includes Destiny");
    }

    static void CheckEquipmentCoverage(Catalog catalog,Planner plan){
        string log=Path.Combine(Storage.Folder,"gear-coverage.log");
        const string armor="+bag+wearItems+1+Item";
        File.WriteAllText(log,Login("8003","97")+Dressed("1","1","7349","20")+
            "+bag+wearItems+1+Index [1]\n"+armor+"+BaseId [3601]\n"+armor+"+UniqueItmId [0]\n"+
            armor+"+Level [90]\n"+armor+"+Prefix+1+Id [99999999]\nend\n");
        var b=SteamLogImport.Scan(catalog,log,false).Snapshots.Single().CreateBuild(catalog);
        Assert(b.gear[0]!=null&&b.gearCoverage[0].Single().affixId=="99999999","Steam coverage records the rejected affix in the imported slot");
        b=ScenarioTestBuild(catalog);
        b.damage.buildBonuses=true;
        b.gear[0]=new Gear{name=Gear.SteamReferencePrefix+"Проверка"};
        b.gearCoverage=new GearCoverageIssue[10][];
        b.gearCoverage[1]=new[]{new GearCoverageIssue{part="Аффикс",affixId="99999999",reason="Нет соответствия в каталоге."}};
        string original=b.scenario.Snapshot(b);
        Assert(original.Contains("gearCoverage")&&original.Contains("99999999")&&b.Check(catalog),"structured coverage enters the snapshot");
        b.scenario.measurement=b.scenario.Capture(b,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        var measured=DamageCalculator.Evaluate(catalog,b)[0];
        Assert(measured.Scenario.Sources[0].Damage.Unknown.Any(x=>x.Contains("99999999"))&&
            measured.Scenario.Sources[0].Damage.Unknown.Any(x=>x.Contains(Gear.SteamReferenceNotice))&&
            measured.Scenario.Sources[1].Damage.Unknown.Count==0&&!measured.Scenario.Deviation.HasValue,
            "unknown affix and legacy reference affect dependent sources and suppress measurement deviation");
        b.damage.buildBonuses=false;
        b.scenario.measurement=b.scenario.Capture(b,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        Assert(DamageCalculator.Evaluate(catalog,b)[0].Scenario.Deviation.HasValue,"manual bases with build bonuses off ignore those gaps");
        var weapon=b.scenario.sources[1].profile;
        weapon.weapon=true;weapon.weaponCrit=false;
        b.gear[4]=Gear.From(catalog.items["Rusted_Bronze_Sword"]);
        b.gearCoverage[4]=new[]{new GearCoverageIssue{part="База",reason="Неизвестная строка оружия.",weaponInput=true}};
        Assert(DamageCalculator.Evaluate(catalog,b)[0].Scenario.Sources[1].Damage.Unknown
            .Any(x=>x.Contains("Неизвестная строка оружия")),"weapon input gaps remain with build bonuses off");
        weapon.weapon=false;b.damage.buildBonuses=true;
        plan.SelectBuild(b);
        var saved=Storage.Open(catalog).builds.First();
        Assert(saved.gearCoverage[1].Single().affixId=="99999999"&&saved.gear[0].IsSteamReference(),"coverage and reference round trip");
        plan.EditGear(0);plan.UpdateLayout();
        Press(plan,"Снять");
        Assert(b.gear[0]==null,"reference removal via WPF");
        b.SetGear(1,Gear.From(catalog.bases.First(item=>item.slot==1)));
        b.SetGear(4,null);
        b.scenario.measurement=b.scenario.Capture(b,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        Assert(b.gearCoverage==null&&b.Check(catalog)&&!b.scenario.Snapshot(b).Contains("gearCoverage")&&
            DamageCalculator.Evaluate(catalog,b)[0].Scenario.Deviation.HasValue,"confirmed replacement and removal clear coverage and allow comparison");
    }
}
}
#endif
