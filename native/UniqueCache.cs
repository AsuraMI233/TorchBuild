using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TorchBuild {
sealed class UniqueCacheResult {
    public readonly bool Changed;
    public readonly string Message;
    public UniqueCacheResult(string message,bool changed=false){Message=message;Changed=changed;}
}

sealed class UniqueCache {
    const int RawLimit=4*1024*1024,DiskLimit=8*1024*1024;
    sealed class Envelope { public string sha256,payload; }
    sealed class Settings { public bool enabled;public string attempted,retryAt; }
    readonly string folder,path,settingsPath;
    readonly SemaphoreSlim busy=new SemaphoreSlim(1);
    readonly Func<string,string,CancellationToken,Task<CompanionReply>> request;
    readonly Func<DateTimeOffset> utc;
    readonly Settings settings;
    volatile UniqueCatalogSnapshot current;

    public UniqueCache(string folder,Func<string,string,CancellationToken,Task<CompanionReply>> request=null,Func<DateTimeOffset> clock=null){
        this.folder=folder;this.request=request??((url,etag,cancel)=>CompanionHttp.Get(url,etag,RawLimit,cancel));utc=clock??(()=>DateTimeOffset.UtcNow);
        path=Path.Combine(folder,"uniques-v1.json");settingsPath=Path.Combine(folder,"settings-v1.json");
        settings=LoadSettings(settingsPath);
        var main=ReadSnapshot(path);
        current=main??ReadSnapshot(path+".bak");
        if(main==null&&current!=null)LoadMessage="Основной кэш повреждён или отсутствует. Открыта предыдущая проверенная копия.";
    }

    internal string LoadMessage;
    public UniqueCatalogSnapshot Current {get{return current;}}
    public bool Enabled {get{lock(settings)return settings.enabled;}}
    public bool HasBackup {get{return File.Exists(path+".bak");}}

    public void SetEnabled(bool value){
        lock(settings){
            bool old=settings.enabled;
            settings.enabled=value;
            try{SaveSettings();}
            catch{settings.enabled=old;throw;}
        }
    }

    public async Task<UniqueCacheResult> Refresh(bool manual){
        if(!await busy.WaitAsync(0).ConfigureAwait(false))return new UniqueCacheResult("Кэш уже обновляется.");
        try{
            var now=utc();
            lock(settings){
                if(!manual&&!settings.enabled)return new UniqueCacheResult("Автообновление выключено.");
                var retry=Date(settings.retryAt);
                if(retry>now)return new UniqueCacheResult("Сервис отложил запросы до "+retry.ToLocalTime().ToString("g")+".");
                if(!manual&&Date(settings.attempted).AddHours(24)>now)
                    return new UniqueCacheResult("Автопроверка уже выполнялась в последние 24 часа.");
                settings.attempted=now.ToString("o",CultureInfo.InvariantCulture);
                SaveSettings();
            }
            var prior=current;
            using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(15))){
                var answers=await Task.WhenAll(request(UniqueCatalog.Legendaries,prior==null?null:prior.uniques.etag,limit.Token),
                    request(UniqueCatalog.Items,prior==null?null:prior.bases.etag,limit.Token)).ConfigureAwait(false);
                var delayed=answers.Where(answer=>answer.Status==429).ToArray();
                if(delayed.Length>0){
                    now=utc();
                    var retry=delayed.Max(answer=>answer.RetryAt??now.AddHours(1));
                    lock(settings){
                        settings.retryAt=(retry>now?retry:now.AddMinutes(1)).ToString("o",CultureInfo.InvariantCulture);
                        SaveSettings();
                    }
                    return new UniqueCacheResult("TLI Companion ограничил частоту запросов (429). Последний проверенный кэш сохранён.");
                }
                if(answers.Any(answer=>answer.Status!=200&&answer.Status!=304))
                    return new UniqueCacheResult("TLI Companion вернул HTTP "+string.Join("/",answers.Select(answer=>answer.Status))+
                        ". Последний проверенный кэш сохранён.");
                if(prior==null&&answers.Any(answer=>answer.Status==304))
                    return new UniqueCacheResult("Сервис вернул 304 без локального снимка.");
                if(answers.All(answer=>answer.Status==304))return new UniqueCacheResult("Проверено: кэш актуален (304).");
                var next=new UniqueCatalogSnapshot{
                    uniques=answers[0].Status==304?prior.uniques:UniqueCatalog.ReadUniques(answers[0].Body,answers[0].ETag),
                    bases=answers[1].Status==304?prior.bases:UniqueCatalog.ReadBases(answers[1].Body,answers[1].ETag),
                    checkedAt=utc().ToString("o",CultureInfo.InvariantCulture)
                };
                next.Verify();
                if(prior!=null&&next.uniques.revision<prior.uniques.revision)
                    throw new InvalidDataException("Сервис вернул более старую ревизию.");
                string payload=UniqueCatalog.Json.Serialize(next);
                string envelope=UniqueCatalog.Json.Serialize(new Envelope{payload=payload,sha256=Hash(payload)});
                if(Encoding.UTF8.GetByteCount(envelope)>DiskLimit)throw new InvalidDataException("Снимок превышает предел размера.");
                Storage.WriteLibrary(path,envelope,ReadSnapshot(path)==null?null:path+".bak");
                current=next;LoadMessage=null;
                return new UniqueCacheResult("Активирован кэш "+next.uniques.patch+" · рев. "+next.uniques.revision+
                    " · "+next.uniques.rows.Length+" уникальных предметов.",true);
            }
        }catch(Exception error){
            if(!CacheError(error)&&!(error is HttpRequestException)&&!(error is OperationCanceledException))throw;
            return new UniqueCacheResult("Обновление не применено. "+error.Message);
        }finally{busy.Release();}
    }

    public UniqueCacheResult Rollback(){
        if(!busy.Wait(0))return new UniqueCacheResult("Кэш уже обновляется.");
        try{
            var backup=ReadSnapshot(path+".bak");
            if(backup==null)return new UniqueCacheResult("Предыдущий проверенный снимок недоступен.");
            string payload=UniqueCatalog.Json.Serialize(backup);
            var envelope=UniqueCatalog.Json.Serialize(new Envelope{payload=payload,sha256=Hash(payload)});
            Storage.WriteLibrary(path,envelope,ReadSnapshot(path)==null?null:path+".bak");
            current=backup;LoadMessage=null;
            return new UniqueCacheResult("Восстановлен предыдущий проверенный кэш.",true);
        }catch(Exception error){
            if(!CacheError(error))throw;
            return new UniqueCacheResult("Откат не применён. "+error.Message);
        }finally{busy.Release();}
    }

    void SaveSettings(){
        Directory.CreateDirectory(folder);
        Storage.WriteLibrary(settingsPath,UniqueCatalog.Json.Serialize(settings),null);
    }
    static Settings LoadSettings(string path){
        try{return File.Exists(path)&&new FileInfo(path).Length<8192?
            UniqueCatalog.Json.Deserialize<Settings>(File.ReadAllText(path))??new Settings():new Settings();}
        catch(Exception error){if(!CacheError(error))throw;return new Settings();}
    }
    static UniqueCatalogSnapshot ReadSnapshot(string path){
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>DiskLimit)return null;
            var envelope=UniqueCatalog.Json.Deserialize<Envelope>(File.ReadAllText(path));
            if(envelope==null||envelope.payload==null||envelope.sha256!=Hash(envelope.payload))return null;
            var snapshot=UniqueCatalog.Json.Deserialize<UniqueCatalogSnapshot>(envelope.payload);
            if(snapshot==null)return null;
            snapshot.Verify();
            return snapshot;
        }catch(Exception error){if(!CacheError(error))throw;return null;}
    }
    static string Hash(string value){return Storage.ContentHash(Encoding.UTF8.GetBytes(value));}
    static DateTimeOffset Date(string value){
        DateTimeOffset stamp;
        return DateTimeOffset.TryParseExact(value,"o",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp)?stamp:DateTimeOffset.MinValue;
    }
    static bool CacheError(Exception error){
        return error is IOException||error is InvalidDataException||error is UnauthorizedAccessException||
            error is InvalidOperationException||error is ArgumentException||error is FormatException||error is OverflowException;
    }

}
}
