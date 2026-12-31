#if TEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckDamageBackend(string mode){
        bool expected=mode=="native"||mode=="unavailable";
        Assert(DamageBackend.NativeAvailable==expected,"DPS backend ready for "+mode);
        var values=new List<double[]>();
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("dps-golden.csv"))){
            string row;
            while((row=reader.ReadLine())!=null)
                values.Add(row.Split(',').Skip(1).Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray());
        }
        var packets=values.Select(x=>new DamageHit{
            Min=x[0],Max=x[1],Factor=x[2],Increased=x[3],More=x[4],Mitigation=x[5],
            Crit=x[6],CritMultiplier=x[7],DoubleChance=x[8],Actions=x[9],Hits=x[10],HitChance=x[11],Uptime=x[12],Overlap=x[13]
        }).ToArray();
        var outputs=DamageBackend.Evaluate(packets);
        Assert(DamageBackend.LastNativeBatchSize==(mode=="native"?packets.Length:0),"DPS whole packet uses expected backend");
        for(int i=0;i<outputs.Length;i++){
            Near(outputs[i].Average,values[i][14],"oracle noncrit");
            Near(outputs[i].Expected,values[i][15],"oracle expected");
            Near(outputs[i].Rate,values[i][16],"oracle rate");
            Near(outputs[i].Dps,values[i][17],"oracle DPS");
        }
        Assert(DamageBackend.Evaluate(new DamageHit[0]).Length==0,"DPS empty batch");
        foreach(double invalid in new[]{double.NaN,double.PositiveInfinity,-1}){
            var bad=packets[0];bad.Min=invalid;
            bool rejected=false;
            try{DamageBackend.Evaluate(new[]{packets[0],bad});}catch(ArgumentOutOfRangeException){rejected=true;}
            Assert(rejected&&DamageBackend.NativeAvailable==(mode=="native"),"invalid hit must surface without changing backend");
        }
        Console.WriteLine("OK DPS ABI/oracle batch and invalid input ("+mode+")");
    }

    static void CheckDamageModel(Catalog d,Planner plan,string mode){
        var sword=new Build{hero=0,name="Меч и Водоворот",damage=new DamageProfile()};
        sword.gear[4]=Gear.From(d.items["Rusted_Bronze_Sword"]);
        sword.skills[0]=new Skill{name="Водоворот"};
        sword.damage.resistance[0]=0;
        var card=DamageCalculator.Evaluate(d,sword)[0];
        var packet=card.Packets.Single();
        Assert(packet.Path.SequenceEqual(new[]{DamageType.Physical})&&packet.Input.Min==6&&packet.Input.Max==6,"sword typed 6–6");
        Near(packet.Input.Actions,3,"sweep APS x2");
        Near(packet.Input.Crit,.05,"weapon rating 500 equals 5%");
        Near(card.Stats["dps"],20.8485,"SS14 card control: neutral sweep and crit");
        sword.@base["flat"]=9999;
        Near(DamageCalculator.Evaluate(d,sword)[0].Stats["dps"],20.8485,"typed weapon ignores untyped base already entered");

        var split=new Build{hero=0,name="Конверсия 60/60",damage=new DamageProfile{weapon=false,buildBonuses=false}};
        split.skills[0]=new Skill{name="Ледяное кольцо"};
        split.damage.damage[0]=new DamageRange{min=100,max=100};
        split.damage.conversions=new[]{new DamageConversion{from=0,to=2,percent=60},new DamageConversion{from=0,to=3,percent=60}};
        split.damage.modifiers=new[]{new DamageModifier{name="Исходный",types=9,percent=20},
            new DamageModifier{name="Огонь",types=8,percent=30},new DamageModifier{name="Холод",types=4,percent=10}};
        split.damage.resistance[2]=0;split.damage.resistance[3]=50;split.damage.penetration[3]=20;
        var check=DamageCalculator.Evaluate(d,sword,split);
        Assert(DamageBackend.LastNativeBatchSize==(mode=="native"?3:0),"compiler batches both plans together");
        Near(check[1].Stats["dps"],117.5,"60/60 with origin bonus once; 50 minus 20 resistance");
        Assert(check[1].Packets.Count==2&&check[1].Packets.All(x=>x.Input.Min==50&&x.Path.Length==2),"normalized 60/60 keeps paths");
        Near(check[0].Stats["dps"],20.8485,"first plan unchanged by second target");
        split.@base["inc"]=200;
        Near(Rules.Totals(split,d)["dps"],117.5,"manual scope excludes already-entered build bonuses");
        split.damage.buildBonuses=true;
        Near(Rules.Totals(split,d)["dps"],287.5,"build increased pool is applied once");
        split.damage.buildBonuses=false;

        var chain=Storage.Clone(split);
        chain.damage.damage[0]=new DamageRange{min=10,max=30};
        chain.damage.conversions=new[]{new DamageConversion{from=0,to=1,percent=100},new DamageConversion{from=1,to=2,percent=100}};
        chain.damage.resistance[2]=-20;
        chain.damage.rate=2;
        chain.damage.modifiers=new[]{
            new DamageModifier{name="Путь",types=7,percent=50},
            new DamageModifier{name="Первый",more=true,group=1,percent=20},
            new DamageModifier{name="Второй",more=true,group=1,percent=30},
            new DamageModifier{name="Отдельный",more=true,group=2,percent=40},
            new DamageModifier{name="Не подтверждён",condition=-1,percent=100}
        };
        var chained=DamageCalculator.Evaluate(d,chain)[0];
        Near(chained.Stats["dps"],151.2,"chain and more group multiplicativity");
        Assert(chained.Unknown.Any(x=>x.Contains("Не подтверждён"))&&chained.Packets[0].Path.Length==3,"condition and path trace");
        chain.damage.resistance[2]=null;
        Assert(DamageCalculator.Evaluate(d,chain)[0].Unknown.Any(x=>x.Contains("Не задана защита")),"unknown target status");
        chain.damage.conversions[0].to=0;
        Assert(!chain.Check(d)&&DamageCalculator.Evaluate(d,chain)[0].Error!=null,"reverse conversion rejected");
        chain.damage.conversions[0].to=1;chain.damage.damage[0].max=1;
        Assert(!chain.Check(d),"invalid range rejected");
        chain.damage.damage[0].max=30;chain.damage.resistance[2]=double.NaN;
        Assert(!chain.Check(d),"nonfinite profile rejected");

        string oldFolder=Storage.Folder;
        Storage.Folder=Path.Combine(oldFolder,"dps-migration");
        try{
            Directory.CreateDirectory(Storage.Folder);
            var prior=new Build{hero=0,version=4,name="Из 2.5"};
            prior.skills[0]=new Skill{name="Водоворот",factor=113};
            prior.@base["flat"]=6;
            prior.@base["aps"]=1.5;
            string oldPath=Path.Combine(Storage.Folder,"builds-v4.json");
            string oldText=Storage.Json.Serialize(new Library{builds=new List<Build>{prior}});
            File.WriteAllText(oldPath,oldText);
            var imported=Storage.Open(d).builds[0];
            Assert(imported.id==prior.id&&imported.version==6&&imported.damage==null,"legacy library keeps its mode and ID");
            Near(Rules.Totals(imported,d)["dps"],20.34,"legacy numbers preserved");
            Assert(File.ReadAllText(oldPath)==oldText,"v4 file unchanged");
            string export=Path.Combine(Storage.Folder,"export.json");
            File.WriteAllText(export,Storage.Json.Serialize(split));
            Near(Rules.Totals(Storage.Import(export,d),d)["dps"],117.5,"typed profile exported and imported");
        }finally{Storage.Folder=oldFolder;}

        var ui=Storage.Clone(sword);ui.damage=null;
        plan.SelectBuild(split);plan.SelectBuild(ui);plan.UpdateLayout();
        ClickTag(plan,"dps-open-report");ClickTag(plan,"dps-report-settings");
        Assert(Find<TextBlock>(plan).Any(x=>x.Text=="Расчёт попадания"),"DPS settings open separately from the report");
        Find<TextBox>(plan).Single(x=>x.Tag as string=="dps-res-0").Text="0";
        Press(plan,"Проверить DPS");
        Assert(ui.damage==null&&Find<TextBlock>(plan).Any(x=>x.Text.Contains("20,85")||x.Text.Contains("20.85")),
            "preview shows card control without saving");
        Shot(plan,"dps-card");
        plan.Width=900;plan.Height=620;Shot(plan,"dps-card-compact");
        plan.Width=1300;plan.Height=820;
        Find<TextBox>(plan).Single(x=>x.Tag as string=="dps-speed").Text="100";
        Press(plan,"Сохранить профиль DPS");
        Assert(ui.damage!=null&&ui.damage.speed==100,"profile saved through editor");
        Near(Rules.Totals(ui,d)["dps"],41.697,"UI edit doubles frequency");
        Near(Rules.Totals(Storage.Open(d).builds[0],d)["dps"],41.697,"typed profile round-trips through library");
        plan.CompareView();plan.UpdateLayout();
        Find<CheckBox>(plan).Single(c=>c.Content is TextBlock&&((TextBlock)c.Content).Text=="Общая защита цели для DPS").IsChecked=false;
        Assert(DamageBackend.LastNativeBatchSize==(mode=="native"?3:0)&&
            Find<TextBlock>(plan).Single(x=>x.Tag as string=="comparison-dps-delta").Text=="—",
            "comparison batches both isolated profiles and suppresses partial differences");
        Shot(plan,"dps-compare");

        plan.SelectBuild(split);plan.EditDamage();plan.UpdateLayout();
        var fireBonus=Find<TextBox>(plan).Single(x=>x.Tag as string=="dps-mod-1");
        var fireResistance=Find<TextBox>(plan).Single(x=>x.Tag as string=="dps-res-3");
        fireBonus.Text="40";fireResistance.Text="40";
        var removedValue=Find<TextBox>(plan).Single(x=>x.Tag as string=="dps-mod-2");
        removedValue.Text="-";
        ClickTag(plan,"dps-remove-modifier-2");
        Assert(Find<TextBox>(plan).Contains(fireBonus)&&Find<TextBox>(plan).Contains(fireResistance)&&
            fireBonus.Text=="40"&&fireResistance.Text=="40","deletion preserves remaining draft fields");
        Press(plan,"Проверить DPS");
        Assert(Find<TextBlock>(plan).Any(x=>x.Text.StartsWith("≈ 124 DPS"))&&split.damage.modifiers.Length==3,
            "preview after deletion uses remaining edits without changing stored profile");
        Press(plan,"Сохранить профиль DPS");
        Assert(split.damage.modifiers.Length==2,"deleted row stays removed");
        Near(Rules.Totals(split,d)["dps"],124,"saved preview after draft deletion");
        Console.WriteLine("OK typed DPS: SS14 card 20.8485, conversion 60/60, groups, migration and WPF comparison ("+mode+")");
        CheckSs14(d,plan,mode);
        CheckSpikeWeapons(d,plan,mode);
        CheckSpikeShadows(d,plan,mode);
    }

    static Build CardBuild(string name,int id){
        var result=new Build{hero=0,name=name,damage=new DamageProfile{
            weapon=false,buildBonuses=false,ss14=new DamageSs14{skillId=id}
        }};
        result.skills[0]=new Skill{name=name,level=20};
        for(int i=0;i<5;i++)result.damage.resistance[i]=0;
        if(id!=DamageSkills.FrostBolt)result.damage.damage[0]=new DamageRange{min=100,max=100};
        return result;
    }

    static void CheckSpikeWeapons(Catalog d,Planner plan,string mode){
        var left=new Item{id="d25-left",name="D25 left",slot=4,pool="One-Handed_Sword",lines=new[]{
            "178 - 178 физического урона","500 показателя крита","1.5 скорости атаки",
            "Добавляет 36 - 46 ед. физического урона к предмету","Добавляет 125 - 166 ед. урона холодом к предмету",
            "+96% к физическому урону предмета","+39% к показателю крита для атак предметом"}};
        var right=new Item{id="d25-right",name="D25 right",slot=4,pool="One-Handed_Sword",lines=new[]{
            "178 - 178 физического урона","500 показателя крита","1.5 скорости атаки",
            "Добавляет 36 - 46 ед. физического урона к предмету","+63% к физическому урону предмета"}};
        var shared=new Item{id="d25-shared",name="D25 shared",slot=2,lines=new[]{
            "Добавляет 45 - 56 ед. физического урона к атакам и заклинаниям","Добавляет 27 - 33 ед. физического урона к атакам",
            "+72% к показателю крита","+30% к показателю крита · +300% к показателю крита снарядов"}};
        var items=new[]{left,right,shared};
        foreach(var item in items)d.items.Add(item.id,item);
        try{
            var b=new Build{hero=0,damage=new DamageProfile{critMultiplier=319,
                ss14=new DamageSs14{skillId=DamageSkills.FrostSpike,frostbite=0,hits=0}}};
            b.skills[0]=new Skill{name=d.mechanics.Find("Frost_Spike").name,level=20};
            b.gear[4]=Gear.From(left);b.gear[9]=Gear.From(right);b.gear[2]=Gear.From(shared);
            b.@base["inc"]=286;b.@base["speed"]=133;b.damage.resistance[2]=0;
            var control=DamageCalculator.Evaluate(d,b)[0];
            Assert(DamageBackend.LastNativeBatchSize==(mode=="native"?3:0),"both Frost Spike hands and damage types share one backend batch");
            Assert(control.Packets.All(p=>Math.Abs(p.Input.Actions-1.7475)<.000001&&p.Input.Factor==2.01&&p.Path.Last()==DamageType.Cold),
                "one action alternates the hands with native 201% and physical to cold conversion");
            Near(control.Packets.Take(2).Sum(p=>(p.Input.Min+p.Input.Max)/2),655.24,"left local and shared attack flat");
            Near((control.Packets[2].Input.Min+control.Packets[2].Input.Max)/2,437.47,"right local and shared attack flat");
            Near(control.Packets[0].Input.Crit,.14039,"left local rating and unconditional shared crit");
            Near(control.Packets[2].Input.Crit,.101,"right critical rating without left local or projectile bonuses");
            Near(control.Packets.Take(2).Sum(p=>p.Result.Expected),6646.763327281561,"left neutral expected hit");
            Near(control.Packets[2].Result.Expected,4144.90782938298,"right neutral expected hit");
            Near(control.Stats["dps"],18858.445346271285,"neutral Frost Spike two-hand DPS");

            var links=new[]{"Haunt","Steamroll","Dual_Onslaught","Willpower","Multiple_Projectiles"};
            b.skills[0].links=links.Select(id=>new SupportLink{id=id,level=20}).ToArray();
            var supported=DamageCalculator.Evaluate(d,b)[0];
            Near(supported.Packets.Where(p=>p.Phase==0).Sum(p=>p.Result.Dps)*2,32688.542359002706,"main hand first");
            Near(supported.Packets.Where(p=>p.Phase==1).Sum(p=>p.Result.Dps)*2,35026.62388358497,"off hand first");
            Near(supported.Stats["dps"],(32688.542359002706+35026.62388358497)/2,"neutral estimate averages both possible phases");
            var phases=Find<TextBlock>(plan.DamageTrace(supported)).Single(text=>text.Text.StartsWith("Dual Onslaught · вклад фазы"));
            Assert(phases.Text.Contains(Format(32688.542359002706/2)+" DPS")&&
                phases.Text.Contains(Format(35026.62388358497/2)+" DPS"),"phase text displays the applied DPS contribution once");
            Assert(supported.Unknown.Any(x=>x.Contains("Willpower"))&&supported.Unknown.Any(x=>x.Contains("теней")),"conditional support effects remain unresolved");
            b.scenario=new DamageScenario{sources=new[]{new DamageSource{slot=0,skillId="Frost_Spike",mode=DamageSource.Independent,amount=4}}};
            var measured=DamageCalculator.Evaluate(d,b)[0].Scenario.Sources.Single().Damage;
            Assert(measured.Packets.All(p=>p.Input.Actions==1),"measured frequency retains all four quarter-weights");
            Near(measured.Stats["dps"],4*measured.Stats["hit"],"measured total receives no second attack speed adjustment");
            var shadowed=Storage.Clone(b);
            var shadowCard=shadowed.damage.ss14;
            shadowCard.shadowHits=2;shadowCard.shadowSimultaneous=true;
            shadowCard.hits=shadowCard.shadowBladeHits1=shadowCard.shadowBladeHits2=1;shadowCard.hitWeight=50;
            var phasesWithShadows=DamageCalculator.Evaluate(d,shadowed)[0].Scenario.Sources.Single().Damage;
            Assert(phasesWithShadows.Packets.Count==36&&phasesWithShadows.Packets.All(p=>p.Input.Actions==1&&p.ActionShare==.25),
                "all six hits retain measured rate and hand weights in each phase");
            foreach(var group in phasesWithShadows.Packets.GroupBy(p=>new{p.Phase,p.Input.Min,p.Input.Max})){
                var hits=group.ToArray();
                var player=hits.Single(p=>p.HitName.EndsWith("Игрок · Укол"));
                foreach(var thrust in hits.Where(p=>p.HitName.EndsWith("Укол")))
                    Near(thrust.Input.More,player.Input.More,"shadow thrust shares the player's phase and Steamroll");
                foreach(var blade in hits.Where(p=>p.HitName.EndsWith("Ледяное лезвие")))
                    Near(blade.Input.More,player.Input.More/1.38,"Steamroll excludes every blade");
            }
            b.scenario.sources[0].mode=DamageSource.Rotation;b.scenario.sources[0].amount=50;
            Near(DamageCalculator.Evaluate(d,b)[0].Stats["dps"],supported.Stats["dps"]/2,"rotation preserves phase weights and halves uptime");
            b.scenario=null;

            var importedProfile=b.damage;
            b.damage=new DamageProfile{weapon=false,rate=2,speed=20,crit=10,critMultiplier=200,buildBonuses=false,
                ss14=new DamageSs14{skillId=DamageSkills.FrostSpike,frostbite=0,hits=0}};
            b.damage.damage[0]=new DamageRange{min=100,max=100};
            var manual=DamageCalculator.Evaluate(d,b)[0];
            Assert(manual.Packets.Count==2&&manual.Packets.All(p=>p.Input.Min==100&&p.Input.Crit==.1&&p.ActionShare==.5),
                "manual base and crit remain authoritative, with equal first and second cast weights");
            Near(manual.Stats["rate"],2/(1/2.4+1/2.0),"manual base rate uses the two sequential speed stages");
            b.damage=importedProfile;

            b.damage.ss14.hits=1;b.damage.ss14.hitWeight=100;
            var coverage=DamageCalculator.Evaluate(d,b)[0];
            Near(coverage.Packets.First(p=>p.HitName.EndsWith("Укол")).Input.More,1.008*1.15*1.38,"Steamroll only multiplies melee");
            Near(coverage.Packets.First(p=>p.HitName.EndsWith("Ледяное лезвие")).Input.More,1.008*1.15,"projectile support does not inflate blade count");
            Assert(coverage.Packets.All(p=>p.Input.Hits==1),"only specified blade count is used");
            b.skills[0].links[1].level=19;
            var unknownLevel=DamageCalculator.Evaluate(d,b)[0];
            Assert(unknownLevel.Unknown.Any(x=>x.Contains("Steamroll")), "other support levels stay unresolved");
            Near(unknownLevel.Packets[0].Input.More,1.008*1.15,"unconfirmed level applies neither the melee bonus nor a penalty");
            b.skills[0].links=new SupportLink[5];b.damage.ss14.hits=0;
            left.lines=left.lines.Concat(new[]{"+45% к физическому урону","+101% к стихийному урону"}).ToArray();
            right.lines=right.lines.Concat(new[]{"+97% к физическому урону","+82% к стихийному урону"}).ToArray();
            shared.lines=shared.lines.Concat(new[]{"+81% к урону холодом","+28% к урону от заклинаний"}).ToArray();
            right.lines[2]="1.3 скорости атаки";
            var typed=DamageCalculator.Evaluate(d,b)[0];
            Near(typed.Stats["rate"],1.4*2.33,"one total frequency uses the arithmetic average of base hand speeds");
            Near(typed.Packets.First(p=>p.Path.Length==2).Input.Increased,6.92,"converted physical gets physical, elemental and cold once");
            Near(typed.Packets.First(p=>p.Path.Length==1).Input.Increased,5.50,"direct cold does not inherit physical bonuses");
            for(int hero=0;hero<d.heroes.Length;hero++){
                var name=d.heroes[hero].Skip(2).FirstOrDefault(n=>d.traits.paths[n].source=="Unsullied_Blade");
                if(name==null)continue;
                b.hero=hero;b.trait=Array.IndexOf(d.heroes[hero],name)-2;
                break;
            }
            var rosa=DamageCalculator.Evaluate(d,b)[0];
            Near(rosa.Packets.First(p=>p.Path.Length==2).Input.Increased,7.20,"Rosa transfers exact unconditional increased spell damage");
            Assert(rosa.Unknown.Any(x=>x.Contains("Крещение")),"Rosa phase and extra hits remain unresolved");
        }finally{
            foreach(var item in items)d.items.Remove(item.id);
        }
        Console.WriteLine("OK Frost Spike: local and shared stats, 18858.445346 DPS, two support phases, measured action weights ("+mode+")");
    }

    static void CheckSpikeShadows(Catalog d,Planner plan,string mode){
        var spike=CardBuild("Морозный шип",DamageSkills.FrostSpike);
        var card=spike.damage.ss14;
        card.hits=card.frostbite=0;
        spike.skills[0].links[0]=new SupportLink{id="Haunt",level=20};
        var old=DamageCalculator.Evaluate(d,spike)[0];
        Near(old.Stats["dps"],202.608,"Haunt level 20 player thrust");
        Assert(old.Packets.Count==1&&old.Unknown.Any(message=>message.Contains("Попадания теней Haunt")),"old profiles never assume shadow hits");
        var scenario=new DamageScenario{sources=new[]{new DamageSource{slot=0,mode=DamageSource.Rotation,amount=100,skillId="Frost_Spike"}}};
        string oldSnapshot=scenario.Snapshot(spike);
        Assert(!oldSnapshot.Contains("shadowHits")&&!oldSnapshot.Contains("shadowSimultaneous")&&
            !oldSnapshot.Contains("shadowBladeHits"),"unset shadow fields preserve old snapshot projection");
        card.shadowHits=0;
        Assert(scenario.Snapshot(spike)!=oldSnapshot,"explicit zero shadow coverage changes the snapshot");
        Assert(!DamageCalculator.Evaluate(d,spike)[0].Unknown.Any(message=>message.Contains("Haunt")),"zero confirmed shadow hits is known");
        card.shadowHits=1;card.shadowBladeHits1=0;
        Near(DamageCalculator.Evaluate(d,spike)[0].Stats["dps"],405.216,"one shadow thrust");
        card.shadowHits=2;
        var timingUnknown=DamageCalculator.Evaluate(d,spike)[0];
        Assert(timingUnknown.Packets.Count==2&&timingUnknown.Unknown.Any(message=>message.Contains("одновременность")),
            "unknown timing skips only the second shadow");
        card.shadowSimultaneous=false;card.shadowBladeHits2=0;
        Near(DamageCalculator.Evaluate(d,spike)[0].Stats["dps"],607.824,"two separate shadow thrusts");
        card.shadowSimultaneous=true;
        Near(DamageCalculator.Evaluate(d,spike)[0].Stats["dps"],465.9984,"two simultaneous shadow thrusts");

        card.hits=card.shadowBladeHits1=card.shadowBladeHits2=1;
        var weightUnknown=DamageCalculator.Evaluate(d,spike)[0];
        Assert(weightUnknown.Packets.Count==3&&weightUnknown.Unknown.Count(message=>message.Contains("вес попадания"))==3,
            "unconfirmed common weight skips all blades");
        card.hitWeight=50;
        var all=DamageCalculator.Evaluate(d,spike)[0];
        Assert(DamageBackend.LastNativeBatchSize==(mode=="native"?6:0),"all confirmed impacts use one batch");
        Near(all.Stats["dps"],698.9976,"six confirmed impacts with shared 50% blade weight");
        Assert(all.Packets.Count==6&&all.Packets.All(p=>p.ActionShare==1&&p.Input.Actions==1),
            "shadows and blades do not increase action frequency");
        Near(all.Packets.Single(p=>p.HitName=="Тень 2 · Ледяное лезвие").Input.Overlap,.15,"both blade and simultaneous weights");
        card.shadowBladeHits2=3;card.frostbite=59;
        Assert(DamageCalculator.Evaluate(d,spike)[0].Error!=null,"a shadow has at most two blades below 60 Frostbite");
        card.frostbite=60;
        Near(DamageCalculator.Evaluate(d,spike)[0].Packets.Single(p=>p.HitName=="Тень 2 · Ледяное лезвие").Input.Hits,3,
            "a shadow can hit with three blades at 60 Frostbite");
        card.shadowBladeHits2=1;card.frostbite=0;card.shadowHits=3;
        Assert(!spike.damage.Valid(),"at most two shadows");
        card.shadowHits=2;

        var armed=Storage.Clone(spike);
        armed.damage.weapon=armed.damage.buildBonuses=armed.damage.autoCritMultiplier=true;
        armed.gear[4]=Gear.From(d.items["Rusted_Bronze_Sword"]);
        armed.@base["critInc"]=102;
        Assert(TalentPlan.TrySetPanel(armed,d,0,1)&&TalentPlan.TrySetPanel(armed,d,1,10),"Gunner on its normal talent panel");
        foreach(int node in new[]{0,1,2,8,14,15})armed.trees[1].ranks[node]=3;
        Assert(armed.Check(d),"valid Gunner talent path");
        var critical=DamageCalculator.Evaluate(d,armed)[0];
        Near(critical.Stats.V("projectileCritInc"),135,"Gunner projectile crit rating nodes");
        Near(critical.Stats.V("projectileCritMulti"),45,"Gunner projectile crit damage nodes");
        foreach(var hit in critical.Packets){
            bool blade=hit.HitName.EndsWith("Ледяное лезвие");
            Near(hit.Input.Crit,blade?.1685:.101,"scoped rating for each player or shadow hit");
            Near(hit.Input.CritMultiplier,blade?1.95:1.50,"automatic multiplier for each player or shadow hit");
        }
        armed.damage.weaponCrit=armed.damage.autoCritMultiplier=false;
        armed.damage.crit=7;armed.damage.critMultiplier=200;
        Assert(DamageCalculator.Evaluate(d,armed)[0].Packets.All(hit=>hit.Input.Crit==.07&&hit.Input.CritMultiplier==2),
            "manual final chance and multiplier override the scoped bonuses");
        armed.damage.weaponCrit=armed.damage.autoCritMultiplier=true;
        armed.damage.buildBonuses=false;
        Assert(DamageCalculator.Evaluate(d,armed)[0].Packets.All(hit=>hit.Input.Crit==.05&&hit.Input.CritMultiplier==1.5),
            "disabled build bonuses keep only base chance and multiplier");

        var ui=Storage.Clone(spike);
        ui.damage.ss14.shadowBladeHits2=3;
        ui.skills[0].links[0].level=19;
        plan.SelectBuild(ui);plan.EditDamage();plan.UpdateLayout();
        Assert(!Find<TextBox>(plan).Any(field=>field.Tag as string=="ss14-shadow-hits")&&
            !DamageCalculator.Evaluate(d,ui)[0].Packets.Any(hit=>hit.HitName.StartsWith("Тень")),
            "Haunt at another level hides and ignores the shadow inputs");
        ui.damage.ss14.shadowHits=ui.damage.ss14.shadowBladeHits1=ui.damage.ss14.shadowBladeHits2=null;
        ui.damage.ss14.shadowSimultaneous=null;
        ui.skills[0].links[0].level=20;
        plan.EditDamage();plan.UpdateLayout();
        Find<TextBox>(plan).Single(field=>field.Tag as string=="ss14-shadow-hits").Text="2";
        Find<TextBox>(plan).Single(field=>field.Tag as string=="ss14-shadow-blades-1").Text="1";
        Find<TextBox>(plan).Single(field=>field.Tag as string=="ss14-shadow-blades-2").Text="1";
        Find<ComboBox>(plan).Single(field=>field.Tag as string=="ss14-shadow-simultaneous").SelectedIndex=2;
        Press(plan,"Проверить DPS");
        Assert(!ui.damage.ss14.shadowHits.HasValue&&Find<TextBlock>(plan).Any(text=>text.Text.Contains("Тень 2 · Ледяное лезвие")),
            "Haunt preview renders shadow packets before save");
        Press(plan,"Сохранить профиль DPS");
        var saved=Storage.Open(d).builds.Single(build=>build.id==ui.id);
        Assert(saved.damage.ss14.shadowHits==2&&saved.damage.ss14.shadowSimultaneous==true&&
            saved.damage.ss14.shadowBladeHits1==1&&saved.damage.ss14.shadowBladeHits2==1,"shadow inputs survive WPF save and reopen");
        Near(DamageCalculator.Evaluate(d,saved)[0].Stats["dps"],698.9976,"saved Haunt profile reproduces DPS");
        Console.WriteLine("OK D32 Frost Spike: six explicit Haunt impacts, phase/hand/Steamroll, scoped Gunner crit, legacy snapshot and WPF ("+mode+")");
    }

    static void CheckSs14(Catalog d,Planner plan,string mode){
        var bolt=CardBuild("Ищущая ледяная стрела",DamageSkills.FrostBolt);
        var spike=CardBuild("Морозный шип",DamageSkills.FrostSpike);
        var bullet=CardBuild("Пылающий снаряд",DamageSkills.BlazingBullet);
        var frostBolt=bolt.damage.ss14;var frostSpike=spike.damage.ss14;var blazing=bullet.damage.ss14;
        frostBolt.projectileBonus=2;frostBolt.unfired=2;frostBolt.hits=2;
        frostBolt.added[2]=new DamageRange{min=10,max=10};
        frostSpike.frostbite=30;frostSpike.hits=0;
        blazing.extraPierces=0;blazing.projectileBonus=0;blazing.directHits=1;blazing.hits=0;
        bullet.damage.conversions=new[]{new DamageConversion{from=0,to=3,percent=100}};
        var cards=DamageCalculator.Evaluate(d,bolt,spike,bullet);
        Assert(DamageBackend.LastNativeBatchSize==(mode=="native"?4:0),"SS14 uses one batch for four hit packets");
        Near(cards[0].Stats["dps"],2683.207296,"SS14 neutral Homing Frost Bolt");
        Near(cards[1].Stats["dps"],221.1,"SS14 neutral Frost Spike");
        Near(cards[2].Stats["dps"],137.94,"SS14 neutral Blazing Bullet");
        Assert(cards[0].Packets[1].Input.Overlap==.6&&cards[1].Packets.Single().Path.Last()==DamageType.Cold&&
            cards[2].Packets.Single().Path.Last()==DamageType.Fire,"SS14 repeat and built-in conversions");
        foreach(var card in cards)foreach(var packet in card.Packets)
            Near(packet.Result.Dps,DamageBackend.Managed(packet.Input).Dps,"SS14 managed/selected backend parity");
        CheckSs14DamageRegressions(d,bullet,mode);

        int[] thresholds={29,30,59,60};
        double[] expected={201,221.1,221.1,238.788};
        for(int index=0;index<thresholds.Length;index++){
            frostSpike.frostbite=thresholds[index];
            var sample=DamageCalculator.Evaluate(d,spike)[0];
            Near(sample.Stats["dps"],expected[index],"Frostbite threshold "+thresholds[index]);
            Assert(sample.Trace.Any(x=>x.Contains("Лезвий выпущено при уколе: "+(index==3?3:2))),"Frostbite blade count");
        }
        frostSpike.frostbite=59;frostSpike.hits=3;frostSpike.projectileBonus=100;
        Assert(DamageCalculator.Evaluate(d,spike)[0].Error!=null,"Frost Spike ignores outside projectile quantity");
        frostSpike.frostbite=60;frostSpike.hitWeight=null;
        var unweighted=DamageCalculator.Evaluate(d,spike)[0];
        Assert(unweighted.Packets.Count==1&&unweighted.Unknown.Any(x=>x.Contains("вес попадания")),"no inferred blade falloff");
        frostSpike.hitWeight=50;
        Near(DamageCalculator.Evaluate(d,spike)[0].Stats["dps"],596.97,"explicit three blade scenario");
        frostSpike.hits=null;frostSpike.frostbite=null;
        var uncertain=DamageCalculator.Evaluate(d,spike)[0];
        Near(uncertain.Stats["dps"],201,"unknown Frost Spike scenario");
        Assert(uncertain.Status=="Частичная оценка"&&uncertain.Unknown.Any(x=>x.Contains("Frostbite неизвестен"))&&
            uncertain.Unknown.Any(x=>x.Contains("покрытие неизвестно")),"unknown Frostbite and hit coverage surfaced");

        var link=new SupportLink{id=DamageSkills.Resonance,level=5};
        Assert(d.support.Any(x=>d.mechanics.Find(x.name).id==link.id)&&
            d.mechanics.CanSupport(bullet.skills[0],link.id,4,bullet)&&
            !d.mechanics.CanSupport(bullet.skills[0],link.id,3,bullet)&&
            !d.mechanics.CanSupport(spike.skills[0],link.id,4,spike),"Dual Resonance UI availability and restrictions");
        blazing.resonanceTier=1;blazing.resonanceChance=55;
        bullet.skills[0].links[3]=link;
        Near(DamageCalculator.Evaluate(d,bullet)[0].Stats["dps"],137.94,"wrong support slot ignored");
        bullet.skills[0].links[3]=null;bullet.skills[0].links[4]=link;
        blazing.projectileBonus=5;blazing.directHits=2;
        Assert(DamageCalculator.Evaluate(d,bullet)[0].Error!=null,"Dual Resonance fixes projectiles to one");
        blazing.directHits=1;blazing.hits=2;blazing.hitWeight=100;
        var dual=DamageCalculator.Evaluate(d,bullet)[0];
        Near(dual.Stats["dps"],653.62869,"Dual Resonance explicit two-explosion scenario");
        Assert(dual.Packets.Count==4&&dual.Packets.Last().Input.Overlap==.5,"secondary repeat packet");
        blazing.resonanceChance=60;
        Assert(DamageCalculator.Evaluate(d,bullet)[0].Error!=null,"actual support chance checked against selected tier");
        blazing.resonanceChance=null;
        var noRoll=DamageCalculator.Evaluate(d,bullet)[0];
        Near(noRoll.Stats["dps"],496.584,"missing support roll not replaced by mean");
        Assert(noRoll.Unknown.Any(x=>x.Contains("фактический шанс")),"missing support roll surfaced");
        blazing.hits=null;blazing.hitWeight=null;bullet.skills[0].links[4]=null;

        var early=Storage.Clone(bolt);
        early.skills[0].level=1;
        early.damage.ss14.hits=null;early.damage.ss14.unfired=null;
        early.damage.ss14.added[2]=new DamageRange();
        Near(DamageCalculator.Evaluate(d,early)[0].Stats["dps"],16.17,"level 1 bolt uses the actual card row");
        early.damage.speed=100;
        var faster=DamageCalculator.Evaluate(d,early)[0];
        Assert(faster.Trace.Any(x=>x.Contains("0.6452 с")),"55% speed influence on condensation");
        early.damage.speed=10000;
        Near(DamageCalculator.Evaluate(d,early)[0].Stats["rate"],30,"SS14 rate cap");

        var ui=Storage.Clone(bolt);
        ui.damage.ss14=null;ui.damage.rate=2;ui.damage.damage[2]=new DamageRange{min=50,max=50};
        plan.SelectBuild(bullet);plan.SelectBuild(ui);plan.UpdateLayout();
        Near(DamageCalculator.Evaluate(d,ui)[0].Stats["dps"],100,"same skill with old detailed profile remains manual");
        ClickTag(plan,"dps-open-report");ClickTag(plan,"dps-report-settings");
        Find<CheckBox>(plan).Single(x=>x.Tag as string=="dps-ss14").IsChecked=true;
        plan.UpdateLayout();
        Find<TextBox>(plan).Single(x=>x.Tag as string=="ss14-projectiles").Text="2";
        Find<TextBox>(plan).Single(x=>x.Tag as string=="ss14-unfired").Text="2";
        Find<TextBox>(plan).Single(x=>x.Tag as string=="ss14-hits").Text="2";
        Find<TextBox>(plan).Single(x=>x.Tag as string=="dps-min-2").Text="10";
        Find<TextBox>(plan).Single(x=>x.Tag as string=="dps-max-2").Text="10";
        Press(plan,"Проверить DPS");
        Assert(ui.damage.ss14==null&&Find<TextBlock>(plan).Any(t=>t.Text.Contains("Повторные стрелы")),"SS14 preview is separate from saved build");
        Press(plan,"Сохранить профиль DPS");
        Near(DamageCalculator.Evaluate(d,ui)[0].Stats["dps"],2683.207296,"SS14 editor commits the preview");
        Assert(ui.damage.damage[2].min==50,"SS14 added damage fields preserve manual base");
        var reopened=Storage.Open(d).builds.Single(x=>x.id==ui.id);
        plan.lib.builds[plan.lib.builds.IndexOf(ui)]=reopened;
        plan.SelectBuild(reopened);plan.EditDamage();plan.UpdateLayout();
        Assert(Find<CheckBox>(plan).Single(x=>x.Tag as string=="dps-ss14").IsChecked==true&&
            Find<TextBox>(plan).Single(x=>x.Tag as string=="ss14-hits").Text=="2","SS14 reopens with saved conditions");
        plan.CompareView();plan.UpdateLayout();
        var target=Find<CheckBox>(plan).Single(c=>c.Content is TextBlock&&((TextBlock)c.Content).Text=="Общая защита цели для DPS");
        target.IsChecked=false;
        Assert(DamageBackend.LastNativeBatchSize==(mode=="native"?3:0),"comparison evaluates SS14 builds together");
        plan.EditDamage();plan.UpdateLayout();
        Find<CheckBox>(plan).Single(x=>x.Tag as string=="dps-ss14").IsChecked=false;
        Press(plan,"Сохранить профиль DPS");
        Near(DamageCalculator.Evaluate(d,reopened)[0].Stats["dps"],100,"disabling SS14 restores the manual profile");
        Console.WriteLine("OK SS14 neutral references, boundaries, unknowns, Dual Resonance and WPF lifecycle ("+mode+")");
    }

    static void CheckSs14DamageRegressions(Catalog d,Build bullet,string mode){
        var typed=Storage.Clone(bullet);
        typed.damage.buildBonuses=true;
        typed.@base["incPhysical"]=20;
        typed.@base["incElemental"]=30;
        var converted=DamageCalculator.Evaluate(d,typed)[0];
        var packet=converted.Packets.Single();
        Assert(packet.Path.SequenceEqual(new[]{DamageType.Physical,DamageType.Fire}),"Blazing Bullet preserves both types");
        Near(packet.Input.Increased,.5,"both typed bonuses exactly once");
        Near(converted.Stats["dps"],206.91,"Blazing Bullet with source and destination bonuses");
        typed.damage.buildBonuses=false;
        Near(DamageCalculator.Evaluate(d,typed)[0].Stats["dps"],137.94,"disabled typed build bonuses");

        var weapon=new Item{id="d32-crit",name="D32 crit",slot=4,pool="One-Handed_Sword",lines=new[]{
            "100 - 100 физического урона","500 показателя крита","1 скорости атаки"}};
        d.items.Add(weapon.id,weapon);
        try{
            var armed=Storage.Clone(bullet);
            armed.damage.weapon=true;
            armed.damage.buildBonuses=true;
            armed.gear[4]=Gear.From(weapon);
            var natural=DamageCalculator.Evaluate(d,armed)[0];
            Near(natural.Packets.Single().Input.Crit,.05,"Blazing Bullet weapon crit before global rating");
            Near(natural.Stats["dps"],141.3885,"Blazing Bullet DPS with 5% crit");
            armed.@base["critInc"]=100;
            armed.gear[9]=Gear.From(weapon);
            var raised=DamageCalculator.Evaluate(d,armed)[0];
            Near(raised.Packets.Single().Input.Crit,.10,"Blazing Bullet increased global weapon crit");
            Near(raised.Stats["dps"],144.837,"Blazing Bullet DPS with 10% crit");
            Assert(raised.Unknown.Any(message=>message.Contains("второй руки")),"Blazing Bullet remains main hand only");
            armed.damage.buildBonuses=false;
            Near(DamageCalculator.Evaluate(d,armed)[0].Packets.Single().Input.Crit,.05,"weapon crit without global build bonuses");
            armed.damage.buildBonuses=true;
            armed.damage.weaponCrit=false;
            armed.damage.crit=7;
            Near(DamageCalculator.Evaluate(d,armed)[0].Packets.Single().Input.Crit,.07,"manual crit overrides weapon rating");
        }finally{d.items.Remove(weapon.id);}

        foreach(string skill in new[]{bullet.skills[0].name,"Ледяное кольцо"}){
            var fast=new Build{hero=0,damage=new DamageProfile{weapon=false,rate=2,speed=1500,buildBonuses=false}};
            fast.skills[0]=new Skill{name=skill};
            fast.damage.damage[0]=new DamageRange{min=100,max=100};
            fast.damage.resistance[0]=0;
            var manual=DamageCalculator.Evaluate(d,fast)[0];
            Near(manual.Packets.Single().Input.Actions,30,"SS14 manual profile actions cap");
            Near(manual.Stats["dps"],3000,"SS14 manual profile DPS cap");

            var legacy=Storage.Clone(fast);
            legacy.damage=null;
            legacy.@base["flat"]=100;legacy.@base["aps"]=2;legacy.@base["speed"]=1500;
            var summary=DamageCalculator.Evaluate(d,legacy)[0];
            Near(summary.Packets.Single().Input.Actions,30,"SS14 legacy summary actions cap");
            Near(summary.Stats["dps"],3000,"SS14 legacy summary DPS cap");

            fast.scenario=new DamageScenario{resistance=fast.damage.resistance,sources=new[]{
                new DamageSource{slot=0,skillId=DamageScenario.SkillId(d,fast.skills[0]),mode=DamageSource.Independent,amount=40}
            }};
            var measured=DamageCalculator.Evaluate(d,fast)[0];
            Near(measured.Packets.Single().Input.Actions,40,"measured activations bypass calculated actions cap");
            Near(measured.Stats["dps"],4000,"actual activations DPS");

            fast.rulesSnapshotId=legacy.rulesSnapshotId=BuildRules.Ss13;
            foreach(var historical in DamageCalculator.Evaluate(d,fast,legacy))
                Assert(historical.Error!=null&&historical.Packets.Count==0,"SS13 blocks packet compilation");
        }
        Console.WriteLine("OK D32: typed Blazing Bullet, global weapon crit, calculated SS14 rate cap and measured activations ("+mode+")");
    }
}
}
#endif
