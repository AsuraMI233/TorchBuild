using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TorchBuild {
sealed class AdviceFeedback {
    public string scenario,proposal,rules;
    public bool suitable;
    public bool? withinBudget;
    public long utcTicks;
}

sealed class AdviceQualityStore {
    const int MaxEntries=512;
    readonly string path;
    sealed class Document { public int version;public AdviceFeedback[] entries; }
    public AdviceQualityStore(string folder){path=Path.Combine(folder,"advice-feedback-v1.json");}

    public AdviceFeedback[] Read(){
        if(!File.Exists(path))return new AdviceFeedback[0];
        if(new FileInfo(path).Length>1024*1024)throw new InvalidDataException("Файл отзывов превышает предел размера.");
        var data=Storage.Json.Deserialize<Document>(File.ReadAllText(path));
        if(data==null||data.version!=1||data.entries==null||data.entries.Length>MaxEntries||
            data.entries.Any(row=>row==null||!UniqueCatalog.ValidHash(row.scenario)||!UniqueCatalog.ValidHash(row.proposal)||
                !BuildRules.ValidId(row.rules)||row.utcTicks<=0||row.utcTicks>DateTime.MaxValue.Ticks))
            throw new InvalidDataException("Файл локальных отзывов не прошёл проверку.");
        return data.entries;
    }

    public void Record(Build source,AdviceOptions options,AdviceProposal proposal,bool suitable,bool? withinBudget,DateTimeOffset time){
        string scenario=AdviceQuality.Scenario(source,options),key=AdviceQuality.Proposal(proposal);
        var next=new AdviceFeedback{scenario=scenario,proposal=key,rules=BuildRules.Id(source),
            suitable=suitable,withinBudget=withinBudget,utcTicks=time.UtcTicks};
        var entries=Read().Where(row=>row.scenario!=scenario||row.proposal!=key).Concat(new[]{next})
            .OrderByDescending(row=>row.utcTicks).Take(MaxEntries).ToArray();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Storage.WriteLibrary(path,Storage.Json.Serialize(new Document{version=1,entries=entries}),null);
    }
}

static class AdviceQuality {
    internal static string Scenario(Build build,AdviceOptions options){
        var inputs=(Dictionary<string,object>)Storage.Json.DeserializeObject(Storage.Json.Serialize(build));
        foreach(var key in new[]{"id","name","notes","rulesSourceBuildId"})inputs.Remove(key);
        if(build.manaMeasurement==null)inputs.Remove("manaMeasurement");
        inputs.Remove("steamBaseline");
        inputs.Remove("variantRootId");
        var passiveGaps=PassiveCoverage.Ordered(build.passiveCoverage);
        if(passiveGaps==null)inputs.Remove("passiveCoverage");
        else inputs["passiveCoverage"]=Storage.Json.DeserializeObject(Storage.Json.Serialize(passiveGaps));
        var scenario=inputs["scenario"] as Dictionary<string,object>;
        if(scenario!=null)scenario.Remove("measurement");
        var plan=(Dictionary<string,object>)Storage.Json.DeserializeObject(Storage.Json.Serialize(options));
        if(options.GearAlternatives==null)plan.Remove("GearAlternatives");
        if(options.OwnedPact==null){plan.Remove("OwnedPact");plan.Remove("PactSlot");}
        if(!options.TargetStage.HasValue)plan.Remove("TargetStage");
        return DamageScenario.Hash(Storage.Json.Serialize(DamageScenario.Canonical(new object[]{inputs,plan})));
    }

    internal static string Proposal(AdviceProposal value){
        return DamageScenario.Hash(Storage.Json.Serialize(value.Steps.Select(step=>step.Key).ToArray()));
    }

    internal static bool Stable(AdviceResult first,AdviceResult second){
        return first.Proposals.Select(Proposal).SequenceEqual(second.Proposals.Select(Proposal))&&
            first.Issues.OrderBy(issue=>issue,StringComparer.Ordinal).SequenceEqual(second.Issues.OrderBy(issue=>issue,StringComparer.Ordinal));
    }

    internal static bool BudgetConfirmed(AdviceOptions options,AdviceProposal proposal){
        return options.Budget>=0&&proposal.Points<=options.FreePoints&&proposal.Steps.All(step=>
            step.Rule==AdviceStep.TalentRule||options.UseOwned&&(step.Rule==AdviceStep.SupportRule||step.Rule==AdviceStep.GearRule||step.Rule==AdviceStep.PactRule));
    }

    internal static bool HasSource(Build build,AdviceProposal proposal){
        return BuildRules.Id(build)==BuildRules.Ss14&&proposal.Steps.Length>0&&proposal.Steps.All(step=>
            step.Rule==AdviceStep.TalentRule||step.Rule==AdviceStep.SupportRule||step.Rule==AdviceStep.GearRule||step.Rule==AdviceStep.PactRule);
    }
}
}
