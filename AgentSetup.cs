using Microsoft.Win32;
using System;
using System.IO;
using System.Diagnostics;
using System.Security.Principal;
using System.Security;

internal static class AgentSetup
{
    const string AppId=@"Software\Classes\AppUserModelId\FluxCM.ScreenRec";
    const string Link=@"Software\Classes\screenrec-update";
    static string Flag=>Path.Combine(Path.GetDirectoryName(L.FilePath),"notifications.off");
    public static bool Enabled=>!File.Exists(Flag);
    static string TaskName=>"ScreenRec-Updates-"+WindowsIdentity.GetCurrent().User.Value;
    static void Run(string args)
    {
        using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),args){
            UseShellExecute=false,CreateNoWindow=true}))
        {
            if(!p.WaitForExit(12000)){p.Kill();throw new TimeoutException("Task Scheduler");}
            if(p.ExitCode!=0 && args.StartsWith("/Create"))throw new IOException("Task Scheduler unavailable.");
        }
    }
    public static void Configure(string dir,bool enable,bool uninstall=false)
    {
        if(!uninstall){
            Directory.CreateDirectory(Path.GetDirectoryName(Flag));
            if(enable)File.Delete(Flag);else File.WriteAllText(Flag,"");
        }
        try{
            if(!enable){
                Run("/Delete /F /TN "+TaskName);
                return;
            }
            string agent=Path.Combine(dir,"UpdateAgent.exe"),exe=Path.Combine(dir,"ScreenRec.exe");
            if(!File.Exists(agent))return;
            using(var key=Registry.CurrentUser.CreateSubKey(AppId)){
                key.SetValue("DisplayName","ScreenRec");
                key.SetValue("IconUri",Path.Combine(dir,"Notification.png"));
                key.SetValue("IconBackgroundColor","0");
            }
            using(var key=Registry.CurrentUser.CreateSubKey(Link)){
                key.SetValue("","URL:ScreenRec updates");key.SetValue("URL Protocol","");
                using(var cmd=key.CreateSubKey(@"shell\open\command"))cmd.SetValue("","\""+exe+"\" --updates");
            }
            var file=Path.GetTempFileName();
            try{
                string user=WindowsIdentity.GetCurrent().User.Value;
                string xml=@"<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
<Triggers><LogonTrigger><Repetition><Interval>PT6H</Interval></Repetition><Enabled>true</Enabled><UserId>"+user+@"</UserId><Delay>PT45S</Delay></LogonTrigger></Triggers>
<Principals><Principal id=""User""><UserId>"+user+@"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable><ExecutionTimeLimit>PT1M</ExecutionTimeLimit></Settings>
<Actions Context=""User""><Exec><Command>"+SecurityElement.Escape(agent)+"</Command></Exec></Actions></Task>";
                File.WriteAllText(file,xml,System.Text.Encoding.Unicode);
                Run("/Create /F /TN "+TaskName+" /XML \""+file+"\"");
            }finally{File.Delete(file);}
        }
        catch(Exception ex){
            try{File.AppendAllText(Path.Combine(Path.GetDirectoryName(Flag),"agent.log"),ex.Message+Environment.NewLine);}catch{}
            if(enable && !uninstall && Environment.GetCommandLineArgs()[0].EndsWith("ScreenRec.exe",StringComparison.OrdinalIgnoreCase))throw;
        }
        finally{
            if(!enable){
                Registry.CurrentUser.DeleteSubKeyTree(Link,false);
                Registry.CurrentUser.DeleteSubKeyTree(AppId,false);
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\FluxCM\ScreenRecAgent",false);
            }
        }
    }
}
