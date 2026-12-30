using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace TorchBuild {
static class BuildRules {
    public const string Ss13="ss13-2026-07-17", Ss14="ss14-2026-10-16";
    public static string Id(Build build){return build.rulesSnapshotId??Ss14;}
    public static string Season(string id){return id==Ss13?"SS13":id==Ss14?"SS14":id;}
    public static bool TryDate(string value,out DateTime date){
        return DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date);
    }
    public static string AsDate(DateTime value){return value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
    public static bool ValidId(string id){
        return Rules.Text(id,64)&&id.All(c=>c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-'||c=='.');
    }
    public static string CalculationIssue(Build build){
        string id=Id(build);
        if(id==Ss14)return null;
        if(id==Ss13)return "Расчёт SS13 недоступен. Снимок содержит только подтверждённые справочные данные.";
        return "Расчёт недоступен для снимка правил "+id+".";
    }
    public static string HistoricalSkillIssue(Build build,Catalog catalog,Skill skill){
        return GearCoverage.ProjectileIssue(build,skill,catalog)??
            (build.rulesAsOf!=null&&DamageScenario.SkillId(catalog,skill)==PatchAdaptation.ChromaticSlug?
                "Исторический перенос Хроматических стрел подтверждает отдельные параметры. Модель DPS навыка недоступна.":null);
    }
    public static string MeasurementId(DamageMeasurement measurement){
        try{
            var input=Storage.Json.DeserializeObject(measurement.snapshot) as Dictionary<string,object>;
            object value;
            if(input==null)return null;
            return input.TryGetValue("rulesSnapshotId",out value)?value as string:Ss14;
        }catch(ArgumentException){return null;}
        catch(InvalidOperationException){return null;}
    }
}

#pragma warning disable 0649 // Filled from the pinned SQLite projection.
sealed class PatchEntity {
    public string kind,id,name,slug,source;
    public int? damageRowId,skillItemId;
}

class PatchField {
    public string id,kind,entityId,field,condition,source,coverage;
    public int? level;
}
sealed class PatchFact : PatchField { public object value; }
sealed class PatchChange : PatchField {
    public string @from,to,operation,published,effective,supersedes;
    public object old,@new;
}
sealed class PatchSnapshot {
    public string season,previous,coverage,effective;
    public string[] sources;
    internal string Id,Hash;
    internal PatchEntity[] Entities;
    internal PatchFact[] Facts;
    internal PatchChange[] Changes;
}
#pragma warning restore 0649

sealed class PatchCatalog : IDisposable {
#pragma warning disable 0649 // Filled from the embedded manifest.
    sealed class Pin { public string id,sha256; }
    sealed class Pins { public int version; public Pin[] snapshots; }
#pragma warning restore 0649
    static readonly Lazy<Dictionary<string,string>> Pinned=new Lazy<Dictionary<string,string>>(LoadPins);
    readonly SqliteReader db;

    public static string DefaultPath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","patches.sqlite");}}
    public PatchCatalog(string path){db=new SqliteReader(path,0x544C5031,"каталог патчей");}

    static Dictionary<string,string> LoadPins(){
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("patches.json"))){
            var manifest=Storage.Json.Deserialize<Pins>(reader.ReadToEnd());
            if(manifest.version!=1)throw new InvalidDataException("Неподдерживаемый манифест патчей.");
            return manifest.snapshots.ToDictionary(row=>row.id,row=>row.sha256);
        }
    }

    public string ActiveId(){
        return db.Query("SELECT snapshot_id FROM activation ORDER BY seq DESC LIMIT 1",row=>SqliteReader.Text(row,0)).SingleOrDefault();
    }

    public PatchSnapshot Read(string id){
        string pinned;
        if(!Pinned.Value.TryGetValue(id,out pinned))throw new InvalidDataException("Снимок не закреплён · "+id+".");
        string stored=db.Query("SELECT sha256 FROM snapshots WHERE id=?1",row=>SqliteReader.Text(row,0),id).SingleOrDefault();
        var records=db.Query("SELECT kind,id,data_json FROM records WHERE snapshot_id=?1 ORDER BY kind,id LIMIT 1000",
            row=>new[]{SqliteReader.Text(row,0),SqliteReader.Text(row,1),SqliteReader.Text(row,2)},id);
        var bytes=Encoding.UTF8.GetBytes(id+"\n"+string.Join("\n",records.Select(row=>string.Join("\t",row))));
        if(stored!=pinned||records.Count==1000||Storage.ContentHash(bytes)!=pinned)
            throw new InvalidDataException("SHA-256 снимка "+id+" не совпадает с закреплённым манифестом.");
        var snapshot=Storage.Json.Deserialize<PatchSnapshot>(records.Single(row=>row[0]=="meta"&&row[1]==id)[2]);
        snapshot.Id=id;snapshot.Hash=pinned;
        snapshot.Entities=ReadRecords<PatchEntity>(records,"entity");
        snapshot.Facts=ReadRecords<PatchFact>(records,"fact");
        snapshot.Changes=ReadRecords<PatchChange>(records,"change");
        return snapshot;
    }

    static T[] ReadRecords<T>(IEnumerable<string[]> records,string kind){
        return records.Where(row=>row[0]==kind).Select(row=>Storage.Json.Deserialize<T>(row[2])).ToArray();
    }

    public void Dispose(){db.Dispose();}
}
}
