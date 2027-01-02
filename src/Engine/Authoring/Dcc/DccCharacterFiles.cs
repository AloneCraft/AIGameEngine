using System.Buffers.Binary;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>キャラクターの道具で選ぶ、ゲームの中の GLB。</summary>
public static class DccCharacterFiles{
    private const string ImportFolder="Assets/Models";

    /// <summary>GLB の一覧。<paramref name="WithBones"/> が真なら骨付きだけ、偽なら骨の無い物だけ。動きだけのファイルは除く。</summary>
    public static IReadOnlyList<string> List(string GameDirectory,bool WithBones){
        var Assets=Path.Combine(GameDirectory,"Assets");
        if(!Directory.Exists(Assets)){return [];}
        return [..Directory.EnumerateFiles(Assets,"*.glb",SearchOption.AllDirectories)
            .Select(Full=>(Full,Name:Path.GetRelativePath(GameDirectory,Full).Replace('\\','/')))
            .Where(static Entry=>!Entry.Name.StartsWith("Assets/Motions/",StringComparison.OrdinalIgnoreCase))
            .Where(Entry=>HasBones(Entry.Full)==WithBones)
            .Select(static Entry=>Entry.Name)
            .OrderBy(static Name=>Name,StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>骨があるか。中身の目次だけを読む。GLB として読めなければ null。</summary>
    internal static bool? HasBones(string FilePath){
        try{
            using var Stream=File.OpenRead(FilePath);
            Span<byte> Head=stackalloc byte[20];
            Stream.ReadExactly(Head);
            var Length=BinaryPrimitives.ReadUInt32LittleEndian(Head[12..]);
            if(!Head[..4].SequenceEqual("glTF"u8)||Length>Stream.Length-20){return null;}
            var Json=new byte[Length];
            Stream.ReadExactly(Json);
            using var Root=JsonDocument.Parse(Json);
            return Root.RootElement.TryGetProperty("skins",out var Skins)&&Skins.GetArrayLength()>0;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException){
            return null;
        }
    }

    /// <summary>選んだ GLB をゲームで使える道にする。ゲームの外の物は <c>Assets/Models</c> へ写す。</summary>
    public static string Bring(string GameDirectory,string FilePath){
        var Full=Path.GetFullPath(FilePath);
        if(!Path.GetExtension(Full).Equals(".glb",StringComparison.OrdinalIgnoreCase)||HasBones(Full)==null){throw new InvalidOperationException(T("GLB ファイルを選んでください。","Choose a GLB file.","Elige un archivo GLB.","请选择 GLB 文件。","GLB 파일을 선택하세요."));}
        var Inside=Path.GetRelativePath(Path.GetFullPath(GameDirectory),Full).Replace('\\','/');
        if(Inside.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)){return Inside;}
        var Target=$"{ImportFolder}/{Path.GetFileName(Full)}";
        var TargetFull=Path.Combine(GameDirectory,Target);
        if(File.Exists(TargetFull)){
            if(File.ReadAllBytes(TargetFull).AsSpan().SequenceEqual(File.ReadAllBytes(Full))){return Target;}
            throw new InvalidOperationException(T($"「{Target}」には、別の物がもうあります。名前を変えてから選んでください。",$"Something else already exists at “{Target}”. Rename it before choosing.",$"Ya existe otra cosa en “{Target}”. Cambia el nombre antes de elegir.",$"“{Target}”处已有其他内容。请改名后再选择。",$"'{Target}'에는 이미 다른 것이 있습니다. 이름을 바꾼 뒤 선택하세요."));
        }
        Directory.CreateDirectory(Path.GetDirectoryName(TargetFull)!);
        File.Copy(Full,TargetFull);
        return Target;
    }
}
