#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckImportHub(Catalog catalog){
        string folder=Storage.Folder;
        Storage.Folder=Path.Combine(folder,"import-hub");
        Directory.CreateDirectory(Storage.Folder);
        var plan=new Planner(catalog){ShowInTaskbar=false,Opacity=0,WindowState=System.Windows.WindowState.Normal,Width=900,Height=690};
        try{
            plan.Show();plan.LibraryView();plan.UpdateLayout();
            ClickTag(plan,"library-import");ClickTag(plan,"import-json");
            string json=Path.Combine(Storage.Folder,"bad.json");
            File.WriteAllText(json,"{");
            Find<TextBox>(plan).Single(x=>x.Tag as string=="json-import-path").Text=json;
            ClickTag(plan,"json-import-apply");
            Assert(Find<TextBlock>(plan).Single(x=>x.Tag as string=="json-import-status").Text.Length>0&&plan.lib.builds.Count==0,
                "invalid JSON explains the failure and leaves the library empty");
            ClickTag(plan,"json-import-back");ClickTag(plan,"import-tb1");
            var input=Find<TextBox>(plan).Single(x=>x.Tag as string=="exchange-code");
            input.Text="TB1:???";ClickTag(plan,"exchange-preview");
            Assert(!SteamButton(plan,"exchange-save").IsEnabled&&Find<TextBlock>(plan)
                .Single(x=>x.Tag as string=="exchange-status").Text.Contains("не удалось"),"invalid TB1 leaves save disabled");
            var source=ScenarioTestBuild(catalog);
            input.Text=BuildExchange.Encode(source);ClickTag(plan,"exchange-preview");
            var preview=Find<TextBlock>(plan).Single(x=>x.Tag as string=="exchange-status").Text;
            Assert(preview.Contains(source.Hero(catalog)[source.trait+2])&&!preview.Contains(source.PathFor(catalog).source)&&
                SteamButton(plan,"exchange-save").IsEnabled,"TB1 shows the localized specialization");
            ClickTag(plan,"exchange-back");ClickTag(plan,"import-steam");
            Assert(Find<TextBlock>(plan).Single(x=>x.Tag as string=="steam-log-instructions").Text.Contains("Enable Log")&&
                !SteamButton(plan,"steam-save").IsEnabled,"Steam instructions appear before the first read");
            ClickTag(plan,"steam-import-back");ClickTag(plan,"import-cancel");
            Assert(Find<Button>(plan).Any(x=>x.Tag as string=="library-import")&&!File.Exists(Storage.FileName),
                "canceling any route returns to the empty library without saving");

            ClickTag(plan,"library-import");ClickTag(plan,"import-json");
            Storage.ExportBuild(json,source);
            Find<TextBox>(plan).Single(x=>x.Tag as string=="json-import-path").Text=json;
            ClickTag(plan,"json-import-apply");
            Assert(plan.lib.builds.Count==1&&plan.b.id!=source.id,"valid JSON follows the standard import path");
            ClickTag(plan,"nav-import");ClickTag(plan,"import-tb1");
            Find<TextBox>(plan).Single(x=>x.Tag as string=="exchange-code").Text=BuildExchange.Encode(source);
            ClickTag(plan,"exchange-preview");ClickTag(plan,"exchange-save");
            Assert(plan.lib.builds.Count==2,"valid TB1 creates a separate build");

            string log=Path.Combine(Storage.Folder,"steam.log");
            File.WriteAllText(log,"Нет снимка\n");plan.ShowSteamImport(log);plan.UpdateLayout();
            ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
            Assert(!SteamButton(plan,"steam-save").IsEnabled&&Find<TextBlock>(plan).Single(x=>x.Tag as string=="steam-import-status")
                .Text.Contains("нет снимка"),"Steam with no snapshot explains the problem and disables save");
            File.WriteAllText(log,Login("8003","81")+Dressed("1","1","7349","19")+"end\n");
            plan.ShowSteamImport(log);plan.UpdateLayout();ClickTag(plan,"steam-preview");WaitForSteamPreview(plan);
            ClickTag(plan,"steam-save");
            Assert(Storage.Open(catalog).builds.Count==3,"valid synthetic Steam snapshot follows the standard save path");
        }finally{plan.Close();Storage.Folder=folder;}
        Console.WriteLine("OK D36: empty-library import hub, three routes, errors and cancellation");
    }

    static void CheckBuildExchange(Catalog catalog,Planner plan){
        var source=ScenarioTestBuild(catalog);
        source.notes="PRIVATE_NOTES";source.variantRootId="PRIVATE_ROOT";
        const string privateItem="PRIVATE_ITEM_LABEL";
        var item=catalog.items["Footman_Helmet"];
        source.gear[0]=Gear.From(item);source.gear[0].name=privateItem;
        source.scenario.measurement=source.scenario.Capture(source,2500,20,DamageMeasurement.Game,DamageMeasurement.ModeledHits);
        string code=BuildExchange.Encode(source);
        string payload=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(4)));
        var decoded=BuildExchange.Decode(code,catalog);
        Assert(decoded.id!=source.id&&decoded.notes==""&&decoded.variantRootId==null&&decoded.scenario.measurement==null&&
            decoded.skills[0].name==source.skills[0].name&&!payload.Contains(privateItem)&&
            decoded.gear[0].refId==item.id&&decoded.gear[0].name==item.name,
            "offline code omits the private item label and restores the canonical name from refId");
        string foreign="TB1:"+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload.Replace(item.id,"unknown_item_fixture")));
        var reference=BuildExchange.Decode(foreign,catalog);
        Assert(reference.gear[0].refId==null&&reference.gear[0].mods.Count==0&&reference.gearCoverage[0].Length==1,
            "unknown catalog item opens as a reference without effects");
        bool rejected=false;
        try{BuildExchange.Decode(new string('x',BuildExchange.Limit+1),catalog);}catch(InvalidDataException){rejected=true;}
        Assert(rejected,"oversized offline code is rejected");
        Assert(BuildExchange.FindItem(catalog,"Редкость: обычный\n"+item.name)==item&&
            BuildExchange.Alternatives(catalog,item).All(value=>value.Fits(item.slot)),"pasted text matches the exact item and local slot alternatives");
        const string prices="{\"sourceUrl\":\"https://tlicompanion.com\",\"attribution\":\"Prices: tlicompanion.com\",\"currency\":\"FE\",\"count\":1,\"items\":[{\"id\":111,\"price\":12.5,\"players7d\":3,\"updatedAt\":\"2026-10-16T00:00:00Z\"}]}";
        const string league="{\"default\":\"ss14\",\"leagues\":[{\"id\":\"ss14\",\"name\":\"Tartarus\"}]}";
        var now=new DateTimeOffset(2026,10,16,2,0,0,TimeSpan.Zero);
        string quote=MarketPrices.Describe(111,prices,league,now);
        Assert(quote.Contains("12,5 FE")&&quote.Contains("ss14")&&quote.Contains("3 игроков")&&quote.Contains("UTC")&&
            quote.Contains("Prices: tlicompanion.com"),"quote displays documented currency, league, sample, age and attribution");
        Assert(MarketPrices.Describe(222,prices,league,now)==MarketPrices.Unknown&&
            MarketPrices.Describe(111,prices,league,now.AddDays(2)).StartsWith(MarketPrices.Unknown)&&
            MarketPrices.Describe(111,prices.Replace("\"players7d\":3","\"players7d\":2"),league,now)==MarketPrices.Unknown,
            "absent, stale and unsupported sample prices stay unknown");
        plan.SelectBuild(source);plan.UpdateLayout();
        string bytes=File.ReadAllText(Storage.FileName);
        ClickTag(plan,"nav-exchange");ClickTag(plan,"exchange-encode");ClickTag(plan,"exchange-preview");
        Assert(SteamButton(plan,"exchange-save").IsEnabled&&File.ReadAllText(Storage.FileName)==bytes,"code preview is read-only");
        Find<TextBox>(plan).Single(x=>x.Tag as string=="exchange-item").Text=item.name;
        ClickTag(plan,"exchange-search");
        Assert(Find<TextBlock>(plan).Single(x=>x.Tag as string=="exchange-item-status").Text.Contains("альтернативы"),"pasted item has offline search results");
        ClickTag(plan,"exchange-save");
        var reopened=Storage.Open(catalog).builds[0];
        Assert(reopened.id!=source.id&&reopened.gear[0].name==item.name&&source.gear[0].name==privateItem,
            "WPF saves the canonical label and leaves the private source label untouched");
        Console.WriteLine("OK D33.7: private-field-free offline code, preview and local item lookup, public price fixture");
    }

    static void CheckScopedExamples(Catalog catalog,Planner plan){
        var spike=CardBuild("Морозный шип",DamageSkills.FrostSpike);
        spike.damage.weapon=false;spike.damage.rate=1;spike.damage.crit=0;
        spike.damage.damage[0]=new DamageRange{min=100,max=100};spike.damage.resistance[2]=0;
        spike.damage.ss14.hits=0;spike.damage.ss14.frostbite=29;
        var low=DamageCalculator.Evaluate(catalog,spike)[0];
        Near(low.Stats["dps"],201,"single Frost Spike thrust below Frostbite threshold");
        spike.damage.ss14.frostbite=30;
        var high=DamageCalculator.Evaluate(catalog,spike)[0];
        Near(high.Stats["dps"],221.1,"single Frost Spike thrust at confirmed threshold");
        Assert(low.Trace.Any(line=>line.Contains("порог 30 не достигнут"))&&high.Trace.Any(line=>line.Contains("порог 30 достигнут")),
            "condition coverage is visible separately from the reported DPS");
        var b=ScenarioTestBuild(catalog);b.scenario=null;b.damage=ScenarioTestProfile(100,1);b.damage.resistance[2]=0;
        var external=DamageModifier.External();external.percent=10;external.types=1<<(int)DamageType.Cold;
        b.damage.modifiers=new[]{external};
        var unknown=DamageCalculator.Evaluate(catalog,b)[0];
        Near(unknown.Stats["dps"],100,"unconfirmed external bonus is not counted");
        Assert(unknown.Unknown.Any(line=>line.Contains("Внешний обычный бонус")),"external input is marked unknown");
        external.condition=1;
        Near(DamageCalculator.Evaluate(catalog,b)[0].Stats["dps"],110,"explicit external ordinary cold bonus applied through packets");
        Assert(ClearObservation.PerMinute("Контрольный маршрут",12,30)==24&&
            ClearObservation.PerMinute("",12,30)==null&&ClearObservation.PerMinute("Маршрут",12,0)==null,
            "clear pace requires a real observation context and positive duration");
        plan.SelectBuild(b);plan.UpdateLayout();
        string bytes=File.ReadAllText(Storage.FileName);
        plan.EditDamage();plan.UpdateLayout();ClickTag(plan,"dps-add-external");
        Assert(Find<TextBox>(plan).Any(field=>field.Text.StartsWith("Внешний обычный бонус"))&&File.ReadAllText(Storage.FileName)==bytes,
            "external modifier is an editable draft with no implicit save");
        plan.ShowMain();plan.UpdateLayout();ClickTag(plan,"nav-advice");
        Find<ComboBox>(plan).Single(control=>control.Tag as string=="advice-goal").SelectedIndex=(int)AdviceGoal.Clear;
        ClickTag(plan,"advice-evaluate");
        Assert(!AdviceCards(plan).Any(),"clear observations do not produce a predicted improvement");
        Press(plan,"Записать замер зачистки для этой сессии");
        Find<TextBox>(plan).Single(control=>control.Tag as string=="clear-route").Text="Контрольный маршрут";
        Find<TextBox>(plan).Single(control=>control.Tag as string=="clear-count").Text="12";
        Find<TextBox>(plan).Single(control=>control.Tag as string=="clear-seconds").Text="30";
        ClickTag(plan,"clear-evaluate");
        Assert(Find<TextBlock>(plan).Single(control=>control.Tag as string=="clear-observation").Text.Contains("24 противников/мин")&&
            File.ReadAllText(Storage.FileName)==bytes,"session-only clear sample shows observed pace without storage mutation");
        Console.WriteLine("OK D33.8: confirmed Frostbite boundary, scoped external input and measured clear pace");
    }
}
}
#endif
