using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace TorchBuild {
static class Launcher {
    [STAThread] static int Main(string[] args){
        string folder=AppDomain.CurrentDomain.BaseDirectory;
        var install=new WindowsInstall(folder);
        bool isolated=Environment.GetEnvironmentVariable(WindowsInstall.LibraryOverride)!=null;
        try{
            if(args.Length==0){install.Launch();return 0;}
            if(args.Length==7&&args[0]=="--update"){
                Update(install,args);
                return 0;
            }
            if(args.Length==1&&args[0]=="--uninstall"&&
                String.Equals(Path.GetFullPath(install.LauncherPath),Path.Combine(WindowsInstall.DefaultRoot,WindowsInstall.Launcher),
                    StringComparison.OrdinalIgnoreCase)){
                if(MessageBox.Show("Удалить приложение TorchBuild? Библиотека билдов будет сохранена.",
                    "TorchBuild",MessageBoxButtons.OKCancel)!=DialogResult.OK)return 0;
                string helper=Path.Combine(Path.GetTempPath(),"TorchBuild-uninstall-"+Guid.NewGuid().ToString("N")+".exe");
                File.Copy(install.LauncherPath,helper);
                using(var self=Process.GetCurrentProcess())
                using(WindowsInstall.Start(helper,"--remove-installed "+self.Id+" "+self.StartTime.ToUniversalTime().Ticks)){}
                return 0;
            }
            if(args.Length==3&&args[0]=="--remove-installed"){
                var canonical=new WindowsInstall(WindowsInstall.DefaultRoot);
                WindowsInstall.WaitForExit(WindowsInstall.ProcessId(args[1]),ReadLong(args[2]),canonical.LauncherPath);
                canonical.RemoveFiles(()=>{
                    Mutex running;
                    if(Mutex.TryOpenExisting(WindowsInstall.AppMutex,out running)){
                        running.Dispose();
                        throw new IOException("Закройте приложение TorchBuild перед удалением.");
                    }
                },ShellInstall.Unregister);
                return 0;
            }
            throw new ArgumentException("Неизвестный параметр Launcher.exe.");
        }catch(Exception e){
            if(isolated)Console.Error.WriteLine(e);
            else MessageBox.Show(e.Message,"TorchBuild",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }

    static long ReadLong(string value){return Int64.Parse(value,NumberStyles.None,CultureInfo.InvariantCulture);}
    static void Update(WindowsInstall install,string[] args){
        var before=install.Current();
        if(before==null)throw new IOException("Отсутствует установленная версия TorchBuild.");
        int pid=WindowsInstall.ProcessId(args[5]);
        long start=ReadLong(args[6]);
        string file=null;
        try{
            file=WindowsInstall.DownloadPath(args[1]);
            var package=new ReleasePackage(ReleasePackage.ParseVersion(args[2]),ReadLong(args[3]),args[4]);
            using(var zip=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
                install.Install(package,zip,null,()=>WindowsInstall.WaitForExit(pid,start,install.Exe(before)),TimeSpan.FromSeconds(45));
            if(String.Equals(install.LauncherPath,Path.Combine(WindowsInstall.DefaultRoot,WindowsInstall.Launcher),
                StringComparison.OrdinalIgnoreCase))ShellInstall.Register(install);
        }catch(Exception failure){
            try{
                if(install.Current()==before){
                    WindowsInstall.WaitForExit(pid,start,install.Exe(before));
                    install.Launch(before);
                }
            }catch(Exception recovery){
                throw new IOException(failure.Message+"\nНе удалось перезапустить прежнюю версию. "+recovery.Message,failure);
            }
            throw;
        }finally{if(file!=null)File.Delete(file);}
    }
}
}
