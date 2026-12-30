using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

namespace TorchBuild {
class DestinyChoice {
    public int node,id;
    public double[] rolls=new double[0];
    public string[] slots;
}

#pragma warning disable 0649 // Filled by the pinned TLIDB projection.
sealed class DestinyCard {
    public const int Micro=1, Medium=2, Kismet=3, Dual=4, Undetermined=5;
    public const int UndeterminedId=350900;
    public int id,kind;
    public string name,slug,pool,tags;
    public double[][] ranges;
    public string Source {get{return kind==Undetermined?"https://tlidb.com/en/Undetermined_Fate":"https://tlidb.com/ru/"+slug;}}

    public bool ValidRolls(double[] rolls){
        return rolls!=null&&rolls.Length==ranges.Length&&ranges.Select((range,i)=>
            DamageProfile.Between(rolls[i],range[0],range[1])).All(valid=>valid);
    }

    public PactEffect Effect(DestinyChoice choice){
        return new PactEffect{stat=id,kind=pool==null?null:"destinyStat",pool=pool,tags=tags,label=name,source=Source,
            values=choice.rolls,reason=pool==null?"Механика Судьбы вне расчёта.":null};
    }
}

sealed class DestinyCatalog {
    public string patch,source,sourceSha256,undeterminedSource;
    public DestinyCard[] cards;
    Dictionary<int,DestinyCard> byId;

    public static DestinyCatalog Load(){
        using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("destinies.gz"))
        using(var stream=new GZipStream(file,CompressionMode.Decompress))
        using(var reader=new StreamReader(stream)){
            var catalog=Storage.Json.Deserialize<DestinyCatalog>(reader.ReadToEnd());
            catalog.byId=catalog.cards.ToDictionary(card=>card.id);
            return catalog;
        }
    }

    public DestinyCard Find(int id){
        DestinyCard card;
        return byId.TryGetValue(id,out card)?card:null;
    }
}
#pragma warning restore 0649

static class PactDestinies {
    public const int Root=11, FirstExtra=12, Last=16;
    public const string Small="CPT_SMALL", Middle="CPT_MIDDLE";
    // Documented variants use Medium slots first in the UI. Match the journal's exact
    // slot order when it is present, and validate the documented counts independently.
    internal static readonly string[][] Layouts={
        new[]{Small},new[]{Small,Small},new[]{Small,Small,Small},new[]{Small,Small,Small,Small},
        new[]{Small,Small,Small,Small,Small},new[]{Middle},new[]{Middle,Small},new[]{Middle,Middle},
        new[]{Middle,Middle,Middle},new[]{Middle,Small,Small}
    };

    public static DestinyChoice Find(PactSelection choice,int node){
        return choice.destinies==null?null:choice.destinies.FirstOrDefault(entry=>entry.node==node);
    }
    public static bool Unknown(PactSelection choice,int node){
        return choice.destinyUnknown!=null&&choice.destinyUnknown.Contains(node);
    }
    public static bool ValidLayout(string[] slots){
        if(slots==null||slots.Any(type=>type!=Small&&type!=Middle))return false;
        int medium=slots.Count(type=>type==Middle);
        return Layouts.Any(layout=>layout.Length==slots.Length&&layout.Count(type=>type==Middle)==medium);
    }
    public static string SlotKind(PactSelection choice,int node){
        if(node>=1&&node<=6)return Small;
        if(node>=7&&node<=9)return Middle;
        var root=Find(choice,Root);
        return node>=FirstExtra&&node<=Last&&root!=null&&root.slots!=null&&node-FirstExtra<root.slots.Length?
            root.slots[node-FirstExtra]:null;
    }

    public static bool Fits(PactSelection choice,int node,DestinyCard card){
        if(node==Root)return card.kind==DestinyCard.Undetermined;
        string slot=SlotKind(choice,node);
        return slot==Small?card.kind==DestinyCard.Micro:
            slot==Middle&&(card.kind==DestinyCard.Medium||card.kind==DestinyCard.Kismet||card.kind==DestinyCard.Dual);
    }
    public static bool Valid(PactSelection choice,DestinyCatalog catalog,bool combat){
        var entries=choice.destinies??new DestinyChoice[0];
        var unknown=choice.destinyUnknown??new int[0];
        if(entries.Length==0&&unknown.Length==0)return true;
        if(!combat||entries.Length>15||unknown.Length>15||
            entries.Any(entry=>entry==null)||entries.Select(entry=>entry.node).Distinct().Count()!=entries.Length||
            unknown.Distinct().Count()!=unknown.Length)return false;
        foreach(var entry in entries){
            var card=catalog.Find(entry.id);
            if(card==null||!Fits(choice,entry.node,card)||!card.ValidRolls(entry.rolls)||unknown.Contains(entry.node)||
                (entry.node==Root?!ValidLayout(entry.slots):entry.slots!=null))return false;
        }
        return unknown.All(node=>node==Root||SlotKind(choice,node)!=null);
    }

    public static void Set(PactSelection choice,int node,DestinyChoice replacement){
        var entries=choice.destinies??new DestinyChoice[0];
        var previous=Find(choice,node);
        bool resetExtra=node==Root&&(replacement==null||previous==null||!previous.slots.SequenceEqual(replacement.slots));
        entries=entries.Where(entry=>entry.node!=node&&(!resetExtra||entry.node<FirstExtra)).ToArray();
        if(replacement!=null)entries=entries.Concat(new[]{replacement}).OrderBy(entry=>entry.node).ToArray();
        choice.destinies=entries.Length==0?null:entries;
        var unknown=(choice.destinyUnknown??new int[0]).Where(point=>point!=node&&(!resetExtra||point<FirstExtra)).ToArray();
        choice.destinyUnknown=unknown.Length==0?null:unknown;
    }

    public static bool Active(PactDefinition pet,PactSelection choice,int node){
        return !choice.rankUnknown&&!choice.allocationUnknown&&(node>=FirstExtra?
            choice.allocated==Pactspirits.CombatPoints&&SlotKind(choice,node)!=null:
            pet.order.Take(choice.allocated).Contains(node));
    }

    public static int ActiveCopies(PactCatalog catalog,PactSelection[] page,int id){
        return page.Take(3).Where(choice=>choice!=null&&choice.destinies!=null).Sum(choice=>
            choice.destinies.Count(entry=>entry.id==id&&Active(catalog.Find(choice.id),choice,entry.node)));
    }
}
}
