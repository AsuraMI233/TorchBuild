using System;
using System.Linq;

namespace TorchBuild {
sealed class PassiveCoverageIssue {
    public int slot;
    public int? support;
    public string id,reason;

    internal string Describe(){
        return "Пассивный слот "+(slot-4)+(support.HasValue?", поддержка "+(support+1):"")+
            (id==null?"":" · ID "+id)+" · "+reason;
    }
}

static class PassiveCoverage {
    internal static bool Valid(PassiveCoverageIssue[] issues){
        return issues==null||issues.Length<=24&&issues.All(issue=>issue!=null&&issue.slot>=5&&issue.slot<=8&&
            !(issue.support<0||issue.support>4)&&Rules.Text(issue.reason,300)&&
            (issue.id==null||issue.id.Length>0&&issue.id.Length<=10&&issue.id.All(c=>c>='0'&&c<='9')))&&
            issues.Select(issue=>new{issue.slot,issue.support}).Distinct().Count()==issues.Length;
    }

    internal static PassiveCoverageIssue[] Ordered(PassiveCoverageIssue[] issues){
        return issues==null||issues.Length==0?null:issues.OrderBy(issue=>issue.slot).ThenBy(issue=>issue.support).ToArray();
    }

    internal static void Confirm(Build build,int slot,int? support=null){
        if(build.passiveCoverage==null)return;
        build.passiveCoverage=Ordered(build.passiveCoverage.Where(issue=>issue.slot!=slot||
            support.HasValue&&issue.support!=support).ToArray());
    }

    internal static void SaveSkill(Build build,int slot,Skill next,int[] confirmedEmpty){
        var old=build.skills[slot];
        build.skills[slot]=next;
        if(next==null||old==null||old.name!=next.name){Confirm(build,slot);GuideSupports.Remove(build,slot);return;}
        for(int i=0;i<next.links.Length;i++){
            var before=old.links[i];var after=next.links[i];
            if(after!=null||confirmedEmpty.Contains(i))GuideSupports.Remove(build,slot,i);
            if(after==null?before!=null||confirmedEmpty.Contains(i):
                before==null||before.id!=after.id||before.level!=after.level)
                Confirm(build,slot,i);
        }
    }
}
}
