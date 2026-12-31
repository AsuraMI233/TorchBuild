using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;

namespace TorchBuild {
partial class Planner {
    void UpdatesView(){
        var status=T("Текущая версия "+Program.ReleaseVersion,14,Soft);
        WindowsInstall install=null;
        try{install=WindowsInstall.FromExecutable(Assembly.GetExecutingAssembly().Location,Program.ReleaseVersion);}
        catch(IOException e){status.Text="Не удалось прочитать состояние установки. "+e.Message;}
        catch(InvalidDataException e){status.Text=e.Message;}
        catch(UnauthorizedAccessException e){status.Text="Не удалось прочитать состояние установки. "+e.Message;}
        var details=T(install==null
            ?"Переносная копия. Для установки скачайте Setup.exe из выпуска GitHub, в котором он опубликован."
            :"Установленная копия. Новая версия будет включена после проверки её запуска.",14,Soft);
        ReleasePackage available=null;
        var button=B(install==null?"Открыть выпуски GitHub":"Установить обновление",()=>{});
        button.IsEnabled=install==null;
        var check=B("Проверить обновления",()=>{});
        check.Click+=async(sender,args)=>{
            check.IsEnabled=false;button.IsEnabled=install==null;available=null;
            status.Text="Проверка GitHub Releases…";
            try{
                available=await ReleasePackage.Latest(Program.ReleaseVersion);
                status.Text=available==null?"Нет выпусков новее "+Program.ReleaseVersion+".":"Доступен TorchBuild "+available.Version+".";
                button.IsEnabled=available!=null||install==null;
            }catch(Exception e){status.Text="Не удалось проверить обновления. "+e.Message;}
            finally{check.IsEnabled=true;}
        };
        button.Click+=async(sender,args)=>{
            if(install==null){
                try{using(Process.Start(new ProcessStartInfo(ReleasePackage.Repository){UseShellExecute=true})){}}
                catch(Exception e){Tell("Не удалось открыть выпуски GitHub. "+e.Message);}
                return;
            }
            if(available==null)return;
            var release=available;
            var page=Content;
            string zip=Path.Combine(Path.GetTempPath(),"TorchBuild-update-"+Guid.NewGuid().ToString("N")+".zip");
            bool handedOff=false;
            check.IsEnabled=false;button.IsEnabled=false;
            status.Text="Загрузка и проверка размера и SHA-256…";
            try{
                await release.Download(zip);
                if(Content!=page||!IsLoaded)return;
                if(!ok)Save();
                if(!ok){status.Text="Обновление отложено. Библиотека не записана.";return;}
                using(var self=Process.GetCurrentProcess()){
                    string command=String.Format(CultureInfo.InvariantCulture,"--update {0} {1} {2} {3} {4} {5}",
                        WindowsInstall.Quote(zip),release.Version,release.Size,release.Digest,self.Id,self.StartTime.ToUniversalTime().Ticks);
                    using(WindowsInstall.Start(install.LauncherPath,command)){}
                }
                handedOff=true;
                Close();
            }catch(Exception e){status.Text="Не удалось установить обновление. "+e.Message;}
            finally{
                if(!handedOff){
                    if(File.Exists(zip))File.Delete(zip);
                    check.IsEnabled=true;button.IsEnabled=true;
                }
            }
        };
        Page(Stack(T("Обновления TorchBuild",26,Ink,true),Gap(details,10),Gap(status,12),Gap(Row(check,Gap(button,0,0,0,8)),12)));
    }
}
}
