using System;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Reflection;
using System.Threading;
[assembly:AssemblyTitle("TorchBuild "+TorchBuild.Program.Version)]
[assembly:AssemblyProduct("TorchBuild")]
[assembly:AssemblyVersion(TorchBuild.Program.Version+".0.0")]
[assembly:AssemblyFileVersion(TorchBuild.Program.Version+".0.0")]
namespace TorchBuild {
static class Program {
    internal const string Version="2.17";
    [STAThread] static int Main(string[] args){
        bool first;
#if TEST
        using(var mutex=new Mutex(true,@"Local\TorchBuild.Native.Tests",out first)){
#else
        using(var mutex=new Mutex(true,@"Local\TorchBuild.Native.2",out first)){
#endif
            if(!first){
#if TEST
                Console.Error.WriteLine("Тестовый экземпляр TorchBuild уже запущен.");
                return 1;
#else
                MessageBox.Show("TorchBuild 2 уже запущен.");return 0;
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
                return app.Run(new Planner(db));
#endif
            }catch(Exception e){
#if TEST
                Console.Error.WriteLine(e);
#else
                MessageBox.Show(e.Message,"TorchBuild 2",MessageBoxButton.OK,MessageBoxImage.Error);
#endif
                return 1;
            }
        }
    }
}
}

