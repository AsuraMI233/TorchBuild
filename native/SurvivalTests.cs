#if TEST
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckSurvivalBackend(string mode){
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("survival-golden.csv"))){
            var rows=reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Select(line=>line.Split(',').Skip(1).Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray()).ToArray();
            var inputs=rows.Select(x=>new SurvivalInput{
                MaxLife=x[0],Life=x[1],MaxShield=x[2],Shield=x[3],Barrier=x[4],BarrierFraction=x[5],
                LifeRegen=x[6],ShieldRegen=x[7],Delay=x[8],Charge=x[9],Evade=x[10],Avoid=x[11],
                BlockChance=x[12],BlockRatio=x[13],Dot=x[14]!=0,Duration=x[15],Interval=x[16],Blocked=x[17]!=0,
                Damage=x.Skip(18).Take(5).ToArray(),Mitigation=x.Skip(23).Take(5).ToArray(),Bypass=x.Skip(28).Take(5).ToArray()
            }).ToArray();
            var output=SurvivalBackend.Evaluate(inputs);
            Assert(rows.Length==12&&SurvivalBackend.LastNativeBatchSize==(mode=="native"?12:0)&&
                SurvivalBackend.NativeAvailable==(mode=="native"),"survival backend selection");
            for(int i=0;i<rows.Length;i++){
                var r=output[i];
                var values=new double?[]{r.Threshold,r.SafeHit,r.Ehp,r.AverageEhp,r.BlockedThreshold,r.LethalProbability,
                    r.HitAfter,r.Absorbed,r.HitLife,r.HitShield,r.HitBarrier,r.HitLethal?1d:0,r.Death,r.Events,
                    r.EndLife,r.EndShield,r.EndBarrier}.Concat(r.ByType).ToArray();
                for(int j=0;j<values.Length;j++){
                    double expected=rows[i][33+j];
                    Assert(Math.Abs((values[j]??-1)-expected)<=Math.Max(1e-10,Math.Abs(expected)*1e-12),"survival fixture "+i+" field "+j);
                }
            }
            inputs[0].Damage[0]=double.NaN;
            bool invalid=false;
            try{SurvivalBackend.Evaluate(inputs);}catch(ArgumentException){invalid=true;}
            Assert(invalid,"survival invalid inputs are rejected");
        }
        Console.WriteLine("OK survival ABI, oracle and fallback ("+mode+")");
    }

    static void CheckSurvivalModel(Catalog d,Planner plan,string mode){
        var x=new Build{hero=0,name="Контроль защиты",baseMode="legacyManual",survival=new SurvivalProfile()};
        x.@base["hp"]=1000;x.@base["es"]=500;
        var threat=x.survival.threat;
        Func<SurvivalReport> eval=()=>SurvivalCalculator.Evaluate(d,threat,x)[0];
        threat.damage[0]=1500;
        Assert(eval().Result.Threshold==1500&&eval().Result.SafeHit==1499&&eval().Result.HitLethal,"1500 lethal threshold");
        x.survival.barrier=true;threat.damage[0]=1800;
        Assert(eval().Result.Threshold==1800&&eval().Result.SafeHit==1799&&eval().Result.HitLethal,"1800 with barrier");
        x.@base["armor"]=30000;threat.damage[0]=3800;
        var armored=eval();
        Near(armored.ArmorReduction[0],10d/19,"player armor");
        Near(armored.ArmorReduction[3],.6*10/19,"nonphysical armor");
        Assert(armored.Result.Threshold==3800&&armored.Result.SafeHit==3799&&armored.Result.HitLethal,"armored exact boundary");
        Assert(armored.CheckMinimum(SurvivalMetric.SafeHit,3799)==MinimumStatus.Pass&&
            armored.CheckMinimum(SurvivalMetric.SafeHit,3800)==MinimumStatus.Fail&&
            armored.CheckMinimum(SurvivalMetric.StressTime,0)==MinimumStatus.Fail,"strict safe and survival minima");

        var reserve=x.skills[5]=Aura(d,"Magical_Source");
        Link(reserve,"Seal_Conversion",20);
        var reserved=eval();
        Near(reserved.Input.MaxLife,1000*(1-.10/.3475),"compiler uses available life");
        Near(reserved.BarrierCapacity,300,"barrier uses pre-reservation maximum");
        reserve.links[0].level=null;
        Assert(eval().CheckMinimum(SurvivalMetric.SafeHit,1)==MinimumStatus.Unknown,"unknown reserve cannot pass");
        x.skills[5]=null;x.@base["armor"]=0;
        threat.dot=true;threat.damage=new[]{0d,0,0,0,1000};x.survival.bypass[4]=100;threat.interval=.5;
        var dot=eval().Result;
        Assert(dot.Death==1&&dot.EndShield==500&&dot.EndBarrier==300&&dot.Absorbed==0&&dot.SafeHit==null,
            "DoT bypass can kill with shield left and preserves active barrier");
        x.survival.bypass[4]=0;
        Assert(eval().Result.Threshold==1500,"erosion has no built-in bypass");

        threat.dot=false;threat.damage=new[]{0d,0,0,500,0};
        x.survival.barrier=false;x.@base["hp"]=100;x.@base["es"]=0;x.@base["fire"]=80;x.survival.cap=80;
        Assert(eval().Result.Threshold==500&&eval().Result.SafeHit==499&&eval().Result.HitLethal,"80 percent exact threshold");
        x.@base["hp"]=114;x.@base["fire"]=43;threat.damage[3]=200;
        var edge=eval();
        Assert(edge.Result.Threshold==200&&edge.Result.SafeHit==199&&edge.Result.HitLethal&&
            edge.CheckMinimum(SurvivalMetric.LethalThreshold,200)==MinimumStatus.Pass&&
            edge.CheckMinimum(SurvivalMetric.SafeHit,200)==MinimumStatus.Fail,"43 percent ULP shared by hit and minimum");
        threat.damage[3]=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(200d)-1);
        Assert(!eval().Result.HitLethal,"immediately adjacent smaller hit below threshold");
        threat.damage[3]=200;x.@base["hp"]=114.00000001;
        Assert(eval().Result.Threshold>200&&eval().Result.SafeHit==200&&!eval().Result.HitLethal,"fractional threshold is retained");
        x.survival.taken[3]=0;var none=eval();
        Assert(none.Result.Threshold==null&&none.CheckMinimum(SurvivalMetric.LethalThreshold,200)==MinimumStatus.Unknown&&
            none.CheckMinimum(SurvivalMetric.StressTime,threat.duration+1)==MinimumStatus.Unknown,"no proof beyond the simulation");
        x.survival.taken[3]=100;x.@base["hp"]=114;

        string original=Storage.Folder;
        Storage.Folder=Path.Combine(original,"survival-migration");
        try{
            Directory.CreateDirectory(Storage.Folder);
            string prior=Path.Combine(Storage.Folder,"builds-v5.json");
            var old=Storage.Clone(x);old.version=5;old.survival=null;old.damage=new DamageProfile();
            var text=Storage.Json.Serialize(new Library{builds={old,x}});
            File.WriteAllText(prior,text);
            var reopened=Storage.Open(d);
            Assert(reopened.builds[0].version==6&&reopened.builds[0].survival==null&&reopened.builds[0].damage!=null&&
                reopened.builds[1].survival.threat.damage[3]==200&&File.ReadAllText(prior)==text,"v5 migration preserves DPS and v6 profile");
            File.WriteAllText(Path.Combine(Storage.Folder,"export.json"),Storage.Json.Serialize(x));
            Assert(Storage.Import(Path.Combine(Storage.Folder,"export.json"),d).survival.cap==80,"profile import");
        }finally{Storage.Folder=original;}

        var y=Storage.Clone(x);y.name="Второй билд защиты";y.id=Guid.NewGuid().ToString("N");y.@base["hp"]=228;
        foreach(var b in new[]{x,y}){
            b.skills[0]=new Skill{name="Водоворот"};
            b.damage=new DamageProfile{weapon=false,weaponCrit=false,buildBonuses=false};
            b.damage.damage[3]=new DamageRange{min=100,max=100};
            b.damage.resistance[3]=b==x?10:30;
        }
        x.survival.threat.targetResistance[3]=50;y.survival.threat.targetResistance[3]=20;
        plan.SelectBuild(y);plan.SelectBuild(x);plan.UpdateLayout();
        var entry=Find<Button>(plan).Single(btn=>Find<TextBlock>(btn).Any(t=>t.Text=="Настроить защиту и угрозу  →"));
        entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));plan.UpdateLayout();
        Find<TextBox>(plan).Single(t=>t.Tag as string=="survival-incoming-3").Text="175";
        Press(plan,"Рассчитать защиту");
        Assert(x.survival.threat.damage[3]==200&&Find<TextBlock>(plan).Any(t=>t.Text.Contains("Максимальный целый удар  199")),
            "protection preview preserves the saved draft");
        Shot(plan,"survival-result");
        plan.Width=900;plan.Height=620;Shot(plan,"survival-compact");
        plan.Width=1300;plan.Height=820;
        Press(plan,"Сохранить защиту");
        Assert(x.survival.threat.damage[3]==175&&Storage.Open(d).builds[0].survival.threat.damage[3]==175,"WPF profile persist");
        plan.CompareView();plan.UpdateLayout();
        var scenario=Find<ComboBox>(plan).Single(c=>c.Tag as string=="survival-comparison-threat");
        Assert(SurvivalBackend.LastNativeBatchSize==(mode=="native"?2:0)&&
            Find<TextBlock>(plan).Any(t=>t.Text.Contains("175 Огонь")),"comparison batches two builds on left threat");
        var damage=DamageCalculator.EvaluateAgainst(d,x.survival.threat.targetResistance,x,y);
        Near(damage[0].Stats["dps"],damage[1].Stats["dps"],"common outgoing target");
        var pair=SurvivalCalculator.Evaluate(d,x.survival.threat,x,y);
        Assert(pair[0].Result.Threshold==200&&pair[1].Result.Threshold==400,"individual defenses under common threat");
        scenario.SelectedIndex=1;plan.UpdateLayout();
        Assert(Find<TextBlock>(plan).Any(t=>t.Text.Contains("200 Огонь")),"right threat switch");
        Shot(plan,"survival-compare");
        Console.WriteLine("OK survivability model, boundaries, reserve, migration and combined WPF comparison ("+mode+")");
    }
}
}
#endif
