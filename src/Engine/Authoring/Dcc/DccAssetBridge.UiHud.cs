using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>
    /// 画面の編集データと、ゲームが読む物（画面、見た目、操作音、字体、C#）を保存する。ゲームのビルドで止まる画面は、何も書かずに断る。
    /// </summary>
    /// <param name="DiscardOutsideEdits">道具の外で直された画面と見た目を、捨てて書き直す。</param>
    /// <param name="EngineRoot">日本語の字体がゲームに無いときに、写す元を探す場所。</param>
    public static DccSavedAssetResult SaveUiHudAsset(string GameDirectory,DccUiHudRecipe Recipe,DccUiAudioResult Sounds,string? EngineRoot=null,bool DiscardOutsideEdits=false){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Sounds);
        var Served=DccUiHudEngine.PathsOf(Recipe,UiFolder(GameDirectory));
        var Files=new DccUiHudFiles(GameDirectory,EngineRoot);
        var Made=DccUiHudEngine.Compile(Recipe,Files,Served);
        if(Made.Errors.Count>0){throw new InvalidOperationException("この画面はゲームで使えないため、保存していません。"+string.Join(" ",Made.Errors));}
        foreach(var Event in DccUiHudSource.Events(Recipe)){
            if(OtherCaseOf(Path.Combine(GameDirectory,DccUiHudSource.EventPath(Event))) is {} Other){
                throw new InvalidOperationException($"合図「{Event}」は、ほかの画面の合図「{Other}」と、大文字と小文字だけが違います。「{Other}」と書くか、別の名前にしてください。");
            }
        }
        DccGeneratedSource.RequireNotEdited(GameDirectory,DccUiHudSource.ValuesPath(Recipe));
        var RecipePath=$"{Served.Folder}/{Served.Stem}{DccUiHudRecipe.Suffix}";
        if(!DiscardOutsideEdits&&IsUiEditedOutside(GameDirectory,RecipePath,Served)){
            throw new DccOutsideEditException($"「{Served.Screen}」か、その見た目は、この道具の外で直されています。保存すると、その直しが消えます。別の名前で保存するか、消してよければ、そう選んでください。");
        }

        string Full(string Relative)=>Path.Combine(GameDirectory,Relative);
        Directory.CreateDirectory(Full(Served.Folder));
        var Sidecars=new List<string>{Served.Look,Served.Confirm,Served.Cancel};
        Sidecars.AddRange(Files.CopyPending(Made.Font));
        Recipe.WrittenMark=MarkOf(Made.Screen,Made.Look);
        File.WriteAllText(Full(RecipePath),Recipe.ToJson()+"\n",new UTF8Encoding(false));
        Sidecars.Add(RecipePath);
        File.WriteAllText(Full(Served.Screen),Made.Screen,new UTF8Encoding(false));
        File.WriteAllText(Full(Served.Look),Made.Look,new UTF8Encoding(false));
        DccVideoFileWriter.WriteWavMono16(Full(Served.Confirm),Sounds.ConfirmPcm,Sounds.SampleRate);
        DccVideoFileWriter.WriteWavMono16(Full(Served.Cancel),Sounds.CancelPcm,Sounds.SampleRate);

        foreach(var Event in DccUiHudSource.Events(Recipe)){
            if(DccUiHudScene.GameDeclares(GameDirectory,Event)){continue;}
            DccGeneratedSource.WriteShared(GameDirectory,DccUiHudSource.EventPath(Event),DccUiHudSource.EventCode(Event));
            Sidecars.Add(DccUiHudSource.EventPath(Event));
        }
        DccGeneratedSource.Write(GameDirectory,DccUiHudSource.ValuesPath(Recipe),DccUiHudSource.ValuesCode(Recipe));
        DccGeneratedSource.WriteShared(GameDirectory,DccUiHudSource.ActionsPath(Recipe),DccUiHudSource.ActionsCode(Recipe));
        Sidecars.Add(DccUiHudSource.ValuesPath(Recipe));
        Sidecars.Add(DccUiHudSource.ActionsPath(Recipe));
        if(!DccUiHudScene.GameWritesInput(GameDirectory)){
            DccGeneratedSource.WriteShared(GameDirectory,DccUiHudSource.InputPath,DccUiHudSource.InputCode);
            Sidecars.Add(DccUiHudSource.InputPath);
        }
        return new DccSavedAssetResult(Served.Screen,Full(Served.Screen),Sidecars);
    }

    /// <summary>大文字と小文字だけが違う名前のファイルがあれば、その名前。</summary>
    private static string? OtherCaseOf(string Full){
        var Folder=Path.GetDirectoryName(Full)!;
        if(!Directory.Exists(Folder)){return null;}
        var Own=Path.GetFileNameWithoutExtension(Full);
        return Directory.EnumerateFiles(Folder,"*.cs").Select(static Name=>Path.GetFileNameWithoutExtension(Name)).FirstOrDefault(Name=>Name!=Own&&string.Equals(Name,Own,StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>画面か見た目が、最後に書き出した時と違うか。編集データの無い画面は、人が書いた物とみなす。</summary>
    private static bool IsUiEditedOutside(string GameDirectory,string RecipePath,DccUiHudEngine.Paths Served){
        var Screen=Path.Combine(GameDirectory,Served.Screen);
        var Look=Path.Combine(GameDirectory,Served.Look);
        if(!File.Exists(Screen)&&!File.Exists(Look)){return false;}
        var Edited=Path.Combine(GameDirectory,RecipePath);
        if(!File.Exists(Screen)||!File.Exists(Look)||!File.Exists(Edited)){return true;}
        return DccUiHudRecipe.ReadJson(File.ReadAllText(Edited)).WrittenMark!=MarkOf(File.ReadAllText(Screen),File.ReadAllText(Look));
    }
    private static string MarkOf(string Screen,string Look)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes((Screen+Look).ReplaceLineEndings("\n"))))[..16];

    /// <summary>その見た目を書き出した編集データ。無いか、道具の外で直されていれば <see langword="null"/>。</summary>
    internal static DccUiHudRecipe? UiRecipeOf(string GameDirectory,string Look){
        var Folder=UiFolder(GameDirectory);
        if(!Look.StartsWith(Folder+"/",StringComparison.Ordinal)){return null;}
        var Served=new DccUiHudEngine.Paths(Folder,Path.GetFileNameWithoutExtension(Look));
        var RecipePath=$"{Folder}/{Served.Stem}{DccUiHudRecipe.Suffix}";
        if(!File.Exists(Path.Combine(GameDirectory,RecipePath))||IsUiEditedOutside(GameDirectory,RecipePath,Served)){return null;}
        return DccUiHudRecipe.ReadJson(File.ReadAllText(Path.Combine(GameDirectory,RecipePath)));
    }

    /// <summary>画面のファイルを置く所。ゲームに Assets/UI があれば、その書き方に合わせる。Windows のほかでは、大文字と小文字が違うと見つからない。</summary>
    private static string UiFolder(string GameDirectory){
        var Assets=Path.Combine(GameDirectory,"Assets");
        if(!Directory.Exists(Assets)){return DccUiHudRecipe.Folder;}
        var Found=Directory.EnumerateDirectories(Assets).Select(Path.GetFileName).FirstOrDefault(static Name=>string.Equals(Name,"Ui",StringComparison.OrdinalIgnoreCase));
        return "Assets/"+(Found??"Ui");
    }
}

/// <summary>保存すると、道具の外での直しが消える。</summary>
public sealed class DccOutsideEditException(string Message):InvalidOperationException(Message);
