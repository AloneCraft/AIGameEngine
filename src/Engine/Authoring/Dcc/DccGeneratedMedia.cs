using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>外のサービスから受け取った素材 1 つ。</summary>
/// <param name="Extension">ゲームに置くときの末尾。</param>
public sealed record DccMediaFile(byte[] Bytes,string Extension);

/// <summary>外部生成の記録 1 件。鍵は入れない。</summary>
/// <param name="Files">ゲームに保存した素材。確認用の実行では空。</param>
public sealed record DccGenerationEntry(string ProviderName,string ModelName,string Prompt,string LicenseTerms,decimal EstimatedCostUsd,DateTimeOffset GeneratedAtUtc,bool IsPreview,IReadOnlyList<string> Files);

/// <summary>受け取った応答から、ゲームで使える素材を取り出す。種類は、名前ではなく中身の先頭で見分ける。</summary>
public static class DccGeneratedMedia{
    /// <summary>画像（PNG、JPEG）、音（WAV）、3D モデル（GLB）なら末尾を返す。</summary>
    public static string? ExtensionOf(ReadOnlySpan<byte> Bytes){
        if(Bytes.StartsWith((ReadOnlySpan<byte>)[0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A])){return ".png";}
        if(Bytes.StartsWith((ReadOnlySpan<byte>)[0xFF,0xD8,0xFF])){return ".jpg";}
        if(Bytes.StartsWith("glTF"u8)){return ".glb";}
        if(Bytes.Length>=12&&Bytes.StartsWith("RIFF"u8)&&Bytes[8..].StartsWith("WAVE"u8)){return ".wav";}
        return null;
    }

    /// <summary>応答そのものか、応答の JSON の中に字で入っている素材の全部。</summary>
    public static IReadOnlyList<DccMediaFile> Read(byte[] Response){
        ArgumentNullException.ThrowIfNull(Response);
        if(ExtensionOf(Response) is {} Own){return [new(Response,Own)];}
        var Found=new List<DccMediaFile>();
        EachText(Response,Text=>{
            var Comma=Text.IndexOf(',');
            if(Text.StartsWith("data:",StringComparison.Ordinal)&&Comma>0){Text=Text[(Comma+1)..];}
            // 短い字は、たまたま読めることがあるので見ない。
            if(Text.Length<16){return;}
            var Bytes=new byte[Text.Length/4*3+3];
            if(Convert.TryFromBase64String(Text,Bytes,out var Length)&&ExtensionOf(Bytes.AsSpan(0,Length)) is {} Extension){Found.Add(new(Bytes[..Length],Extension));}
        });
        return Found;
    }

    /// <summary>応答の JSON にある、素材の場所。暗号にしない場所は使わない。</summary>
    internal static Uri? LinkIn(byte[] Response){
        Uri? Found=null;
        EachText(Response,Text=>{
            if(Found==null&&Text.StartsWith("https://",StringComparison.OrdinalIgnoreCase)&&Uri.TryCreate(Text,UriKind.Absolute,out var Link)){Found=Link;}
        });
        return Found;
    }

    private static void EachText(byte[] Response,Action<string> Work){
        try{
            using var Document=JsonDocument.Parse(Response);
            Visit(Document.RootElement);
        }catch(JsonException){
            // JSON でない応答には、字で入った素材は無い。
        }
        void Visit(JsonElement Node){
            switch(Node.ValueKind){
                case JsonValueKind.String:Work(Node.GetString()!);break;
                case JsonValueKind.Array:
                    foreach(var Item in Node.EnumerateArray()){Visit(Item);}
                    break;
                case JsonValueKind.Object:
                    foreach(var Item in Node.EnumerateObject()){Visit(Item.Value);}
                    break;
            }
        }
    }
}
