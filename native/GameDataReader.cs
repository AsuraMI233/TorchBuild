using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TorchBuild {
class GameDataSnapshot {
    public string Id, Patch, Lang, Source, License, Notice, RawHash;
    public int Revision, Traits, Memories;
}

class GameDataEntry {
    public string Kind, Data;
    public int Id, GroupId, Unlock;
}

// Read-only SQLite access for the two offline catalogs.
sealed class SqliteReader : IDisposable {
    const string Library="winsqlite3.dll";
    const int Row=100, Done=101, ReadOnly=1;
    IntPtr db;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int length,out IntPtr stmt,IntPtr tail);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_bind_text(IntPtr stmt,int index,byte[] value,int length,IntPtr destroy);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_step(IntPtr stmt);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_finalize(IntPtr stmt);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_column_int(IntPtr stmt,int column);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr sqlite3_column_text(IntPtr stmt,int column);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_column_bytes(IntPtr stmt,int column);

    public SqliteReader(string path,int applicationId,string name){
        if(!File.Exists(path))throw new FileNotFoundException("Отсутствует "+name+".",path);
        try{
            int rc=sqlite3_open_v2(Utf8(Path.GetFullPath(path)),out db,ReadOnly,IntPtr.Zero);
            Check(rc);
            if(Query("PRAGMA application_id",s=>Integer(s,0))[0]!=applicationId||
                Query("PRAGMA user_version",s=>Integer(s,0))[0]!=1)
                throw new InvalidDataException("Неподдерживаемый формат · "+name+".");
        }catch{
            Dispose();
            throw;
        }
    }

    static byte[] Utf8(string text){return Encoding.UTF8.GetBytes(text+"\0");}

    static string ReadUtf8(IntPtr address,int length){
        if(length==0||address==IntPtr.Zero)return "";
        if(length<0||length>65536)throw new InvalidDataException("Слишком длинное значение в каталоге.");
        var bytes=new byte[length];
        Marshal.Copy(address,bytes,0,length);
        return Encoding.UTF8.GetString(bytes);
    }

    public static string Text(IntPtr s,int column){
        IntPtr address=sqlite3_column_text(s,column);
        return ReadUtf8(address,sqlite3_column_bytes(s,column));
    }

    public static int Integer(IntPtr s,int column){return sqlite3_column_int(s,column);}

    void Check(int rc){
        if(rc==0)return;
        IntPtr message=db==IntPtr.Zero?IntPtr.Zero:sqlite3_errmsg(db);
        int length=0;
        if(message!=IntPtr.Zero)while(length<1024&&Marshal.ReadByte(message,length)!=0)length++;
        throw new InvalidDataException("SQLite "+rc+" "+ReadUtf8(message,length));
    }

    public List<T> Query<T>(string sql,Func<IntPtr,T> get,params string[] values){
        if(db==IntPtr.Zero)throw new ObjectDisposedException("SqliteReader");
        IntPtr stmt=IntPtr.Zero;
        try{
            Check(sqlite3_prepare_v2(db,Utf8(sql),-1,out stmt,IntPtr.Zero));
            for(int i=0;i<values.Length;i++){
                var bytes=Utf8(values[i]);
                Check(sqlite3_bind_text(stmt,i+1,bytes,bytes.Length-1,new IntPtr(-1)));
            }
            var result=new List<T>();
            int rc;
            while((rc=sqlite3_step(stmt))==Row)result.Add(get(stmt));
            if(rc!=Done)Check(rc);
            return result;
        }finally{if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);}
    }

    public void Dispose(){
        if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}
    }
}

sealed class GameDataReader : IDisposable {
    readonly SqliteReader db;
    public static string DefaultPath {
        get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","heroes.sqlite");}
    }

    public GameDataReader(string path){db=new SqliteReader(path,0x544C4931,"каталог героев");}

    static int Number(IntPtr statement,int column){return SqliteReader.Integer(statement,column);}
    static string Text(IntPtr statement,int column){return SqliteReader.Text(statement,column);}

    public GameDataSnapshot Active(){
        var values=db.Query(@"SELECT s.id,s.patch,s.revision,s.lang,s.source,s.license,s.names_notice,s.raw_sha256,
             (SELECT count(*) FROM records r WHERE r.snapshot_id=s.id AND r.kind='hero-traits'),
             (SELECT count(*) FROM records r WHERE r.snapshot_id=s.id AND r.kind='memories')
             FROM activation a JOIN snapshots s ON s.id=a.snapshot_id ORDER BY a.seq DESC LIMIT 1",
             s=>new GameDataSnapshot{Id=Text(s,0),Patch=Text(s,1),Revision=Number(s,2),
                 Lang=Text(s,3),Source=Text(s,4),License=Text(s,5),Notice=Text(s,6),RawHash=Text(s,7),
                 Traits=Number(s,8),Memories=Number(s,9)});
        if(values.Count==0)throw new InvalidDataException("В каталоге нет активного снимка.");
        return values[0];
    }

    public List<GameDataEntry> Search(string snapshot,string kind,string prefix){
        if(prefix==null||prefix.Length>10)throw new ArgumentException("Введите до 10 цифр ID.");
        foreach(char digit in prefix)if(digit<'0'||digit>'9')throw new ArgumentException("Поиск принимает только цифры ID.");
        return db.Query(@"SELECT kind,id,group_id,unlock_level,data_json FROM records
            WHERE snapshot_id=?1 AND (?2='' OR kind=?2)
            AND (CAST(id AS TEXT) LIKE ?3 OR CAST(group_id AS TEXT) LIKE ?3)
            ORDER BY kind,id LIMIT 80",
            s=>new GameDataEntry{Kind=Text(s,0),Id=Number(s,1),GroupId=Number(s,2),
                Unlock=Number(s,3),Data=Text(s,4)},snapshot,kind,prefix+"%");
    }

    public void Dispose(){db.Dispose();}
}
}
