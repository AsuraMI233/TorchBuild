using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TorchBuild {
using Fields=Dictionary<string,object>;

sealed class PublicGuideRequest {
    public readonly string Slug,VariantId;
    internal PublicGuideRequest(string slug,string variantId){Slug=slug;VariantId=variantId;}
}

sealed class PublicGuideVariant {
    public readonly string Id,Name;
    internal readonly Fields Data;
    internal PublicGuideVariant(string id,string name,Fields data){Id=id;Name=name;Data=data;}
}

sealed class PublicGuideSnapshot {
    public readonly string Slug,Title;
    public readonly double? AuthorDps;
    public readonly PublicGuideVariant[] Variants;
    internal PublicGuideSnapshot(string slug,string title,double? dps,PublicGuideVariant[] variants){
        Slug=slug;Title=title;AuthorDps=dps;Variants=variants;
    }
    public Build CreateBuild(Catalog catalog,string variantId){
        var variant=Variants.FirstOrDefault(row=>row.Id==variantId);
        if(variant==null)throw new InvalidDataException("Показанный вариант гайда не найден.");
        return PublicGuideImport.Project(catalog,this,variant);
    }
}

sealed class PublicGuideCoverage {
    public string slug,variantId,mainMissing;
    public string[] missing;
    internal bool Valid(){
        return PublicGuideImport.ValidSlug(slug)&&PublicGuideImport.ValidVariant(variantId)&&
            (mainMissing==null||Rules.Text(mainMissing,300))&&missing!=null&&missing.Length>=1&&missing.Length<=100&&
            missing.All(reason=>Rules.Text(reason,300));
    }
}

static partial class PublicGuideImport {
    const string GuideHost="tlicompendium.com";
    const string Api="https://api.tlicompendium.com/api/buildguides/by-slug/";
    internal const int ResponseBytes=2000000;
    static readonly Regex SlugId=new Regex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z");
    static readonly Regex VariantId=new Regex(@"\A[A-Za-z0-9_-]+\z");
    static readonly Regex GuidePath=new Regex(@"\A/(?:[a-z]{2}/)?build-guides/([^/]+)/?\z");
    static readonly string[] EquipmentKeys={"helmet","chest","gloves","boots","mainHand","necklace","ring1","ring2","belt","offHand"};
    static readonly string[] EquipmentCategories={"helmet","chest_armor","gloves","boots",null,"trinket","trinket","trinket","trinket",null};
    static readonly string[] OtherEffects={"divinity","etherealPrisms","vorax","mercenaries","scentBottle"};

#pragma warning disable 0649 // Values come from the embedded, verified mapping.
    sealed class Key {
        public string name,nativeId;
    }
    sealed class PactKey {
        public string name;
        public int nativeId,category;
    }
    sealed class VerifiedIds {
        public Dictionary<string,Key> heroes;
        public Dictionary<string,SkillKey> skills;
        public Dictionary<string,PactKey> pacts;
    }
    sealed class SkillKey {
        public string name,nativeId,category;
    }
#pragma warning restore 0649
    static readonly Lazy<VerifiedIds> Ids=new Lazy<VerifiedIds>(() => {
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("public-guide-ids.json"))){
            return Storage.Json.Deserialize<VerifiedIds>(reader.ReadToEnd());
        }
    });
    static readonly Fields Empty=new Fields();

    internal static bool ValidSlug(string value){return value!=null&&value.Length<=128&&SlugId.IsMatch(value);}
    internal static bool ValidVariant(string value){return value!=null&&value.Length<=120&&VariantId.IsMatch(value);}
    internal static string GuideLink(string slug,string variantId){
        return "https://"+GuideHost+"/en/build-guides/"+slug+"?build="+variantId;
    }

    public static PublicGuideRequest ParseInput(string value){
        value=(value??"").Trim();
        if(ValidSlug(value))return new PublicGuideRequest(value,null);
        Uri uri;
        if(value.Length>2048||!Uri.TryCreate(value,UriKind.Absolute,out uri)||uri.Scheme!="https"||
            uri.Host!=GuideHost||!uri.IsDefaultPort||uri.UserInfo!=""||uri.Fragment!=""||value.Contains("\\"))
            throw new InvalidDataException("Введите HTTPS-ссылку на публичный гайд TLI Compendium или его slug.");
        var match=GuidePath.Match(uri.AbsolutePath);
        if(!match.Success||!ValidSlug(match.Groups[1].Value))
            throw new InvalidDataException("Ссылка должна вести на публичный гайд TLI Compendium.");
        string variant=null;
        foreach(string pair in uri.Query.TrimStart('?').Split('&')){
            var parts=pair.Split(new[]{'='},2);
            if(Uri.UnescapeDataString(parts[0])!="build")continue;
            if(variant!=null||parts.Length!=2||!ValidVariant(Uri.UnescapeDataString(parts[1])))
                throw new InvalidDataException("Проверьте параметр build в ссылке.");
            variant=Uri.UnescapeDataString(parts[1]);
        }
        return new PublicGuideRequest(match.Groups[1].Value,variant);
    }

    internal static async Task<PublicGuideSnapshot> LoadAsync(PublicGuideRequest request,CancellationToken cancel){
        if(request==null||!ValidSlug(request.Slug))throw Invalid("Неверный slug гайда.");
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var token=timeout.Token;
            try{
                var reply=await CompanionHttp.Get(Api+request.Slug,null,ResponseBytes,token).ConfigureAwait(false);
                if(reply.Status==404)throw new InvalidDataException("Публичный гайд не найден.");
                if(reply.Status!=200||!string.Equals(reply.MediaType,"application/json",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("TLI Compendium не вернул публичный JSON (HTTP "+reply.Status+").");
                return await Task.Run(()=>ReadPayload(reply.Body,request.Slug,token),token).ConfigureAwait(false);
            }catch(OperationCanceledException){
                cancel.ThrowIfCancellationRequested();
                throw Invalid("TLI Compendium не ответил за 25 секунд.");
            }catch(ObjectDisposedException){
                cancel.ThrowIfCancellationRequested();
                if(!token.IsCancellationRequested)throw;
                throw Invalid("TLI Compendium не ответил за 25 секунд.");
            }
        }
    }

    public static PublicGuideSnapshot Read(string json,string expectedSlug){
        return ReadPayload(json,expectedSlug,CancellationToken.None);
    }

    static PublicGuideSnapshot ReadPayload(string json,string expectedSlug,CancellationToken cancel){
        if(!ValidSlug(expectedSlug)||json==null||json.Length>ResponseBytes||Encoding.UTF8.GetByteCount(json)>ResponseBytes)
            throw Invalid("Неверный slug или размер ответа.");
        cancel.ThrowIfCancellationRequested();
        var envelope=Parse(json,ResponseBytes);
        int? schema=Int(envelope,"schemaVersion");
        if(Str(envelope,"slug")!=expectedSlug||Str(envelope,"patchVersion")!="SS14"||
            (schema!=1&&schema!=2)||Flag(envelope,"isDraft")!=false)
            throw Invalid("Проверьте slug, сезон SS14 и публичную версию формата (1 или 2).");
        string inflated=PublicGuideCompression.Decode(Str(envelope,"compressedBuildData"),cancel);
        var body=Parse(inflated,PublicGuideCompression.OutputLimit);
        if(Str(body,"patch")!="SS14")throw Invalid("В распакованном билде не подтверждён сезон SS14.");
        var rows=Rows(Child(body,"loadouts"),"loadouts");
        if(rows==null||rows.Length==0||rows.Length>80)throw Invalid("Варианты гайда отсутствуют или их слишком много.");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var visible=new List<PublicGuideVariant>();
        foreach(object row in rows){
            cancel.ThrowIfCancellationRequested();
            var variant=row as Fields;
            var hidden=Flag(variant,"hiddenInGuide");
            if(hidden==true)continue;
            var id=Str(variant,"id");
            string label=Str(variant,"name");
            if(!ValidVariant(id)||!ids.Add(id)||!SafeLabel(label,160)||!hidden.HasValue)
                throw Invalid("В открытом варианте не подтверждены ID, имя или видимость.");
            visible.Add(new PublicGuideVariant(id,label,variant));
        }
        if(visible.Count==0)throw Invalid("У гайда нет открытых вариантов.");
        double number;
        object raw=Get(envelope,"damage");
        // The publisher reports a guide-wide number. It is not a measurement for the selected loadout.
        double? dps=double.TryParse(raw as string??(raw is ValueType?Convert.ToString(raw,CultureInfo.InvariantCulture):null),
            NumberStyles.Float,CultureInfo.InvariantCulture,out number)&&number>=0&&number<double.PositiveInfinity?(double?)number:null;
        var title=Str(envelope,"title");
        return new PublicGuideSnapshot(expectedSlug,SafeLabel(title,150)?title:expectedSlug,dps,visible.ToArray());
    }

    internal static Build Project(Catalog catalog,PublicGuideSnapshot guide,PublicGuideVariant variant){
        var data=variant.Data;
        var hero=Child(data,"hero");
        var key=Find(Ids.Value.heroes,Str(hero,"heroGuid"));
        if(key==null||key.name!=Str(hero,"heroId"))throw Invalid("Герой или специализация варианта не подтверждены.");
        int? level=Int(Child(data,"config"),"characterLevel");
        if(!level.HasValue||level<1||level>100)throw Invalid("В варианте не подтверждён уровень персонажа от 1 до 100.");
        var heroSlots=from h in Enumerable.Range(0,catalog.heroes.Length)
                      from t in Enumerable.Range(0,catalog.heroes[h].Length-2)
                      where catalog.traits.paths[catalog.heroes[h][2+t]].source==key.nativeId
                      select new{Hero=h,Trait=t};
        var resolved=heroSlots.ToArray();
        if(resolved.Length!=1)throw Invalid("Специализация недоступна в каталоге TorchBuild.");
        string name=guide.Title+" · "+variant.Name;
        var build=new Build{name=name.Length<=120?name:name.Substring(0,120),notes="Публичный билд SS14 · "+GuideLink(guide.Slug,variant.Id)};
        build.ChangeHero(catalog,resolved[0].Hero,resolved[0].Trait,level.Value);
        var gaps=new List<string>();
        var coverage=new PublicGuideCoverage{slug=guide.Slug,variantId=variant.Id};
        ReadSkills(catalog,build,coverage,Child(data,"skills"),gaps);
        ReadGear(catalog,build,Child(data,"gear"),gaps);
        ReadPacts(catalog,build,Rows(data,"pactspirits"),gaps);
        build.damage=DamageSkills.PublicGuideProfile(catalog,build);
        if(DamageScenario.SkillId(catalog,build.skills[0])=="Whirlwind"&&build.gear[4]!=null&&
            build.gear[4].IsTwoHanded(catalog)&&build.gear[9]==null)
            build.skills[0].factor=Rules.Whirl[build.skills[0].level-1];
        string target=ReadTargetReference(Child(Child(data,"config"),"enemyDummy"));
        if(target!=null)build.notes+="\n"+target;
        var trees=Rows(Child(data,"skillTree"),"slots");
        if(trees==null)gaps.Add("Таланты: данных о деревьях нет.");
        else{
            int occupied=trees.OfType<Fields>().Count(tree=>!string.IsNullOrEmpty(Str(tree,"treeId")));
            if(occupied>0)gaps.Add("Таланты: заполнено деревьев "+occupied+". Узлы и ключевые таланты не сопоставлены.");
        }
        var memories=Child(Child(data,"heroMemories"),"equipped");
        if(memories==null)gaps.Add("Воспоминания: данных об установленных предметах нет.");
        else{
            int equipped=memories.Values.Count(HasData);
            if(equipped>0)gaps.Add("Воспоминания: установлено "+equipped+". Предметы и роллы не сопоставлены.");
        }
        if(HasData(Get(hero,"traits"))||HasData(Get(hero,"traitSupports")))
            gaps.Add("Черты: выбранные узлы и поддержки специализации не перенесены.");
        var fates=Rows(data,"kismets");
        if(fates!=null&&fates.Any(HasData))gaps.Add("Судьбы: назначений "+fates.Count(HasData)+". Их свойства не подтверждены.");
        if(OtherEffects.Any(field=>HasData(Get(data,field))))gaps.Add("Внешние эффекты: дополнительные системы гайда не перенесены.");
        gaps.Add("Боевые условия и параметры цели из гайда не подтверждены. Локальная оценка частичная.");
        coverage.missing=gaps.ToArray();
        build.publicGuideCoverage=coverage;
        if(!build.Check(catalog))throw Invalid("Вариант не прошёл проверку модели TorchBuild.");
        return build;
    }

    const string TargetReferencePrefix="Настройки цели калькулятора гайда · ";

    internal static string TargetReference(Build build){
        return build.publicGuideCoverage==null?null:build.notes.Split('\n').FirstOrDefault(line=>line.StartsWith(TargetReferencePrefix,StringComparison.Ordinal));
    }

    static string ReadTargetReference(Fields dummy){
        int? level=Int(dummy,"level");
        string rarity=Str(dummy,"rarity");
        double? physical=RollNumber(dummy,"armorMitPct");
        string[] fields={"fireRes","coldRes","lightningRes","erosionRes"};
        var resistance=fields.Select(field=>RollNumber(dummy,field)).ToArray();
        if(!level.HasValue||level<1||level>1000||!new[]{"normal","magic","rare","boss"}.Contains(rarity)||
            !physical.HasValue||physical<0||physical>100||
            resistance.Any(value=>!value.HasValue||value< -400||value>100))return null;
        return TargetReferencePrefix+rarity+" ур. "+level+" · снижение физического урона "+Choice.Str(physical.Value)+
            "% · сопротивления огню, холоду, молнии и эрозии "+string.Join(" / ",resistance.Select(value=>Choice.Str(value.Value)))+
            "% · справочно, без применения к расчёту и замеру.";
    }

    static void ReadSkills(Catalog catalog,Build build,PublicGuideCoverage coverage,Fields data,List<string> gaps){
        var passives=new List<PassiveCoverageIssue>();
        var special=new List<GuideSupport>();
        for(int group=0;group<2;group++){
            bool active=group==0;
            int count=active?5:4,start=active?0:5;
            var rows=Rows(data,active?"activeSkills":"passiveSkills");
            if(rows!=null&&rows.Length>count)gaps.Add((active?"Активные":"Пассивные")+" навыки: лишние позиции вне модели пропущены.");
            for(int i=0;i<count;i++){
                int slot=start+i;
                string label=(active?"Активный":"Пассивный")+" слот "+(i+1);
                if(rows==null||i>=rows.Length){
                    AddSkillGap(passives,gaps,slot,null,label+": нет данных о навыке.");
                    continue;
                }
                if(rows[i]==null)continue;
                var row=rows[i] as Fields;
                if(Flag(row,"enabled")==false)continue;
                var mapped=Find(Ids.Value.skills,Str(row,"skillGuid"));
                string name=mapped==null?"навык без подтверждённого имени":mapped.name;
                var def=mapped==null?null:catalog.mechanics.Find(mapped.nativeId);
                int? level=Int(row,"level");
                if(def==null||mapped.category!=(active?"active":"passive")||
                    !(active?catalog.active:catalog.passive).Any(info=>info.name==def.name)||level<1||level>20||
                    !level.HasValue||Flag(row,"enabled")!=true){
                    string reason=def==null?name+" вне поддержанного каталога.":name+" · уровень, активность или категория не подтверждены.";
                    if(slot==0)coverage.mainMissing="Основной источник · "+reason;
                    AddSkillGap(passives,gaps,slot,null,label+": "+reason);
                    continue;
                }
                var skill=new Skill{name=def.name,level=level.Value};
                build.skills[slot]=skill;
                if(HasData(Get(row,"modifiers")))gaps.Add(label+" · "+def.name+": модификаторы навыка не перенесены.");
                var supports=Rows(row,"supports");
                if(supports==null||supports.Length>5){
                    AddSkillGap(passives,gaps,slot,null,label+" · "+def.name+": неполная или расширенная схема поддержек.");
                }
                if(supports==null)continue;
                var used=new HashSet<string>();
                for(int pos=0;pos<Math.Min(5,supports.Length);pos++){
                    if(supports[pos]==null)continue;
                    var item=supports[pos] as Fields;
                    var imported=GuideSupports.Read(catalog,skill,slot,pos,item);
                    if(imported!=null){
                        special.Add(imported);
                        gaps.Add(label+", поддержка "+(pos+1)+": "+GuideSupports.Describe(imported)+" · условные эффекты покрыты частично.");
                        continue;
                    }
                    var support=Find(Ids.Value.skills,Str(item,"supportGuid"));
                    var rank=Int(item,"level");
                    if(support==null||support.category!="support"||support.nativeId==null||Str(item,"type")!="support"||
                        !rank.HasValue||rank<1||rank>20||!catalog.mechanics.CanSupport(skill,support.nativeId,pos,build,slot)||
                        !used.Add(support.nativeId)){
                        AddSkillGap(passives,gaps,slot,pos,label+", поддержка "+(pos+1)+": "+
                            (support==null?"ID не сопоставлен.":support.name+" · тип, уровень или совместимость не подтверждены."));
                        continue;
                    }
                    skill.links[pos]=new SupportLink{id=support.nativeId,level=rank.Value};
                    if(HasData(Get(item,"modifiers")))AddSkillGap(passives,gaps,slot,pos,label+", поддержка "+(pos+1)+": роллы не подтверждены.");
                }
            }
        }
        if(build.skills[0]==null&&coverage.mainMissing==null)
            coverage.mainMissing="В открытом варианте не подтверждён основной активный навык.";
        build.passiveCoverage=PassiveCoverage.Ordered(passives.ToArray());
        if(special.Count>0)build.compendiumSupports=special.ToArray();
    }

    static void AddSkillGap(List<PassiveCoverageIssue> passives,List<string> gaps,int slot,int? support,string reason){
        gaps.Add(reason);
        if(slot>=5)passives.Add(new PassiveCoverageIssue{slot=slot,support=support,reason=reason});
    }

    static void ReadGear(Catalog catalog,Build build,Fields data,List<string> gaps){
        var equipped=Child(data,"equipped");
        var inventory=Rows(data,"inventory");
        if(inventory!=null&&inventory.Length>350)throw Invalid("Инвентарь варианта превышает допустимый размер.");
        var rows=(inventory??new object[0]).OfType<Fields>().Where(item=>ValidVariant(Str(item,"id")))
            .ToLookup(item=>Str(item,"id"),StringComparer.Ordinal);
        var chosen=new HashSet<string>(StringComparer.Ordinal);
        for(int slot=0;slot<EquipmentKeys.Length;slot++){
            object entry;
            if(equipped==null||!equipped.TryGetValue(EquipmentKeys[slot],out entry)){
                GearGap(build,gaps,slot,"Нет данных о слоте.",true);
                continue;
            }
            if(entry==null)continue;
            string reference=entry as string;
            var matches=reference==null?new Fields[0]:rows[reference].ToArray();
            if(matches.Length!=1||!chosen.Add(reference)){
                GearGap(build,gaps,slot,"Установленный предмет не сопоставлен однозначно с инвентарём.",true);
                continue;
            }
            var item=matches[0];
            bool legendary=Str(item,"rarity")=="Legendary";
            var original=Child(item,legendary?"legendaryItem":"baseItem");
            string name=Str(original,"name"), nameKey=ItemKey(name);
            string category=Str(item,"gearCategory"), subtype=ItemKey(Str(item,"gearSubType"));
            var candidates=nameKey.Length==0||subtype.Length==0?new Item[0]:(legendary?catalog.unique:catalog.bases)
                .Where(candidate=>ItemKey(candidate.id)==nameKey).ToArray();
            var bases=candidates.Select(candidate=>legendary?catalog.items[candidate.@base]:candidate)
                .Where(basis=>basis.Fits(slot)&&ItemKey(basis.pool)==subtype&&
                    category==(EquipmentCategories[slot]??(basis.slot==9?"shield":basis.two?"two_handed":"one_handed")))
                .Distinct().ToArray();
            string origin=SafeLabel(name,145)?name:"Предмет без подтверждённого имени";
            if(bases.Length!=1||slot==9&&build.gear[4]!=null&&build.gear[4].IsTwoHanded(catalog)){
                GearGap(build,gaps,slot,origin+" · нет однозначной совместимой основы и свободного слота.",true);
                continue;
            }
            var basisItem=bases[0];
            var gear=Gear.From(basisItem);
            var variants=legendary?candidates.Where(candidate=>candidate.@base==basisItem.id).ToArray():new Item[0];
            var unique=variants.Length==1?variants[0]:null;
            if(unique!=null)gear.name=unique.name+" · основа";
            var itemLevel=Int(item,"itemLevel");
            bool levelKnown=itemLevel>=1&&itemLevel<=100;
            if(levelKnown)gear.ilvl=itemLevel.Value;
            int imported=0,skipped=0;
            if(build.level<basisItem.req||unique!=null&&build.level<unique.req||Get(item,"itemLevel")!=null&&!levelKnown){
                skipped=Math.Max(1,legendary?(Rows(item,"legendaryMods")??new object[0]).Length:
                    (Rows(item,"prefixes")??new object[0]).Length+(Rows(item,"suffixes")??new object[0]).Length);
            }else if(legendary){
                ReadUniqueRolls(unique,item,gear,out imported,out skipped);
            }else{
                ReadOrdinaryRolls(catalog,basisItem,item,gear,levelKnown?itemLevel:null,out skipped);
                imported=gear.picks.Count;
            }
            build.gear[slot]=gear;
            skipped+=new[]{"baseAffix","baseAffix2","corrosionImplicit","beltBlend","towerSequence","sweetDreamAffix","randomAffixSlots"}
                .Count(key=>HasData(Get(item,key)));
            if(skipped>0||!levelKnown&&!legendary){
                string known=imported==0?"перенесена основа":"подтверждённых свойств: "+imported;
                GearGap(build,gaps,slot,origin+" · "+known+
                    (skipped==0?"":"; пропущено строк и групп свойств: "+skipped)+
                    (levelKnown||legendary?".":"; уровень предмета не подтверждён."),false);
            }
        }
    }

    static void GearGap(Build build,List<string> gaps,int slot,string reason,bool missingBase){
        if(build.gearCoverage==null)build.gearCoverage=new GearCoverageIssue[10][];
        build.gearCoverage[slot]=new[]{new GearCoverageIssue{part=missingBase?"Основа":"Свойства",reason=reason,
            weaponInput=GearCoverage.IsHand(slot)}};
        gaps.Add(Rules.Slots[slot]+": "+reason);
    }

    static void ReadPacts(Catalog catalog,Build build,object[] rows,List<string> gaps){
        if(rows==null){gaps.Add("Питомцы: данные состава отсутствуют.");return;}
        if(rows.Length>Pactspirits.SlotCount)gaps.Add("Питомцы: лишние позиции вне модели пропущены.");
        var choices=new PactSelection[Pactspirits.SlotCount];
        var used=new HashSet<int>();
        for(int slot=0;slot<Math.Min(choices.Length,rows.Length);slot++){
            if(rows[slot]==null)continue;
            var row=rows[slot] as Fields;
            var key=Find(Ids.Value.pacts,Str(row,"guid"));
            var pet=key==null?null:catalog.pactspirits.Find(key.nativeId);
            string label="Питомцы · слот "+(slot+1)+": ";
            if(pet==null||key.category!=pet.category||pet.category!=Pactspirits.Category(slot)||!used.Add(pet.id)){
                gaps.Add(label+"ID, категория или уникальность не подтверждены.");
                continue;
            }
            var level=Int(row,"level");
            bool known=level>=1&&level<=6;
            choices[slot]=new PactSelection{id=pet.id,rank=known?level.Value:1,rankUnknown=!known,allocationUnknown=slot<3};
            if(!known||slot<3)gaps.Add(label+pet.name+" · "+
                (!known?"ранг не подтверждён"+(slot<3?", ":""):"")+(slot<3?"распределение очков не подтверждено":"")+".");
        }
        if(choices.Any(choice=>choice!=null))build.pacts=choices;
    }

    static Fields Parse(string json,int limit){
        try{
            var fields=new JavaScriptSerializer{MaxJsonLength=limit,RecursionLimit=48}.DeserializeObject(json) as Fields;
            if(fields!=null)return fields;
        }catch(ArgumentException){}catch(InvalidOperationException){}
        throw Invalid("Неверная или слишком глубокая структура JSON.");
    }
    static bool SafeLabel(string name,int max){return Rules.Text(name,max)&&!name.Any(char.IsControl);}
    static string ItemKey(string name){
        return name==null||name.Length>200?"":new string(name.ToLowerInvariant().Where(c=>c>='a'&&c<='z'||c>='0'&&c<='9').ToArray());
    }
    static T Find<T>(Dictionary<string,T> entries,string id) where T:class {
        T row;
        return id!=null&&entries.TryGetValue(id,out row)?row:null;
    }
    static bool HasData(object value){
        if(value==null)return false;
        var dictionary=value as Fields;
        if(dictionary!=null)return dictionary.Values.Any(HasData);
        var rows=value as object[];
        if(rows!=null)return rows.Any(HasData);
        return (value as string)!=""&&!object.Equals(value,false)&&!object.Equals(value,0);
    }
    static object Get(Fields row,string key){object value;return (row??Empty).TryGetValue(key,out value)?value:null;}
    internal static Fields Child(Fields row,string key){return Get(row,key) as Fields;}
    internal static object[] Rows(Fields row,string key){return Get(row,key) as object[];}
    internal static string Str(Fields row,string key){return Get(row,key) as string;}
    internal static int? Int(Fields row,string key){return Get(row,key) as int?;}
    static bool? Flag(Fields row,string key){return Get(row,key) as bool?;}
    static InvalidDataException Invalid(string message){return new InvalidDataException(message);}
}
}
