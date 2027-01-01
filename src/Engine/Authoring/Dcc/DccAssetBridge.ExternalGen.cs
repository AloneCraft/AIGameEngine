using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    private const string GeneratedFolder="Assets/ExternalAi",GenerationLog=".aige/external-generation.json";

    /// <summary>受け取った素材をゲームに保存し、いつ、何に、何を頼んだかを記録する。同じ名前の素材があれば、番号を付ける。</summary>
    /// <param name="IsPreview">外へ送らない確認。素材は保存せず、記録だけを残す。</param>
    public static DccGenerationEntry SaveGeneratedMedia(string GameDirectory,string Name,DccExternalGenerationRequest Request,DccExternalGenerationResult Result,bool IsPreview){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Request);
        ArgumentNullException.ThrowIfNull(Result);
        var Files=new List<string>();
        if(!IsPreview){
            var Media=DccGeneratedMedia.Read(Result.Payload);
            if(Media.Count==0){throw new InvalidDataException("相手の応答に、ゲームで使える素材（PNG、JPEG、WAV、GLB）がありませんでした。何も保存していません。送り先とモデル名を確かめてください。");}
            var Folder=Path.Combine(GameDirectory,GeneratedFolder);
            Directory.CreateDirectory(Folder);
            foreach(var One in Media){
                var Free=DccRecipeFiles.FreeName(GameDirectory,GeneratedFolder,One.Extension,SanitizeFileStem(Name,"generated"));
                File.WriteAllBytes(Path.Combine(Folder,Free+One.Extension),One.Bytes);
                Files.Add($"{GeneratedFolder}/{Free}{One.Extension}");
            }
        }
        var Entry=new DccGenerationEntry(Request.ProviderName,Request.ModelName,Request.Prompt,Request.LicenseTerms,Request.EstimatedCostUsd,Result.Provenance.GeneratedAtUtc,IsPreview,Files);
        var Log=Path.Combine(GameDirectory,GenerationLog);
        Directory.CreateDirectory(Path.GetDirectoryName(Log)!);
        List<DccGenerationEntry> Entries=[Entry,..ReadGenerationLog(GameDirectory)];
        File.WriteAllText(Log,JsonSerializer.Serialize(Entries,DccRecipeJsonContext.Default.ListDccGenerationEntry)+"\n",new UTF8Encoding(false));
        return Entry;
    }

    /// <summary>そのゲームの外部生成の記録。新しい順。</summary>
    public static IReadOnlyList<DccGenerationEntry> ReadGenerationLog(string GameDirectory){
        var Log=Path.Combine(GameDirectory,GenerationLog);
        if(!File.Exists(Log)){return [];}
        try{return JsonSerializer.Deserialize(File.ReadAllText(Log),DccRecipeJsonContext.Default.ListDccGenerationEntry)??[];}
        catch(JsonException Error){throw new InvalidDataException($"外部生成の記録「{GenerationLog}」を読めません。{Error.Message}",Error);}
    }
}
