using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace TorchBuild {
sealed class SteamLogSnapshot {
    internal const string NotesMarker="Импорт из локального журнала Steam.";
    public DateTime? Stamp;
    public int Hero=-1,Trait,Level;
    public readonly Skill[] Skills=new Skill[9];
    public readonly List<PassiveCoverageIssue> PassiveGaps=new List<PassiveCoverageIssue>();
    public readonly SteamCoverage[] Coverage=new SteamCoverage[SteamReimport.Sections.Length];
    public readonly Gear[] Gear=new Gear[10];
    public readonly string[] GearLabels=new string[10];
    public readonly GearCoverageIssue[][] GearCoverage=new GearCoverageIssue[10][];
    public readonly PactSelection[] Pacts=new PactSelection[Pactspirits.SlotCount];
    public readonly string[] PactSlotIssues=new string[Pactspirits.SlotCount];
    public readonly string[] PactPointBounds=new string[Pactspirits.SlotCount];
    public readonly Tree[] Trees={new Tree(),new Tree(),new Tree(),new Tree()};
    public readonly HeroPlan Progress=new HeroPlan();
    public readonly List<string> Warnings=new List<string>();
    public bool MissingUniqueIds;
    public bool CanImport {get{return Hero>=0&&Level>=1&&Level<=100;}}

    public string HeroLabel(Catalog catalog){
        return Hero<0?"Специализация не определена":catalog.heroes[Hero][0]+" · "+catalog.heroes[Hero][Trait+2];
    }

    internal static bool HasNotesMarker(string notes){
        return notes!=null&&(notes==NotesMarker||notes.StartsWith(NotesMarker+"\n",StringComparison.Ordinal)||
            notes.StartsWith(NotesMarker+"\r\n",StringComparison.Ordinal));
    }

    public Build CreateBuild(Catalog catalog){
        if(!CanImport)throw new InvalidDataException();
        var result=new Build{hero=Hero,trait=Trait,level=Level,name="Импорт Steam · "+HeroLabel(catalog),
            skills=Storage.Clone(Skills),gear=Storage.Clone(Gear),trees=Storage.Clone(Trees),progress=Storage.Clone(Progress),
            passiveCoverage=PassiveCoverage.Ordered(PassiveGaps.ToArray()),
            gearCoverage=GearCoverage.Any(slot=>slot!=null)?Storage.Clone(GearCoverage):null,
            pacts=Pacts.Any(choice=>choice!=null)?Storage.Clone(Pacts):null,
            notes=NotesMarker+(Warnings.Count==0?"":"\n"+string.Join("\n",Warnings.Distinct()))};
        if(!result.Check(catalog))throw new InvalidDataException();
        result.steamBaseline=Coverage.Select((status,section)=>status==SteamCoverage.Supported?SteamReimport.Hash(result,section):null).ToArray();
        if(DamageSkills.Id(catalog,result.skills[0])==DamageSkills.FrostSpike){
            result.damage=DamageSkills.ImportedSpikeProfile(catalog,result);
            if(result.damage==null)result.notes+="\nАвтопрофиль Морозного шипа пропущен: множитель крита из снимка вне допустимого диапазона.";
            if(!result.Check(catalog))throw new InvalidDataException();
        }
        return result;
    }
}

sealed class SteamLogScan {
    public readonly Queue<SteamLogSnapshot> Snapshots=new Queue<SteamLogSnapshot>();
    public int Headers,Incomplete,Oversized,Hidden;
    public bool TailOnly;
}

static partial class SteamLogImport {
    internal const string Header="----Socket RecvMessage STT----GetPlayerData----";
    internal const int TailLimit=64*1024*1024, SnapshotLimit=8*1024*1024;
    const int VisibleLimit=200;
    static readonly Regex ItemId=new Regex(@"\A[0-9]{1,10}(?:_[A-Za-z0-9-]{1,90})?\z");
    static readonly Lazy<IdTable> ids=new Lazy<IdTable>(LoadIds);

#pragma warning disable 0649 // Filled from the embedded SS14 mapping.
    sealed class IdTable {
        public Dictionary<string,string> heroes,skills,passives,supports,bases,uniques;
        public Dictionary<string,TalentMap> talents;
        public Dictionary<string,MemoryMap> memories;
        public Dictionary<string,string[]> implicits;
        public Dictionary<string,Dictionary<string,UniqueRoll>> uniqueLayouts;
    }
#pragma warning restore 0649

    static IdTable LoadIds(){
        using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("steam-ids.json"))
        using(var reader=new StreamReader(file))return Storage.Json.Deserialize<IdTable>(reader.ReadToEnd());
    }

    public static SteamLogScan Scan(Catalog catalog,string path,bool live){return ScanWithCache(catalog,path,live,null);}

    internal static SteamLogScan ScanWithCache(Catalog catalog,string path,bool live,UniqueCatalogSnapshot uniques){
        path=SteamLogLocator.LocalPath(path);
        if(path==null||!string.Equals(Path.GetExtension(path),".log",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,65536,FileOptions.SequentialScan)){
            long end=file.Length;
            long start=Math.Max(0,end-TailLimit);
            var scan=new SteamLogScan{TailOnly=start>0};
            if(start>0&&(start&1)!=0)start++;
            file.Position=start;
            var probe=new byte[(int)Math.Min(end-start,4096)];
            int sampled=file.Read(probe,0,probe.Length);
            Encoding encoding=DetectEncoding(probe,sampled,start==0);
            byte[] bom=encoding.GetPreamble();
            int skip=start==0&&bom.Length>0&&sampled>=bom.Length&&probe.Take(bom.Length).SequenceEqual(bom)?bom.Length:0;
            file.Position=start+skip;
            Projection current=null;
            int bytes=0,waiting=0;
            bool treeStarted=false,skipFirst=start>0;
            foreach(var line in Lines(file,end-file.Position,encoding)){
                if(skipFirst){skipFirst=false;continue;}
                string text=line.Text;
                bool tree=IsTree(text);
                bool header=!tree&&text!=null&&text.IndexOf(Header,StringComparison.Ordinal)>=0;
                if(header){
                    if(current!=null)Finish(scan,catalog,current,treeStarted,live,uniques);
                    scan.Headers++;
                    if(!line.Complete){scan.Incomplete++;current=null;continue;}
                    current=new Projection{Stamp=ReadStamp(text)};
                    waiting=0;bytes=line.Bytes;treeStarted=false;
                    continue;
                }
                if(current==null)continue;
                if(treeStarted&&!tree&&line.Complete&&!line.Long){
                    Finish(scan,catalog,current,true,live,uniques);
                    current=null;
                    continue;
                }
                bytes+=line.Bytes;
                if(bytes>SnapshotLimit||line.Long){
                    scan.Oversized++;
                    current=null;
                }else if(!line.Complete&&!(line.EndOfFile&&!live&&tree&&text.EndsWith("]",StringComparison.Ordinal)&&
                    text.IndexOf(" [",StringComparison.Ordinal)>=0)){
                    scan.Incomplete++;
                    current=null;
                }else if(tree){
                    treeStarted=true;
                    current.Read(text);
                }else if(++waiting>=4){
                    Finish(scan,catalog,current,treeStarted,live,uniques);
                    current=null;
                }
            }
            if(current!=null)Finish(scan,catalog,current,!live&&file.Position>=end&&treeStarted,live,uniques);
            return scan;
        }
    }

    static void Finish(SteamLogScan scan,Catalog catalog,Projection source,bool complete,bool live,UniqueCatalogSnapshot uniques){
        if(!complete||live&&source.Truncated){scan.Incomplete++;return;}
        if(scan.Snapshots.Count==VisibleLimit){scan.Snapshots.Dequeue();scan.Hidden++;}
        scan.Snapshots.Enqueue(source.Snapshot(catalog,uniques));
    }

    static DateTime? ReadStamp(string line){
        DateTime stamp;
        return line.Length>=25&&line[0]=='['&&line[24]==']'&&DateTime.TryParseExact(line.Substring(1,23),
            "yyyy.MM.dd-HH.mm.ss:fff",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp)?stamp:(DateTime?)null;
    }

    static bool IsTree(string line){
        if(line==null)return false;
        int first=0;
        while(first<line.Length&&(line[first]==' '||line[first]=='\t'))first++;
        return first<line.Length&&(line[first]=='+'||line[first]=='|')&&line.IndexOf('+',first)>=0;
    }

    static Encoding DetectEncoding(byte[] probe,int count,bool atStart){
        if(atStart&&count>=2){
            if(probe[0]==255&&probe[1]==254)return Encoding.Unicode;
            if(probe[0]==254&&probe[1]==255)return Encoding.BigEndianUnicode;
            if(count>=3&&probe[0]==239&&probe[1]==187&&probe[2]==191)return Encoding.UTF8;
        }
        int pairs=count/2,even=0,odd=0;
        for(int i=0;i<pairs;i++){
            if(probe[i*2]==0)even++;
            if(probe[i*2+1]==0)odd++;
        }
        if(pairs>=8&&odd>pairs*.4&&even<pairs*.05)return Encoding.Unicode;
        if(pairs>=8&&even>pairs*.4&&odd<pairs*.05)return Encoding.BigEndianUnicode;
        return Encoding.UTF8;
    }

    sealed class LogLine {
        public string Text;
        public int Bytes;
        public bool Complete,Long,EndOfFile;
    }

    static IEnumerable<LogLine> Lines(FileStream file,long budget,Encoding encoding){
        var buffer=new byte[(int)Math.Min(budget,SnapshotLimit)];
        int size=0;
        bool padding=false;
        bool bigEndian=encoding.CodePage==1201;
        int unit=encoding.CodePage==1200||bigEndian?2:1;
        while(budget>=unit){
            int first=file.ReadByte();
            if(first<0)break;
            int second=unit==2?file.ReadByte():0;
            if(second<0)break;
            budget-=unit;
            int character=bigEndian?(first<<8)|second:first|(second<<8);
            if(character==10||character==0){
                if(!padding||size>0||character==10)
                    yield return DecodeLine(encoding,buffer,size,size+unit,character==10);
                size=0;
                padding=character==0;
                continue;
            }
            padding=false;
            if(size<buffer.Length){
                buffer[size]=(byte)first;
                if(unit==2)buffer[size+1]=(byte)second;
            }
            size+=unit;
        }
        if(size>0||budget!=0){
            var last=DecodeLine(encoding,buffer,size,size,false);
            last.EndOfFile=budget==0;
            yield return last;
        }
    }

    static LogLine DecodeLine(Encoding encoding,byte[] buffer,int size,int bytes,bool complete){
        return new LogLine{Text=size>buffer.Length?null:encoding.GetString(buffer,0,size).TrimEnd('\r'),
            Bytes=bytes,Complete=complete,Long=size>buffer.Length};
    }

    enum Branch { Root,Ignore,Player,Bag,Layout,Inventory,DressedRows,LayoutRows,InventoryRows,Dressed,LayoutEntry,Item,Value,InventoryEntry }

    sealed class ItemRow {
        public string Slot,Id,Level;
        public readonly HashSet<int> Slots=new HashSet<int>();
        public bool Conflict,IdConflict;
    }

    sealed class Frame {
        public int Column;
        public Branch Branch;
        public ItemRow Row;
        public Shape Shape;
        public Fields Fields;
    }

    sealed class Projection {
        readonly List<Frame> frames=new List<Frame>{new Frame{Column=-1,Branch=Branch.Root,Shape=Structure,Fields=new Fields()}};
        readonly List<ItemRow> dressed=new List<ItemRow>(),layout=new List<ItemRow>(),inventory=new List<ItemRow>();
        string hero,level;
        bool heroConflict,levelConflict,cut,dressedSeen,layoutSeen,dressedCut,layoutCut;
        public DateTime? Stamp;
        public bool Truncated {get{return cut||frames[0].Fields.Clipped();}}

        public void Read(string line){
            int plus=line.IndexOf('+'), valueAt=line.IndexOf(" [",plus,StringComparison.Ordinal);
            bool scalar=valueAt>=0&&line.EndsWith("]",StringComparison.Ordinal);
            int end=scalar?valueAt:line.Length;
            while(frames.Count>1&&frames[frames.Count-1].Column>=plus)frames.RemoveAt(frames.Count-1);
            while(plus<end){
                if(frames.Count>=24){MarkCut(frames[frames.Count-1]);return;}
                int next=line.IndexOf('+',plus+1,end-plus-1);
                if(next<0)next=end;
                string key=line.Substring(plus+1,next-plus-1).Trim();
                var parent=frames[frames.Count-1];
                if(key=="..."&&(parent.Branch!=Branch.Ignore||parent.Fields!=null)){
                    MarkCut(parent);
                }
                if(next==end&&scalar){
                    string value=line.Substring(valueAt+2,line.Length-valueAt-3);
                    Set(parent,key,value);
                    Shape field;
                    if(parent.Fields!=null&&(field=parent.Shape.Next(key))!=null&&field.Leaf)
                        parent.Fields.Add(key).Set(value);
                    return;
                }
                var frame=Child(parent,key);
                if(parent.Fields!=null&&(frame.Shape=parent.Shape.Next(key))!=null)frame.Fields=parent.Fields.Add(key);
                frame.Column=plus;
                frames.Add(frame);
                plus=next;
            }
        }

        void MarkCut(Frame parent){
            cut=true;
            if(parent.Fields!=null)parent.Fields.Cut=true;
            if(parent.Branch==Branch.DressedRows||parent.Branch==Branch.Bag||parent.Branch==Branch.Dressed||parent.Branch==Branch.Item)
                dressedCut=true;
            if(parent.Branch==Branch.LayoutRows||parent.Branch==Branch.Layout||parent.Branch==Branch.LayoutEntry||parent.Branch==Branch.Value)
                layoutCut=true;
        }

        Frame Child(Frame parent,string key){
            var node=new Frame{Branch=Branch.Ignore,Row=parent.Row};
            switch(parent.Branch){
                case Branch.Root:
                    if(key=="player")node.Branch=Branch.Player;
                    else if(key=="bag")node.Branch=Branch.Bag;
                    else if(key=="skillLayout")node.Branch=Branch.Layout;
                    else if(key=="skills")node.Branch=Branch.Inventory;
                    break;
                case Branch.Bag: if(key=="dressSkillItems"){node.Branch=Branch.DressedRows;dressedSeen=true;}break;
                case Branch.Layout: if(key=="slots"){node.Branch=Branch.LayoutRows;layoutSeen=true;}break;
                case Branch.Inventory: if(key=="skills")node.Branch=Branch.InventoryRows;break;
                case Branch.DressedRows: AddRow(node,key,dressed,Branch.Dressed);break;
                case Branch.LayoutRows: AddRow(node,key,layout,Branch.LayoutEntry);break;
                case Branch.InventoryRows: AddRow(node,key,inventory,Branch.InventoryEntry);break;
                case Branch.Dressed: if(key=="Item")node.Branch=Branch.Item;break;
                case Branch.LayoutEntry: if(key=="value")node.Branch=Branch.Value;break;
            }
            return node;
        }

        void AddRow(Frame node,string key,List<ItemRow> rows,Branch branch){
            if(key=="...")return;
            if(rows.Count>=256){
                cut=true;
                if(rows==dressed)dressedCut=true;
                if(rows==layout)layoutCut=true;
                return;
            }
            node.Branch=branch;
            node.Row=new ItemRow();
            rows.Add(node.Row);
        }

        void Set(Frame node,string key,string text){
            if(node.Branch==Branch.Player){
                if(key=="HeroPurchaseId")SetOnce(ref hero,Number(text),ref heroConflict);
                if(key=="Level")SetOnce(ref level,Number(text),ref levelConflict);
                return;
            }
            var row=node.Row;
            if(row==null)return;
            if(node.Branch==Branch.Dressed&&key=="Index"||node.Branch==Branch.LayoutEntry&&key=="key"){
                string slot=Number(text);
                int parsed;
                if(int.TryParse(slot,out parsed)&&parsed>=1&&parsed<=1024)row.Slots.Add(parsed);
                SetOnce(ref row.Slot,slot,ref row.Conflict);
            }
            else if((node.Branch==Branch.Item||node.Branch==Branch.InventoryEntry)&&key=="Id"||node.Branch==Branch.Value&&key=="skillId"){
                SetOnce(ref row.Id,text.Length<=101&&ItemId.IsMatch(text)?text:"",ref row.IdConflict);
                row.Conflict|=row.IdConflict;
            }
            else if((node.Branch==Branch.Item||node.Branch==Branch.InventoryEntry)&&key=="Level")
                SetOnce(ref row.Level,Number(text),ref row.Conflict);
        }

        public SteamLogSnapshot Snapshot(Catalog catalog,UniqueCatalogSnapshot uniques){
            var result=new SteamLogSnapshot{Stamp=Stamp};
            string slug;
            if(!heroConflict&&hero!=null&&ids.Value.heroes.TryGetValue(hero,out slug)){
                for(int h=0;h<catalog.heroes.Length;h++){
                    for(int t=2;t<catalog.heroes[h].Length;t++){
                        var name=catalog.heroes[h][t];
                        if(catalog.traits.paths[name].source==slug){result.Hero=h;result.Trait=t-2;}
                    }
                }
            }
            if(result.Hero<0)result.Warnings.Add("ID специализации отсутствует, неизвестен или противоречив.");
            int rank;
            if(!levelConflict&&int.TryParse(level,out rank)&&rank>=1&&rank<=100)result.Level=rank;
            else result.Warnings.Add("Уровень персонажа отсутствует или не подтверждён (1–100).");
            if(Truncated)result.Warnings.Add("Журнал содержит обрезанные ветки. Их значения не восстановлены.");
            if(dressed.Count==0&&layout.Count==0)result.Warnings.Add("В снимке нет данных об активных слотах.");
            else if(dressed.Concat(layout).Any(row=>string.IsNullOrEmpty(row.Slot)))
                result.Warnings.Add("Есть записи без подтверждённого номера активного слота.");
            result.Coverage[0]=result.Level>0?SteamCoverage.Supported:SteamCoverage.Missing;
            int before=result.Warnings.Count;
            ReadSkills(catalog,result);
            result.Coverage[1]=!(dressedSeen||layoutSeen)?SteamCoverage.Missing:
                result.Warnings.Count==before&&!result.PassiveGaps.Any()&&
                (dressedSeen&&!dressedCut&&dressed.All(row=>row.Slots.Count!=0)||
                 layoutSeen&&!layoutCut&&layout.All(row=>row.Slots.Count!=0))?SteamCoverage.Supported:SteamCoverage.Partial;
            if(result.CanImport)ReadSections(catalog,result,frames[0].Fields,uniques);
            return result;
        }

        void ReadSkills(Catalog catalog,SteamLogSnapshot result){
            bool incomplete=!(dressedSeen&&!dressedCut&&dressed.All(row=>row.Slots.Count!=0))&&
                !(layoutSeen&&!layoutCut&&layout.All(row=>row.Slots.Count!=0));
            for(int index=0;index<result.Skills.Length;index++){
                bool active=index<5;
                int baseSlot=active?index+1:1001+6*(index-5);
                int rank;
                var skill=ResolveSkill(catalog,result,baseSlot,active?"active":"passive",active?ids.Value.skills:ids.Value.passives,
                    index,null,incomplete,out rank);
                if(skill!=null)result.Skills[index]=new Skill{name=skill.name,level=rank};
                for(int link=0;link<5;link++){
                    int slot=active?baseSlot*100+link+1:baseSlot+link+1;
                    var support=ResolveSkill(catalog,result,slot,"support",ids.Value.supports,index,link,incomplete&&skill!=null,out rank);
                    if(support==null)continue;
                    if(skill==null){
                        SkillGap(result,slot,index,link,null,"поддержка пропущена: основной камень не распознан.");
                        if(!active&&!result.PassiveGaps.Any(issue=>issue.slot==index&&!issue.support.HasValue))
                            SkillGap(result,baseSlot,index,null,null,"есть поддержка без подтверждённого пассивного навыка.");
                    }
                    else result.Skills[index].links[link]=new SupportLink{id=support.id,level=rank};
                }
            }
            if(!result.CanImport)return;
            var context=new Build{hero=result.Hero,trait=result.Trait,level=result.Level,skills=result.Skills};
            for(int index=0;index<result.Skills.Length;index++){
                var skill=result.Skills[index];
                if(skill==null)continue;
                for(int link=0;link<skill.links.Length;link++){
                    var support=skill.links[link];
                    if(support!=null&&!catalog.mechanics.CanSupport(skill,support.id,link,context,index)){
                        int logSlot=index<5?(index+1)*100+link+1:1002+6*(index-5)+link;
                        var token=dressed.Concat(layout).FirstOrDefault(row=>row.Slots.Contains(logSlot)&&!string.IsNullOrEmpty(row.Id));
                        SkillGap(result,logSlot,index,link,token==null?null:Number(token.Id.Split('_')[0]),
                            catalog.mechanics.Find(support.id).name+" сохранена по журналу. Проверка тегов её не подтверждает.");
                    }
                }
            }
        }

        MechanicDef ResolveSkill(Catalog catalog,SteamLogSnapshot result,int slot,string category,
            Dictionary<string,string> lookup,int index,int? support,bool incomplete,out int rank){
            rank=0;
            var rows=dressed.Concat(layout).Where(row=>row.Slots.Contains(slot)).ToArray();
            if(rows.Length==0){
                if(index>=5&&incomplete)SkillGap(result,slot,index,support,null,"ветка навыков отсутствует или неполна.");
                return null;
            }
            var tokens=rows.Select(row=>row.Id).Where(value=>!string.IsNullOrEmpty(value)).Distinct(StringComparer.Ordinal).ToArray();
            if(rows.Any(row=>row.Conflict)||tokens.Length>1){
                var idsInConflict=tokens.Select(value=>Number(value.Split('_')[0])).Distinct().ToArray();
                SkillGap(result,slot,index,support,idsInConflict.Length==1&&!rows.Any(row=>row.IdConflict)?idsInConflict[0]:null,
                    "противоречивые записи навыка.");
                return null;
            }
            if(tokens.Length==0){
                SkillGap(result,slot,index,support,null,"ID навыка отсутствует или не подтверждён.");
                return null;
            }
            string token=tokens[0],slug;
            if(token=="0"&&index>=5)return null;
            string id=Number(token.Split('_')[0]);
            var definition=id!=""&&lookup.TryGetValue(id,out slug)?catalog.mechanics.Find(slug):null;
            if(definition==null||definition.category!=category){
                SkillGap(result,slot,index,support,id,category=="active"?"неизвестный активный навык.":"неизвестный камень.");
                return null;
            }
            var records=rows.Concat(inventory.Where(row=>row.Id==token)).Where(row=>row.Id==token).ToArray();
            var levels=records.Where(row=>row.Level!=null).Select(row=>row.Level).Distinct().ToArray();
            if(records.Any(row=>row.Conflict)||levels.Length!=1||!int.TryParse(levels[0],out rank)||rank<1||rank>20){
                SkillGap(result,slot,index,support,id,"уровень навыка "+definition.name+" отсутствует или не подтверждён (1–20).");
                return null;
            }
            return definition;
        }

        static void SkillGap(SteamLogSnapshot result,int logSlot,int index,int? support,string id,string reason){
            result.Warnings.Add("Слот "+logSlot+" · "+reason+(string.IsNullOrEmpty(id)?"":" (ID "+id+")"));
            if(index>=5)result.PassiveGaps.Add(new PassiveCoverageIssue{slot=index,support=support,
                id=string.IsNullOrEmpty(id)?null:id,reason=reason});
        }
    }

    static string Number(string value){
        int n;
        return int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n)?n.ToString(CultureInfo.InvariantCulture):"";
    }

    internal static int? MarketItemId(Item item){
        var matches=(item.gold?ids.Value.uniques:ids.Value.bases).Where(pair=>pair.Value==item.id).Take(2).ToArray();
        int id;
        return matches.Length==1&&int.TryParse(matches[0].Key,out id)&&id>0?(int?)id:null;
    }

    static void SetOnce(ref string field,string value,ref bool conflict){
        if(field==null)field=value;
        else if(field!=value)conflict=true;
    }
}
}
