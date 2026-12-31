using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TorchBuild {
static class ShellInstall {
    const string Key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\TorchBuild";
    static string Shortcut{
        get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"TorchBuild.lnk");}
    }
    internal static void Register(WindowsInstall install){
        using(install.Lock()){
            var version=install.Current();
            if(version==null)return;
            using(var uninstall=Registry.CurrentUser.CreateSubKey(Key)){
                uninstall.SetValue("DisplayName","TorchBuild");
                uninstall.SetValue("DisplayVersion",version.ToString());
                uninstall.SetValue("DisplayIcon",install.Exe(version));
                uninstall.SetValue("InstallLocation",Path.GetDirectoryName(install.LauncherPath));
                uninstall.SetValue("Publisher","TorchBuild");
                uninstall.SetValue("UninstallString",WindowsInstall.Quote(install.LauncherPath)+" --uninstall");
                uninstall.SetValue("NoModify",1,RegistryValueKind.DWord);
                uninstall.SetValue("NoRepair",1,RegistryValueKind.DWord);
            }
            WriteShortcut(Shortcut,install.LauncherPath);
        }
    }

    internal static void WriteShortcut(string path,string launcher){
        var shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        object shortcut=null;
        try{
            shortcut=shell.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{path});
            var type=shortcut.GetType();
            type.InvokeMember("TargetPath",BindingFlags.SetProperty,null,shortcut,new object[]{launcher});
            type.InvokeMember("IconLocation",BindingFlags.SetProperty,null,shortcut,new object[]{launcher+",0"});
            type.InvokeMember("Save",BindingFlags.InvokeMethod,null,shortcut,null);
        }finally{
            if(shortcut!=null)Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
    }
    internal static void Unregister(){
        File.Delete(Shortcut);
        Registry.CurrentUser.DeleteSubKeyTree(Key,false);
    }
}
}
