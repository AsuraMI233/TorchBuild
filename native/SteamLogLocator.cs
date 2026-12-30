using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace TorchBuild {
static class SteamLogLocator {
    const string AppId="1974050";
    const string SteamKey=@"Software\Valve\Steam";
    internal const string LogName="UE_game.log";
    internal static readonly string LogRelative=Path.Combine("UE_game","TorchLight","Saved","Logs",LogName);

    public static string Find(){
        var roots=new[]{
            RegistryPath(RegistryHive.CurrentUser,RegistryView.Default,"SteamPath"),
            RegistryPath(RegistryHive.LocalMachine,RegistryView.Registry32,"InstallPath"),
            RegistryPath(RegistryHive.LocalMachine,RegistryView.Registry64,"InstallPath")
        };
        return Find(roots);
    }

    internal static string Find(IEnumerable<string> roots){
        var checkedLibraries=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in roots.Select(LocalPath).Where(path=>path!=null).Distinct(StringComparer.OrdinalIgnoreCase)){
            foreach(var library in Libraries(root).Where(checkedLibraries.Add)){
                string apps=Path.Combine(library,"steamapps");
                var manifest=Read(Path.Combine(apps,"appmanifest_"+AppId+".acf"));
                var app=manifest==null?null:manifest.Get("AppState");
                if(app==null||app.GetText("appid")!=AppId)continue;
                string install=app.GetText("installdir");
                if(string.IsNullOrWhiteSpace(install)||install=="."||install==".."||install.EndsWith(".")||
                    install.EndsWith(" ")||install.IndexOfAny(Path.GetInvalidFileNameChars())>=0)continue;
                string log=Path.Combine(apps,"common",install,LogRelative);
                if(File.Exists(log))return log;
            }
        }
        return null;
    }

    internal static string LocalPath(string path){
        if(string.IsNullOrWhiteSpace(path)||path.Length<3||!char.IsLetter(path[0])||path[1]!=':'||
            (path[2]!='\\'&&path[2]!='/'))return null;
        try{return Path.GetFullPath(path);}
        catch(ArgumentException){return null;}
        catch(NotSupportedException){return null;}
        catch(PathTooLongException){return null;}
        catch(SecurityException){return null;}
    }

    static IEnumerable<string> Libraries(string root){
        yield return root;
        var file=Read(Path.Combine(root,"steamapps","libraryfolders.vdf"));
        var folders=file==null?null:file.Get("libraryfolders");
        if(folders==null||folders.Fields==null)yield break;
        foreach(var entry in folders.Fields){
            int index;
            if(!int.TryParse(entry.Key,out index)||index<0)continue;
            string path=LocalPath(entry.Value.Text??entry.Value.GetText("path"));
            if(path!=null)yield return path;
        }
    }

    static string RegistryPath(RegistryHive hive,RegistryView view,string value){
        try{
            using(var baseKey=RegistryKey.OpenBaseKey(hive,view))
            using(var key=baseKey.OpenSubKey(SteamKey))
                return key==null?null:key.GetValue(value) as string;
        }catch(UnauthorizedAccessException){return null;}
        catch(SecurityException){return null;}
        catch(IOException){return null;}
    }

    static Vdf Read(string path){
        const int maxSize=4*1024*1024;
        try{
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(file.Length>maxSize)return null;
                using(var reader=new StreamReader(file)){
                    var buffer=new char[file.Length+1];
                    int count=reader.ReadBlock(buffer,0,buffer.Length);
                    if(count==buffer.Length||reader.Peek()!=-1)return null;
                    int position=0;
                    return Block(new string(buffer,0,count),ref position,0);
                }
            }
        }catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
        catch(SecurityException){return null;}
        catch(ArgumentException){return null;}
        catch(FormatException){return null;}
    }

    sealed class Vdf {
        public string Text;
        public Dictionary<string,Vdf> Fields;
        public Vdf Get(string key){
            Vdf result;
            return Fields!=null&&Fields.TryGetValue(key,out result)?result:null;
        }
        public string GetText(string key){
            var value=Get(key);
            return value==null?null:value.Text;
        }
    }

    static Vdf Block(string text,ref int position,int depth){
        if(depth>16)throw new FormatException();
        var pairs=new Dictionary<string,Vdf>(StringComparer.OrdinalIgnoreCase);
        while(true){
            SkipSpace(text,ref position);
            if(position==text.Length||text[position]=='}'){
                if((position==text.Length)!=(depth==0))throw new FormatException();
                if(depth!=0)position++;
                return new Vdf{Fields=pairs};
            }
            string key=Quoted(text,ref position);
            SkipSpace(text,ref position);
            if(position==text.Length||pairs.ContainsKey(key))throw new FormatException();
            if(text[position]=='{'){position++;pairs.Add(key,Block(text,ref position,depth+1));}
            else pairs.Add(key,new Vdf{Text=Quoted(text,ref position)});
        }
    }

    static void SkipSpace(string text,ref int position){
        while(position<text.Length){
            if(char.IsWhiteSpace(text[position]))position++;
            else if(position+1<text.Length&&text[position]=='/'&&text[position+1]=='/'){
                while(position<text.Length&&text[position]!='\n')position++;
            }else break;
        }
    }

    static string Quoted(string text,ref int position){
        if(position==text.Length||text[position++]!='"')throw new FormatException();
        var value=new StringBuilder();
        while(position<text.Length){
            char current=text[position++];
            if(current=='"')return value.ToString();
            if(current=='\\'&&position<text.Length&&(text[position]=='\\'||text[position]=='"'))current=text[position++];
            value.Append(current);
        }
        throw new FormatException();
    }
}
}
