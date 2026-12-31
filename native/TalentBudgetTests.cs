#if TEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;

namespace TorchBuild {
partial class Planner {
    static void CheckTalentBudgetBackend(string mode){
        bool active=TalentBudget.NativeAvailable;
        if(mode=="native"||mode=="unavailable")
            Assert(active,"expected to load the native budget DLL, mode "+mode);
        if(mode=="managed"||mode=="incompatible")
            Assert(!active,"expected C# backend, mode "+mode);

        var fields=new List<int[]>();
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("talent-budget-golden.csv"))){
            reader.ReadLine();
            string line;
            while((line=reader.ReadLine())!=null)
                fields.Add(line.Split(',').Skip(1).Select(s=>int.Parse(s,CultureInfo.InvariantCulture)).ToArray());
        }
        var inputs=fields.Select(row=>new TalentBudgetInput(row[0],row[1],row[2],row[3],row[4])).ToArray();
        var results=TalentBudget.Evaluate(inputs);
        Assert(TalentBudget.LastBatchSize==fields.Count&&TalentBudget.LastNativeBatchSize==(mode=="native"?fields.Count:0),
            "backend actually processed the complete batch");
        if(mode=="unavailable")Assert(!TalentBudget.NativeAvailable,"native backend disabled after status 4");
        for(int i=0;i<results.Length;i++){
            int[] row=fields[i];
            var managed=TalentBudget.EvaluateManaged(inputs[i]);
            Assert(results[i].Spent==row[5]&&results[i].Remaining==row[6]&&results[i].CanAdd==(row[7]==1)&&
                results[i].Spent==managed.Spent&&results[i].Remaining==managed.Remaining&&results[i].CanAdd==managed.CanAdd,
                "reference result "+i);
        }
        Assert(TalentBudget.Evaluate(new TalentBudgetInput[0]).Length==0,"empty batch");
        foreach(var bad in new[]{
            new TalentBudgetInput(-1,0,0,0,0),
            new TalentBudgetInput(20,0,-1,0,0),
            new TalentBudgetInput(int.MaxValue,int.MaxValue,1,0,0)
        }){
            bool rejected=false;
            try{TalentBudget.Evaluate(new[]{inputs[0],bad});}catch(ArgumentOutOfRangeException){rejected=true;}
            Assert(rejected,"invalid numeric input must surface");
            Assert(TalentBudget.NativeAvailable==(mode=="native"),"bad input must not switch backend");
        }
        Console.WriteLine("OK talent budget backend: "+mode+", seven reference rows, empty batch and invalid input");
    }

    static void CheckBudgetComparison(Catalog d,Planner plan,string mode){
        var left=new Build{hero=0,talentBudget=2,name="Два очка"};
        var right=new Build{hero=0,talentBudget=8,name="Восемь очков"};
        Assert(TalentPlan.TrySetPanel(left,d,0,0)&&
            TalentPlan.TryAllocate(left,d,0,AvailableNode(left,d,0),1),"comparison fixture with spent point");
        plan.SelectBuild(right);
        plan.SelectBuild(left);
        plan.tab=3;plan.ShowMain();plan.UpdateLayout();
        var talentLabels=Find<TextBlock>(plan).Select(x=>x.Text).ToArray();
        Assert(talentLabels.Contains("Лимит плана")&&talentLabels.Any(text=>text.Contains("Остаток плана 1"))&&
            talentLabels.Contains(TalentPointsHelp),"talents distinguish their plan from actual points");
        plan.CompareView();plan.UpdateLayout();
        Assert(TalentBudget.LastBatchSize==2&&TalentBudget.LastNativeBatchSize==(mode=="native"?2:0),
            "comparison must evaluate two builds in one call");
        var labels=Find<TextBlock>(plan).Select(x=>x.Text).ToArray();
        Assert(labels.Contains("Распределено в плане")&&labels.Contains("Лимит плана")&&labels.Contains("Остаток плана")&&
            labels.Contains("2")&&labels.Contains("8")&&labels.Contains("+7")&&labels.Contains(TalentPointsHelp),
            "comparison shows both budgets and remaining delta");
        Console.WriteLine("OK WPF comparison uses one two-build budget batch ("+mode+")");
    }
}
}
#endif
