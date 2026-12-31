using System;
using System.Globalization;
using System.Linq;
using Stats=System.Collections.Generic.Dictionary<string,double>;

namespace TorchBuild {
sealed class ManaReserveMeasurement {
    public const string GameScreen="Экран игры";
    public int maximum,sealedMana;
    public string source,date,sha256;
    internal int Available {get{return maximum-sealedMana;}}

    internal bool Valid(){
        DateTimeOffset stamp;
        return maximum>0&&sealedMana>=0&&sealedMana<=maximum&&source==GameScreen&&UniqueCatalog.ValidHash(sha256)&&
            DateTimeOffset.TryParseExact(date,"o",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp);
    }

    internal static ManaReserveMeasurement Capture(Build build,Catalog catalog,Stats totals,Reservation reserve,
        int maximum,int sealedMana,DateTimeOffset time){
        return new ManaReserveMeasurement{maximum=maximum,sealedMana=sealedMana,source=GameScreen,
            date=time.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture),
            sha256=Fingerprint(build,catalog,totals,reserve)};
    }

    internal bool Matches(Build build,Catalog catalog,Stats totals,Reservation reserve){
        return Valid()&&sha256==Fingerprint(build,catalog,totals,reserve);
    }

    static string Fingerprint(Build build,Catalog catalog,Stats totals,Reservation reserve){
        var inputs=new{version=1,rules=BuildRules.Id(build),build.rulesAsOf,build.hero,build.trait,build.level,build.baseMode,
            modelMana=totals.V("mana"),manaPercent=totals.V("manaPct"),manualMana=build.@base.V("mana"),
            intelligence=build.baseMode=="automatic"?(double?)totals.V("int"):null,globalCompensation=totals.V("sealComp"),
            build.progress,
            // Equipment and pet effects can exceed resource-model coverage even when the totals coincide.
            gear=build.gear.Select(item=>item==null?null:new{
                item.refId,item.cachedUnique,item.ilvl,item.referenceTwoHanded,reference=item.IsSteamReference(),
                item.rolls,picks=item.picks.OrderBy(pick=>pick.id,StringComparer.Ordinal).ToArray()
            }).ToArray(),
            coverage=build.gearCoverage==null?null:build.gearCoverage.Select(issues=>issues==null?null:issues
                .Where(issue=>!issue.historicalProjectile).Select(issue=>new{issue.part,issue.affixId}).ToArray()).ToArray(),
            pacts=build.pacts==null?null:build.pacts.Select(pact=>pact==null?null:new{
                pact.id,pact.rank,pact.allocated,pact.rankUnknown,pact.allocationUnknown,
                destinies=pact.destinies==null?null:pact.destinies.OrderBy(destiny=>destiny.node).ToArray(),
                unknown=pact.destinyUnknown==null?null:pact.destinyUnknown.OrderBy(node=>node).ToArray()
            }).ToArray(),
            unknownCost=reserve.CostIssue!=null,passives=build.skills.Select((skill,slot)=>new{skill,slot})
                .Skip(5).Select(row=>row.skill==null?null:new{
                    id=DamageScenario.SkillId(catalog,row.skill),row.skill.level,row.skill.links,
                    localCompensation=row.skill.mods.V("sealComp"),fraction=reserve.manaFractions[row.slot]
                }).ToArray()};
        var fields=(System.Collections.Generic.Dictionary<string,object>)Storage.Json.DeserializeObject(Storage.Json.Serialize(inputs));
        var gaps=PassiveCoverage.Ordered(build.passiveCoverage);
        if(gaps!=null)fields.Add("passiveCoverage",gaps);
        var special=build.compendiumSupports==null?new GuideSupport[0]:build.compendiumSupports
            .Where(support=>support.slot>=5).OrderBy(support=>support.slot).ThenBy(support=>support.position).ToArray();
        if(special.Length>0)fields.Add("compendiumSupports",special.Select(support=>new{support.slot,support.position,support.id}).ToArray());
        return DamageScenario.Hash(Storage.Json.Serialize(DamageScenario.Canonical(fields)));
    }

    internal static string Status(Build build,Reservation reserve){
        if(reserve.MeasuredMana!=null)
            return "Действующий замер: доступно "+reserve.MeasuredMana.Available+" маны. Оплата навыков не проверена.";
        return build.manaMeasurement==null?"Замера маны нет. Проверка по номинальному резерву.":
            "Замер маны устарел. Проверка по номинальному резерву.";
    }
}
}
