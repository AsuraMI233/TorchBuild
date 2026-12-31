using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace TorchBuild {
internal sealed class WindowsInstall {
    internal const string Launcher="Launcher.exe";
    internal const string ReadyFlag="--install-ready";
    internal const string LibraryOverride="TORCHBUILD_ISOLATED_LIBRARY";
    internal const string AppMutex=@"Local\TorchBuild.Native.2";
    internal static string DefaultRoot{
        get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","TorchBuild");}
    }

    readonly string root,versions,pointer;
    internal WindowsInstall(string folder){
        root=Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        versions=Path.Combine(root,"versions");
        pointer=Path.Combine(root,"current.json");
    }

    internal static WindowsInstall FromExecutable(string exe,Version version){
        var folder=Path.GetDirectoryName(Path.GetFullPath(exe));
        var parent=Path.GetDirectoryName(folder);
        if(parent==null||Path.GetDirectoryName(parent)==null||
            !String.Equals(Path.GetFileName(parent),"versions",StringComparison.OrdinalIgnoreCase)||
            !String.Equals(Path.GetFileName(folder),version.ToString(),StringComparison.Ordinal)||
            !String.Equals(Path.GetFileName(exe),ReleasePackage.Executable(version),StringComparison.OrdinalIgnoreCase))
            return null;
        var install=new WindowsInstall(Path.GetDirectoryName(parent));
        return File.Exists(install.LauncherPath)&&install.Current()==version?install:null;
    }
    internal string LauncherPath{get{return Path.Combine(root,Launcher);}}
    internal string Exe(Version version){return Path.Combine(versions,version.ToString(),ReleasePackage.Executable(version));}
    internal static string Signal(string token,string name){return @"Local\TorchBuild.Install."+token+"."+name;}
    internal static string IsolatedRoot(string value){
        string full=Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar);
        Guid token;
        var name=Path.GetFileName(full);
        if(!String.Equals(Path.GetDirectoryName(full),Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)||
            !name.StartsWith("TorchBuild-D34-",StringComparison.Ordinal)||
            !Guid.TryParseExact(name.Substring("TorchBuild-D34-".Length),"N",out token))
            throw new InvalidDataException("Тестовый корень должен быть отдельной папкой TorchBuild-D34-GUID в TEMP.");
        CheckPath(full);
        return full;
    }

    internal static string DownloadPath(string value){
        string full=Path.GetFullPath(value);
        var name=Path.GetFileNameWithoutExtension(full);
        Guid token;
        if(!String.Equals(Path.GetDirectoryName(full),Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)||
            Path.GetExtension(full)!=".zip"||!name.StartsWith("TorchBuild-update-",StringComparison.Ordinal)||
            !Guid.TryParseExact(name.Substring("TorchBuild-update-".Length),"N",out token))
            throw new InvalidDataException("Некорректный путь временного ZIP.");
        CheckPath(full);
        return full;
    }

    internal static string Quote(string arg){
        if(arg.Contains("\"")||arg.EndsWith("\\",StringComparison.Ordinal))
            throw new ArgumentException("Недопустимый аргумент процесса.");
        return "\""+arg+"\"";
    }
    internal static Process Start(string exe,string args){
        return Process.Start(new ProcessStartInfo(exe,args){
            UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)
        });
    }

    sealed class InstallLock : IDisposable {
        readonly Mutex mutex;
        internal InstallLock(string name){
            mutex=new Mutex(false,name);
            try{
                if(!mutex.WaitOne(0)){
                    mutex.Dispose();
                    throw new IOException("Установка или обновление TorchBuild уже выполняется.");
                }
            }catch(AbandonedMutexException){}
        }
        public void Dispose(){mutex.ReleaseMutex();mutex.Dispose();}
    }
    internal IDisposable Lock(){
        using(var path=new MemoryStream(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))
            return new InstallLock(@"Global\TorchBuild.Install."+ReleasePackage.Hash(path));
    }

    static void CheckPath(string path){
        if((File.Exists(path)||Directory.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Установка не работает с перенаправленными путями.");
    }
    internal Version Current(){return ReadState("current");}
    internal Version Previous(){return ReadState("previous");}
    Version ReadState(string key){
        CheckPath(root);CheckPath(pointer);
        var file=new FileInfo(pointer);
        if(!file.Exists)return null;
        using(var stream=new FileStream(pointer,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        using(var reader=new StreamReader(stream,Encoding.UTF8)){
            if(stream.Length>4096)throw new InvalidDataException("Файл текущей версии повреждён.");
            Dictionary<string,string> state;
            try{state=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(reader.ReadToEnd());}
            catch(ArgumentException error){throw new InvalidDataException("Файл текущей версии повреждён.",error);}
            catch(InvalidOperationException error){throw new InvalidDataException("Файл текущей версии повреждён.",error);}
            string value;
            if(state==null||!state.TryGetValue(key,out value)||(key=="current"&&value==null))
                throw new InvalidDataException("Файл текущей версии повреждён.");
            return value==null?null:ReleasePackage.ParseVersion(value);
        }
    }
    void Activate(Version version,Version previous){
        string temporary=pointer+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            var state=new JavaScriptSerializer().Serialize(new{current=version.ToString(),previous=previous==null?null:previous.ToString()});
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var bytes=Encoding.UTF8.GetBytes(state);
                output.Write(bytes,0,bytes.Length);
                output.Flush(true);
            }
            if(File.Exists(pointer))File.Replace(temporary,pointer,null);
            else File.Move(temporary,pointer);
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    internal void Install(ReleasePackage package,Stream zip,Stream launcher,Action waitForOld,TimeSpan timeout){
        using(Lock()){
            var previous=Current();
            if(previous!=null&&package.Version<=previous)
                throw new InvalidOperationException("Этот выпуск уже установлен или старее текущего.");
            CheckPath(versions);CheckPath(LauncherPath);
            var folder=Path.GetDirectoryName(Exe(package.Version));
            if(Directory.Exists(folder)||File.Exists(folder))
                throw new IOException("Папка версии уже существует. Закройте её процессы и повторите установку после проверки папки.");
            string stage=Path.Combine(versions,".stage-"+Guid.NewGuid().ToString("N"));
            string preparedLauncher=Path.Combine(root,".launcher-"+Guid.NewGuid().ToString("N"));
            bool moved=false,active=false,newLauncher=false;
            try{
                package.Extract(zip,stage);
                if(!File.Exists(LauncherPath)){
                    if(launcher==null)throw new IOException("Launcher.exe отсутствует.");
                    using(var output=new FileStream(preparedLauncher,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        launcher.CopyTo(output);
                    File.Move(preparedLauncher,LauncherPath);
                    newLauncher=true;
                }
                if(waitForOld!=null)waitForOld();
                Directory.Move(stage,folder);moved=true;
                var token=Guid.NewGuid().ToString("N");
                using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(token,"ready")))
                using(var commit=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(token,"commit")))
                using(var candidate=Start(Exe(package.Version),ReadyFlag+" "+token)){
                    try{
                        var deadline=Stopwatch.StartNew();
                        while(!ready.WaitOne(100)){
                            if(candidate.HasExited||deadline.Elapsed>=timeout)
                                throw new IOException("Новая версия не подтвердила запуск.");
                        }
                        if(candidate.HasExited)throw new IOException("Новая версия завершилась при запуске.");
                        Activate(package.Version,previous);
                        active=true;
                        commit.Set();
                    }finally{
                        if(!active&&!candidate.HasExited){candidate.Kill();candidate.WaitForExit(5000);}
                    }
                }
            }finally{
                DeleteVersion(stage,package.Version);
                if(moved&&!active)DeleteVersion(folder,package.Version);
                if(newLauncher&&!active)File.Delete(LauncherPath);
                if(File.Exists(preparedLauncher))File.Delete(preparedLauncher);
            }
        }
    }

    internal void Launch(Version previous=null){
        using(Lock()){
            var current=Current();
            if(previous!=null&&current!=previous)return;
            if(current==null)throw new IOException("TorchBuild ещё не установлен.");
            CheckPath(versions);CheckPath(Path.GetDirectoryName(Exe(current)));CheckPath(Exe(current));
            string exe=Exe(current);
            if(previous!=null&&IsRunning(exe))return;
            using(Start(exe,"")){}
        }
    }

    static bool IsRunning(string exe){
        var processes=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
        try{
            foreach(var process in processes){
                try{
                    if(!process.HasExited&&String.Equals(process.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase))return true;
                }catch(InvalidOperationException){}
                catch(System.ComponentModel.Win32Exception){}
            }
            return false;
        }finally{
            foreach(var process in processes)process.Dispose();
        }
    }

    static void DeleteVersion(string folder,Version version){
        if(!Directory.Exists(folder))return;
        CheckPath(folder);
        var data=Path.Combine(folder,"data");
        CheckPath(data);
        foreach(var name in ReleasePackage.Files(version)){
            var file=Path.Combine(folder,name.Replace('/','\\'));
            if(File.Exists(file))File.Delete(file);
        }
        DeleteEmpty(data);
        DeleteEmpty(folder);
    }
    static void DeleteEmpty(string folder){
        if(Directory.Exists(folder)&&Directory.GetFileSystemEntries(folder).Length==0)Directory.Delete(folder);
    }
    internal void RemoveFiles(Action check=null,Action finish=null){
        using(Lock()){
            CheckPath(root);CheckPath(versions);
            if(check!=null)check();
            if(Directory.Exists(versions))foreach(var folder in Directory.GetDirectories(versions)){
                Version version;
                try{version=ReleasePackage.ParseVersion(Path.GetFileName(folder));}
                catch(InvalidDataException){continue;}
                DeleteVersion(folder,version);
            }
            File.Delete(pointer);File.Delete(LauncherPath);
            DeleteEmpty(versions);DeleteEmpty(root);
            if(finish!=null)finish();
        }
    }

    internal static int ProcessId(string value){
        int id;
        if(!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out id)||id<=0)
            throw new InvalidDataException("Некорректный ID закрываемого процесса.");
        return id;
    }
    internal static void WaitForExit(int id,long started,string expectedExe){
        Process old;
        try{old=Process.GetProcessById(id);}
        catch(ArgumentException){return;}
        using(old){
            try{
                if(old.StartTime.ToUniversalTime().Ticks!=started)return;
                if(expectedExe!=null&&!String.Equals(old.MainModule.FileName,expectedExe,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Процесс не соответствует установленной версии.");
            }catch(InvalidOperationException){if(old.HasExited)return;throw;}
            if(!old.WaitForExit(20000))throw new IOException("Дождитесь закрытия текущего TorchBuild и повторите обновление.");
        }
    }
}
}
