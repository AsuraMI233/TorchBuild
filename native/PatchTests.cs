#if TEST
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckPatchCatalog(Catalog catalog,Planner plan,bool hasData){
        var source=ScenarioTestBuild(catalog);
        source.name="Сценарий по исходным правилам";
        string fingerprint=source.scenario.Snapshot(source);
        source.scenario.measurement=source.scenario.Capture(source,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        var explicitSs14=Storage.Clone(source);
        explicitSs14.rulesSnapshotId=BuildRules.Ss14;
        Assert(explicitSs14.scenario.Snapshot(explicitSs14)==fingerprint&&
            DamageCalculator.Evaluate(catalog,explicitSs14)[0].Scenario.Deviation.HasValue,
            "explicit SS14 preserves legacy fingerprint and measurement");
        var ss13=Storage.Clone(source);
        ss13.rulesSnapshotId=BuildRules.Ss13;
        var blocked=DamageCalculator.Evaluate(catalog,ss13)[0];
        Assert(blocked.Error.Contains("SS13")&&blocked.Stats.Count==0&&blocked.Packets.Count==0&&blocked.Trace.Count==0&&
            blocked.Scenario.MeasuredDps==125&&!blocked.Scenario.Deviation.HasValue&&blocked.Scenario.MeasurementIssue.Contains("несопоставим"),
            "SS13 blocks all derived DPS, packets and trace while preserving the previous measurement");
        Assert(DamageCalculator.EvaluateSource(catalog,ss13,0,ss13.damage).Packets.Count==0&&
            SurvivalCalculator.Evaluate(catalog,SurvivalCalculator.DefaultThreat,ss13)[0].Input==null,
            "independent hit and survival paths also block the SS14 rules on an SS13 build");
        ss13.scenario=null;ss13.damage=null;
        var legacy=DamageCalculator.Evaluate(catalog,ss13)[0];
        Assert(legacy.Stats.Count==0&&legacy.Packets.Count==0&&legacy.Trace.Count==0,"legacy summary cannot use SS14 rules on SS13");
        Near(DamageCalculator.Evaluate(catalog,source)[0].Stats["dps"],140,"normal SS14 works with the new guard");
        if(!hasData)return;

        string path=PatchCatalog.DefaultPath;
        PatchSnapshot older,newer;
        using(var reader=new PatchCatalog(path)){
            older=reader.Read(BuildRules.Ss13);newer=reader.Read(BuildRules.Ss14);
            Assert(reader.ActiveId()==BuildRules.Ss14&&older.Facts.Count(fact=>fact.field=="basePhysicalDamage")==2&&
                newer.Facts.Count(fact=>fact.field=="basePhysicalDamage")==20&&newer.Changes.Length==4&&
                newer.Changes.Single(row=>row.operation=="remove").@new==null&&
                newer.Entities.Single(row=>row.id=="1120").damageRowId==41&&
                newer.Entities.Single(row=>row.id=="1120").skillItemId==7007,
                "two independently verified snapshots with scoped facts and stable IDs");
        }

        plan.SelectBuild(source);
        int count=plan.lib.builds.Count;
        string bytes=File.ReadAllText(Storage.FileName);
        Func<string> canonicalSource=()=>Storage.Json.Serialize(DamageScenario.Canonical(
            Storage.Json.DeserializeObject(Storage.Json.Serialize(source))));
        string sourceJson=canonicalSource();
        plan.GameDataView();plan.UpdateLayout();ClickTag(plan,"nav-patches");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("498–831")),"SS14 WPF shows verified base damage");
        Find<ComboBox>(plan).Single(combo=>combo.Tag as string=="patch-snapshot").SelectedIndex=0;
        plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Уровни 2–19 неизвестны"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("529–881")),"SS13 WPF shows only the verified endpoint coverage");
        ClickTag(plan,"patch-preview");ClickTag(plan,"patch-cancel");
        Assert(plan.b==source&&plan.lib.builds.Count==count&&File.ReadAllText(Storage.FileName)==bytes,
            "cancelled transition leaves the isolated library unchanged");

        string corrupt=Path.Combine(Storage.Folder,"patches-corrupt.sqlite");
        var database=File.ReadAllBytes(path);
        byte[] wanted=Encoding.ASCII.GetBytes(older.Hash);
        int position=Enumerable.Range(0,database.Length-wanted.Length+1)
            .First(index=>database[index]==wanted[0]&&database.Skip(index).Take(wanted.Length).SequenceEqual(wanted));
        database[position]=(byte)(database[position]=='0'?'1':'0');
        plan.ShowPatches(corrupt);plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Tag as string=="patch-status"&&text.Text.Contains("Отсутствует")),
            "absent database has a visible explanation");
        File.Copy(path,corrupt);
        plan.ShowPatches(corrupt);plan.UpdateLayout();
        Find<ComboBox>(plan).Single(combo=>combo.Tag as string=="patch-snapshot").SelectedIndex=0;
        ClickTag(plan,"patch-preview");
        File.WriteAllBytes(corrupt,database);
        ClickTag(plan,"patch-save-copy");
        Assert(Find<TextBlock>(plan).Any(text=>text.Tag as string=="patch-transition-status"&&text.Text.Contains("SHA-256"))&&
            plan.b==source&&plan.lib.builds.Count==count&&File.ReadAllText(Storage.FileName)==bytes,
            "save verifies the snapshot again and rejects corruption introduced after preview");
        using(var reader=new PatchCatalog(corrupt)){
            Assert(reader.Read(BuildRules.Ss14).Id==BuildRules.Ss14,"the healthy snapshot remains readable independently");
        }

        string folder=Storage.Folder;
        try{
            Storage.Folder=corrupt;
            Assert(plan.SavePatchAdaptation(path,source,BuildRules.Ss13,DateTime.Today,null)!=null&&plan.b==source&&plan.lib.builds.Count==count,
                "failed write leaves the selection and library unchanged");
        }finally{Storage.Folder=folder;}
        Assert(File.ReadAllText(Storage.FileName)==bytes,"failed write leaves the persisted library unchanged");
        plan.ShowPatches(path);plan.UpdateLayout();
        Find<ComboBox>(plan).Single(combo=>combo.Tag as string=="patch-snapshot").SelectedIndex=0;
        ClickTag(plan,"patch-preview");ClickTag(plan,"patch-save-copy");
        var moved=plan.b;
        Assert(Guid.Parse(moved.id)!=Guid.Parse(source.id)&&moved.rulesSnapshotId==BuildRules.Ss13&&
            moved.rulesSourceBuildId==source.id&&moved.scenario.season=="SS13"&&!moved.scenario.conditionsConfirmed&&
            moved.scenario.measurement.sha256==source.scenario.measurement.sha256&&canonicalSource()==sourceJson,
            "migration creates a validated copy, preserves original and leaves previous measurement unchanged");
        var reopened=Storage.Open(catalog);
        var saved=reopened.builds.Single(build=>build.id==moved.id);
        Assert(saved.Check(catalog)&&reopened.builds.Count==count+1&&saved.rulesSnapshotId==moved.rulesSnapshotId,
            "snapshot and original link survive reopening");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Замер несопоставим"))&&
            Find<TextBlock>(plan).Any(text=>text.Text=="Нет оценки")&&
            !Find<TextBlock>(plan).Any(text=>text.Text=="Сопротивления"||text.Text.StartsWith("≈ ")),
            "SS13 overview displays the previous measurement as incomparable");
        plan.CompareView();plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Single(text=>text.Tag as string=="comparison-dps-delta").Text=="—"&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("Снимки правил билдов различаются")),
            "WPF refuses a DPS difference across snapshots");
        plan.ShowPatches(path);plan.UpdateLayout();ClickTag(plan,"patch-original");
        Assert(plan.b==source&&plan.lib.builds.Count==count+1&&canonicalSource()==sourceJson&&
            DamageCalculator.Evaluate(catalog,source)[0].Scenario.Deviation.HasValue,
            "original build is available for a reproducible return with its original measurement");
        Console.WriteLine("OK D30.2: pinned patch snapshots, WPF cancellation and copy, corrupt/refused saves, original return, SS13 gate and SS14 history");
    }
}
}
#endif
