#if TEST
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static object BeamSpecial(string guid,string type,double roll){
        return new{supportGuid=guid,type,tier=0,rank=1,rollValues=new[]{roll}};
    }

    static void CheckD41Presets(Catalog catalog,Planner plan){
        var beam=DirectSpellBuild(catalog,"Scorching_Beam",20);
        var card=beam.damage.ss14;
        card.beamExplosionOverlap=true;
        card.beamChannelStacks=5;
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,947.64,"continuous channel with five layers");
        card.beamChannelStacks=3;
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,1134.4,"confirmed Immolate channel with three layers");
        card.beamExplosionsPerSecond=.6;
        Assert(!card.Valid(),"preset and actual explosion frequency are distinct modes");
        card.beamExplosionsPerSecond=null;
        card.beamExplosionOverlap=null;
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,667.5,"unconfirmed preset overlap preserves direct DPS");

        const string beamGuid="07d159f3-e1b0-5464-8870-68ab4415e6e6";
        var supercharge=BeamSpecial("802dc9de-ebeb-5321-974e-01e35155125b","magnificent_support",7.6);
        var immolate=BeamSpecial("98baf0db-4b57-5804-8ca5-fd50b4f2211e","noble_support",16);
        var fromGuide=PublicGuideImport.Read(GuideFixture(mainSkillGuid:beamGuid,
            activeSupports:new[]{null,null,supercharge,null,immolate}),GuideTestSlug).CreateBuild(catalog,"base");
        var fromCard=fromGuide.damage.ss14;
        fromCard.beamChannelStacks=3;fromCard.beamExplosionOverlap=true;
        var blocked=DamageCalculator.Evaluate(catalog,fromGuide)[0];
        Assert(fromGuide.Check(catalog)&&fromGuide.compendiumSupports.Length==2&&
            fromGuide.compendiumSupports.Any(link=>link.id==GuideSupports.Supercharge&&link.rank==1&&link.roll==7.6)&&
            blocked.Packets.Count==1&&blocked.Unknown.Any(warning=>warning.Contains("упрощённый непрерывный канал отключён")),
            "a known Supercharge prevents the simplified channel without discarding the supported direct hit");
        Near(blocked.Dps.Value,774.3,"only the confirmed unconditional Immolate roll modifies the direct beam");
        GuideSupports.Remove(fromGuide,0,2);
        Near(DamageCalculator.Evaluate(catalog,fromGuide)[0].Dps.Value,1134.4*1.16,"Immolate affects both modeled components once");
        fromCard.beamChannelStacks=5;
        Assert(DamageCalculator.Evaluate(catalog,fromGuide)[0].Packets.Count==1,"the ordinary preset conflicts with equipped Immolate");
        fromCard.beamChannelStacks=null;
        fromCard.beamExplosionsPerSecond=.6;
        Near(DamageCalculator.Evaluate(catalog,fromGuide)[0].Dps.Value,947.64*1.16,"independent manual count remains available");

        var dagger=new{id="blade",rarity="Rare",gearCategory="one_handed",gearSubType="dagger",
            baseItem=new{name="Blind Faith Dagger"},itemLevel=85,prefixes=new object[0],suffixes=new object[0]};
        var twoDaggers=new{equipped=new{mainHand="blade",offHand="blade2"},
            inventory=new[]{dagger,new{id="blade2",dagger.rarity,dagger.gearCategory,dagger.gearSubType,dagger.baseItem,
                dagger.itemLevel,dagger.prefixes,dagger.suffixes}}};
        const string spectralGuid="2164818f-5aee-5327-b9d3-b30520ccd7a9";
        var spectral=PublicGuideImport.Read(GuideFixture(equipment:twoDaggers,mainSkillGuid:spectralGuid),GuideTestSlug).CreateBuild(catalog,"base");
        var wrong=DamageCalculator.Evaluate(catalog,spectral)[0];
        Assert(spectral.gear[4]!=null&&spectral.gear[9]!=null&&!wrong.Dps.HasValue&&wrong.Error.Contains("меч, топор или молот"),
            "known incompatible double daggers cannot display Spectral Slash DPS");
        spectral.gear[4]=null;
        var uncertain=DamageCalculator.Evaluate(catalog,spectral)[0];
        Assert(uncertain.Error==null&&uncertain.Unknown.Any(text=>text.Contains("Совместимость оружия не подтверждена")),
            "an unknown base does not cause a categorical error");

        var greatsword=new{id="blade",rarity="Rare",gearCategory="two_handed",gearSubType="two-handed_sword",
            baseItem=new{name="Black Pass Claymore"},itemLevel=100,prefixes=new object[0],suffixes=new object[0]};
        var equipment=new{equipped=new{mainHand="blade",offHand=(string)null},inventory=new[]{greatsword}};
        var whirlwind=PublicGuideImport.Read(GuideFixture(equipment:equipment,mainSkillGuid:"29be7c7e-4677-5d3a-af1d-0a977bbd9067"),
            GuideTestSlug).CreateBuild(catalog,"base");
        var accurate=DamageCalculator.Evaluate(catalog,whirlwind)[0];
        Assert(whirlwind.damage==null&&whirlwind.skills[0].factor==199&&accurate.Unknown.Any(line=>line.Contains("Строгий удар")),
            "fresh two-handed Whirlwind uses the ordinary Sweep coefficient");
        var legacy=Storage.Clone(whirlwind);legacy.skills[0].factor=100;
        Near(accurate.Dps.Value,DamageCalculator.Evaluate(catalog,legacy)[0].Dps.Value*1.99,"Whirlwind coefficient applies once");

        plan.SelectBuild(beam);plan.UpdateLayout();ClickTag(plan,"dps-open-report");ClickTag(plan,"dps-report-settings");
        var channel=Find<ComboBox>(plan).Single(box=>box.Tag as string=="ss14-beam-channel-stacks");
        var absolute=Find<TextBox>(plan).Single(box=>box.Tag as string=="ss14-beam-explosions-second");
        var perAction=Find<TextBox>(plan).Single(box=>box.Tag as string=="ss14-beam-explosions-action");
        channel.SelectedIndex=1;
        Assert(!absolute.IsEnabled&&!perAction.IsEnabled,"preset disables both manual frequencies");
        channel.SelectedIndex=0;
        Assert(absolute.IsEnabled&&perAction.IsEnabled,"returning to manual input enables both fields");
        channel.SelectedIndex=1;
        Find<ComboBox>(plan).Single(box=>box.Tag as string=="ss14-beam-overlap").SelectedIndex=2;
        string original=File.ReadAllText(Storage.FileName);
        Press(plan,"Проверить DPS");
        Assert(File.ReadAllText(Storage.FileName)==original&&Find<TextBlock>(plan).Any(line=>line.Text.Contains("Условный непрерывный канал")),
            "WPF offers a named channel scenario without writing preview fields");
        Press(plan,"Сохранить профиль DPS");
        var reopened=Storage.Open(catalog).builds.Single(build=>build.id==beam.id);
        Assert(reopened.damage.ss14.beamChannelStacks==5&&reopened.damage.ss14.beamExplosionsPerSecond==null&&
            reopened.damage.ss14.beamExplosionsPerAction==null,"presets persist separately from manual frequency");
        Near(DamageCalculator.Evaluate(catalog,reopened)[0].Dps.Value,947.64,"saved ordinary preset");

        var ice=DirectSpellBuild(catalog,"Ice_Lances",20);
        plan.SelectBuild(ice);plan.UpdateLayout();ClickTag(plan,"dps-open-report");ClickTag(plan,"dps-report-settings");
        ClickTag(plan,"ss14-ice-one");Press(plan,"Сохранить профиль DPS");
        Assert(ice.damage.ss14.iceExtraHits==1&&ice.damage.ss14.iceExtraWeight==null,"quick Ice case confirms exactly one repeat");
        var moon=DirectSpellBuild(catalog,"Moons_Dawn",20);
        plan.SelectBuild(moon);plan.UpdateLayout();ClickTag(plan,"dps-open-report");ClickTag(plan,"dps-report-settings");
        ClickTag(plan,"ss14-moon-one");Press(plan,"Сохранить профиль DPS");
        Assert(moon.damage.ss14.moonSecondaryHits==1&&moon.damage.ss14.moonSecondaryWeight==100,
            "quick Moon case explicitly confirms a single full-weight blade");
        plan.ShowMain();
        System.Console.WriteLine("OK D41 presets: verified Beam supports, manual and preset rates, quick cases, Spectral Slash and Whirlwind");
    }
}
}
#endif
