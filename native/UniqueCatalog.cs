using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace TorchBuild {
#pragma warning disable 0649 // Filled by the verified numeric projection.
sealed class UniqueTierGroup {
    public int group;
    public int[] tiers;
}

sealed class UniqueCatalogItem {
    public int id,baseId;
    public UniqueTierGroup[][] lines;
    public string[] nameKeys;
    public bool HasTier(int id){return lines.Any(line=>line.Any(group=>group.tiers.Contains(id)));}
}

sealed class UniqueCatalogBase {
    public int id,requiredLevel;
    public int[] types,slots,implicitRefs,baseAttributes;
}

sealed class UniqueTable<T> {
    public int revision;
    public string patch,version,etag;
    public T[] rows;
}
#pragma warning restore 0649

sealed class UniqueCatalogSnapshot {
    public UniqueTable<UniqueCatalogItem> uniques;
    public UniqueTable<UniqueCatalogBase> bases;
    public string checkedAt;
    Dictionary<int,UniqueCatalogItem> byId;
    Dictionary<int,UniqueCatalogBase> byBase;

    public UniqueCatalogItem Find(int id){
        UniqueCatalogItem item;
        return byId.TryGetValue(id,out item)?item:null;
    }
    public UniqueCatalogBase Basis(int id){
        UniqueCatalogBase item;
        return byBase.TryGetValue(id,out item)?item:null;
    }
    public UniqueCatalogItem ByName(string name,int[] types,string patch,string version){
        if(!Rules.Text(name,180)||!UniqueCatalog.ValidTypes(types)||patch!=uniques.patch||version!=uniques.version)return null;
        string key=UniqueCatalog.NameKey(name);
        var matches=uniques.rows.Where(item=>item.nameKeys.Contains(key)&&Basis(item.baseId).types.SequenceEqual(types)).Take(2).ToArray();
        return matches.Length==1?matches[0]:null;
    }

    internal void Verify(){
        DateTimeOffset stamp;
        if(uniques==null||bases==null||!DateTimeOffset.TryParseExact(checkedAt,"o",CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp)||
            !UniqueCatalog.ValidTable(uniques,686)||!UniqueCatalog.ValidTable(bases,1174)||
            uniques.revision!=bases.revision||uniques.patch!=bases.patch)
            throw new InvalidDataException("Снимки уникальных предметов и баз различаются по патчу, ревизии или полноте.");
        var uniqueIndex=new Dictionary<int,UniqueCatalogItem>();
        var baseIndex=new Dictionary<int,UniqueCatalogBase>();
        foreach(var item in bases.rows){
            if(item==null||item.id<=0||baseIndex.ContainsKey(item.id)||!UniqueCatalog.ValidTypes(item.types)||
                item.slots==null||item.slots.Length<1||item.slots.Length>10||item.slots.Distinct().Count()!=item.slots.Length||
                item.slots.Any(slot=>slot<1||slot>10)||item.requiredLevel<0||item.requiredLevel>100||
                !UniqueCatalog.PositiveIds(item.baseAttributes,32)||!UniqueCatalog.PositiveIds(item.implicitRefs,32))
                throw new InvalidDataException("Неверная или повторная запись основы.");
            baseIndex.Add(item.id,item);
        }
        foreach(var item in uniques.rows){
            if(item==null||item.id<=0||uniqueIndex.ContainsKey(item.id)||!baseIndex.ContainsKey(item.baseId)||
                item.nameKeys==null||item.nameKeys.Length>5||item.nameKeys.Any(key=>!UniqueCatalog.ValidHash(key))||
                item.lines==null||item.lines.Length!=8||item.lines.Any(line=>line==null||line.Length>128||
                    line.Any(group=>group==null||group.group<=0||!UniqueCatalog.PositiveIds(group.tiers,32)||group.tiers.Length==0)))
                throw new InvalidDataException("Неверная или повторная запись уникального предмета.");
            uniqueIndex.Add(item.id,item);
        }
        byId=uniqueIndex;byBase=baseIndex;
    }
}

static class UniqueCatalog {
    public const string Patch="SS14";
    public const string Host="https://tlicompanion.com";
    public const string Docs=Host+"/api";
    public const string Official="https://torchlight.xd.com/ss14pn?lang=en";
    public const string Legendaries=Host+"/api/data/v1/categories/legendaries?lang=ru";
    public const string Items=Host+"/api/data/v1/categories/items?lang=ru";
    internal static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=8000000,RecursionLimit=32};

#pragma warning disable 0649 // API projection; unneeded fields are discarded.
    sealed class CategoryId { public string id; }
    sealed class ApiCategory {
        public string format,lang,patch,version,license;
        public int formatVersion,revision;
        public CategoryId category;
        public ApiTable[] tables;
    }
    sealed class ApiTable { public string id,patch; public int version,rowCount; public ApiRow[] rows; }
    sealed class ApiRow { public string id,name; public int version; public Dictionary<string,string> names; public object data; }
#pragma warning restore 0649

    public static UniqueTable<UniqueCatalogItem> ReadUniques(string json,string etag){
        return ReadTable<UniqueCatalogItem>("legendaries","legendaries",json,etag,(row,item)=>{
            var names=(row.names??new Dictionary<string,string>()).Where(name=>new[]{"ru","en","zh","ko"}.Contains(name.Key))
                .Select(name=>name.Value).Concat(new[]{row.name});
            item.nameKeys=names.Where(name=>Rules.Text(name,180)).Select(NameKey).Distinct().OrderBy(key=>key,StringComparer.Ordinal).ToArray();
            return item.id;
        });
    }
    public static UniqueTable<UniqueCatalogBase> ReadBases(string json,string etag){
        return ReadTable<UniqueCatalogBase>("items","item-bases",json,etag,(row,item)=>item.id);
    }
    static UniqueTable<T> ReadTable<T>(string category,string tableId,string json,string etag,Func<ApiRow,T,int> getId) where T:class {
        var feed=Json.Deserialize<ApiCategory>(json);
        if(feed==null||feed.category==null||feed.category.id!=category||feed.format!="tlicompanion-gamedata-category"||
            feed.formatVersion!=1||feed.lang!="ru"||feed.license!="CC0-1.0"||feed.patch!=Patch||
            !ValidVersion(feed.version)||feed.revision<515||feed.tables==null)
            throw new InvalidDataException("Несовместимый выпуск TLI Companion для "+category+".");
        var tables=feed.tables.Where(entry=>entry!=null&&entry.id==tableId).ToArray();
        if(tables.Length!=1)throw new InvalidDataException("Таблица не найдена или повторяется: "+tableId+".");
        var table=tables[0];
        if(table.version!=1||table.patch!=feed.patch||table.rows==null||table.rows.Length!=table.rowCount||table.rows.Length>4000)
            throw new InvalidDataException("Неполная или несовместимая таблица "+tableId+".");
        var rows=table.rows.Select(row=>{
            if(row==null||row.version!=1||row.data==null)throw new InvalidDataException("Нет числовых данных строки.");
            var data=Json.ConvertToType<T>(row.data);
            if(data==null||row.id!=getId(row,data).ToString(CultureInfo.InvariantCulture))
                throw new InvalidDataException("ID строки не совпадает с её числовой записью.");
            return data;
        }).ToArray();
        return new UniqueTable<T>{patch=feed.patch,revision=feed.revision,version=feed.version,etag=etag,rows=rows};
    }
    internal static bool ValidTable<T>(UniqueTable<T> table,int minimum){
        return table.patch==Patch&&table.revision>=515&&ValidVersion(table.version)&&
            table.rows!=null&&table.rows.Length>=minimum&&table.rows.Length<=4000;
    }
    internal static bool ValidVersion(string version){
        return Rules.Text(version,64)&&version.All(c=>c>='0'&&c<='9'||c>='a'&&c<='z'||c>='A'&&c<='Z'||c=='-'||c=='.');
    }
    internal static bool ValidTypes(int[] values){return values!=null&&values.Length==4&&values.All(value=>value>0&&value<=1000);}
    internal static bool PositiveIds(int[] values,int max){return values!=null&&values.Length<=max&&values.All(value=>value>0);}
    internal static bool ValidHash(string key){return key!=null&&key.Length==64&&key.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');}
    internal static string NameKey(string name){
        string normalized=name.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        return Storage.ContentHash(Encoding.UTF8.GetBytes(normalized));
    }
}
}
