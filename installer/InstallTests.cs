using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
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
    static Process CandidateProcess(string exe){
        string name=Path.GetFileNameWithoutExtension(exe);
        foreach(var process in Process.GetProcessesByName(name)){
            if(String.Equals(ReadProcessPath(process),exe,StringComparison.OrdinalIgnoreCase)&&process.MainWindowHandle!=IntPtr.Zero&&
                process.MainWindowTitle.StartsWith(name.Replace('-', ' '),StringComparison.Ordinal))return process;
            process.Dispose();
        }
        return null;
    }
    static bool CandidateWindow(string exe){
        return SpinWait.SpinUntil(()=>{using(var process=CandidateProcess(exe))return process!=null;},7000);
    }
    static string NewRoot(){return Path.Combine(Path.GetTempPath(),"TorchBuild-D34-"+Guid.NewGuid().ToString("N"));}
    static void Run(string exe,string args){
        using(var cmd=WindowsInstall.Start(exe,args))
            Check(cmd.WaitForExit(65000)&&cmd.ExitCode==0,"Процесс завершился с ошибкой: "+Path.GetFileName(exe));
    }

    static void InputTests(string zipPath,Version older,Version next){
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

    static void CheckInstalledZip(WindowsInstall install,Version version,string zipPath){
        string folder=Path.GetDirectoryName(install.Exe(version));
        using(var input=File.OpenRead(zipPath))
        using(var zip=new ZipArchive(input,ZipArchiveMode.Read))
            foreach(var file in ReleasePackage.Files(version))
                using(var entry=zip.GetEntry(file).Open())
                using(var installed=File.OpenRead(Path.Combine(folder,file)))
                    Check(ReleasePackage.Hash(entry)==ReleasePackage.Hash(installed),"installed file matches ZIP: "+file);
    }

    static void CheckRestartAfterRejectedUpdate(WindowsInstall install,Version current){
        string exe=install.Exe(current);
        var target=new Version(current.Major,current.Minor,current.Build+1);
        string download=Path.Combine(Path.GetTempPath(),"TorchBuild-update-"+Guid.NewGuid().ToString("N")+".zip");
        try{
            ReleasePackage package;
            using(var zip=new FileStream(download,FileMode.CreateNew,FileAccess.ReadWrite)){
                using(var archive=new ZipArchive(zip,ZipArchiveMode.Create,true))
                foreach(string file in ReleasePackage.Files(target)){
                    using(var output=archive.CreateEntry(file).Open()){
                        if(file==ReleasePackage.Executable(target))using(var input=File.OpenRead(exe))input.CopyTo(output);
                        else output.WriteByte(0);
                    }
                }
                package=Package(target,zip);
            }
            int oldId;
            using(var old=CandidateProcess(exe)){
                Check(old!=null,"previous WPF is running");
                oldId=old.Id;
                string args="--update "+WindowsInstall.Quote(download)+" "+target+" "+package.Size+" "+package.Digest+" "+
                    oldId+" "+old.StartTime.ToUniversalTime().Ticks;
                using(var launcher=WindowsInstall.Start(install.LauncherPath,args)){
                    launcher.WaitForExit(1500);
                    Check(old.CloseMainWindow()&&old.WaitForExit(6000),"previous WPF closes normally during update");
                    Check(launcher.WaitForExit(25000)&&launcher.ExitCode==1,"wrong FileVersion rejects the update");
                }
            }
            Check(install.Current()==current&&install.Previous()==null&&!File.Exists(install.Exe(target))&&
                !File.Exists(download)&&CandidateWindow(exe),"failed update reopens the unchanged WPF installation");
            using(var restored=CandidateProcess(exe))
            using(var unrelated=Process.GetCurrentProcess()){
                Check(restored.Id!=oldId,"Launcher restarted the previous WPF");
                string args="--update "+WindowsInstall.Quote(download)+" "+target+" "+package.Size+" "+package.Digest+" "+
                    unrelated.Id+" "+unrelated.StartTime.ToUniversalTime().Ticks;
                using(var launcher=WindowsInstall.Start(install.LauncherPath,args))
                    Check(launcher.WaitForExit(6000)&&launcher.ExitCode==1,"recovery refuses an unrelated running process");
                args="--update "+WindowsInstall.Quote(download)+" "+target+" "+package.Size+" "+package.Digest+" "+
                    unrelated.Id+" "+(unrelated.StartTime.ToUniversalTime().Ticks-1);
                using(var launcher=WindowsInstall.Start(install.LauncherPath,args))
                    Check(launcher.WaitForExit(6000)&&launcher.ExitCode==1,"failed update with an expired identity reports failure");
                using(var stillRunning=CandidateProcess(exe))
                    Check(stillRunning!=null&&stillRunning.Id==restored.Id,"recovery leaves the operating WPF alone");
                int running=0;
                foreach(var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))using(process)
                    if(String.Equals(ReadProcessPath(process),exe,StringComparison.OrdinalIgnoreCase))running++;
                Check(running==1,"rollback does not start a duplicate installed WPF");
            }
            Console.WriteLine("OK audit: wrong FileVersion waits for previous WPF and restarts it");
        }finally{if(File.Exists(download))File.Delete(download);}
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
        string setup=args[0],zipPath=args[1],previousSetup=args[2],previousZip=args[3];
        var previous=new Version(2,22,0);
        var next=new Version(2,22,1);
        InputTests(zipPath,previous,next);

        string fresh=NewRoot();
        var clean=new WindowsInstall(fresh);
        Run(setup,"--isolated-test "+WindowsInstall.Quote(fresh));
        Check(clean.Current()==next&&clean.Previous()==null&&File.Exists(clean.LauncherPath)&&CandidateWindow(clean.Exe(next)),
            "standalone Setup, state and real WPF ready");
        var assemblyVersion=new Version(next.Major,next.Minor,next.Build,0);
        Check(AssemblyName.GetAssemblyName(clean.Exe(next)).Version==assemblyVersion&&
            FileVersionInfo.GetVersionInfo(clean.Exe(next)).FileVersion==assemblyVersion.ToString(),"assembly and file versions");
        CheckInstalledZip(clean,next,zipPath);
        StopCandidate(clean.Exe(next));
        string shortcut=Path.Combine(fresh,"TorchBuild.lnk");
        ShellInstall.WriteShortcut(shortcut,clean.LauncherPath);
        Check(File.Exists(shortcut)&&new FileInfo(shortcut).Length>0,"Windows shortcut in temporary folder");
        File.Delete(shortcut);
        Environment.SetEnvironmentVariable(WindowsInstall.LibraryOverride,fresh);
        Run(clean.LauncherPath,"");
        Check(CandidateWindow(clean.Exe(next)),"normal Launcher WPF");
        CheckRestartAfterRejectedUpdate(clean,next);
        StopCandidate(clean.Exe(next));
        Run(clean.LauncherPath,"");
        Check(CandidateWindow(clean.Exe(next)),"normal Launcher WPF after rejected update");
        StopCandidate(clean.Exe(next));

        string upgradedRoot=NewRoot();
        Environment.SetEnvironmentVariable(WindowsInstall.LibraryOverride,upgradedRoot);
        var upgrade=new WindowsInstall(upgradedRoot);
        string library=Path.Combine(upgradedRoot,"library");
        Directory.CreateDirectory(library);
        string marker=Path.Combine(library,"keep.txt");
        File.WriteAllText(marker,"isolated data");
        string libraryPath=Path.Combine(library,"builds-v6.json");
        const string savedLibrary="{\"builds\":[{\"version\":6,\"id\":\"4d998a8bf72b4ef4b1f73323ba36738a\",\"name\":\"D42 isolation\",\"hero\":0,\"level\":20}],\"current\":0}";
        File.WriteAllText(libraryPath,savedLibrary);
        byte[] libraryBytes=File.ReadAllBytes(libraryPath);
        Run(previousSetup,"--isolated-test "+WindowsInstall.Quote(upgradedRoot));
        Check(upgrade.Current()==previous&&upgrade.Previous()==null&&CandidateWindow(upgrade.Exe(previous)),
            "published Setup starts the previous version");
        CheckInstalledZip(upgrade,previous,previousZip);
        StopCandidate(upgrade.Exe(previous));
        string priorLauncherHash;
        using(var launcher=File.OpenRead(upgrade.LauncherPath))priorLauncherHash=ReleasePackage.Hash(launcher);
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
            Check(File.ReadAllBytes(libraryPath).SequenceEqual(libraryBytes),
                "readiness failure preserves saved builds byte for byte");

            using(var bad=new MemoryStream()){
                using(var archive=new ZipArchive(bad,ZipArchiveMode.Create,true))
                foreach(string file in ReleasePackage.Files(previous)){
                    string name=file==ReleasePackage.Executable(previous)?ReleasePackage.Executable(next):file;
                    using(var output=archive.CreateEntry(name).Open())
                    using(var input=File.OpenRead(Path.Combine(Path.GetDirectoryName(upgrade.Exe(previous)),file)))input.CopyTo(output);
                }
                Reject(()=>Package(next,bad).Extract(bad,Path.Combine(fresh,"bad-version")),"exe version");
                foreach(string file in ReleasePackage.Files(next))File.Delete(Path.Combine(fresh,"bad-version",file));
                Directory.Delete(Path.Combine(fresh,"bad-version","data"));
                Directory.Delete(Path.Combine(fresh,"bad-version"));
            }
            string download=Path.Combine(Path.GetTempPath(),"TorchBuild-update-"+Guid.NewGuid().ToString("N")+".zip");
            File.Copy(zipPath,download);
            Run(upgrade.LauncherPath,"");
            Check(CandidateWindow(upgrade.Exe(previous)),"published Launcher reopens previous WPF after rollback");
            using(var old=CandidateProcess(upgrade.Exe(previous))){
                Check(old!=null,"published WPF is running before update");
                string argsLine="--update "+WindowsInstall.Quote(download)+" "+next+" "+package.Size+" "+package.Digest+" "+
                    old.Id+" "+old.StartTime.ToUniversalTime().Ticks;
                using(var launcher=WindowsInstall.Start(upgrade.LauncherPath,argsLine)){
                    Check(!launcher.WaitForExit(1200)&&File.ReadAllText(state)==original,
                        "published Launcher waits before activating the update");
                    Check(old.CloseMainWindow()&&old.WaitForExit(6000),"published WPF closes normally for update");
                    Check(launcher.WaitForExit(65000)&&launcher.ExitCode==0,"published Launcher activates patch");
                }
            }
            Check(upgrade.Current()==next&&upgrade.Previous()==previous&&File.Exists(upgrade.Exe(previous))&&
                !File.Exists(download)&&File.ReadAllText(marker)=="isolated data"&&CandidateWindow(upgrade.Exe(next)),
                "published 2.22.0 to 2.22.1 update, previous and library preserved");
            using(var launcher=File.OpenRead(upgrade.LauncherPath))
                Check(ReleasePackage.Hash(launcher)==priorLauncherHash,"published Launcher stays in place");
            CheckInstalledZip(upgrade,next,zipPath);
            Check(File.ReadAllBytes(libraryPath).SequenceEqual(libraryBytes)&&Directory.GetFiles(library).Length==2,
                "update preserves saved builds byte for byte");
        }
        StopCandidate(upgrade.Exe(next));
        Run(upgrade.LauncherPath,"");
        Check(CandidateWindow(upgrade.Exe(next)),"normal Launcher WPF after successful update");
        StopCandidate(upgrade.Exe(next));
        upgrade.RemoveFiles();
        Check(File.Exists(marker)&&!File.Exists(upgrade.LauncherPath)&&!File.Exists(state),"removal leaves isolated library");
        clean.RemoveFiles();
        Console.WriteLine("OK isolated Setup and Launcher WPF, lock, rollback, FileVersion, published 2.22.0 to 2.22.1, library bytes and removal");
    }
}
}
