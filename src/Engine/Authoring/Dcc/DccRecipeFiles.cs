using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccRecipeFile(string Name,string FullPath);

/// <summary>道具の編集データの一覧と、別のデータを黙って上書きしないための確認。</summary>
public static class DccRecipeFiles{
    /// <summary><paramref name="Folder"/> の中で、<paramref name="Suffix"/> で終わる編集データを名前順に返す。</summary>
    public static IReadOnlyList<DccRecipeFile> List(string GameDirectory,string Folder,string Suffix){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(Suffix);
        var Full=Path.Combine(GameDirectory,Folder);
        if(!Directory.Exists(Full)){return [];}
        return [..Directory.EnumerateFiles(Full,"*"+Suffix)
            .Select(File_=>new DccRecipeFile(Path.GetFileName(File_)[..^Suffix.Length],File_))
            .OrderBy(static Entry=>Entry.Name,StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>この名前で保存する先。使えない文字は「_」にする。</summary>
    public static string Target(string GameDirectory,string Folder,string Suffix,string Name){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        if(string.IsNullOrWhiteSpace(Name)){throw new InvalidOperationException(T("名前を入力してください。","Enter a name.","Escribe un nombre.","请输入名称。","이름을 입력하세요."));}
        var Stem=DccAssetBridge.SanitizeFileStem(Name,"");
        if(Stem.Length==0){throw new InvalidOperationException(T("名前に使える文字がありません。","The name has no usable characters.","El nombre no tiene caracteres utilizables.","名称中没有可用的字符。","이름에 사용할 수 있는 문자가 없습니다."));}
        return Path.Combine(GameDirectory,Folder,Stem+Suffix);
    }

    /// <summary>まだ使っていない名前を返す。使ってあれば、後ろに番号を付ける。</summary>
    public static string FreeName(string GameDirectory,string Folder,string Suffix,string Name){
        var Free=Name;
        for(var Number=2;File.Exists(Target(GameDirectory,Folder,Suffix,Free));Number++){Free=Name+Number;}
        return Free;
    }

    /// <summary>開いた物でも自分で保存した物でもないデータが既にあれば、保存を断る。</summary>
    public static void RequireNotTaken(string Target,string? OpenedPath){
        if(!File.Exists(Target)||OpenedPath!=null&&string.Equals(Path.GetFullPath(Target),Path.GetFullPath(OpenedPath),StringComparison.OrdinalIgnoreCase)){return;}
        throw new InvalidOperationException(T($"「{Path.GetFileName(Target)}」は既にあります。「開く」で続きから編集するか、別の名前にしてください。",$"“{Path.GetFileName(Target)}” already exists. Use “Open” to continue editing it, or use a different name.",$"“{Path.GetFileName(Target)}” ya existe. Usa “Abrir” para seguir editándolo o usa otro nombre.",$"“{Path.GetFileName(Target)}”已存在。请用“打开”继续编辑，或换一个名称。",$"'{Path.GetFileName(Target)}'이(가) 이미 있습니다. '열기'로 이어서 편집하거나 다른 이름을 사용하세요."));
    }
}
