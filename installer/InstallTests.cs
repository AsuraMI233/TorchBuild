using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;

namespace TorchBuild {
static class InstallTests {
    static void Check(bool value,string label){if(!value)throw new Exception(label);}
    static void Reject(Action action,string label){
        try{action();}catch(IOException){return;}catch(InvalidDataException){return;}
        throw new Exception("Принято ошибочное значение: "+label);
    }

    static ReleasePackage Package(Version version,Stream zip){
        zip.Position=0;
        var digest=ReleasePackage.Hash(zip);
        zip.Position=0;
        return new ReleasePackage(version,zip.Length,digest);
    }
    static void FixtureZip(Stream stream,string[] paths){
        using(var archive=new ZipArchive(stream,ZipArchiveMode.Create,true))
            foreach(var path in paths)using(var output=archive.CreateEntry(path).Open())output.WriteByte(0);
    }
    static string ReadProcessPath(Process process){
        try{return process.MainModule.FileName;}
        catch(System.ComponentModel.Win32Exception){return "";}
        catch(InvalidOperationException){return "";}
    }
    static void StopCandidate(string exe){
        foreach(var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))using(process){
            if(!String.Equals(ReadProcessPath(process),exe,StringComparison.OrdinalIgnoreCase))continue;
            if(!process.CloseMainWindow()||!process.WaitForExit(6000))
                throw new Exception("Не удалось штатно закрыть тестовый процесс.");
        }
    }
    static bool CandidateWindow(string exe){
        return SpinWait.SpinUntil(()=>{
            foreach(var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))using(process)
                if(String.Equals(ReadProcessPath(process),exe,StringComparison.OrdinalIgnoreCase)&&process.MainWindowHandle!=IntPtr.Zero&&
                    process.MainWindowTitle.StartsWith("TorchBuild 2.22",StringComparison.Ordinal))return true;
            return false;
        },7000);
    }
    static string NewRoot(){return Path.Combine(Path.GetTempPath(),"TorchBuild-D34-"+Guid.NewGuid().ToString("N"));}
    static void Run(string exe,string args){
        using(var cmd=WindowsInstall.Start(exe,args))
            Check(cmd.WaitForExit(65000)&&cmd.ExitCode==0,"Процесс завершился с ошибкой: "+Path.GetFileName(exe));
    }

    static void InputTests(string zipPath,Version next){
        var older=new Version(2,21,0);
        Check(ReleasePackage.ParseVersion("2.10.0")>ReleasePackage.ParseVersion("2.9.9"),"numeric versions");
        Check(ReleasePackage.Executable(new Version(2,22,1))=="TorchBuild-2.22.1.exe","patch executable");
        foreach(string value in new[]{"2.22","02.22.0","2.22.0-beta","../2.22.0","2147483648.0.0"})
            Reject(()=>ReleasePackage.ParseVersion(value),value);
        foreach(string value in new[]{"https://api.github.com/a","https://github.com/x","https://release-assets.githubusercontent.com/a?t=1"})
            Check(ReleasePackage.DownloadHost(new Uri(value)),value);
        foreach(string value in new[]{"http://github.com","https://api.github.com.evil.test","https://other.githubusercontent.com",
            "https://github.com:8443","https://a@github.com","https://github.com/#a"})
            Check(!ReleasePackage.DownloadHost(new Uri(value)),value);
        using(var zip=File.OpenRead(zipPath)){
            var package=Package(next,zip);
            string json="{\"tag_name\":\"v"+next+"\",\"draft\":false,\"prerelease\":false,\"assets\":[{"+
                "\"name\":\""+ReleasePackage.Archive(next)+"\",\"state\":\"uploaded\",\"id\":12,\"size\":"+zip.Length+
                ",\"digest\":\"sha256:"+package.Digest+"\"}]}";
            Check(ReleasePackage.ReadLatest(json,next)==null&&ReleasePackage.ReadLatest(json,older).Id==12,"latest contract");
            Reject(()=>ReleasePackage.ReadLatest(json.Replace("sha256:",""),older),"missing digest");
            Reject(()=>ReleasePackage.ReadLatest(json.Replace("uploaded","new"),older),"asset state");
            Reject(()=>ReleasePackage.ReadLatest(json.Replace("prerelease\":false","prerelease\":true"),older),"pre-release");
            Reject(()=>new ReleasePackage(next,zip.Length,new string('0',64)).Verify(zip),"wrong digest");
            Reject(()=>new ReleasePackage(next,ReleasePackage.ZipLimit+1,package.Digest),"ZIP size cap");
            using(var interrupted=new MemoryStream(new byte[64]))Reject(()=>package.Verify(interrupted),"short response");
            using(var oversized=new MemoryStream(new byte[65]))
            using(var destination=new MemoryStream())
                Reject(()=>ReleasePackage.Transfer(oversized,destination,64,CancellationToken.None).GetAwaiter().GetResult(),"response limit");
        }
        foreach(string path in new[]{"../heroes.sqlite","data/patches.sqlite","DATA/heroes.sqlite"}){
            using(var bad=new MemoryStream()){
                FixtureZip(bad,new[]{ReleasePackage.Executable(next),ReleasePackage.Dll,path,"data/patches.sqlite"});
                var test=Package(next,bad);
                Reject(()=>test.Extract(bad,NewRoot()),path);
            }
        }
        Console.WriteLine("OK version, latest asset, HTTPS redirect hosts, SHA-256, short/oversized transfer, ZIP traversal/duplicate/case");
    }

    static void Seed(WindowsInstall install,string previousPath,Version previous,string launcher){
        string folder=Path.GetDirectoryName(install.Exe(previous));
        Directory.CreateDirectory(Path.Combine(folder,"data"));
        foreach(var file in ReleasePackage.Files(previous))
            File.Copy(Path.Combine(previousPath,file),Path.Combine(folder,file));
        string root=Path.GetDirectoryName(install.LauncherPath);
        File.Copy(launcher,install.LauncherPath);
        File.WriteAllText(Path.Combine(root,"current.json"),"{\"current\":\""+previous+"\",\"previous\":null}");
    }

    [STAThread] static void Main(string[] args){
        if(args.Length==1&&(args[0]=="--latest"||args[0]=="--download")){
            var latest=ReleasePackage.Latest(new Version(0,0,0)).GetAwaiter().GetResult();
            Console.WriteLine("OK live latest v{0}  asset {1}  {2} bytes  sha256:{3}",latest.Version,latest.Id,latest.Size,latest.Digest);
            if(args[0]=="--latest")return;
            string file=Path.Combine(Path.GetTempPath(),"TorchBuild-update-"+Guid.NewGuid().ToString("N")+".zip");
            try{
                latest.Download(file).GetAwaiter().GetResult();
                Console.WriteLine("OK live GitHub asset download and SHA-256");
            }finally{if(File.Exists(file))File.Delete(file);}
            return;
        }
        if(args.Length==2&&args[0]=="--wait-test"){
            using(var stop=EventWaitHandle.OpenExisting(args[1]))stop.WaitOne(12000);
            return;
        }
        string setup=args[0],zipPath=args[1],previousPath=args[2];
        var previous=new Version(2,21,0);
        var next=new Version(2,22,0);
        InputTests(zipPath,next);

        string fresh=NewRoot();
        var clean=new WindowsInstall(fresh);
        Run(setup,"--isolated-test "+WindowsInstall.Quote(fresh));
        Check(clean.Current()==next&&clean.Previous()==null&&File.Exists(clean.LauncherPath)&&CandidateWindow(clean.Exe(next)),
            "standalone Setup, state and real WPF ready");
        StopCandidate(clean.Exe(next));
        string shortcut=Path.Combine(fresh,"TorchBuild.lnk");
        ShellInstall.WriteShortcut(shortcut,clean.LauncherPath);
        Check(File.Exists(shortcut)&&new FileInfo(shortcut).Length>0,"Windows shortcut in temporary folder");
        File.Delete(shortcut);
        Environment.SetEnvironmentVariable(WindowsInstall.LibraryOverride,fresh);
        Run(clean.LauncherPath,"");
        Check(CandidateWindow(clean.Exe(next)),"normal Launcher WPF");
        StopCandidate(clean.Exe(next));

        string upgradedRoot=NewRoot();
        Environment.SetEnvironmentVariable(WindowsInstall.LibraryOverride,upgradedRoot);
        var upgrade=new WindowsInstall(upgradedRoot);
        Seed(upgrade,previousPath,previous,clean.LauncherPath);
        string library=Path.Combine(upgradedRoot,"library");
        Directory.CreateDirectory(library);
        string marker=Path.Combine(library,"keep.txt");
        File.WriteAllText(marker,"isolated data");
        string legacy=Path.Combine(library,"builds-v5.json");
        const string savedLibrary="{\"builds\":[],\"current\":0}";
        File.WriteAllText(legacy,savedLibrary);
        string state=Path.Combine(upgradedRoot,"current.json");
        string original=File.ReadAllText(state);
        using(var hold=upgrade.Lock()){
            bool denied=false;
            var parallel=new Thread(()=>{try{using(upgrade.Lock()){} }catch(IOException){denied=true;}});
            parallel.Start();parallel.Join();
            Check(denied,"exclusive installation transaction");
        }
        var eventName=WindowsInstall.Signal(Guid.NewGuid().ToString("N"),"wait-test");
        var testExe=Assembly.GetExecutingAssembly().Location;
        using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,eventName))
        using(var prior=WindowsInstall.Start(testExe,"--wait-test "+eventName)){
            var timer=Stopwatch.StartNew();
            var release=new Thread(()=>{Thread.Sleep(400);stop.Set();});
            release.Start();
            WindowsInstall.WaitForExit(prior.Id,prior.StartTime.ToUniversalTime().Ticks,testExe);
            release.Join();
            Check(prior.HasExited&&timer.ElapsedMilliseconds>=300,"Launcher waits for the identified process");
        }
        using(var zip=File.OpenRead(zipPath)){
            var package=Package(next,zip);
            using(var running=new Mutex(true,WindowsInstall.AppMutex+".Test."+Path.GetFileName(upgradedRoot))){
                Reject(()=>upgrade.Install(package,zip,null,null,TimeSpan.FromSeconds(6)),"candidate did not signal");
            }
            Check(File.ReadAllText(state)==original&&File.Exists(upgrade.Exe(previous))&&!File.Exists(upgrade.Exe(next)),
                "readiness failure keeps original pointer and version");

            var wrongVersion=new Version(2,22,1);
            using(var bad=new MemoryStream()){
                using(var archive=new ZipArchive(bad,ZipArchiveMode.Create,true))
                foreach(string file in ReleasePackage.Files(previous)){
                    string name=file==ReleasePackage.Executable(previous)?ReleasePackage.Executable(wrongVersion):file;
                    using(var output=archive.CreateEntry(name).Open())
                    using(var input=File.OpenRead(Path.Combine(previousPath,file)))input.CopyTo(output);
                }
                Reject(()=>Package(wrongVersion,bad).Extract(bad,Path.Combine(fresh,"bad-version")),"exe version");
                foreach(string file in ReleasePackage.Files(wrongVersion))File.Delete(Path.Combine(fresh,"bad-version",file));
                Directory.Delete(Path.Combine(fresh,"bad-version","data"));
                Directory.Delete(Path.Combine(fresh,"bad-version"));
            }
            string download=Path.Combine(Path.GetTempPath(),"TorchBuild-update-"+Guid.NewGuid().ToString("N")+".zip");
            File.Copy(zipPath,download);
            using(var process=Process.GetCurrentProcess()){
                WindowsInstall.WaitForExit(process.Id,process.StartTime.ToUniversalTime().Ticks-1,null);
                Run(upgrade.LauncherPath,"--update "+WindowsInstall.Quote(download)+" "+next+" "+package.Size+" "+package.Digest+" "+
                    process.Id+" "+(process.StartTime.ToUniversalTime().Ticks-1));
            }
            Check(upgrade.Current()==next&&upgrade.Previous()==previous&&File.Exists(upgrade.Exe(previous))&&
                !File.Exists(download)&&File.ReadAllText(marker)=="isolated data"&&CandidateWindow(upgrade.Exe(next)),
                "2.21 to 2.22 update, previous and library preserved");
            Check(File.ReadAllText(legacy)==savedLibrary&&Directory.GetFiles(library).Length==2,
                "candidate did not write or migrate the isolated library");
        }
        StopCandidate(upgrade.Exe(next));
        upgrade.RemoveFiles();
        Check(File.Exists(marker)&&!File.Exists(upgrade.LauncherPath)&&!File.Exists(state),"removal leaves isolated library");
        clean.RemoveFiles();
        Console.WriteLine("OK isolated Setup and Launcher WPF, lock, rollback, FileVersion, 2.21 to 2.22 and removal");
    }
}
}
