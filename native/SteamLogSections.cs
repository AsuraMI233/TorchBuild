using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace TorchBuild {
static partial class SteamLogImport {
    static readonly Shape Structure=MakeShape();
    static readonly Regex FixedNumbers=new Regex(@"-?\d+(?:\.\d+)?");
    static readonly int[] GearPositions={0,4,9,1,5,6,7,8,2,3};
    internal static int ModelGearSlot(int index){return GearPositions[index-1];}

#pragma warning disable 0649 // Filled from the embedded SS14 mapping.
    sealed class TalentMap {
        public int id;
        public Dictionary<string,int> nodes;
        public Dictionary<string,CoreMap> cores;
    }
    sealed class CoreMap { public int slot,gate;public string name; }
    sealed class MemoryMap {
        public int type;
        public Dictionary<string,string> rolls;
        public Dictionary<string,MemoryLevel> levels;
    }
    sealed class MemoryLevel { public int cap;public int[] traits; }
    sealed class UniqueRoll { public int line;public string text;public int parameter=-1;public double[] constants; }
#pragma warning restore 0649

    sealed class Shape {
        public bool Leaf;
        public readonly Dictionary<string,Shape> Children=new Dictionary<string,Shape>(StringComparer.Ordinal);
        public Shape Next(string key){
            Shape child;
            if(Children.TryGetValue(key,out child))return child;
            uint index;
            return key.Length<=8&&uint.TryParse(key,NumberStyles.None,CultureInfo.InvariantCulture,out index)&&
                Children.TryGetValue("*",out child)?child:null;
        }
    }

    sealed class Fields {
        public readonly Dictionary<string,Fields> Children=new Dictionary<string,Fields>(StringComparer.Ordinal);
        public bool Cut,Conflict;
        public string Value;
        public Fields Add(string key){
            Fields result;
            if(Children.TryGetValue(key,out result))return result;
            if(Children.Count>=256){Cut=true;return new Fields();}
            result=new Fields();Children.Add(key,result);
            return result;
        }
        public Fields At(params string[] path){
            Fields node=this;
            foreach(var key in path)if(!node.Children.TryGetValue(key,out node))return null;
            return node;
        }
        public string Get(string name){
            var field=At(name);
            return field==null||field.Conflict?null:field.Value;
        }
        public void Set(string value){
            double number;
            if(value.Length>45||value!="true"&&value!="false"&&value!=PactDestinies.Small&&value!=PactDestinies.Middle&&
                (!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out number)||!Rules.Real(number)))value="";
            SetOnce(ref Value,value,ref Conflict);
        }
        public bool Invalid(){return Conflict||Children.Values.Any(value=>value.Invalid());}
        public bool Clipped(){return Cut||Children.Values.Any(value=>value.Clipped());}
    }

    static Shape MakeShape(){
        const string gear="bag/wearItems/*/";
        const string memory="heroCharacterv3OverView/reminiscenceOverView/reminiscence/*/";
        const string tree="geniusInfos/info/*/";
        var scalar=new List<string>{
            gear+"Index",memory+"index","heroCharacterv3OverView/pointOverView/activeId/*",
            tree+"geniusCareerId",tree+"geniusList/*/geniusId",tree+"geniusList/*/point",
            tree+"geniusList/*/position/x",tree+"geniusList/*/position/y",
            tree+"bonusGeniusInfo/*/key",tree+"bonusGeniusInfo/*/value/geniusId",
            tree+"bonusGeniusInfo/*/value/isPrismSkill",
            "ContractInfosV2/ContractDatas/*/areaId","ContractInfosV2/ContractDatas/*/servantId",
            "ServantInfos/servantData/*/servantId","ServantInfos/servantData/*/starLevel",
            "ContractInfosV2/pointDatas/*/contractPointId","ContractInfosV2/pointDatas/*/isActive",
            "ContractInfosV2/pointDatas/*/selectContract","ContractInfosV2/pointDatas/*/pointType",
            "ContractInfosV2/pointDatas/*/tattoInfo/BaseId","ContractInfosV2/pointDatas/*/tattoInfo/ExtraContractPoints/*"
        };
        foreach(string branch in new[]{"tattoInfo/BaseAffix","Modifiers"}){
            scalar.Add("ContractInfosV2/pointDatas/*/"+branch+"/*/Id");
            scalar.Add("ContractInfosV2/pointDatas/*/"+branch+"/*/DynArgs/*");
        }
        foreach(string key in new[]{"BaseId","UniqueItmId","Level"})scalar.Add(gear+"Item/"+key);
        foreach(string key in new[]{"BaseId","Level","RareValue","ReminiscenceLevel"})scalar.Add(memory+"detail/"+key);
        foreach(string part in new[]{"BaseAttrAffix","FixedBaseAffix","BaseAffix","Prefix","Suffix","EnchantAffixs","ChipAffix"}){
            foreach(string prefix in new[]{gear+"Item/",memory+"detail/"}){
                scalar.Add(prefix+part+"/*/Id");
                scalar.Add(prefix+part+"/*/DynArgs/*");
            }
        }
        var root=new Shape();
        foreach(string path in scalar){
            var cursor=root;
            foreach(string key in path.Split('/')){
                Shape child;
                if(!cursor.Children.TryGetValue(key,out child)){child=new Shape();cursor.Children.Add(key,child);}
                cursor=child;
            }
            cursor.Leaf=true;
        }
        return root;
    }

    static int Integer(string text,int fallback=-1){
        int value;
        return int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value)?value:fallback;
    }
    static IEnumerable<KeyValuePair<string,Fields>> Rows(Fields list){
        return list==null?Enumerable.Empty<KeyValuePair<string,Fields>>():list.Children.OrderBy(row=>Integer(row.Key));
    }
    static double[] Parameters(Fields affix){
        var args=affix.At("DynArgs");
        if(args!=null&&(args.Cut||args.Invalid()))return null;
        var values=new List<double>();
        foreach(var field in Rows(args)){
            double value;
            if(!double.TryParse(field.Value.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out value)||!Rules.Real(value))return null;
            values.Add(value);
        }
        return values.ToArray();
    }

    static Choice CheckedRoll(string id,string description,double[] values){
        if(values==null)return null;
        int ranges=Choice.Range.Matches(description).Count;
        if(ranges==0){
            var fixedValues=FixedNumbers.Matches(description).Cast<Match>().Select(match=>Choice.Num(match.Value));
            return values.SequenceEqual(fixedValues)?new Choice{id=id}:null;
        }
        var choice=new Choice{id=id,values=values};
        return choice.Valid(description)?choice:null;
    }

    static void ReadSections(Catalog catalog,SteamLogSnapshot snapshot,Fields root,UniqueCatalogSnapshot uniques){
        var build=new Build{hero=snapshot.Hero,trait=snapshot.Trait,level=snapshot.Level,
            gear=snapshot.Gear,progress=snapshot.Progress,trees=snapshot.Trees};
        var gear=root.At("bag","wearItems");var hero=root.At("heroCharacterv3OverView");
        var talents=root.At("geniusInfos","info");var contracts=root.At("ContractInfosV2");
        RecordSection(snapshot,2,gear,()=>ReadGear(catalog,snapshot,gear,uniques));
        RecordSection(snapshot,3,hero,()=>ReadHero(catalog,snapshot,build,hero));
        RecordSection(snapshot,4,talents,()=>ReadTalents(catalog,snapshot,build,talents));
        RecordSection(snapshot,5,contracts,()=>ReadPacts(catalog.pactspirits,snapshot,contracts,root.At("ServantInfos","servantData")));
    }

    static void RecordSection(SteamLogSnapshot snapshot,int section,Fields fields,Action read){
        int before=snapshot.Warnings.Count;
        read();
        snapshot.Coverage[section]=fields==null?SteamCoverage.Missing:
            snapshot.Warnings.Count!=before||fields.Clipped()||fields.Invalid()?SteamCoverage.Partial:SteamCoverage.Supported;
    }

    static void ReadPacts(PactCatalog catalog,SteamLogSnapshot snapshot,Fields contracts,Fields servants){
        var slots=contracts==null?null:contracts.At("ContractDatas");
        if(slots==null){
            snapshot.Warnings.Add("Питомцы: в снимке нет ветки экипированных слотов.");
            return;
        }
        var entries=Rows(slots).Select(row=>new{Slot=Integer(row.Value.Get("areaId")),Id=Integer(row.Value.Get("servantId"))}).ToArray();
        if(entries.Any(row=>row.Slot<1||row.Slot>Pactspirits.SlotCount))
            snapshot.Warnings.Add("Питомцы: пропущены записи без однозначного номера слота 1–6.");
        if(slots.Clipped())snapshot.Warnings.Add("Питомцы: список слотов обрезан, перенесены только подтверждённые записи.");
        var accepted=entries.Where(row=>row.Slot>=1&&row.Slot<=Pactspirits.SlotCount).ToLookup(row=>row.Slot);
        var duplicates=new HashSet<int>(accepted.SelectMany(group=>group).Where(row=>row.Id>0).GroupBy(row=>row.Id)
            .Where(group=>group.Select(row=>row.Slot).Distinct().Count()>1).Select(group=>group.Key));
        var ranks=Rows(servants).ToLookup(row=>Integer(row.Value.Get("servantId")),row=>row.Value);
        var points=contracts.At("pointDatas");
        bool pointsComplete=points!=null&&!contracts.Cut&&!points.Clipped()&&
            Rows(points).All(row=>Integer(row.Value.Get("contractPointId"))>0);
        for(int pos=0;pos<Pactspirits.SlotCount;pos++){
            var group=accepted[pos+1].ToArray();
            int id=group.Length==1?group[0].Id:-1;
            var pet=catalog.Find(id);
            string issue=group.Length==0?"слот не подтверждён":group.Length>1?"несколько записей одного слота":
                id==0?"пусто по журналу":id<0?"ID питомца отсутствует или противоречив":
                duplicates.Contains(id)?"ID питомца повторяется в нескольких слотах":
                pet==null?"питомец отсутствует в каталоге":
                pet.category!=Pactspirits.Category(pos)?"категория питомца не соответствует слоту":null;
            if(issue!=null){
                snapshot.PactSlotIssues[pos]=issue;
                if(id!=0)snapshot.Warnings.Add("Питомцы, слот "+(pos+1)+": "+issue+".");
                continue;
            }
            var matching=ranks[id].ToArray();
            int star=matching.Length==1?Integer(matching[0].Get("starLevel")):-1;
            int? allocated=pet.category==Pactspirits.Loot?0:pointsComplete?PactAllocation(points,pet,pos+1):null;
            bool rankUnknown=star<0||star>5;
            var choice=new PactSelection{id=id,rank=rankUnknown?1:star+1,rankUnknown=rankUnknown,
                allocated=allocated??0,allocationUnknown=!allocated.HasValue};
            snapshot.Pacts[pos]=choice;
            if(pet.category==Pactspirits.Combat){
                ReadDestinies(catalog.Destinies,choice,PactPointRows(points,pos+1),pointsComplete);
                if(choice.allocationUnknown)snapshot.PactPointBounds[pos]=PactBounds(points,pet,pos+1);
                if(choice.destinyUnknown!=null)
                    snapshot.Warnings.Add("Питомцы, слот "+(pos+1)+": Судьбы части узлов не подтверждены. Их исходные эффекты пропущены.");
            }
            if(choice.rankUnknown||choice.allocationUnknown)
                snapshot.Warnings.Add("Питомцы, слот "+(pos+1)+" · "+pet.name+": "+
                    (choice.rankUnknown&&choice.allocationUnknown?"ранг и распределение очков не подтверждены":
                        choice.rankUnknown?"ранг не подтверждён":"распределение очков не подтверждено")+".");
        }
    }

    static int? PactAllocation(Fields points,PactDefinition pet,int slot){
        var order=pet.order.Take(Pactspirits.CombatPoints).ToArray();
        var states=new Dictionary<int,bool>();
        foreach(var entry in Rows(points)){
            var row=entry.Value;
            int id=Integer(row.Get("contractPointId"));
            if(id/100!=slot)continue;
            int node=id%100;
            if(node>10&&node<=16)continue; // Destiny nodes do not report invested combat points.
            string active=row.Get("isActive"), variant=row.Get("selectContract");
            if(!order.Contains(node)||states.ContainsKey(node)||row.Invalid()||
                (active!="true"&&active!="false")||
                (active=="true"?variant!="1"&&variant!="2":variant!=null&&variant!="0"&&variant!="1"&&variant!="2"))
                return null;
            states.Add(node,active=="true");
        }
        int invested=order.TakeWhile(node=>states.ContainsKey(node)&&states[node]).Count();
        if(invested!=states.Values.Count(active=>active))return null;
        // A complete active-only list gives a contiguous prefix. Zero needs explicit inactive nodes.
        return states.Count==order.Length||invested>0&&states.Count==invested?(int?)invested:null;
    }

    static ILookup<int,Fields> PactPointRows(Fields points,int slot){
        return Rows(points).Select(entry=>entry.Value).Where(row=>Integer(row.Get("contractPointId"))/100==slot)
            .ToLookup(row=>Integer(row.Get("contractPointId"))%100);
    }

    static string PactBounds(Fields points,PactDefinition pet,int slot){
        var rows=PactPointRows(points,slot);
        int lower=0,upper=Pactspirits.CombatPoints;
        for(int i=0;i<Pactspirits.CombatPoints;i++){
            var matches=rows[pet.order[i]].ToArray();
            if(matches.Length>1)return null;
            if(matches.Length==0)continue;
            string active=matches[0].Get("isActive");
            if(active=="true")lower=i+1;
            if(active=="false")upper=Math.Min(upper,i);
        }
        return lower>0&&lower<=upper?(lower==upper?lower.ToString():lower+"–"+upper):null;
    }

    static void ReadDestinies(DestinyCatalog catalog,PactSelection choice,ILookup<int,Fields> rows,bool pointsComplete){
        var unknown=Enumerable.Range(1,9).Concat(new[]{PactDestinies.Root}).ToList();
        var root=UniquePactPoint(rows,PactDestinies.Root);
        var tattoo=root==null?null:root.At("tattoInfo");
        bool explicitEmpty=root!=null&&tattoo==null&&root.At("Modifiers")==null&&
            (root.Get("isActive")=="false"||root.Get("selectContract")=="1");
        bool absentOnCompletePage=pointsComplete&&!choice.allocationUnknown&&
            !rows.Any(group=>group.Key>=PactDestinies.Root&&group.Key<=PactDestinies.Last);
        if(root!=null&&root.Get("isActive")!="false"&&tattoo!=null&&Integer(tattoo.Get("BaseId"))==DestinyCard.UndeterminedId){
            var extra=tattoo.At("ExtraContractPoints");
            var entries=Rows(extra).ToArray();
            var slots=entries.Select(entry=>entry.Value.Value).ToArray();
            if(extra!=null&&!extra.Clipped()&&!extra.Invalid()&&
                entries.Select(entry=>Integer(entry.Key)).SequenceEqual(Enumerable.Range(1,slots.Length))&&PactDestinies.ValidLayout(slots)){
                PactDestinies.Set(choice,PactDestinies.Root,new DestinyChoice{
                    node=PactDestinies.Root,id=DestinyCard.UndeterminedId,slots=slots});
                unknown.Remove(PactDestinies.Root);
                unknown.AddRange(Enumerable.Range(PactDestinies.FirstExtra,slots.Length));
            }
        }else if(explicitEmpty||absentOnCompletePage)unknown.Remove(PactDestinies.Root);
        foreach(int node in unknown.Where(node=>node!=PactDestinies.Root).ToArray()){
            var row=UniquePactPoint(rows,node);
            if(row==null)continue;
            string slot=PactDestinies.SlotKind(choice,node), reportedSlot=row.Get("pointType");
            if(reportedSlot!=null&&reportedSlot!=slot||
                node>=PactDestinies.FirstExtra&&(reportedSlot==null||row.Get("isActive")=="false"))continue;
            if(row.Get("selectContract")=="1"){
                if(node<=9&&row.At("tattoInfo")==null&&row.At("Modifiers")==null)unknown.Remove(node);
                continue;
            }
            var affixes=row.At("tattoInfo","BaseAffix");
            var baseRows=Rows(affixes).ToArray();
            if(baseRows.Length!=1)continue;
            var original=baseRows[0].Value;
            var card=catalog.Find(Integer(original.Get("Id")));
            if(card==null||!PactDestinies.Fits(choice,node,card))continue;
            var matches=Rows(row.At("Modifiers")).Where(entry=>Integer(entry.Value.Get("Id"))==card.id).ToArray();
            if(matches.Length>1)continue;
            var rolls=Parameters(original);
            if(matches.Length==1){
                var matching=Parameters(matches[0].Value);
                if(rolls==null||matching==null||original.At("DynArgs")!=null&&matches[0].Value.At("DynArgs")!=null&&
                    !rolls.SequenceEqual(matching))continue;
                if(original.At("DynArgs")==null)rolls=matching;
            }
            if(!card.ValidRolls(rolls))continue;
            PactDestinies.Set(choice,node,new DestinyChoice{node=node,id=card.id,rolls=rolls});
            unknown.Remove(node);
        }
        choice.destinyUnknown=unknown.Count==0?null:unknown.ToArray();
    }

    static Fields UniquePactPoint(ILookup<int,Fields> rows,int node){
        var matches=rows[node].ToArray();
        return matches.Length==1&&!matches[0].Clipped()&&!matches[0].Invalid()?matches[0]:null;
    }

    static void GearGap(SteamLogSnapshot snapshot,int slot,string part,string id,string reason,bool weaponInput=false){
        var existing=snapshot.GearCoverage[slot]??new GearCoverageIssue[0];
        if(existing.Length>=64)return;
        if(existing.Length==63){part="Аффиксы";id=null;reason="Оставшиеся строки не подтверждены.";weaponInput=true;}
        var issue=new GearCoverageIssue{part=part,affixId=id!=null&&id.Length>=1&&id.Length<=10&&
            id.All(c=>c>='0'&&c<='9')?id:null,reason=reason,weaponInput=weaponInput||GearCoverage.IsHand(slot)};
        snapshot.GearCoverage[slot]=existing.Concat(new[]{issue}).ToArray();
        snapshot.Warnings.Add(GearCoverage.Describe(slot,issue));
    }

    static void ReadGear(Catalog catalog,SteamLogSnapshot snapshot,Fields list,UniqueCatalogSnapshot uniques){
        if(list==null){
            for(int i=0;i<snapshot.Gear.Length;i++)GearGap(snapshot,i,"Предмет",null,"Ветка экипировки отсутствует.");
            return;
        }
        var groups=Rows(list).Select(row=>row.Value).ToLookup(row=>Integer(row.Get("Index")));
        if(list.Cut||list.Conflict||groups.Any(group=>group.Key<1||group.Key>10)){
            snapshot.Warnings.Add("Часть позиций экипировки не подтверждена.");
            for(int i=1;i<=10;i++)if(!groups.Contains(i))
                GearGap(snapshot,GearPositions[i-1],"Предмет",null,"Запись слота отсутствует в неполном списке.");
        }
        foreach(var group in groups){
            if(group.Key<1||group.Key>10)continue;
            int position=GearPositions[group.Key-1];
            string label="Экипировка, слот "+group.Key+" · ";
            if(group.Count()!=1){GearGap(snapshot,position,"Предмет",null,"Противоречивые записи.");continue;}
            var row=group.Single().At("Item");
            if(row==null){GearGap(snapshot,position,"Предмет",null,"Нет записи предмета.");continue;}
            string baseId=row.Get("BaseId"), uniqueId=row.Get("UniqueItmId"), baseRef, uniqueRef;
            int level=Integer(row.Get("Level"));
            Item source;
            if(baseId==null||!ids.Value.bases.TryGetValue(baseId,out baseRef)||!catalog.items.TryGetValue(baseRef,out source)){
                if(Integer(uniqueId)>0&&Integer(baseId)>0){ReadCachedUnique(catalog,snapshot,uniques,row,position,level,Integer(baseId),Integer(uniqueId));continue;}
                GearGap(snapshot,position,"База",null,"База не сопоставлена.");continue;
            }
            if(uniqueId==null||Integer(uniqueId)<0){
                GearGap(snapshot,position,"Предмет",null,"Тип предмета не подтверждён.");continue;
            }
            if(uniqueId!="0"){
                if(!ids.Value.uniques.TryGetValue(uniqueId,out uniqueRef)||!catalog.items.TryGetValue(uniqueRef,out source)||source.@base!=baseRef){
                    ReadCachedUnique(catalog,snapshot,uniques,row,position,level,Integer(baseId),Integer(uniqueId));continue;
                }
            }
            snapshot.GearLabels[position]=source.name;
            label+=source.name+": ";
            if(level<1||level>100||!source.Fits(position)){
                GearGap(snapshot,position,"Предмет",null,"Неподходящий слот или уровень.");continue;
            }
            var basis=catalog.items[baseRef];
            bool implicitMatches=CheckImplicit(ids.Value,baseId,basis,row);
            if(!implicitMatches)GearGap(snapshot,position,"База",null,"Базовые характеристики журнала расходятся с каталогом.");
            if(row.Clipped()||row.Conflict)GearGap(snapshot,position,"Предмет",null,"Часть строк предмета обрезана или противоречива.");
            var gear=new Gear{name=source.name,refId=source.id,art=source.art,ilvl=level};
            if(source.gold){
                bool uniqueMatches=ReadUnique(snapshot,row,source,uniqueId,gear,label,position);
                if(!implicitMatches||!uniqueMatches||row.Clipped()||row.Conflict){
                    gear=new Gear{name=Gear.SteamReferencePrefix+source.name,art=source.art,ilvl=level,
                        referenceTwoHanded=source.slot==4||basis.slot==4?(bool?)(source.two||basis.two):null};
                    snapshot.Warnings.Add(label+Gear.SteamReferenceNotice);
                }
            }else{
                if(!implicitMatches){snapshot.Warnings.Add(label+"предмет пропущен.");continue;}
                ReadAffixes(catalog,snapshot,row,source,gear,position);
            }
            if(!gear.IsValid(catalog,position)){GearGap(snapshot,position,"Предмет",null,"Предмет не прошёл проверку модели.");continue;}
            snapshot.Gear[position]=gear;
            if(!gear.IsSteamReference()&&source.variants!=null)snapshot.Warnings.Add(label+Gear.SteamUniqueNotice);
        }
        if(snapshot.Gear[4]!=null&&snapshot.Gear[4].IsTwoHanded(catalog)&&snapshot.Gear[9]!=null){
            snapshot.Gear[9]=null;
            GearGap(snapshot,9,"Предмет",null,"Предмет пропущен: конфликт с двуручным оружием.");
        }
    }

    static void ReadCachedUnique(Catalog catalog,SteamLogSnapshot snapshot,UniqueCatalogSnapshot cache,Fields row,
        int slot,int level,int baseId,int uniqueId){
        snapshot.GearLabels[slot]="Уникальный предмет #"+uniqueId;
        if(level<1||level>100||baseId<=0||uniqueId<=0){
            GearGap(snapshot,slot,"Предмет",null,"Не подтверждён уровень или числовой ID уникального предмета.");
            return;
        }
        var found=cache==null?null:cache.Find(uniqueId);
        var basis=found==null?null:cache.Basis(found.baseId);
        if(found==null)snapshot.MissingUniqueIds=true;
        var gear=UniqueReferenceGear(catalog,cache,found,basis,uniqueId,baseId,slot,level);
        var reference=gear.cachedUnique;
        var uniqueSections=new[]{"BaseAffix","Prefix","Suffix","EnchantAffixs","ChipAffix"};
        var baseSections=new[]{"BaseAttrAffix","FixedBaseAffix"};
        reference.observed=ObservedRolls(row,uniqueSections);
        reference.observedBase=ObservedRolls(row,baseSections);
        reference.completeEvidence=!row.Clipped()&&!row.Invalid()&&
            uniqueSections.Sum(section=>Rows(row.At(section)).Count())==reference.observed.Length&&
            baseSections.Sum(section=>Rows(row.At(section)).Count())==reference.observedBase.Length;
        BindCachedBase(catalog,reference,found,basis);
        if(found!=null&&!reference.Resolved)
            GearGap(snapshot,slot,"Каталог",null,"ID, база, слот или уровень расходятся с проверенным кэшем.");
        if(reference.Resolved&&reference.observed.Any(roll=>!found.HasTier(roll.id)))
            GearGap(snapshot,slot,"Аффиксы",null,"ID строки отсутствует у предмета в проверенной ревизии.");
        GearGap(snapshot,slot,"Уникальный предмет",null,"ID "+uniqueId+" · "+(reference.baseRolls==null?
            "Бонусы не подтверждены. Предмет указан справочно.":"Подтверждена только база. Уникальные свойства указаны справочно."));
        snapshot.Gear[slot]=gear;
    }

    static void BindCachedBase(Catalog catalog,UniqueItemReference reference,UniqueCatalogItem found,UniqueCatalogBase basis){
        if(!reference.Resolved||!reference.completeEvidence||reference.observedBase.Length==0||
            reference.observed.Any(roll=>!found.HasTier(roll.id)))return;
        var expected=basis.implicitRefs.Concat(basis.baseAttributes).OrderBy(id=>id);
        if(!reference.observedBase.Select(roll=>roll.id).OrderBy(id=>id).SequenceEqual(expected))return;
        reference.baseRolls=reference.observedBase;
        if(VerifiedCachedBasis(catalog,reference)==null)reference.baseRolls=null;
    }

    internal static Gear ResolveReferenceAgain(Catalog catalog,UniqueCatalogSnapshot cache,UniqueCatalogItem found,
        UniqueCatalogBase basis,Gear previous){
        var old=previous.cachedUnique;
        var gear=UniqueReferenceGear(catalog,cache,found,basis,old.id,old.baseId,old.slot,previous.ilvl);
        var reference=gear.cachedUnique;
        reference.observed=old.observed;
        reference.observedBase=old.observedBase;
        reference.completeEvidence=old.completeEvidence;
        BindCachedBase(catalog,reference,found,basis);
        return gear;
    }

    static UniqueObservedRoll[] ObservedRolls(Fields item,string[] sections){
        var rolls=new List<UniqueObservedRoll>();
        foreach(string section in sections)
            foreach(var entry in Rows(item.At(section))){
                int id=Integer(entry.Value.Get("Id"));
                var values=Parameters(entry.Value);
                if(id>0&&values!=null&&values.Length<=16&&rolls.Count<64)rolls.Add(new UniqueObservedRoll{id=id,values=values});
            }
        return rolls.ToArray();
    }

    internal static Gear UniqueReferenceGear(Catalog catalog,UniqueCatalogSnapshot cache,UniqueCatalogItem found,
        UniqueCatalogBase basis,int id,int baseId,int slot,int level){
        bool matches=found!=null&&basis!=null&&found.id==id&&found.baseId==baseId&&basis.id==baseId&&
            basis.slots.Contains(Array.IndexOf(GearPositions,slot)+1)&&level>=basis.requiredLevel;
        var reference=new UniqueItemReference{id=id,baseId=baseId,slot=slot,patch=UniqueCatalog.Patch,
            observed=new UniqueObservedRoll[0],observedBase=new UniqueObservedRoll[0]};
        Item local=null;
        if(matches){
            reference.revision=cache.uniques.revision;reference.version=cache.uniques.version;reference.basesVersion=cache.bases.version;
            local=CachedLocalBase(catalog,baseId,slot);
            if(local!=null&&local.req!=basis.requiredLevel)local=null;
        }
        return new Gear{name="Уникальный предмет #"+id+(local==null?"":" · "+local.name),cachedUnique=reference,
            ilvl=level,art=local==null?0:local.art,referenceTwoHanded=local!=null&&local.slot==4?(bool?)local.two:null};
    }

    static Item CachedLocalBase(Catalog catalog,int baseId,int slot){
        string key;
        Item item;
        return ids.Value.bases.TryGetValue(baseId.ToString(CultureInfo.InvariantCulture),out key)&&
            catalog.items.TryGetValue(key,out item)&&!item.gold&&item.Fits(slot)?item:null;
    }

    internal static Item VerifiedCachedBasis(Catalog catalog,UniqueItemReference reference){
        if(!reference.Resolved||reference.baseRolls==null)return null;
        var basis=CachedLocalBase(catalog,reference.baseId,reference.slot);
        string[] idsForBase;
        if(basis==null||!ids.Value.implicits.TryGetValue(reference.baseId.ToString(CultureInfo.InvariantCulture),out idsForBase)||
            idsForBase.Length!=basis.lines.Length||idsForBase.Length!=reference.baseRolls.Length)return null;
        for(int i=0;i<idsForBase.Length;i++){
            var rows=reference.baseRolls.Where(roll=>roll.id.ToString(CultureInfo.InvariantCulture)==idsForBase[i]).Take(2).ToArray();
            if(rows.Length!=1||CheckedRoll("",basis.lines[i],rows[0].values)==null)return null;
        }
        return basis;
    }

    static bool CheckImplicit(IdTable table,string baseId,Item basis,Fields item){
        var actual=new Dictionary<string,Fields>();
        foreach(string section in new[]{"BaseAttrAffix","FixedBaseAffix"})
            foreach(var line in Rows(item.At(section))){
                string key=line.Value.Get("Id");
                if(string.IsNullOrEmpty(key)||actual.ContainsKey(key))return false;
                actual.Add(key,line.Value);
            }
        if(actual.Count==0)return true; // Older logs can omit the static characteristics supplied by the catalog.
        string[] expected;
        return table.implicits.TryGetValue(baseId,out expected)&&expected.Length==basis.lines.Length&&
            actual.Count==expected.Length&&expected.Select((key,index)=>actual.ContainsKey(key)&&
                CheckedRoll("",basis.lines[index],Parameters(actual[key]))!=null).All(ok=>ok);
    }

    static void ReadAffixes(Catalog catalog,SteamLogSnapshot snapshot,Fields item,Item source,Gear gear,int slot){
        Affix[] pool;
        if(!catalog.pools.TryGetValue(source.pool??"",out pool))pool=new Affix[0];
        var used=new HashSet<string>();
        foreach(string side in new[]{"Prefix","Suffix"}){
            int count=0;
            foreach(var line in Rows(item.At(side))){
                string id=line.Value.Get("Id");
                var match=pool.FirstOrDefault(affix=>affix.id==id&&affix.pre==(side=="Prefix"));
                var choice=match==null?null:CheckedRoll(id,match.desc,Parameters(line.Value));
                if(match==null||choice==null||match.ilvl>gear.ilvl||count>=3||!used.Add(match.family)){
                    GearGap(snapshot,slot,"Аффикс",id,"Аффикс пропущен: соответствие, ролл или уровень не подтверждены.",
                        match!=null&&DamageCalculator.HasAddedAttackDamage(match.desc));
                    continue;
                }
                gear.picks.Add(choice);
                count++;
            }
        }
        foreach(string key in new[]{"BaseAffix","EnchantAffixs","ChipAffix"})
            foreach(var entry in Rows(item.At(key)))
                GearGap(snapshot,slot,key,entry.Value.Get("Id"),"Дополнительная строка не перенесена.");
    }

    internal static void AddUniqueChoices(Catalog catalog){
        var table=ids.Value;
        foreach(var layout in table.uniqueLayouts){
            var item=catalog.items[table.uniques[layout.Key]];
            var variants=layout.Value.Where(entry=>entry.Value.text!=null).ToArray();
            item.variants=variants.ToDictionary(entry=>entry.Key,entry=>entry.Value.text);
            item.choices=variants.GroupBy(entry=>entry.Value.line).ToDictionary(
                group=>item.lines[group.Key],group=>group.Select(entry=>entry.Key).ToArray());
        }
    }

    static bool ReadUnique(SteamLogSnapshot snapshot,Fields item,Item source,string id,Gear gear,string label,int slot){
        Dictionary<string,UniqueRoll> map;
        if(!ids.Value.uniqueLayouts.TryGetValue(id,out map)){
            GearGap(snapshot,slot,"Аффиксы",null,"Уникальные строки пока не сопоставлены. Предмет указан справочно.");
            return false;
        }
        var rolls=new Choice[source.lines.Length];
        bool mismatch=false;
        foreach(string section in new[]{"BaseAffix","Prefix","Suffix","EnchantAffixs","ChipAffix"}){
            foreach(var entry in Rows(item.At(section))){
                var affix=entry.Value;
                string key=affix.Get("Id");
                UniqueRoll rule;
                if(key==null||!map.TryGetValue(key,out rule)||rule.line<0||rule.line>=rolls.Length){
                    mismatch=true;GearGap(snapshot,slot,"Аффикс",key,"Неподдержанная уникальная строка.");continue;
                }
                var values=Parameters(affix);
                if(rule.parameter>=0){
                    if(values==null||values.Length!=rule.constants.Length+1||
                        !values.Where((value,index)=>index!=rule.parameter).SequenceEqual(rule.constants))values=null;
                    else values=new[]{values[rule.parameter]};
                }
                string text=rule.text??source.lines[rule.line];
                var choice=CheckedRoll(rule.text==null?"":key,text,values);
                if(rolls[rule.line]!=null||choice==null){
                    mismatch=true;GearGap(snapshot,slot,"Аффикс",key,"Строка "+(rule.line+1)+" не помещается в диапазон модели.",
                        DamageCalculator.HasAddedAttackDamage(text));
                    continue;
                }
                rolls[rule.line]=choice;
            }
        }
        if(mismatch||rolls.Any(roll=>roll==null)){
            if(rolls.Any(roll=>roll==null))GearGap(snapshot,slot,"Аффиксы",null,"Не все обязательные строки подтверждены.");
            snapshot.Warnings.Add(label+"перенос без неподтверждённых роллов невозможен. Предмет указан справочно и исключён из расчётов.");
            var confirmed=rolls.Select((roll,index)=>roll==null?null:
                roll.Apply(string.IsNullOrEmpty(roll.id)?source.lines[index]:source.ChoiceText(roll.id))).Where(line=>line!=null).ToArray();
            if(confirmed.Length>0)snapshot.Warnings.Add(label+"Подтверждённые строки справочно · "+string.Join(" · ",confirmed)+".");
            return false;
        }
        gear.rolls=rolls;
        return true;
    }

    static void ReadHero(Catalog catalog,SteamLogSnapshot snapshot,Build build,Fields root){
        if(root==null){snapshot.Warnings.Add("Черты и воспоминания: ветка отсутствует.");return;}
        var path=build.PathFor(catalog);
        var traitList=root.At("pointOverView","activeId");
        foreach(var value in Rows(traitList).Select(row=>row.Value).OrderBy(row=>{
            var node=path.Find(row.Value);return node==null?int.MaxValue:node.req;
        })){
            var node=!value.Conflict&&value.Value!=null?path.Find(value.Value):null;
            if(node!=null&&node.req==1)continue;
            if(node!=null&&node.req<=build.level&&!build.progress.selected.Contains(node.id)){
                build.progress.selected.Add(node.id);
                if(build.progress.Valid(build,catalog))continue;
                build.progress.selected.Remove(node.id);
            }
            snapshot.Warnings.Add("Черта пропущена: специализация, порог или родитель не подтверждены.");
        }
        if(traitList==null)snapshot.Warnings.Add("Черты: список выбранных узлов отсутствует.");
        var memoryList=root.At("reminiscenceOverView","reminiscence");
        if(memoryList==null)snapshot.Warnings.Add("Воспоминания: список отсутствует.");
        foreach(var group in Rows(memoryList).Select(row=>row.Value).GroupBy(row=>Integer(row.Get("index")))){
            int slot=group.Key;
            if(slot<1||slot>3||group.Count()!=1){snapshot.Warnings.Add("Воспоминание пропущено: позиция не подтверждена.");continue;}
            var detail=group.Single().At("detail");
            if(detail==null)continue; // Unlocked, empty slot.
            string basis=detail.Get("BaseId"),rarity=detail.Get("RareValue");
            int ilvl=Integer(detail.Get("Level")), enhancement=Integer(detail.Get("ReminiscenceLevel"));
            MemoryMap map;
            MemoryLevel stage;
            string label="Воспоминание "+slot+" · ";
            if(basis==null||!ids.Value.memories.TryGetValue(basis,out map)||map.type!=slot||
                rarity==null||!map.levels.TryGetValue(rarity,out stage)||ilvl<1||ilvl>100||
                enhancement<1||enhancement>stage.cap||build.level<HeroPlan.Levels[slot]){
                snapshot.Warnings.Add(label+"база, редкость или уровень не подтверждены.");continue;
            }
            var memory=new HeroMemory{type=slot,ilvl=ilvl,grade=Integer(rarity)-1,
                rank=1+stage.traits.Count(level=>level<=enhancement)};
            ReadMemoryRolls(catalog,snapshot,memory,map,detail,"BaseAttrAffix",0,1,label);
            ReadMemoryRolls(catalog,snapshot,memory,map,detail,"BaseAffix",1,2,label);
            ReadMemoryRolls(catalog,snapshot,memory,map,detail,"Suffix",3,2,label);
            foreach(string key in new[]{"Prefix","FixedBaseAffix","EnchantAffixs","ChipAffix"})
                if(Rows(detail.At(key)).Any())snapshot.Warnings.Add(label+"строки "+key+" не перенесены.");
            int max=HeroPlan.MaxRank(path,slot);
            if(memory.Valid(catalog.traits,max)){
                build.progress.memories[slot]=memory;
                if(build.progress.Valid(build,catalog))continue;
                build.progress.memories[slot]=null;
            }
            snapshot.Warnings.Add(label+"базовый ролл или итоговый ранг не помещается в модель.");
        }
    }

    static void ReadMemoryRolls(Catalog catalog,SteamLogSnapshot snapshot,HeroMemory memory,MemoryMap map,
        Fields detail,string section,int first,int count,string label){
        var rows=Rows(detail.At(section)).Select(row=>row.Value).ToArray();
        if(rows.Length>count){
            snapshot.Warnings.Add(label+"в "+section+" больше строк, чем поддерживает модель. Группа пропущена.");
            return;
        }
        for(int index=0;index<rows.Length;index++){
            var row=rows[index];
            string id=row.Get("Id"), resolved;
            MemoryMod mod;
            var choice=id!=null&&map.rolls.TryGetValue(id,out resolved)&&catalog.traits.byId.TryGetValue(resolved,out mod)&&
                memory.Fits(first+index,mod,catalog.traits)?CheckedRoll(resolved,mod.desc,Parameters(row)):null;
            if(choice!=null&&choice.values.All(value=>value==Math.Truncate(value)))memory.rolls[first+index]=choice;
            else snapshot.Warnings.Add(label+"ролл "+(id??"без ID")+" не подтверждён и пропущен.");
        }
    }

    static void ReadTalents(Catalog catalog,SteamLogSnapshot snapshot,Build build,Fields list){
        if(list==null){snapshot.Warnings.Add("Таланты: ветка отсутствует.");return;}
        foreach(var entry in Rows(list)){
            int slot=Integer(entry.Key)-1;
            string career=entry.Value.Get("geniusCareerId");
            if(career=="0")continue;
            TalentMap map;
            string label="Таланты, панель "+(slot+1)+" · ";
            if(slot<0||slot>=4||career==null||!ids.Value.talents.TryGetValue(career,out map)){
                snapshot.Warnings.Add(label+"позиция или дерево не подтверждены.");continue;
            }
            var diagram=catalog.trees[map.id];
            var tree=new Tree{id=map.id,ranks=new int[diagram.nodes.Length]};
            var nodes=entry.Value.At("geniusList");
            var seen=new HashSet<int>();
            bool valid=nodes!=null&&!entry.Value.Invalid();
            foreach(var row in Rows(nodes).Select(item=>item.Value)){
                var point=row.At("point");
                int rank=point==null?0:Integer(point.Value);
                string id=row.Get("geniusId");
                int index;
                if(rank==0){
                    if(id!=null&&map.nodes.TryGetValue(id,out index)&&!seen.Add(index)){valid=false;break;}
                    continue;
                }
                var coords=row.At("position");
                if(rank<0||id==null||coords==null||!map.nodes.TryGetValue(id,out index)||!seen.Add(index)||
                    Integer(coords.Get("y"))-1!=diagram.nodes[index].x||Integer(coords.Get("x"))-1!=diagram.nodes[index].y){
                    valid=false;break;
                }
                tree.ranks[index]=rank;
            }
            foreach(var row in Rows(entry.Value.At("bonusGeniusInfo")).Select(item=>item.Value)){
                var value=row.At("value");
                string id=value==null?null:value.Get("geniusId");
                if(value!=null&&value.Get("isPrismSkill")=="true"){
                    snapshot.Warnings.Add(label+"бонус призмы пропущен.");continue;
                }
                CoreMap core;
                if(id==null||!map.cores.TryGetValue(id,out core)||core.slot>=TalentPlan.MajorCount(tree.id)||
                    core.gate!=TalentPlan.MajorThreshold(tree.id,core.slot)||
                    !TalentPlan.MajorOptions(catalog,tree.id,core.slot).Contains(core.name)){
                    snapshot.Warnings.Add(label+"позиция ключевого таланта не подтверждена.");continue;
                }
                if(tree.Points()<core.gate){
                    snapshot.Warnings.Add(label+"«"+core.name+"» пропущен: нужно "+core.gate+" очков, распределено "+tree.Points()+".");
                    continue;
                }
                if(tree.major[core.slot]!=""){valid=false;break;}
                tree.major[core.slot]=core.name;
            }
            if(valid&&tree.Valid(catalog)){
                build.trees[slot]=tree;
                string problem=TalentPlan.Issue(build,catalog);
                if(problem==null){
                    if(nodes.Cut)snapshot.Warnings.Add(label+"ветка обрезана, перенесены подтверждённые распределённые узлы.");
                    continue;
                }
                build.trees[slot]=new Tree();
                snapshot.Warnings.Add(label+diagram.name+" пропущено. "+problem);continue;
            }
            snapshot.Warnings.Add(label+diagram.name+" пропущено: конфликт состава, узлов, порогов или бюджета.");
        }
    }
}
}
