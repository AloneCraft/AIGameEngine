using System.Text;
using static AIGameEngine.Contracts.UiText;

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
        if(Made.Errors.Count>0){throw new InvalidOperationException(T("この画面はゲームで使えないため、保存していません。","This screen cannot be used in the game, so it was not saved. ","Esta pantalla no se puede usar en el juego, así que no se guardó. ","此界面无法在游戏中使用，因此未保存。","이 화면은 게임에서 쓸 수 없어 저장하지 않았습니다. ")+string.Join(" ",Made.Errors));}
        foreach(var Event in DccUiHudSource.Events(Recipe)){
            if(OtherCaseOf(Path.Combine(GameDirectory,DccUiHudSource.EventPath(Event))) is {} Other){
                throw new InvalidOperationException(T($"合図「{Event}」は、ほかの画面の合図「{Other}」と、大文字と小文字だけが違います。「{Other}」と書くか、別の名前にしてください。",$"The signal “{Event}” differs from another screen’s signal “{Other}” only in letter case. Write “{Other}” or use a different name.",$"La señal “{Event}” solo se diferencia en mayúsculas de la señal “{Other}” de otra pantalla. Escribe “{Other}” o usa otro nombre.",$"信号“{Event}”与其他界面的信号“{Other}”只有大小写不同。请写成“{Other}”，或换一个名称。",$"신호 '{Event}'은(는) 다른 화면의 신호 '{Other}'과(와) 대소문자만 다릅니다. '{Other}'(으)로 쓰거나 다른 이름을 사용하세요."));
            }
        }
        DccGeneratedSource.RequireNotEdited(GameDirectory,DccUiHudSource.ValuesPath(Recipe));
        var RecipePath=$"{Served.Folder}/{Served.Stem}{DccUiHudRecipe.Suffix}";
        if(!DiscardOutsideEdits&&IsUiEditedOutside(GameDirectory,RecipePath,Served)){
            throw new DccOutsideEditException(T($"「{Served.Screen}」か、その見た目は、この道具の外で直されています。保存すると、その直しが消えます。別の名前で保存するか、消してよければ、そう選んでください。",$"“{Served.Screen}” or its look was edited outside this tool. Saving would lose those edits. Save with a different name, or choose to discard them.",$"“{Served.Screen}” o su apariencia se modificó fuera de esta herramienta. Al guardar se perderían esos cambios. Guarda con otro nombre o elige descartarlos.",$"“{Served.Screen}”或其外观已在此工具之外修改。保存会丢失这些修改。请用其他名称保存，或在可以丢弃时选择丢弃。",$"'{Served.Screen}' 또는 그 모양이 이 도구 밖에서 수정되었습니다. 저장하면 그 수정이 사라집니다. 다른 이름으로 저장하거나, 지워도 되면 그렇게 선택하세요."));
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
