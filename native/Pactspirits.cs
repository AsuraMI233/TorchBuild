using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

namespace TorchBuild {
class PactSelection {
    public int id,rank=1,allocated;
    public bool rankUnknown,allocationUnknown;
    public DestinyChoice[] destinies;
    public int[] destinyUnknown;
}

#pragma warning disable 0649 // Fields populated by the embedded catalog.
sealed class PactCatalog {
    public string patch,license,namesNotice;
    public int revision;
    public PactDefinition[] pets;
    internal DestinyCatalog Destinies;
    Dictionary<int,PactDefinition> byId;

    public static PactCatalog Load(){
        using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("pactspirits.gz"))
        using(var stream=new GZipStream(file,CompressionMode.Decompress))
        using(var reader=new StreamReader(stream)){
            var catalog=Storage.Json.Deserialize<PactCatalog>(reader.ReadToEnd());
            catalog.byId=catalog.pets.ToDictionary(pet=>pet.id);
            catalog.Destinies=DestinyCatalog.Load();
            return catalog;
        }
    }

    public PactDefinition Find(int id){
        PactDefinition pet;
        return byId.TryGetValue(id,out pet)?pet:null;
    }
}

sealed class PactDefinition {
    public int id,category,rarity;
    public string name;
    public int[] order;
    public PactEffect[][] baseNodes,promotions;
    public PactEffect[] Node(int rank,int point){
        return point==10&&rank>1?promotions[rank-2]:baseNodes[point-1];
    }
}

sealed class PactEffect {
    // Unknown operations preserve their source ID and parameters for display only.
    public long stat;
    public string kind,source,reason,pool,tags,label;
    public double[] values;
    public double amount;
    public double Value {get{return kind=="lootCopy"?amount:values[0];}}

    public string Name {
        get {
            if(label!=null)return label;
            switch(kind){
                case "spellDamage": return "Урон заклинаний";
                case "castSpeed": return "Скорость сотворения";
                case "attackSpeed": return "Скорость атаки";
                case "lightning": return "Урон молнией";
                case "erosion": return "Урон эрозией";
                case "coldPen": return "Пробивание сопротивления холоду";
                case "lightningPen": return "Пробивание сопротивления молнии";
                case "fireMore": return "Дополнительный урон огнём";
                case "playerMore":
                case "playerAndMinionMore": return "Дополнительный урон игрока";
                case "lootCopy": return "Шанс копирования добычи из Тайника надзирателя";
                default: return stat==0?"Нет данных об эффекте":"statId "+stat;
            }
        }
    }
    public int TypeMask {
        get {
            switch(kind){
                case "lightning": return 1<<(int)DamageType.Lightning;
                case "erosion": return 1<<(int)DamageType.Erosion;
                case "fireMore": return 1<<(int)DamageType.Fire;
                default: return 0;
            }
        }
    }
    public bool AppliesToSkill(string tags){
        if(pool!=null)return string.IsNullOrEmpty(this.tags)||this.tags.Split('|').Any(tag=>tags.Contains(tag));
        switch(kind){
            case "attackSpeed": return tags.Contains("Атака");
            case "spellDamage":
            case "castSpeed": return tags.Contains("Заклинание");
            default: return true;
        }
    }
    public string StatPool(string tags){
        if(!AppliesToSkill(tags))return null;
        if(pool!=null)return pool;
        switch(kind){
            case "spellDamage": return "inc";
            case "attackSpeed":
            case "castSpeed": return "speed";
            default: return null;
        }
    }
}
#pragma warning restore 0649

static class Pactspirits {
    public const int Combat=1, Loot=2, SlotCount=6, CombatPoints=10;
    public static int Category(int slot){return slot<3?Combat:Loot;}
    public static string RankLabel(PactSelection choice){return choice.rankUnknown?"ранг неизвестен":"C"+choice.rank;}

    public static bool Valid(PactSelection[] slots,PactCatalog catalog){
        if(slots==null)return true;
        if(slots.Length!=SlotCount)return false;
        var ids=new HashSet<int>();
        for(int i=0;i<slots.Length;i++){
            var choice=slots[i];
            if(choice==null)continue;
            var pet=catalog.Find(choice.id);
            if(pet==null||pet.category!=Category(i)||choice.rank<1||choice.rank>6||
                choice.allocated<0||choice.allocated>(i<3?CombatPoints:0)||
                choice.rankUnknown&&choice.rank!=1||choice.allocationUnknown&&(i>=3||choice.allocated!=0)||
                !ids.Add(choice.id)||!PactDestinies.Valid(choice,catalog.Destinies,i<3))return false;
        }
        return true;
    }

    public static int ActivePoints(PactDefinition pet,PactSelection choice){
        return pet.category==Loot?CombatPoints:choice.allocated;
    }

    internal sealed class Applied {
        public readonly PactDefinition Pet;
        public readonly PactEffect Effect;
        public Applied(PactDefinition pet,PactEffect effect){Pet=pet;Effect=effect;}
    }

    public static IEnumerable<Applied> CombatEffects(Build build,PactCatalog catalog){
        if(build.pacts==null)yield break;
        var paired=new HashSet<int>();
        for(int slot=0;slot<3;slot++){
            var selection=build.pacts[slot];
            if(selection==null||selection.rankUnknown||selection.allocationUnknown)continue;
            var pet=catalog.Find(selection.id);
            foreach(int point in pet.order.Take(selection.allocated)){
                if(PactDestinies.Find(selection,point)!=null)continue;
                if(PactDestinies.Unknown(selection,point)){
                    yield return new Applied(pet,new PactEffect{label="Судьба узла "+point+" неизвестна",values=new double[0]});
                    continue;
                }
                foreach(var effect in pet.Node(selection.rank,point))yield return new Applied(pet,effect);
            }
            var active=(selection.destinies??new DestinyChoice[0]).Where(entry=>PactDestinies.Active(pet,selection,entry.node));
            foreach(var entry in active){
                var card=catalog.Destinies.Find(entry.id);
                if(card.kind!=DestinyCard.Dual||!paired.Contains(card.id)&&
                    PactDestinies.ActiveCopies(catalog,build.pacts,card.id)>=2&&paired.Add(card.id))
                    yield return new Applied(pet,card.Effect(entry));
            }
            if(selection.destinyUnknown!=null&&selection.allocated==CombatPoints)
                foreach(int point in selection.destinyUnknown.Where(node=>node>=PactDestinies.Root))
                    yield return new Applied(pet,new PactEffect{label="Судьба узла "+point+" неизвестна",values=new double[0]});
        }
    }

}
}
