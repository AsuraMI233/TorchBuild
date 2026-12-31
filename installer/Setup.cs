using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace TorchBuild {
static class Setup {
    [STAThread] static int Main(string[] args){
        bool isolated=args.Length==2&&args[0]=="--isolated-test";
        try{
            if(!isolated&&args.Length!=0)throw new ArgumentException("Неизвестный параметр установщика.");
            string root=isolated?WindowsInstall.IsolatedRoot(args[1]):WindowsInstall.DefaultRoot;
            if(isolated)Environment.SetEnvironmentVariable(WindowsInstall.LibraryOverride,root);
            if(!isolated&&MessageBox.Show("Установить TorchBuild для текущего пользователя?\n"+root+
                "\nПеред установкой закройте открытое окно TorchBuild.",
                "Установка TorchBuild",MessageBoxButtons.OKCancel)!=DialogResult.OK)return 0;
            var install=new WindowsInstall(root);
            var assembly=Assembly.GetExecutingAssembly();
            using(var config=new StreamReader(assembly.GetManifestResourceStream("package.txt")))
            using(var zip=assembly.GetManifestResourceStream("package.zip"))
            using(var launcher=assembly.GetManifestResourceStream("Launcher.exe")){
                var version=ReleasePackage.ParseVersion(config.ReadLine());
                if(install.Current()!=version){
                    var package=new ReleasePackage(version,zip.Length,config.ReadLine());
                    install.Install(package,zip,launcher,null,TimeSpan.FromSeconds(45));
                }else install.Launch();
                if(!isolated)ShellInstall.Register(install);
            }
            return 0;
        }catch(Exception e){
            if(isolated) Console.Error.WriteLine(e);
            else MessageBox.Show(e.Message,"Установка TorchBuild",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
}
