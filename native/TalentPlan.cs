using System;
using System.Collections.Generic;
using System.Linq;

namespace TorchBuild {
static class TalentPlan {
    public const int Slots=4;
    public const int DefaultBudget=115;
    const int BasicCount=6;
    const int AdvancedPerBasic=4;

    public static bool IsBasic(int id){return id>=0&&id<BasicCount;}
    static bool IsAdvancedFor(int id,int first){
        return IsBasic(first)&&id>=BasicCount&&(id-BasicCount)/AdvancedPerBasic==first;
    }
    static bool KeepsLegacyPanel(Build b,int slot){
        return slot<b.legacyTreeIds.Length&&b.legacyTreeIds[slot]==b.trees[slot].id;
    }
    public static bool HasLegacySelection(Build b){
        int second=b.trees[1].id;
        if(second>=0&&!IsAdvancedFor(second,b.trees[0].id))return true;
        var chosen=b.trees.Where(t=>t.id>=0).ToArray();
        return chosen.Select(t=>t.id).Distinct().Count()!=chosen.Length;
    }
    static TalentBudgetInput Input(Build b){
        return new TalentBudgetInput(b.talentBudget,b.trees[0].Points(),b.trees[1].Points(),b.trees[2].Points(),b.trees[3].Points());
    }
    public static TalentBudgetResult[] Evaluate(params Build[] builds){
        return TalentBudget.Evaluate(builds.Select(Input).ToArray());
    }
    public static int Spent(Build b){return Evaluate(b)[0].Spent;}
    public static bool TrySetBudget(Build b,int budget){
        if(budget<Spent(b))return false;
        b.talentBudget=budget;
        return true;
    }
    public static IEnumerable<int> PanelOptions(Build b,Catalog d,int slot){
        for(int id=0;id<d.trees.Length;id++){
            if(id==b.trees[slot].id){yield return id;continue;}
            if(b.trees.Any(t=>t.id==id))continue;
            if(slot==0&&!IsBasic(id)||slot==1&&!IsAdvancedFor(id,b.trees[0].id))continue;
            yield return id;
        }
    }
    public static bool ClearsSecond(Build b,int slot,int id){
        return slot==0&&id!=b.trees[0].id&&b.trees[1].id>=0&&!IsAdvancedFor(b.trees[1].id,id);
    }
    public static bool TrySetPanel(Build b,Catalog d,int slot,int id){
        if(slot<0||slot>=Slots||id< -1||id>=0&&!PanelOptions(b,d,slot).Contains(id))return false;
        if(b.trees[slot].id==id)return true;
        if(ClearsSecond(b,slot,id))ReplacePanel(b,d,1,-1);
        ReplacePanel(b,d,slot,id);
        return true;
    }
    static void ReplacePanel(Build b,Catalog d,int slot,int id){
        b.trees[slot]=new Tree{id=id,ranks=id<0?new int[0]:new int[d.trees[id].nodes.Length]};
        if(slot<b.legacyTreeIds.Length)b.legacyTreeIds[slot]=null;
    }
    public static int MajorCount(int id){return id<0?0:IsBasic(id)?2:1;}
    public static int MajorThreshold(int id,int major){return IsBasic(id)&&major==0?12:24;}
    public static IEnumerable<string> MajorOptions(Catalog d,int id,int major){
        return IsBasic(id)?d.trees[id].major.Skip(3*major).Take(3):d.trees[id].major;
    }
    static string MajorAtIssue(Tree tree,Catalog d,int major){
        if(tree.major[major]=="")return null;
        if(major>=MajorCount(tree.id)||!MajorOptions(d,tree.id,major).Contains(tree.major[major]))
            return "ключевой талант "+(major+1)+" не относится к этой позиции (расход "+tree.Points()+" очков).";
        int threshold=MajorThreshold(tree.id,major),spent=tree.Points();
        return spent<threshold?"для «"+tree.major[major]+"» нужно "+threshold+" очков, распределено "+spent+".":null;
    }
    public static string MajorIssue(Tree tree,Catalog d){
        if(tree.major==null||tree.major.Length!=2)return "неверный список ключевых талантов.";
        return MajorAtIssue(tree,d,0)??MajorAtIssue(tree,d,1);
    }
    public static bool ClearInvalidMajors(Build build,Catalog d){
        if(build.trees==null||build.trees.Length!=Slots||build.trees.Any(t=>t==null||!t.ValidNodes(d)))return false;
        bool changed=false;
        foreach(var tree in build.trees){
            if(tree.major==null||tree.major.Length!=2){tree.major=new[]{"",""};changed=true;continue;}
            for(int i=0;i<2;i++)if(MajorAtIssue(tree,d,i)!=null){tree.major[i]="";changed=true;}
        }
        return changed;
    }
    public static bool TryAllocate(Build b,Catalog d,int slot,int node,int delta){
        if(slot<0||slot>=Slots||delta!=1&&delta!=-1)return false;
        var tree=b.trees[slot];
        if(tree==null||tree.id<0||!tree.ValidNodes(d)||tree.major==null||tree.major.Length!=2||
            node<0||node>=tree.ranks.Length||delta>0&&!Evaluate(b)[0].CanAdd)return false;
        int rank=tree.ranks[node];
        tree.ranks[node]+=delta;
        if(!tree.ValidNodes(d)){tree.ranks[node]=rank;return false;}
        var oldMajors=(string[])tree.major.Clone();
        int points=tree.Points();
        for(int major=0;major<MajorCount(tree.id);major++)
            if(points<MajorThreshold(tree.id,major))tree.major[major]="";
        if(Valid(b,d))return true;
        tree.ranks[node]=rank;tree.major=oldMajors;
        return false;
    }
    public static bool Valid(Build b,Catalog d){
        return Issue(b,d)==null;
    }
    public static string Issue(Build b,Catalog d){
        if(b.trees==null||b.trees.Length!=Slots||b.legacyTreeIds==null||b.legacyTreeIds.Length>3||
            b.talentBudget<0)return "Неверная структура панелей или лимита талантов.";
        for(int slot=0;slot<Slots;slot++){
            var tree=b.trees[slot];
            string label="Таланты, панель "+(slot+1)+" · ";
            if(tree==null||!tree.ValidNodes(d))return label+"нераспознанное дерево, ранги или связи обычных узлов.";
            string major=MajorIssue(tree,d);
            if(major!=null)return label+major;
        }
        int spent=b.trees.Sum(tree=>tree.Points());
        if(spent>b.talentBudget)return "Таланты: распределено "+spent+" очков при лимите "+b.talentBudget+".";
        int first=b.trees[0].id,second=b.trees[1].id;
        if(first>=0&&!IsBasic(first))return "Таланты, панель 1 · требуется базовое дерево.";
        if(second>=0&&(IsBasic(second)||!IsAdvancedFor(second,first)&&!(KeepsLegacyPanel(b,0)&&KeepsLegacyPanel(b,1))))
            return "Таланты, панель 2 · дерево не относится к базовой панели.";
        for(int slot=0;slot<Slots;slot++){
            int id=b.trees[slot].id;
            for(int prior=0;prior<slot;prior++)
                if(id>=0&&id==b.trees[prior].id&&!(KeepsLegacyPanel(b,prior)&&KeepsLegacyPanel(b,slot)))
                    return "Таланты, панель "+(slot+1)+" · это дерево уже выбрано.";
        }
        return null;
    }
}
}
