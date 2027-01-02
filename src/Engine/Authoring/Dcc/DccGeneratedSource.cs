using System.Globalization;
using System.Text;
using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>道具が書き出す C#。先頭に中身の印を付け、人が手で直したファイルは上書きしない。</summary>
public static class DccGeneratedSource{
    private const string Mark="// DCC の道具が書き出したファイル。手で直すと、道具からは上書きしなくなる。印: ";

    public static void Write(string GameDirectory,string RelativePath,string Code){
        ArgumentNullException.ThrowIfNull(Code);
        RequireNotEdited(GameDirectory,RelativePath);
        WriteMarked(GameDirectory,RelativePath,Code);
    }

    /// <summary>いくつもの素材が一緒に使う部品を書き出す。手で直してあれば、その内容を残して使う。</summary>
    public static void WriteShared(string GameDirectory,string RelativePath,string Code){
        ArgumentNullException.ThrowIfNull(Code);
        if(!IsEdited(GameDirectory,RelativePath)){WriteMarked(GameDirectory,RelativePath,Code);}
    }

    /// <summary>手で直してあれば断る。ほかのファイルを書き始める前に呼ぶと、途中まで保存した状態にならない。</summary>
    public static void RequireNotEdited(string GameDirectory,string RelativePath){
        if(IsEdited(GameDirectory,RelativePath)){
            throw new InvalidOperationException(T($"「{RelativePath}」は手で直してあるため、上書きしません。別の名前で保存するか、このファイルを移してください。",$"“{RelativePath}” was edited by hand, so it will not be overwritten. Save with a different name or move this file.",$"“{RelativePath}” se modificó a mano, así que no se sobrescribirá. Guarda con otro nombre o mueve este archivo.",$"“{RelativePath}”已被手动修改，因此不会覆盖。请用其他名称保存，或移动此文件。",$"'{RelativePath}'은(는) 손으로 수정되어 덮어쓰지 않습니다. 다른 이름으로 저장하거나 이 파일을 옮기세요."));
        }
    }

    private static bool IsEdited(string GameDirectory,string RelativePath){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(RelativePath);
        var Full=Path.Combine(GameDirectory,RelativePath);
        if(!File.Exists(Full)){return false;}
        var Text=Normalize(File.ReadAllText(Full));
        var End=Text.IndexOf('\n');
        return End<0||!Text.StartsWith(Mark,StringComparison.Ordinal)||Text[Mark.Length..End]!=Stamp(Text[(End+1)..]);
    }

    private static void WriteMarked(string GameDirectory,string RelativePath,string Code){
        var Full=Path.Combine(GameDirectory,RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        var Body=Normalize(Code);
        File.WriteAllText(Full,Mark+Stamp(Body)+"\n"+Body,new UTF8Encoding(false));
    }

    private static string Normalize(string Text)=>Text.Replace("\r\n","\n",StringComparison.Ordinal);
    private static string Stamp(string Body)=>Fnv1aHash64.ComputeString(Body).ToString("x16",CultureInfo.InvariantCulture);
}
