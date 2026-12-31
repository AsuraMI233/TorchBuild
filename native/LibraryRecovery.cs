using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TorchBuild {
sealed class RejectedBuild {
    public int row;
    public string json,reason;
}

sealed class LibraryRecovery {
    public string source,sha256,rootIssue;
    public RejectedBuild[] rejected;
    internal string Sidecar,SidecarHash,AccessIssue;
    internal bool Blocked;
}

static partial class Storage {
    sealed class RecoveryFile {
        public LibraryRecovery recovery;
        public Library library;
    }

    static Library OpenRecoverable(string source,Catalog catalog,bool allowWrite){
        byte[] bytes=File.ReadAllBytes(source);
        string hash=ContentHash(bytes);
        var recovery=new LibraryRecovery{source=Path.GetFileName(source),sha256=hash,
            Sidecar=source+".recovery-"+hash+".json"};
        var rejected=new List<RejectedBuild>();
        Library library=ReadEntries(FileText(bytes),catalog,rejected,out recovery.rootIssue);
        bool pending=File.Exists(recovery.Sidecar);
        if(pending){
            try{
                byte[] saved=File.ReadAllBytes(recovery.Sidecar);
                var raw=Json.DeserializeObject(FileText(saved)) as Dictionary<string,object>;
                var prior=raw!=null&&raw.ContainsKey("recovery")?Json.ConvertToType<LibraryRecovery>(raw["recovery"]):null;
                if(prior==null||prior.source!=recovery.source||prior.sha256!=hash||prior.rejected==null||
                    prior.rejected.Any(row=>row==null||row.row<1||row.json==null||row.reason==null)||!raw.ContainsKey("library"))
                    throw new InvalidDataException("Снимок восстановления не соответствует исходному файлу.");
                var pendingRejected=new List<RejectedBuild>();
                string issue;
                var working=ReadEntries(Json.Serialize(raw["library"]),catalog,pendingRejected,out issue);
                if(issue!=null)throw new InvalidDataException(issue);
                foreach(var row in prior.rejected){
                    object entry=Json.DeserializeObject(row.json);
                    AddEntry(working,catalog,pendingRejected,entry,row.row);
                }
                library=working;rejected=pendingRejected;recovery.rootIssue=prior.rootIssue;
                recovery.SidecarHash=ContentHash(saved);
            }catch(Exception e){
                if(!EntryError(e)&&!FileError(e))throw;
                recovery.Blocked=true;
                recovery.AccessIssue="Файл восстановления оставлен без изменений. "+e.Message;
            }
        }else if(recovery.rootIssue!=null&&File.Exists(source+".bak")){
            try{
                var backupRejected=new List<RejectedBuild>();
                string backupIssue;
                var backup=ReadEntries(File.ReadAllText(source+".bak"),catalog,backupRejected,out backupIssue);
                if(backupIssue==null){library=backup;rejected=backupRejected;recovery.rootIssue+=" Открыта резервная копия.";}
                else recovery.rootIssue+=" Резервная копия: "+backupIssue;
            }catch(Exception e){
                if(!FileError(e))throw;
                recovery.rootIssue+=" Резервная копия недоступна: "+e.Message;
            }
        }
        if(!pending&&recovery.rootIssue==null&&rejected.Count==0)return library;
        recovery.rejected=rejected.ToArray();
        library.Recovery=recovery;
        if(allowWrite&&!recovery.Blocked){
            try{SaveRecovery(library);}
            catch(Exception e){
                if(!FileError(e))throw;
                recovery.AccessIssue="Не удалось записать восстановление. "+e.Message;
            }
        }
        return library;
    }

    static Library ReadEntries(string text,Catalog catalog,List<RejectedBuild> rejected,out string issue){
        var library=new Library();
        issue=null;
        Dictionary<string,object> root;
        try{root=Json.DeserializeObject(text) as Dictionary<string,object>;}
        catch(Exception e){
            if(!EntryError(e))throw;
            issue="Корневой JSON не читается.";return library;
        }
        var entries=root!=null&&root.ContainsKey("builds")?root["builds"] as IList:null;
        if(entries==null){issue="В корневом JSON отсутствует массив билдов.";return library;}
        int selected=0;
        if(root.ContainsKey("current"))int.TryParse(Convert.ToString(root["current"]),out selected);
        Build current=null;
        for(int i=0;i<entries.Count;i++){
            var entry=AddEntry(library,catalog,rejected,entries[i],i+1);
            if(i==selected)current=entry;
        }
        library.current=current==null?0:library.builds.IndexOf(current);
        return library;
    }

    static Build AddEntry(Library library,Catalog catalog,List<RejectedBuild> rejected,object raw,int row){
        string json=Json.Serialize(raw);
        try{
            var build=BuildMigration.UpgradeBuild(raw,catalog);
            library.builds.Add(build);
            return build;
        }catch(Exception e){
            if(!EntryError(e))throw;
            string reason=e is KeyNotFoundException?"В текущем каталоге отсутствует запись, на которую ссылается билд.":e.Message;
            rejected.Add(new RejectedBuild{row=row,json=json,reason=reason});
            return null;
        }
    }

    static bool EntryError(Exception e){
        return e is InvalidDataException||e is ArgumentException||e is InvalidOperationException||
            e is KeyNotFoundException||e is NullReferenceException||e is FormatException||
            e is OverflowException||e is InvalidCastException||e is IndexOutOfRangeException;
    }
    static bool FileError(Exception e){
        return e is IOException||e is UnauthorizedAccessException||e is System.Security.SecurityException;
    }

    static string FileText(byte[] bytes){
        using(var reader=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true))return reader.ReadToEnd();
    }
    internal static string ContentHash(byte[] bytes){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    }

    static void CheckRecovery(LibraryRecovery recovery){
        string source=Path.Combine(Folder,recovery.source);
        if(recovery.Blocked||!File.Exists(source)||ContentHash(File.ReadAllBytes(source))!=recovery.sha256)
            throw new IOException("Исходник восстановления недоступен или изменился. Откройте библиотеку заново.");
        string sidecarHash=File.Exists(recovery.Sidecar)?ContentHash(File.ReadAllBytes(recovery.Sidecar)):null;
        if(sidecarHash!=recovery.SidecarHash)throw new IOException("Файл восстановления изменился. Откройте библиотеку заново.");
    }

    static void SaveRecovery(Library library){
        var recovery=library.Recovery;
        CheckRecovery(recovery);
        string json;
        try{json=Json.Serialize(new RecoveryFile{library=library,recovery=recovery});}
        catch(InvalidOperationException e){throw new IOException("Снимок восстановления превышает ограничения формата.",e);}
        WriteLibrary(recovery.Sidecar,json,null);
        recovery.SidecarHash=ContentHash(Encoding.UTF8.GetBytes(json));
        recovery.AccessIssue=null;
    }

    public static void Restore(Library library){
        var recovery=library.Recovery;
        if(recovery==null||recovery.rejected.Length!=0)throw new IOException("В восстановлении остались недоступные записи.");
        SaveRecovery(library);
        bool replace=recovery.source==Path.GetFileName(FileName);
        if(!replace&&File.Exists(FileName))throw new IOException("Основная библиотека уже создана другим процессом.");
        string archive=replace?FileName+".before-recovery-"+Guid.NewGuid().ToString("N")+".json":null;
        string json=Json.Serialize(library);
        if(ContentHash(Encoding.UTF8.GetBytes(json))==recovery.sha256)json+="\n";
        WriteLibrary(FileName,json,archive,replace);
        library.Recovery=null;
    }

    internal static void WriteLibrary(string path,string json,string backup,bool allowReplace=true){
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(tmp,json);
            if(allowReplace&&File.Exists(path))File.Replace(tmp,path,backup);
            else File.Move(tmp,path);
        }finally{
            if(File.Exists(tmp))File.Delete(tmp);
        }
    }
}
}
