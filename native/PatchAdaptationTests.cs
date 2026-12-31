#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckPatchAdaptation(Catalog d,Planner plan){
        PatchSnapshot older,newer;
        using(var reader=new PatchCatalog(PatchCatalog.DefaultPath)){
            older=reader.Read(BuildRules.Ss13);newer=reader.Read(BuildRules.Ss14);
        }
        var source=ScenarioTestBuild(d);
        source.name="Проверка исторического переноса";
        source.rulesSnapshotId=BuildRules.Ss13;
        source.scenario.season="SS13";
        source.skills[0]=new Skill{name=d.mechanics.Find("Chromatic_Shot").name,level=20};
        source.skills[0].links[0]=new SupportLink{id="Multiple_Projectiles",level=20};
        source.scenario.sources[0].skillId=DamageScenario.SkillId(d,source.skills[0]);
        source.gear[4]=Gear.From(d.items["Rusted_Bronze_Sword"]);
        source.gear[4].mods["inc"]=18;
        var prefix=d.pools[source.gear[4].Source(d).pool].First(row=>row.pre&&row.ilvl<=source.gear[4].ilvl);
        source.gear[4].picks.Add(Choice.Make(prefix.id,prefix.desc));
        source.scenario.measurement=source.scenario.Capture(source,2500,20,DamageMeasurement.Synthetic,DamageMeasurement.ModeledHits);
        var publication=new DateTime(2026,10,14);
        var effective=new DateTime(2026,10,16);
        var pre=PatchAdaptation.Adapt(d,source,older,newer,publication.AddDays(-1));
        var announced=PatchAdaptation.Adapt(d,source,older,newer,publication);
        var pending=PatchAdaptation.Adapt(d,source,older,newer,effective.AddDays(-1));
        Assert(pre.Copy==null&&pre.Consequences.All(row=>row.After==null)&&pre.Consequences.Single(row=>row.Title.Contains("коэффициент")).Before==null,
            "future supplement values are unavailable before publication");
        Assert(announced.Copy==null&&pending.Copy==null&&announced.Consequences.All(row=>row.After==null)&&
            Convert.ToInt32(announced.Consequences.Single(row=>row.Title.Contains("коэффициент")).Before)==70,
            "published old value is known while future rules have not taken effect");
        Func<string> canonicalSource=()=>Storage.Json.Serialize(DamageScenario.Canonical(
            Storage.Json.DeserializeObject(Storage.Json.Serialize(source))));
        string original=canonicalSource();
        var launched=PatchAdaptation.Adapt(d,source,older,newer,effective);
        var baseDamage=launched.Consequences.Single(row=>row.Title.Contains("базовый физический урон"));
        var overlap=launched.Consequences.Single(row=>row.Title.Contains("коэффициент"));
        Assert(PatchValue(baseDamage.Before)=="529–881"&&PatchValue(baseDamage.After)=="498–831"&&baseDamage.Status=="Ослаблен"&&
            Convert.ToInt32(overlap.Before)==70&&Convert.ToInt32(overlap.After)==80&&overlap.Status=="Усилен"&&launched.DpsDelta==null&&
            launched.Copy.rulesAsOf=="2026-10-16"&&launched.Copy.id!=source.id&&canonicalSource()==original,
            "effective-date boundary shows opposing changes by component and keeps the original build");
        var late=PatchAdaptation.Adapt(d,source,older,newer,effective.AddDays(1));
        Assert(late.Copy!=null&&PatchValue(late.Consequences.First().After)=="498–831","supplement remains effective after boundary");
        var first=Storage.Clone(source);first.skills[0].level=1;
        var atOne=PatchAdaptation.Adapt(d,first,older,newer,effective).Consequences.First();
        Assert(PatchValue(atOne.Before)=="7–11"&&PatchValue(atOne.After)=="6–11","level-one endpoint is independent");
        var middle=Storage.Clone(source);middle.skills[0].level=12;
        var tooEarly=PatchAdaptation.Adapt(d,middle,older,newer,effective).Consequences.First();
        var knownLater=PatchAdaptation.Adapt(d,middle,older,newer,new DateTime(2026,12,2)).Consequences.First();
        Assert(tooEarly.Before==null&&tooEarly.After==null&&knownLater.Before==null&&PatchValue(knownLater.After)=="70–117"&&
            knownLater.Status=="Недостаточно данных","no interpolation or backdating of observed SS14 data at intermediate levels");
        var other=Storage.Clone(source);other.skills[0].name="Ледяное кольцо";
        Assert(PatchAdaptation.Adapt(d,other,older,newer,effective).Consequences.All(row=>!row.Title.Contains("Хроматические")),
            "unrelated builds do not display Chromatic Shot consequences");

        var staged=Storage.Clone(newer);
        staged.Id=newer.Id;
        staged.Facts=newer.Facts;
        staged.Changes=Storage.Clone(newer.Changes);
        var supplement=staged.Changes.Single(row=>row.field=="basePhysicalDamage"&&row.level==20);
        var initial=Storage.Clone(supplement);initial.id="synthetic-main";initial.published="2026-10-13";initial.@new=new[]{510,850};
        supplement.old=initial.@new;supplement.supersedes=initial.id;
        staged.Changes=staged.Changes.Concat(new[]{initial}).ToArray();
        Assert(PatchValue(PatchAdaptation.Adapt(d,source,older,staged,effective).Consequences.First().After)=="498–831",
            "synthetic earlier value yields to the later verified publication");
        supplement.published=initial.published;
        Assert(PatchAdaptation.Adapt(d,source,older,staged,effective).Consequences.First().Status=="Недостаточно данных",
            "same-priority conflict is not applied");
        supplement.published="2026-10-14";supplement.old=new[]{999,999};
        Assert(PatchAdaptation.Adapt(d,source,older,staged,effective).Consequences.First().After==null,
            "disagreement with the superseded value blocks the affected field");

        var disputed=launched.Consequences.Single(row=>row.Slot==4);
        Assert(disputed.Status=="Недостаточно данных"&&disputed.Replaceable&&launched.Copy.gear[4].refId==source.gear[4].refId&&
            GearCoverage.ProjectileIssue(launched.Copy,launched.Copy.skills[0],d)!=null&&
            DamageCalculator.EvaluateSource(d,launched.Copy,0,launched.Copy.damage).Packets.Count==0,
            "unknown rarity and base line retain the weapon, block dependent packets and do not claim a mandatory replacement");
        Assert(BuildAdvisor.Evaluate(d,launched.Copy,new AdviceOptions()).Issues.Any(issue=>issue.Contains("Базовый аффикс снарядов")),
            "dependent advice is excluded while the exact effect is unknown");
        var explicitRare=Storage.Clone(source);
        explicitRare.gear[4].recordedRareWeapon=true;explicitRare.gear[4].recordedBaseProjectileCount=2;
        var stripped=PatchAdaptation.Adapt(d,explicitRare,older,newer,effective).Copy;
        Assert(stripped.gear[4].recordedBaseProjectileCount==0&&stripped.gear[4].refId==explicitRare.gear[4].refId&&
            Storage.Json.Serialize(stripped.gear[4].picks)==Storage.Json.Serialize(explicitRare.gear[4].picks)&&stripped.gear[4].mods.V("inc")==18&&
            stripped.skills[0].links[0].id=="Multiple_Projectiles"&&stripped.skills[0].links[0].level==20&&
            explicitRare.gear[4].recordedBaseProjectileCount==2,"only the proven obsolete base property changes");
        explicitRare.gear[4].recordedRareWeapon=null;
        Assert(PatchAdaptation.Adapt(d,explicitRare,older,newer,effective).Copy.gear[4].recordedBaseProjectileCount==2,
            "a known count without verified rare quality is not removed");
        explicitRare.gear[4].recordedRareWeapon=false;
        Assert(PatchAdaptation.Adapt(d,explicitRare,older,newer,effective).Copy.gear[4].recordedBaseProjectileCount==2,
            "another confirmed quality keeps the original base effect");

        var replacement=Gear.From(d.items["Rusted_Bronze_Sword"]);replacement.name="Доступный свой меч SS14";
        var options=new AdviceOptions{OwnedGear=replacement,GearSlot=4,Budget=0};
        var replaced=PatchAdaptation.Adapt(d,source,older,newer,effective,options);
        Assert(replaced.Copy.gear[4].name==replacement.name&&replaced.Consequences.Any(row=>row.Status=="Заменён")&&
            GearCoverage.ProjectileIssue(replaced.Copy,replaced.Copy.skills[0],d)==null&&replaced.Copy.scenario.measurement.sha256==source.scenario.measurement.sha256,
            "available same-class replacement validates at zero cost and preserves old measurement");
        options.LockedSlots[4]=true;
        Assert(PatchAdaptation.Adapt(d,source,older,newer,effective,options).Issues.Any(value=>value.Contains("закреплён")),
            "locked weapon forbids replacement");
        options.LockedSlots[4]=false;
        explicitRare.gear[4].recordedRareWeapon=true;explicitRare.gear[4].recordedBaseProjectilesRequired=true;
        var missing=PatchAdaptation.Adapt(d,explicitRare,older,newer,effective,options);
        Assert(missing.Consequences.Any(row=>row.Status=="Требует замены")&&missing.Issues.Any(value=>value.Contains("обязательный базовый бонус")),
            "proven missing requirement is distinct from an unidentified base property");

        var inventory=new Build{hero=0,name="Меч подтверждённого снимка",rulesSnapshotId=BuildRules.Ss14};
        inventory.gear[4]=replacement;
        plan.SelectBuild(inventory);plan.SelectBuild(source);plan.UpdateLayout();
        ClickTag(plan,"nav-advice");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Исторический вариант развития"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("529–881 → 498–831")),"advisor shows verified historical parameters");
        var advisorDate=Find<DatePicker>(plan).Single(control=>control.Tag as string=="advice-patch-date");
        advisorDate.SelectedDate=publication.AddDays(-1);
        Assert(!Find<TextBlock>(plan).Any(text=>text.Text.Contains("498–831")),"historical advisor excludes unpublished values on the selected date");
        ClickTag(plan,"advice-historical-transfer");
        var date=Find<DatePicker>(plan).Single(control=>control.Tag as string=="patch-date");
        Assert(date.SelectedDate==publication.AddDays(-1),"historical preview receives the same date as the advisor");
        date.SelectedDate=publication;plan.UpdateLayout();ClickTag(plan,"patch-preview");
        Assert(!Find<Button>(plan).Single(button=>button.Tag as string=="patch-save-copy").IsEnabled&&
            !Find<TextBlock>(plan).Any(text=>text.Text.Contains("498–831")),"WPF does not preview future values as effective or allow saving");
        ClickTag(plan,"patch-cancel");plan.UpdateLayout();ClickTag(plan,"nav-advice");ClickTag(plan,"advice-historical-transfer");
        Find<DatePicker>(plan).Single(control=>control.Tag as string=="patch-date").SelectedDate=effective;
        plan.UpdateLayout();ClickTag(plan,"patch-preview");
        var select=Find<ComboBox>(plan).Single(control=>control.Tag as string=="patch-replacement");
        select.SelectedItem=select.Items.Cast<string>().Single(name=>name.Contains(inventory.name));
        Find<CheckBox>(plan).Single(control=>control.Tag as string=="patch-owned").IsChecked=true;
        plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Заменён"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("Недоступно")||text.Text.Contains("недоступно")),"WPF shows the replacement with the DPS comparison withheld");
        ClickTag(plan,"patch-save-copy");
        var library=Storage.Open(d);var reopened=library.builds[0];
        Assert(reopened.Check(d)&&reopened.rulesAsOf=="2026-10-16"&&reopened.rulesSnapshotId==BuildRules.Ss14&&
            reopened.gear[4].name==replacement.name&&reopened.id!=source.id&&
            reopened.scenario.measurement.sha256==source.scenario.measurement.sha256&&
            DamageCalculator.Evaluate(d,reopened)[0].Scenario.Deviation==null&&canonicalSource()==original,
            "WPF copy reopens with the chosen date, replacement and the original measurement marked incomparable");
        ClickTag(plan,"nav-advice");
        Find<CheckBox>(plan).Single(control=>control.Tag as string=="advice-dated-changes").IsChecked=true;
        var adviceDate=Find<TextBox>(plan).Single(control=>control.Tag as string=="public-as-of");
        adviceDate.Text="2026-10-13";plan.UpdateLayout();
        Assert(!Find<TextBlock>(plan).Any(text=>text.Text.Contains("498–831")),"linked advisor omits unpublished patch values");
        adviceDate.Text="2026-10-16";plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("529–881 → 498–831"))&&
            Find<TextBlock>(plan).Any(text=>text.Text.Contains("70 → 80"))&&
            !Find<TextBlock>(plan).Any(text=>text.Text.StartsWith("Разница DPS")),"linked advisor uses dated evidence without a historical DPS promise");
        plan.ShowMain();plan.UpdateLayout();
        Console.WriteLine("OK D33.6: linked advisor shows only published and effective patch consequences at the selected cut");
        Console.WriteLine("OK D30.4: dates and priority, level bounds, scoped consequences, exact base removal, conditional replacement, historical advisor and WPF save/open");
    }
}
}
#endif
