using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

/// <summary>ゲームフォルダ配下のファイルやフォルダを、OS のファイルマネージャー（Windows ではエクスプローラー）で表示する。</summary>
internal static class FileReveal{
    /// <summary>相対パスをゲームフォルダ配下の正規フルパスへ解決する。フォルダ外や絶対パスは拒否する。</summary>
    internal static string ResolveTargetPath(string GameDirectory,string? RelativePath){
        var Root=Path.GetFullPath(GameDirectory);
        if(string.IsNullOrWhiteSpace(RelativePath)){return Root;}
        if(Path.IsPathRooted(RelativePath)){
            throw new InvalidOperationException("ゲームフォルダ外のパスは開けません。");
        }
        var Full=Path.GetFullPath(RelativePath,Root);
        var Relative=Path.GetRelativePath(Root,Full);
        if(Relative==".."||Relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||
            Relative.StartsWith(".."+Path.AltDirectorySeparatorChar,StringComparison.Ordinal)||Path.IsPathRooted(Relative)){
            throw new InvalidOperationException("ゲームフォルダ外のパスは開けません。");
        }
        return Full;
    }

    internal static (string FileName,string Arguments) BuildWindowsCommand(string FullPath,bool IsDirectory){
        var Normalized=FullPath.Replace('/','\\');
        return ("explorer.exe",IsDirectory?$"\"{Normalized}\"":$"/select,\"{Normalized}\"");
    }

    internal static (string FileName,string[] Arguments) BuildUnixCommand(string FullPath,bool IsDirectory,bool IsMac){
        if(IsMac){return ("open",IsDirectory?[FullPath]:["-R",FullPath]);}
        var Target=IsDirectory?FullPath:(Path.GetDirectoryName(FullPath)??FullPath).Replace('\\','/');
        return ("xdg-open",[Target]);
    }

    internal static void Reveal(string FullPath){
        var IsDirectory=Directory.Exists(FullPath);
        if(!IsDirectory&&!File.Exists(FullPath)){
            throw new FileNotFoundException("対象のファイルが見つかりません。",FullPath);
        }
        if(OperatingSystem.IsWindows()){
            var (FileName,Arguments)=BuildWindowsCommand(FullPath,IsDirectory);
            Process.Start(new ProcessStartInfo(FileName,Arguments){UseShellExecute=false});
            return;
        }
        var (UnixFile,UnixArgs)=BuildUnixCommand(FullPath,IsDirectory,OperatingSystem.IsMacOS());
        var Info=new ProcessStartInfo(UnixFile){UseShellExecute=false};
        foreach(var Arg in UnixArgs){Info.ArgumentList.Add(Arg);}
        Process.Start(Info);
    }
}
