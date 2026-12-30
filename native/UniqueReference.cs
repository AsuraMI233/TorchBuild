using System;
using System.Linq;

namespace TorchBuild {
sealed class UniqueObservedRoll {
    public int id;
    public double[] values;
}

sealed class UniqueItemReference {
    public int id,baseId,slot,revision;
    public string patch,version,basesVersion;
    public UniqueObservedRoll[] observed,observedBase,baseRolls;
    public bool completeEvidence;
    internal bool Resolved {get{return revision>=515;}}

    internal bool Valid(int position){
        return id>0&&baseId>0&&slot==position&&patch==UniqueCatalog.Patch&&
            (Resolved?UniqueCatalog.ValidVersion(version)&&UniqueCatalog.ValidVersion(basesVersion):
                revision==0&&version==null&&basesVersion==null&&baseRolls==null)&&
            ValidRolls(observed)&&ValidRolls(observedBase)&&
            (baseRolls==null||completeEvidence&&baseRolls.Length>0&&ValidRolls(baseRolls));
    }

    static bool ValidRolls(UniqueObservedRoll[] rows){
        return rows!=null&&rows.Length<=64&&rows.All(row=>row!=null&&row.id>0&&row.values!=null&&
            row.values.Length<=16&&row.values.All(Rules.Real));
    }

    internal string Provenance(){
        return "ID "+id+" · основа "+baseId+" · "+patch+(Resolved?
            " · TLI Companion · рев. "+revision+" · версии "+version+" / "+basesVersion:
            " · соответствие не подтверждено");
    }
}
}
