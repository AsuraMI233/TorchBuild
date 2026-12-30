using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TorchBuild {
sealed class PublicBuildEntry {
    public string id,title,author,hero,heroTitle,tree,skill,patch,stage,mode,region,archetype,goal,budget;
    public long? date,created,published,updated,views;
    public int? level,season;
    public double? dps;
    public string[] items,skills,traits;
    public bool announcedTob,invalidDates;
    public string tobStatus,tobEtag,tobSha256;
    public string[] tobSections;

    public string Link(){return PublicBuildCache.Host+"/b/"+id;}
}

sealed class PublicBuildObservation {
    public int schema=1;
    public string source=PublicBuildCache.Index;
    public long observedUtcTicks;
    public PublicBuildEntry[] rows;
    public string[] absent;
    public string indexEtag;
    public DateTimeOffset Observed(){return new DateTimeOffset(observedUtcTicks,TimeSpan.Zero);}
}

sealed class PublicBuildCache {
    public const string Host=UniqueCatalog.Host;
    public const string Index=Host+"/api/public/v1/builds";
    const int PageSize=200,MaxRows=1000,MaxDisk=8*1024*1024,MaxPage=4*1024*1024;
    readonly string folder,retryPath;
    readonly Func<string,string,int,CancellationToken,Task<CompanionReply>> request;
    readonly Func<DateTimeOffset> utc;
    readonly SemaphoreSlim busy=new SemaphoreSlim(1);
    volatile PublicBuildObservation current;
    DateTimeOffset retryAt;

    sealed class Envelope { public string sha256,payload; }
    static JavaScriptSerializer Json(){return new JavaScriptSerializer{MaxJsonLength=MaxDisk,RecursionLimit=32};}

    public PublicBuildCache(string folder,Func<string,string,int,CancellationToken,Task<CompanionReply>> request=null,
        Func<DateTimeOffset> clock=null){
        this.folder=folder;retryPath=Path.Combine(folder,"retry-v1");
        this.request=request??CompanionHttp.Get;utc=clock??(()=>DateTimeOffset.UtcNow);
        current=At(DateTimeOffset.MaxValue);
        try{
            if(File.Exists(retryPath)&&new FileInfo(retryPath).Length<100)
                DateTimeOffset.TryParseExact(File.ReadAllText(retryPath),"o",CultureInfo.InvariantCulture,DateTimeStyles.None,out retryAt);
        }catch(Exception error){if(!Expected(error))throw;}
    }

    public PublicBuildObservation Current {get{return current;}}

    // One immutable, complete walk per file. A missing row is never inferred from a failed walk.
    public PublicBuildObservation At(DateTimeOffset date){
        try{
            if(!Directory.Exists(folder))return null;
            foreach(var path in Directory.EnumerateFiles(folder,"walk-*.json").OrderByDescending(name=>name,StringComparer.Ordinal)){
                long ticks;
                var name=Path.GetFileNameWithoutExtension(path);
                if(name.Length!=24||!long.TryParse(name.Substring(5),NumberStyles.None,CultureInfo.InvariantCulture,out ticks)||
                    ticks<=0||ticks>date.UtcTicks)continue;
                var snapshot=Read(path,ticks);
                if(snapshot!=null)return snapshot;
            }
        }catch(Exception error){if(!Expected(error))throw;}
        return null;
    }

    public async Task<string> Refresh(){
        if(!await busy.WaitAsync(0).ConfigureAwait(false))return "Индекс уже обновляется.";
        try{
            if(retryAt>utc())return "TLI Companion отложил запросы до "+retryAt.ToLocalTime().ToString("g")+".";
            var before=Current;
            using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(35))){
                var cancel=limit.Token;
                var rows=new List<PublicBuildEntry>();
                var seen=new HashSet<string>(StringComparer.Ordinal);
                int? total=null,season=null;
                string indexEtag=null;
                do{
                    int offset=rows.Count;
                    string tag=offset==0&&before!=null?before.indexEtag:null;
                    string address=Index+"?sort=date&dir=desc&limit="+PageSize+"&offset="+offset.ToString(CultureInfo.InvariantCulture);
                    var reply=await Fetch(address,tag,MaxPage,cancel).ConfigureAwait(false);
                    if(reply.Status==304&&tag!=null){
                        // Only a tag for the entire one-page index is stored.
                        rows.AddRange(Json().Deserialize<PublicBuildEntry[]>(Json().Serialize(before.rows)));
                        indexEtag=tag;
                        break;
                    }
                    RequireOk(reply);
                    var page=Json().DeserializeObject(reply.Body) as Dictionary<string,object>;
                    var list=page==null?null:Get(page,"builds") as object[];
                    int? count=page==null?null:Int(page,"total"),all=page==null?null:Int(page,"all");
                    int? pageSeason=page==null?null:Int(page,"season");
                    if(list==null||count==null||count<0||count>MaxRows||Int(page,"offset")!=offset||
                        Int(page,"limit")!=PageSize||all.HasValue&&all!=count||total.HasValue&&(total!=count||season!=pageSeason)||
                        list.Length!=Math.Min(PageSize,count.Value-offset))
                        throw new InvalidDataException("Публичный индекс неполон или изменился во время обхода страниц.");
                    total=count;season=pageSeason;
                    if(offset==0&&count<=PageSize)indexEtag=ValidTag(reply.ETag);
                    foreach(var raw in list){
                        var entry=Parse(raw as Dictionary<string,object>);
                        if(!seen.Add(entry.id))throw new InvalidDataException("Повтор ID между строками публичного индекса.");
                        rows.Add(entry);
                    }
                }while(rows.Count<total);

                var prior=before==null?new Dictionary<string,PublicBuildEntry>():before.rows.ToDictionary(row=>row.id,StringComparer.Ordinal);
                foreach(var entry in rows){
                    PublicBuildEntry old;
                    prior.TryGetValue(entry.id,out old);
                    // The index date can change on an edit. Keep the known publication time while the share remains listed.
                    entry.published=old==null?entry.published??entry.date:old.published??old.date??entry.published??entry.date;
                    ResetTob(entry);
                    if(!entry.announcedTob)continue;
                    string tag=old!=null&&old.tobStatus=="verified"?old.tobEtag:null;
                    var reply=await Fetch(entry.Link()+".tob1",tag,TobPublicCode.MaxCode,cancel).ConfigureAwait(false);
                    if(reply.Status==404){entry.tobStatus="missing";continue;}
                    if(reply.Status==304&&tag!=null){
                        entry.tobStatus=old.tobStatus;entry.tobEtag=tag;
                        entry.tobSha256=old.tobSha256;entry.tobSections=old.tobSections;
                        continue;
                    }
                    RequireOk(reply);
                    if(reply.MediaType!="text/plain")throw new InvalidDataException("TOB1 опубликован с неизвестным типом содержимого.");
                    entry.tobSha256=TobPublicCode.Read(reply.Body,out entry.tobSections);
                    entry.tobStatus="verified";entry.tobEtag=ValidTag(reply.ETag);
                }
                cancel.ThrowIfCancellationRequested();
                var active=new HashSet<string>(rows.Select(row=>row.id),StringComparer.Ordinal);
                long ticks=utc().UtcTicks;
                if(before!=null&&ticks<=before.observedUtcTicks)
                    throw new InvalidDataException("Часы не продвинулись после предыдущего наблюдения.");
                var next=new PublicBuildObservation{observedUtcTicks=ticks,rows=rows.ToArray(),indexEtag=indexEtag,
                    absent=prior.Keys.Where(id=>!active.Contains(id)).OrderBy(id=>id,StringComparer.Ordinal).ToArray()};
                string payload=Json().Serialize(next);
                string envelope=Json().Serialize(new Envelope{sha256=Hash(payload),payload=payload});
                if(Encoding.UTF8.GetByteCount(envelope)>MaxDisk)throw new InvalidDataException("Наблюдение превышает предел размера.");
                Directory.CreateDirectory(folder);
                Storage.WriteLibrary(Path.Combine(folder,"walk-"+ticks.ToString("D19",CultureInfo.InvariantCulture)+".json"),
                    envelope,null,false);
                current=next;
                return "Проверено записей: "+rows.Count+". Снято с публичного индекса: "+next.absent.Length+".";
            }
        }catch(Exception error){
            if(!Expected(error)&&!(error is HttpRequestException)&&!(error is OperationCanceledException))throw;
            return "Проверка не завершена. Предыдущее наблюдение сохранено. "+error.Message;
        }finally{busy.Release();}
    }

    async Task<CompanionReply> Fetch(string url,string tag,int max,CancellationToken cancel){
        var reply=await request(url,tag,max,cancel).ConfigureAwait(false);
        if(reply.Status==429){
            var now=utc();
            var retry=reply.RetryAt??now.AddMinutes(1);
            retryAt=retry>now?retry:now.AddMinutes(1);
            Directory.CreateDirectory(folder);
            Storage.WriteLibrary(retryPath,retryAt.ToString("o",CultureInfo.InvariantCulture),null);
            throw new InvalidDataException("Сервис ограничил частоту запросов (429).");
        }
        return reply;
    }

    static void RequireOk(CompanionReply reply){
        if(reply.Status!=200||reply.Body==null)throw new InvalidDataException("TLI Companion вернул HTTP "+reply.Status+".");
    }

    static PublicBuildEntry Parse(Dictionary<string,object> row){
        if(row==null)throw new InvalidDataException("Некорректная запись публичного индекса.");
        string id=Text(row,"id",8);
        if(!ValidId(id)||Text(row,"url",12)!="/b/"+id)
            throw new InvalidDataException("Публичная ссылка не совпадает с ID записи.");
        var amount=Number(row,"budget");
        return new PublicBuildEntry{id=id,title=Text(row,"title",180),author=Text(row,"author",100),
            hero=Text(row,"hero",100),heroTitle=Text(row,"heroTitle",100),tree=Text(row,"tree",100),skill=Text(row,"skill",100),
            patch=Text(row,"patch",64),stage=Text(row,"stage",60),mode=Text(row,"mode",60),region=Text(row,"region",60),
            archetype=Text(row,"archetype",100),goal=Text(row,"goal",60),budget=Text(row,"budget",100)??
                (amount.HasValue?amount.Value.ToString(CultureInfo.InvariantCulture):null),
            date=Time(row,"date"),created=Time(row,"created"),
            published=LatestTime(row,"published","publishedAt"),updated=LatestTime(row,"updated","updatedAt"),
            invalidDates=new[]{"date","created","published","publishedAt","updated","updatedAt"}.Any(key=>{
                var value=Get(row,key);
                return value!=null&&(value as string)!=""&&!Time(row,key).HasValue;
            }),
            views=NonnegativeLong(row,"views",long.MaxValue),
            season=Range(Int(row,"season"),1,999),
            level=Range(Int(row,"level"),1,100),dps=Number(row,"dps"),
            items=Names(row,"items"),skills=Names(row,"skills"),traits=Names(row,"traits"),
            announcedTob=AnnouncesTob(Get(row,"tob"))};
    }

    static bool AnnouncesTob(object value){
        return value is bool&&(bool)value||value is string&&!string.IsNullOrWhiteSpace((string)value);
    }
    static void ResetTob(PublicBuildEntry row){
        row.tobStatus="unannounced";row.tobEtag=null;row.tobSha256=null;row.tobSections=null;
    }

    static string[] Names(Dictionary<string,object> row,string key){
        var items=Get(row,key) as object[];
        if(items==null||items.Length>50)return null;
        var names=items.Select(value=>TextValue(value,120)).ToArray();
        return names.Any(name=>name==null)?null:names;
    }
    static string Text(Dictionary<string,object> row,string key,int max){
        return TextValue(Get(row,key),max);
    }
    static string TextValue(object value,int max){
        string text=value as string;
        if(text==null||!Rules.Text(text,max)||text.Any(char.IsControl))return null;
        try{text.Normalize(NormalizationForm.FormKC);}
        catch(ArgumentException){return null;}
        return text;
    }
    static object Get(Dictionary<string,object> row,string key){object value;return row.TryGetValue(key,out value)?value:null;}
    static double? Number(Dictionary<string,object> row,string key){
        object value=Get(row,key);
        if(!(value is int||value is long||value is decimal||value is double))return null;
        double result=Convert.ToDouble(value,CultureInfo.InvariantCulture);
        return result>=0&&!double.IsInfinity(result)?(double?)result:null;
    }
    static int? Int(Dictionary<string,object> row,string key){
        var value=Number(row,key);
        return value.HasValue&&value<=int.MaxValue&&value.Value==Math.Truncate(value.Value)?(int?)value.Value:null;
    }
    static int? Range(int? value,int min,int max){return value>=min&&value<=max?value:null;}
    static long? Time(Dictionary<string,object> row,string key){
        return NonnegativeLong(row,key,253402300799999L)??IsoTime(row,key);
    }
    static long? LatestTime(Dictionary<string,object> row,string first,string second){
        var a=Time(row,first);var b=Time(row,second);
        return !a.HasValue||b>a?b:a;
    }
    static long? NonnegativeLong(Dictionary<string,object> row,string key,long max){
        var value=Number(row,key);
        return value>=0&&value<=max&&value<9223372036854775808d&&value.Value==Math.Truncate(value.Value)?(long?)value.Value:null;
    }
    static long? IsoTime(Dictionary<string,object> row,string key){
        var value=Get(row,key) as string;
        DateTimeOffset stamp;
        return value!=null&&value.Length<=35&&(value.EndsWith("Z",StringComparison.Ordinal)||
            value.Length>6&&(value[value.Length-6]=='+'||value[value.Length-6]=='-')&&value[value.Length-3]==':')&&
            DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp)?(long?)stamp.ToUnixTimeMilliseconds():null;
    }
    static string ValidTag(string tag){return tag!=null&&tag.Length<=256&&!tag.Any(char.IsControl)?tag:null;}
    internal static bool ValidId(string id){
        return id!=null&&id.Length==8&&id.All(c=>c>='0'&&c<='9'||c>='a'&&c<='z'||c>='A'&&c<='Z');
    }
    static string Hash(string value){return Storage.ContentHash(Encoding.UTF8.GetBytes(value));}
    static bool Expected(Exception error){
        return error is IOException||error is InvalidDataException||error is UnauthorizedAccessException||
            error is InvalidOperationException||error is ArgumentException||error is FormatException||error is OverflowException;
    }
    static PublicBuildObservation Read(string path,long ticks){
        try{
            if(new FileInfo(path).Length>MaxDisk)return null;
            var envelope=Json().Deserialize<Envelope>(File.ReadAllText(path));
            if(envelope==null||envelope.payload==null||envelope.sha256!=Hash(envelope.payload))return null;
            var value=Json().Deserialize<PublicBuildObservation>(envelope.payload);
            return value!=null&&value.schema==1&&value.source==Index&&value.observedUtcTicks==ticks&&
                value.rows!=null&&value.rows.Length<=MaxRows&&value.rows.All(row=>row!=null&&ValidId(row.id))&&
                value.rows.Select(row=>row.id).Distinct(StringComparer.Ordinal).Count()==value.rows.Length&&
                value.absent!=null&&value.absent.All(ValidId)?value:null;
        }catch(Exception error){if(!Expected(error))throw;return null;}
    }
}
}
