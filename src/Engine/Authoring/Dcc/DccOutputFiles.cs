using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 道具が編集データと一緒に書き出す、ゲーム用のファイル。書き出した時の中身の印を編集データに残しておき、
/// 後から手で直した物や、ほかで作った物を、次の保存で消さない。
/// </summary>
internal sealed class DccOutputFiles{
    private const string Record="written";
    private static readonly JsonSerializerOptions Readable=new(){WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    private readonly string GameDirectory;
    private readonly string RecipePath;
    private readonly JsonObject? Written;
    private readonly bool HasOldRecipe;

    /// <param name="RecipePath">編集データのファイル。</param>
    internal DccOutputFiles(string GameDirectory,string RecipePath){
        this.GameDirectory=GameDirectory;
        this.RecipePath=RecipePath;
        if(!File.Exists(RecipePath)){return;}
        this.HasOldRecipe=true;
        try{
            this.Written=(JsonNode.Parse(File.ReadAllText(RecipePath)) as JsonObject)?[Record] as JsonObject;
        }catch(JsonException){
            //編集データが壊れていれば、記録もないものとして扱う
        }
    }

    /// <summary>
    /// 今あるファイルを書き換えてよいか確かめる。何かを書き始める前に、書く物すべてについて呼ぶ。
    /// </summary>
    /// <param name="IsOldOutput">印を残していなかった頃に、この道具が書いた物か。</param>
    internal void RequireOwn(string RelativePath,Func<string,bool>? IsOldOutput=null){
        var Full=Path.Combine(this.GameDirectory,RelativePath);
        if(!File.Exists(Full)||(string?)this.Written?[RelativePath]==Stamp(Full)){return;}
        if(IsOldOutput!=null&&this.Written==null&&IsOldOutput(Full)){return;}
        if(this.Written?[RelativePath]!=null){
            throw new InvalidOperationException(T($"「{RelativePath}」は手で直してあるため、上書きしません。別の名前で保存するか、このファイルを移してください。",$"“{RelativePath}” was edited by hand, so it will not be overwritten. Save with a different name or move this file.",$"“{RelativePath}” se modificó a mano, así que no se sobrescribirá. Guarda con otro nombre o mueve este archivo.",$"“{RelativePath}”已被手动修改，因此不会覆盖。请用其他名称保存，或移动此文件。",$"'{RelativePath}'은(는) 손으로 수정되어 덮어쓰지 않습니다. 다른 이름으로 저장하거나 이 파일을 옮기세요."));
        }
        throw new InvalidOperationException(T($"「{RelativePath}」は、この道具で作った物ではありません。別の名前にしてください。",$"“{RelativePath}” was not created by this tool. Use a different name.",$"“{RelativePath}” no fue creado con esta herramienta. Usa otro nombre.",$"“{RelativePath}”不是用此工具创建的。请换一个名称。",$"'{RelativePath}'은(는) 이 도구로 만든 것이 아닙니다. 다른 이름을 사용하세요."));
    }

    /// <summary>印がなくても、編集データが残っていれば、この道具が書いた物とみなす。画像や形のように、ほかの道具と名前が重ならない物に使う。</summary>
    internal bool HasRecipe(string FullPath)=>this.HasOldRecipe;

    internal void Write(string RelativePath,string Text){
        var Full=Path.Combine(this.GameDirectory,RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Text,new UTF8Encoding(false));
    }

    /// <summary>もう使わない物を消す。先に <see cref="RequireOwn"/> で確かめておく。</summary>
    internal void Remove(string RelativePath)=>File.Delete(Path.Combine(this.GameDirectory,RelativePath));

    /// <summary>書き出した物の印を付けて、編集データを保存する。</summary>
    internal void SaveRecipe(string Json,IEnumerable<string> Outputs){
        var Data=JsonNode.Parse(Json)!.AsObject();
        var Stamps=new JsonObject();
        foreach(var Output in Outputs){Stamps[Output]=Stamp(Path.Combine(this.GameDirectory,Output));}
        Data[Record]=Stamps;
        Directory.CreateDirectory(Path.GetDirectoryName(this.RecipePath)!);
        File.WriteAllText(this.RecipePath,Data.ToJsonString(Readable)+"\n",new UTF8Encoding(false));
    }

    /// <summary>Git が改行を書き換えても、同じ中身とみなす。</summary>
    private static string Stamp(string FullPath){
        var Bytes=File.ReadAllBytes(FullPath);
        if(Path.GetExtension(FullPath) is not(".png" or ".glb")){
            Bytes=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Bytes).Replace("\r\n","\n",StringComparison.Ordinal));
        }
        return Convert.ToHexStringLower(SHA256.HashData(Bytes))[..16];
    }
}
