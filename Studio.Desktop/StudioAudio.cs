using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

internal static class StudioAudio{
    private static long LastClick;
    private static string? Player;
    [DllImport("winmm.dll",CharSet=CharSet.Unicode,EntryPoint="PlaySoundW")]
    private static extern bool PlaySound(string? FileName,nint Module,uint Flags);
    private static Process? PreviewPlayer;
    private static int PreviewCount;
    /// <summary>試し聞きの音が鳴っている。この間は、操作音で途切れないようにする。</summary>
    internal static bool IsPreviewing{get;private set;}

    /// <summary>作った音を試し聞きする。止めるまで、または <see cref="StopPreview"/> まで鳴る。</summary>
    internal static void Preview(ReadOnlySpan<float> Pcm,int SampleRate,bool Loop){
        StopPreview();
        // 鳴らし終えた直後のファイルは、まだ使われていることがあるので、2 つを交互に使う。
        PreviewCount^=1;
        var Folder=Path.Combine(Path.GetTempPath(),"AIGameEngineStudio");
        var PathName=Path.Combine(Folder,$"preview_{Environment.ProcessId}_{PreviewCount}.wav");
        Directory.CreateDirectory(Folder);
        Authoring.Dcc.DccVideoFileWriter.WriteWavMono16(PathName,Pcm,SampleRate);
        if(OperatingSystem.IsWindows()){
            // 非同期、ファイル名、既定の音なし。くり返すときは 0x8 を足す。
            IsPreviewing=PlaySound(PathName,0,0x20001|2|(Loop?0x8u:0u));
            if(!IsPreviewing){throw new InvalidOperationException("音を鳴らせませんでした。PC の音の出力先を確かめてください。");}
            return;
        }
        Player??=FindPlayer();
        if(Player.Length==0){throw new InvalidOperationException("音を鳴らすプログラム（paplay か aplay）が見つかりません。");}
        var Info=new ProcessStartInfo(Player){UseShellExecute=false,CreateNoWindow=true};
        Info.ArgumentList.Add(PathName);
        PreviewPlayer=Process.Start(Info);
        IsPreviewing=PreviewPlayer!=null;
    }

    internal static void StopPreview(){
        if(!IsPreviewing){return;}
        IsPreviewing=false;
        if(OperatingSystem.IsWindows()){
            PlaySound(null,0,0);
            return;
        }
        if(PreviewPlayer is {} Running){
            PreviewPlayer=null;
            if(!Running.HasExited){Running.Kill();}
            Running.Dispose();
        }
    }

    internal static void Play(string Cue){
        if(IsPreviewing){return;}
        long Now=Environment.TickCount64;
        if(Cue is "click" or "select"){
            if(Now-LastClick<70){return;}
            LastClick=Now;
        }
        var PathName=Path.Combine(AppContext.BaseDirectory,"Sounds",Cue+".wav");
        if(OperatingSystem.IsWindows()){
            PlaySound(PathName,0,0x20001|2);
            return;
        }
        Player??=FindPlayer();
        if(Player.Length==0){return;}
        var Info=new ProcessStartInfo(Player){UseShellExecute=false,CreateNoWindow=true};
        if(Path.GetFileName(Player)=="aplay"){Info.ArgumentList.Add("-q");}
        Info.ArgumentList.Add(PathName);
        try{Process.Start(Info)?.Dispose();}
        catch(Win32Exception Error){Debug.WriteLine(Error.Message);}
    }
    internal static string FindPlayer(){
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
