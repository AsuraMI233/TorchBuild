#if TEST
using System;
using System.IO;
using System.Linq;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckSecondarySpells(Catalog catalog,Planner plan){
        var ice=DirectSpellBuild(catalog,"Ice_Lances",20);
        var beam=DirectSpellBuild(catalog,"Scorching_Beam",20);
        var moon=DirectSpellBuild(catalog,"Moons_Dawn",20);
        ice.damage.ss14.iceExtraHits=1;
        moon.damage.ss14.moonSecondaryHits=1;
        moon.damage.ss14.moonSecondaryWeight=100;
        beam.damage.ss14.beamExplosionsPerSecond=.6;
        beam.damage.ss14.beamExplosionOverlap=true;
        var calculated=DamageCalculator.Evaluate(catalog,ice,beam,moon);
        Near(calculated[0].Dps.Value,3434.508,"Ice Lances one confirmed repeat at 80%");
        Near(calculated[1].Dps.Value,947.64,"Scorching Beam independent explosion hits at 70%");
        Near(calculated[2].Dps.Value,730.625,"Moon's Dawn confirmed secondary blade");
        Assert(calculated.All(result=>result.Packets.Count==2)&&
            (!DamageBackend.NativeAvailable||DamageBackend.LastNativeBatchSize==6),"two components per card in the same backend batch");

        ice.damage.ss14.iceExtraHits=2;
        var unknownIce=DamageCalculator.Evaluate(catalog,ice)[0];
        Near(unknownIce.Dps.Value,1908.06,"several Ice Lances repeats require an explicit mean weight");
        Assert(unknownIce.Unknown.Any(warning=>warning.Contains("перекрытие"))&&unknownIce.Packets.Count==1,"missing Ice Lances weight visible");
        ice.damage.ss14.iceExtraWeight=50;
        Near(DamageCalculator.Evaluate(catalog,ice)[0].Dps.Value,3816.12,"confirmed mean repeat weight used once");
        ice.damage.ss14.iceExtraHits=0;
        var zeroIce=DamageCalculator.Evaluate(catalog,ice)[0];
        Assert(zeroIce.Packets.Count==1&&zeroIce.Unknown.Count==0&&zeroIce.Trace.Any(step=>step.Contains("цели · 0")),
            "Ice Lances explicit zero is distinct from unknown");

        beam.damage.ss14.beamExplosionOverlap=null;
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,667.5,"unknown explosion overlap preserves only direct beam");
        beam.damage.ss14.beamExplosionsPerSecond=0;
        var zeroBeam=DamageCalculator.Evaluate(catalog,beam)[0];
        Assert(zeroBeam.Packets.Count==1&&zeroBeam.Unknown.Count==0&&zeroBeam.Trace.Any(step=>step.Contains("взрывов луча · 0")),
            "zero beam explosions need no overlap assumption");
        beam.damage.ss14.beamExplosionsPerSecond=.6;
        beam.damage.ss14.beamExplosionOverlap=true;
        var fire=beam.damage.ss14.added[(int)DamageType.Fire];fire.min=fire.max=100;
        var beamPlus=DamageCalculator.Evaluate(catalog,beam)[0];
        Near(beamPlus.Dps.Value,1122.72,"explosion uses its own 124% added damage against the beam's 41%");
        Near(beamPlus.Packets.Single(packet=>packet.FixedRate).Input.Min,591,"explosion added damage is applied once");
        Near(beamPlus.Stats.V("hit"),263.5,"an absolute explosion is outside mean damage per beam action");

        moon.damage.ss14.moonSecondaryWeight=null;
        Near(DamageCalculator.Evaluate(catalog,moon)[0].Dps.Value,486.875,"unknown blade weight preserves the main blade");
        moon.damage.ss14.moonSecondaryHits=0;
        var zeroMoon=DamageCalculator.Evaluate(catalog,moon)[0];
        Assert(zeroMoon.Packets.Count==1&&zeroMoon.Unknown.Count==0&&zeroMoon.Trace.Any(step=>step.Contains("клинков · 0")),
            "zero secondary blades need no weight assumption");
        moon.damage.ss14.moonSecondaryHits=1;
        moon.damage.ss14.moonSecondaryWeight=100;
        var physical=moon.damage.ss14.added[(int)DamageType.Physical];physical.min=physical.max=100;
        var moonPlus=DamageCalculator.Evaluate(catalog,moon)[0];
        Near(moonPlus.Dps.Value,865.625,"secondary blade uses 36% added damage against the main blade's 72%");
        Near(moonPlus.Packets.Single(packet=>packet.HitName=="Вторичный лунный клинок").Input.Min,182,
            "secondary blade uses its own base and added damage");
        moon.damage.resistance[(int)DamageType.Physical]=100;
        var immune=DamageCalculator.Evaluate(catalog,moon)[0];
        Assert(immune.Dps==0&&immune.Packets.Count==2,"full protection keeps a computed zero with both packets");
        moon.damage.resistance[(int)DamageType.Physical]=0;
        moon.damage.conversions=new[]{new DamageConversion{from=(int)DamageType.Physical,to=(int)DamageType.Fire,percent=100}};
        moon.damage.resistance[(int)DamageType.Fire]=50;
        moon.damage.modifiers=new[]{new DamageModifier{name="Подтверждённый бонус огня",types=1<<(int)DamageType.Fire,percent=50}};
        Near(DamageCalculator.Evaluate(catalog,moon)[0].Dps.Value,649.21875,"secondary blade uses the same conversion, target and explicit modifiers");

        fire.min=fire.max=0;
        var source=new DamageSource{slot=0,mode=DamageSource.Rotation,skillId="Scorching_Beam",amount=50};
        beam.scenario=new DamageScenario{sources=new[]{source},resistance=new double?[]{0,0,0,0,0}};
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,613.89,"absolute explosion rate already covers the whole rotation interval");
        source.mode=DamageSource.Independent;
        source.amount=4;
        var measured=DamageCalculator.Evaluate(catalog,beam)[0];
        Near(measured.Dps.Value,1170.14,"measured beam activation never overwrites absolute explosion frequency");
        Assert(measured.Packets.Single(p=>p.FixedRate).Input.Actions==.6&&measured.Packets.Single(p=>!p.FixedRate).Input.Actions==4,
            "separate actual frequencies survive source compilation");
        beam.damage.ss14.beamExplosionsPerAction=.2;
        Assert(!beam.Check(catalog),"absolute and per-action explosion rates are mutually exclusive");
        beam.damage.ss14.beamExplosionsPerSecond=null;
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,1263.52,"relative explosion frequency follows measured actions");
        source.mode=DamageSource.Rotation;
        source.amount=50;
        Near(DamageCalculator.Evaluate(catalog,beam)[0].Dps.Value,473.82,"relative explosion rate follows the selected rotation window");

        beam.damage.ss14.beamExplosionsPerAction=null;
        beam.damage.ss14.beamExplosionOverlap=null;
        string original=beam.scenario.Snapshot(beam);
        Assert(!original.Contains("iceExtra")&&!original.Contains("beamExplosion")&&!original.Contains("moonSecondary"),
            "empty secondary inputs leave legacy scenario projection unchanged");
        beam.damage.ss14.beamExplosionsPerAction=0;
        Assert(beam.scenario.Snapshot(beam)!=original&&beam.scenario.Snapshot(beam).Contains("beamExplosionsPerAction"),
            "explicit secondary zero changes the recorded scenario inputs");
        beam.damage.ss14.beamExplosionsPerAction=null;
        Assert(beam.scenario.Snapshot(beam)==original,"clearing new inputs restores the old fingerprint");

        beam.scenario=null;
        plan.SelectBuild(beam);
        plan.UpdateLayout();
        ClickTag(plan,"dps-open-report");
        ClickTag(plan,"dps-report-settings");
        var perSecond=Find<TextBox>(plan).Single(box=>box.Tag as string=="ss14-beam-explosions-second");
        var perAction=Find<TextBox>(plan).Single(box=>box.Tag as string=="ss14-beam-explosions-action");
        var overlap=Find<ComboBox>(plan).Single(box=>box.Tag as string=="ss14-beam-overlap");
        perSecond.Text="0,6";perAction.Text="0,2";overlap.SelectedIndex=2;
        string before=File.ReadAllText(Storage.FileName);
        Press(plan,"Сохранить профиль DPS");
        Assert(beam.damage.ss14.beamExplosionsPerSecond==null&&File.ReadAllText(Storage.FileName)==before,
            "WPF refuses conflicting explosion frequency inputs without saving");
        perAction.Text="";
        Press(plan,"Проверить DPS");
        Assert(Find<TextBlock>(plan).Any(text=>text.Text.Contains("Взрыв обжигающего луча"))&&File.ReadAllText(Storage.FileName)==before,
            "WPF preview includes the separate explosion packet without saving");
        Press(plan,"Сохранить профиль DPS");
        var saved=Storage.Open(catalog).builds.Single(build=>build.id==beam.id);
        Assert(saved.damage.ss14.beamExplosionsPerSecond==.6&&saved.damage.ss14.beamExplosionOverlap==true,
            "secondary spell fields survive WPF Save/Open");
        Near(DamageCalculator.Evaluate(catalog,saved)[0].Dps.Value,947.64,"saved secondary spell estimate");
        Console.WriteLine("OK D40 secondary spells: explicit counts and rates, exact ranges and added scaling, true zero, WPF and legacy hashes");
    }
}
}
#endif
