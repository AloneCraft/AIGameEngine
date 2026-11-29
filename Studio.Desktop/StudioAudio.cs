using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

internal static class StudioAudio{
    private static long LastClick;
    private static string? Player;
    [DllImport("winmm.dll",CharSet=CharSet.Unicode,EntryPoint="PlaySoundW")]
    private static extern bool PlaySound(string FileName,nint Module,uint Flags);

    internal static void Play(string Cue){
        long Now=Environment.TickCount64;
        if(Cue is "click" or "select"){
            if(Now-LastClick<70){return;}
            LastClick=Now;
        }
        var PathName=Path.Combine(AppContext.BaseDirectory,"Sounds",Cue+".wav");
        _=PlayFile(PathName);
    }

    internal static bool PlayFile(string PathName){
        if(OperatingSystem.IsWindows()){
            return PlaySound(PathName,0,0x20001|2);
        }
        Player??=FindPlayer();
        if(Player.Length==0){return false;}
        var Info=new ProcessStartInfo(Player){UseShellExecute=false,CreateNoWindow=true};
        if(Path.GetFileName(Player)=="aplay"){Info.ArgumentList.Add("-q");}
        Info.ArgumentList.Add(PathName);
        try{using var Playback=Process.Start(Info);return Playback!=null;}
        catch(Win32Exception Error){Debug.WriteLine(Error.Message);return false;}
    }
    private static string FindPlayer(){
        if(OperatingSystem.IsMacOS()){return "/usr/bin/afplay";}
        foreach(var Name in new[]{"paplay","aplay"}){
            foreach(var Folder in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries)){
                var FullPath=Path.Combine(Folder,Name);
                if(File.Exists(FullPath)){return FullPath;}
            }
        }
        return "";
    }
}
