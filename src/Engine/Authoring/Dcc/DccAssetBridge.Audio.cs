using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    private const string AudioFolder="Assets/Audio";

    /// <summary>楽譜と、それを鳴らした WAV を保存する。</summary>
    public static DccSavedAssetResult SaveMusicAsset(string GameDirectory,DccMusicMap Map,ReadOnlySpan<float> MonoPcm,int SampleRate){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Map);
        var Stem=SanitizeFileStem(Map.Title,"dcc_music");
        var RelJson=$"{AudioFolder}/{Stem}.music.json";
        var RelWav=$"{AudioFolder}/{Stem}.wav";
        RequireOwnFile(GameDirectory,RelWav,RelJson);
        var FullJson=Path.Combine(GameDirectory,"Assets","Audio",$"{Stem}.music.json");
        Directory.CreateDirectory(Path.GetDirectoryName(FullJson)!);
        File.WriteAllText(FullJson,Map.ToJson()+"\n",new UTF8Encoding(false));
        DccVideoFileWriter.WriteWavMono16(Path.Combine(GameDirectory,RelWav),MonoPcm,SampleRate);
        return new DccSavedAssetResult(RelJson,FullJson,[RelWav]);
    }

    /// <summary>場面で変わる曲の編集データと、同じ長さの 3 つの WAV、切り替えの C# を保存する。</summary>
    /// <returns>付属は、基本、戦闘、ピンチの WAV の順。最後が C#。</returns>
    public static DccSavedAssetResult SaveAdaptiveAudioAsset(string GameDirectory,DccAdaptiveAudioRecipe Recipe,DccAdaptiveLayers Layers){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Layers);
        var Stem=SanitizeFileStem(Recipe.Name,"dcc_adaptive");
        var Rel=$"{AudioFolder}/{Stem}.adaptive.json";
        (string Path,float[] Pcm)[] Sounds=[
            ($"{AudioFolder}/{Stem}_base.wav",Layers.Base),
            ($"{AudioFolder}/{Stem}_battle.wav",Layers.Battle),
            ($"{AudioFolder}/{Stem}_pinch.wav",Layers.Pinch)
        ];
        foreach(var Sound in Sounds){RequireOwnFile(GameDirectory,Sound.Path,Rel);}
        var Full=Path.Combine(GameDirectory,"Assets","Audio",$"{Stem}.adaptive.json");
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        foreach(var Sound in Sounds){DccVideoFileWriter.WriteWavMono16(Path.Combine(GameDirectory,Sound.Path),Sound.Pcm,Layers.SampleRate);}
        WriteSharedSource(GameDirectory,DccMusicScene.SourcePath,DccMusicScene.SourceCode());
        return new DccSavedAssetResult(Rel,Full,[..Sounds.Select(static Sound=>Sound.Path),DccMusicScene.SourcePath]);
    }

    /// <summary>動的 BGM の元にする曲を読む。選んでいなければ null。</summary>
    public static DccMusicMap? ReadSourceMusic(string GameDirectory,DccAdaptiveAudioRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(string.IsNullOrWhiteSpace(Recipe.SourceMusic)){return null;}
        var Full=Path.GetFullPath(Path.Combine(GameDirectory,Recipe.SourceMusic));
        if(!Full.StartsWith(Path.GetFullPath(GameDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!File.Exists(Full)){
            throw new InvalidOperationException($"元の曲「{Recipe.SourceMusic}」が見つかりません。");
        }
        return DccMusicMap.ReadJson(File.ReadAllText(Full));
    }

    /// <summary>
    /// どの作品でも同じ中身の C# を書く。人が手で直してあれば、それを残す。
    /// </summary>
    internal static void WriteSharedSource(string GameDirectory,string RelativePath,string Code){
        try{DccGeneratedSource.RequireNotEdited(GameDirectory,RelativePath);}
        catch(InvalidOperationException){return;}
        DccGeneratedSource.Write(GameDirectory,RelativePath,Code);
    }

    /// <summary>道具の編集データがないのに同じ名前のファイルがあれば、人が入れた物なので上書きしない。</summary>
    private static void RequireOwnFile(string GameDirectory,string FilePath,string RecipePath){
        if(File.Exists(Path.Combine(GameDirectory,FilePath))&&!File.Exists(Path.Combine(GameDirectory,RecipePath))){
            throw new InvalidOperationException($"「{FilePath}」は、この道具で作った物ではないため、上書きしません。別の名前にしてください。");
        }
    }
}
