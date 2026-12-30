using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TorchBuild {
enum SeasonConfidence { Unavailable, Sparse, Preliminary, Sustained }

sealed class SeasonAdviceQuery {
    public string Tree,Skill,RulesId,Stage,Mode,Region,Goal,Archetype;
    public int? Budget;
    public int Early=5,Established=20;
    public DateTimeOffset? PatchEffective,BuildAsOf;
}

sealed class SeasonReference {
    public PublicBuildEntry Row;
    public DateTimeOffset? Published;
    public string[] Gaps;
    internal string Author,Configuration;
}

sealed class SeasonAdviceReport {
    public SeasonConfidence Confidence;
    public string Issue;
    public int Last48,Last72,Comparable,PublishedRows;
    public DateTimeOffset? Observed,First,Last;
    public SeasonReference[] References=new SeasonReference[0],Priority=new SeasonReference[0];
}

static class SeasonAdvice {
    public static SeasonAdviceReport Replay(PublicBuildObservation snapshot,DateTimeOffset cutoff,SeasonAdviceQuery query){
        var report=new SeasonAdviceReport();
        if(snapshot==null||snapshot.Observed()>cutoff){
            report.Issue="На выбранный момент нет сохранённого наблюдения публичного индекса.";
            return report;
        }
        var observed=snapshot.Observed();
        report.Observed=observed;
        report.Confidence=SeasonConfidence.Sparse;
        if(!query.PatchEffective.HasValue)report.Issue="Действие снимка правил на эту дату не подтверждено.";
        else if(query.PatchEffective>cutoff||query.BuildAsOf>cutoff)report.Issue="Эти правила или перенос билда ещё не действовали.";
        else if(Key(query.Mode)=="")report.Issue="Для сопоставимой группы выберите режим лиги.";
        else if(!query.Budget.HasValue||query.Budget<0)report.Issue="Для сопоставимой группы укажите бюджет.";
        else if(query.Early<1||query.Established<query.Early)report.Issue="Пороги сопоставимой группы выходят за допустимые значения.";

        var related=new List<SeasonReference>();
        string tree=Key(query.Tree),skill=Key(query.Skill),region=Key(query.Region),mode=Key(query.Mode);
        foreach(var row in snapshot.rows){
            var publication=Time(row.published??row.date);
            if(publication>observed||Time(row.date)>observed||Time(row.updated)>observed||Time(row.created)>observed)continue;
            report.PublishedRows++;
            if(tree==""||Key(row.tree)!=tree||skill!=""&&Key(row.skill)!=skill)continue;
            if(ExplicitOther(row.region,region)||ExplicitOther(row.mode,mode))continue;
            var gaps=new List<string>();
            if(report.Issue!=null)gaps.Add(report.Issue);
            if(!row.season.HasValue)gaps.Add("сезон не указан");
            else if("SS"+row.season.Value!=BuildRules.Season(query.RulesId))gaps.Add("другой сезон");
            if(row.patch==null)gaps.Add("подпатч не указан");
            else if(!string.Equals(row.patch,query.RulesId,StringComparison.OrdinalIgnoreCase))gaps.Add("другой патч");
            if(publication<query.PatchEffective)gaps.Add("опубликован до вступления патча");
            if(!publication.HasValue)gaps.Add("дата публикации не указана");
            if(row.invalidDates)gaps.Add("даты источника не прошли проверку");
            if(Key(row.stage)!=Key(query.Stage)||Key(row.stage)=="")gaps.Add(row.stage==null?"этап не указан":"другой этап");
            if(Key(row.mode)=="")gaps.Add("режим не указан");
            if(region!=""&&Key(row.region)=="")gaps.Add("регион не указан");
            bool goalMatches=Key(row.goal)!=""&&Key(row.goal)==Key(query.Goal);
            bool archetypeMatches=Key(row.archetype)!=""&&Key(row.archetype)==Key(query.Archetype);
            if(ExplicitOther(row.goal,Key(query.Goal))||!goalMatches&&!archetypeMatches)
                gaps.Add(row.goal==null&&row.archetype==null?"цель и архетип не указаны":"цель или архетип не совпадают");
            decimal cost;
            if(!decimal.TryParse(row.budget,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out cost)||cost<0)
                gaps.Add("бюджет источника не подтверждён");
            else if(query.Budget.HasValue&&cost>query.Budget.Value)gaps.Add("выше выбранного бюджета");
            string author=Key(row.author),config=Configuration(row);
            if(author=="")gaps.Add("автор не указан");
            if(config==null)gaps.Add("состав известен частично");
            related.Add(new SeasonReference{Row=row,Published=publication,Gaps=gaps.ToArray(),Author=author,Configuration=config});
        }
        var ordered=related.OrderBy(row=>row.Gaps.Length!=0).ThenByDescending(row=>row.Published)
            .ThenBy(row=>row.Row.id,StringComparer.Ordinal).ToArray();
        var eligible=ordered.Where(row=>row.Gaps.Length==0).ToArray();
        var match48=Independent(eligible.Where(row=>cutoff-row.Published.Value<=TimeSpan.FromHours(48)));
        var match72=Independent(eligible.Where(row=>cutoff-row.Published.Value<=TimeSpan.FromHours(72)));
        report.Last48=match48.Length;report.Last72=match72.Length;report.Comparable=Independent(eligible).Length;
        if(match72.Length>0){report.First=match72.Min(row=>row.Published);report.Last=match72.Max(row=>row.Published);}
        if(report.Last72>=query.Established){
            report.Confidence=SeasonConfidence.Sustained;
            report.Priority=match72.Take(3).ToArray();
        }else if(report.Last48>=query.Early){
            report.Confidence=SeasonConfidence.Preliminary;
            report.Priority=match48.Take(1).ToArray();
        }
        report.References=ordered.GroupBy(ReferenceKey,StringComparer.Ordinal).Select(group=>group.First()).ToArray();
        return report;
    }

    // Independent votes use unique authors and configurations. Augmenting paths
    // avoid losing a vote when an author posted more than one eligible configuration.
    static SeasonReference[] Independent(IEnumerable<SeasonReference> rows){
        var byAuthor=rows.GroupBy(row=>row.Author,StringComparer.Ordinal)
            .ToDictionary(group=>group.Key,group=>group.ToArray(),StringComparer.Ordinal);
        var assigned=new Dictionary<string,SeasonReference>(StringComparer.Ordinal);
        foreach(var author in byAuthor.Keys.OrderBy(key=>key,StringComparer.Ordinal))
            Assign(author,byAuthor,assigned,new HashSet<string>(StringComparer.Ordinal));
        return assigned.Values.OrderByDescending(row=>row.Published).ThenBy(row=>row.Row.id,StringComparer.Ordinal).ToArray();
    }

    static bool Assign(string author,Dictionary<string,SeasonReference[]> byAuthor,
        Dictionary<string,SeasonReference> assigned,HashSet<string> visited){
        foreach(var candidate in byAuthor[author]){
            if(!visited.Add(candidate.Configuration))continue;
            SeasonReference owner;
            if(!assigned.TryGetValue(candidate.Configuration,out owner)||Assign(owner.Author,byAuthor,assigned,visited)){
                assigned[candidate.Configuration]=candidate;
                return true;
            }
        }
        return false;
    }

    static string ReferenceKey(SeasonReference member){
        var row=member.Row;
        return member.Author==""||member.Configuration==null?row.id:
            Hash(new[]{member.Author,member.Configuration,row.patch,Key(row.stage),Key(row.mode),Key(row.region),
                Key(row.goal),Key(row.archetype),row.budget,row.season.ToString()});
    }
    static string Configuration(PublicBuildEntry row){
        return row.items==null||row.skills==null||row.skills.Length==0||row.traits==null?null:
            Hash(new[]{new[]{Key(row.tree),Key(row.skill)},Names(row.items),Names(row.skills),Names(row.traits)});
    }
    static string[] Names(string[] values){return values.Select(Key).OrderBy(value=>value,StringComparer.Ordinal).ToArray();}
    static string Hash(object value){return DamageScenario.Hash(Storage.Json.Serialize(value));}
    static bool ExplicitOther(string text,string selected){
        string value=Key(text);
        return value!=""&&selected!=""&&value!=selected;
    }
    static string Key(string value){
        if(value==null)return "";
        try{return new string(value.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant).ToArray());}
        catch(ArgumentException){return "";}
    }
    static DateTimeOffset? Time(long? value){
        return value>=-62135596800000L&&value<=253402300799999L?(DateTimeOffset?)DateTimeOffset.FromUnixTimeMilliseconds(value.Value):null;
    }
}
}
