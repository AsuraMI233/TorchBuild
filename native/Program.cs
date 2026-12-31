using System;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
[assembly:AssemblyTitle("TorchBuild "+TorchBuild.Program.Version)]
[assembly:AssemblyProduct("TorchBuild")]
[assembly:AssemblyVersion(TorchBuild.Program.Version+".0.0")]
[assembly:AssemblyFileVersion(TorchBuild.Program.Version+".0.0")]
namespace TorchBuild {
static class Program {
    internal const string Version="2.22";
    internal static readonly Version ReleaseVersion=new Version(Version+".0");
    [STAThread] static int Main(string[] args){
        bool first;
#if TEST
        using(var mutex=new Mutex(true,@"Local\TorchBuild.Native.Tests",out first)){
#else
        var token=StartupToken(args);
        string isolated=Environment.GetEnvironmentVariable(WindowsInstall.LibraryOverride);
        if(isolated!=null){
            var root=WindowsInstall.IsolatedRoot(isolated);
            if(!String.Equals(Path.GetFullPath(Assembly.GetExecutingAssembly().Location),
                new WindowsInstall(root).Exe(ReleaseVersion),StringComparison.OrdinalIgnoreCase))return 1;
            Storage.Folder=Path.Combine(root,"library");
        }
        string instanceMutex=isolated==null?WindowsInstall.AppMutex:WindowsInstall.AppMutex+".Test."+Path.GetFileName(isolated);
        using(var mutex=new Mutex(true,instanceMutex,out first)){
#endif
            if(!first){
#if TEST
                Console.Error.WriteLine("Тестовый экземпляр TorchBuild уже запущен.");
                return 1;
#else
                if(token==null)MessageBox.Show("TorchBuild 2 уже запущен.");
                return token==null?0:1;
#endif
            }
            try{
                var app=new Application();
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                    app.Resources=(ResourceDictionary)XamlReader.Load(stream);
                var db=Catalog.Load();
#if TEST
                return Planner.Test(db,args);
#else
                var window=new Planner(db,token!=null);
                if(token!=null)AwaitActivation(window,token);
                return app.Run(window);
#endif
            }catch(Exception e){
#if TEST
                Console.Error.WriteLine(e);
#else
                if(token==null)MessageBox.Show(e.Message,"TorchBuild 2",MessageBoxButton.OK,MessageBoxImage.Error);
#endif
                return 1;
            }
        }
    }
#if !TEST
    static string StartupToken(string[] args){
        Guid token;
        return args.Length==2&&args[0]==WindowsInstall.ReadyFlag&&Guid.TryParseExact(args[1],"N",out token)
            ?token.ToString("N"):null;
    }

    static void AwaitActivation(Window window,string token){
        window.Opacity=0;
        window.ShowInTaskbar=false;
        window.ContentRendered+=async(sender,args)=>{
            try{
                using(var ready=EventWaitHandle.OpenExisting(WindowsInstall.Signal(token,"ready")))
                using(var commit=EventWaitHandle.OpenExisting(WindowsInstall.Signal(token,"commit"))){
                    ready.Set();
                    if(!await Task.Run(()=>commit.WaitOne(TimeSpan.FromSeconds(55)))){window.Close();return;}
                }
                window.ShowInTaskbar=true;window.Opacity=1;window.Activate();
            }catch(WaitHandleCannotBeOpenedException){window.Close();}
        };
    }
#endif
}
}

