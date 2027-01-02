namespace AIGameEngine.Authoring.Dcc;

/// <param name="SequenceRelativePath">ゲームが再生する時間割。</param>
/// <param name="EditRelativePath">編集データ。</param>
/// <param name="AudioRelativePath">曲、声、効果音を混ぜた WAV。なければ空。</param>
/// <param name="Notes">書き出せなかった物、置けなかった物と理由。</param>
public sealed record DccAiTimelineExportResult(
    string SequenceRelativePath,
    string EditRelativePath,
    string AudioRelativePath,
    double LengthSeconds,
    int CameraCutCount,
    int SubtitleCount,
    int AudioTrackCount,
    IReadOnlyList<string> Notes,
    string Summary);

public sealed record DccAiDialogueResult(
    string ScriptRelativePath,
    string SequenceRelativePath,
    string Title,
    int LineCount,
    int CameraCutCount,
    int AudioTrackCount,
    string Summary);

public sealed record DccAiCinematicCameraResult(
    string RelativePath,
    string AssetName,
    string RailKind,
    float VerticalFovDegrees,
    float RuleOfThirdsScore,
    bool FramingPassed,
    string Summary,
    string SequenceRelativePath="");

public static partial class DccAiCommandService{
    /// <summary>
    /// 保存してある演出を、ゲームが流せる形に書き出し直してシーンに置く。絵の動画は、シーンを描ける Studio の「出力」で作る。
    /// </summary>
    /// <param name="LengthTicks">長さ（1 秒を 60）。0 なら保存した長さのまま。</param>
    public static DccAiTimelineExportResult ExportTimelineSequence(GameWorkspace Workspace,string GameName,string SequenceId,int LengthTicks=0,bool PlaceInScene=true,string? ScenePath=null,DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        ArgumentOutOfRangeException.ThrowIfNegative(LengthTicks);
        var GameDir=Workspace.GameDirectory(GameName);
        var Opened=DccRecipeFiles.Target(GameDir,DccTimelineDocument.Folder,DccTimelineDocument.Suffix,SequenceId);
        if(!File.Exists(Opened)){
            var Known=string.Join("、",DccRecipeFiles.List(GameDir,DccTimelineDocument.Folder,DccTimelineDocument.Suffix).Select(static Entry=>Entry.Name));
            if(Known.Length==0){Known="まだ 1 つもありません";}
            throw new InvalidOperationException($"保存した演出「{SequenceId}」がありません。保存した演出：{Known}。会話カットシーンかタイムラインで作ってから書き出してください。");
        }
        var Document=DccTimelineDocument.ReadJson(File.ReadAllText(Opened));
        // ファイル名を名前にする。中の名前と違っていても、別のファイルに書かない。
        Document.Rename(Path.GetFileName(Opened)[..^DccTimelineDocument.Suffix.Length]);
        var Outside=0;
        if(LengthTicks>0){Outside=DccTimelineEdits.SetLength(Document,LengthTicks);}
        DccTimelineCast.Renew(Document,SceneText:null,PlayerId:null);
        var Saved=DccAssetBridge.SaveTimelineAsset(GameDir,Document);
        var (Scene,Notes)=PlaceTimeline(Workspace,GameName,GameDir,Document,Saved,PlaceInScene,ScenePath,OpenScene);
        if(Outside>0){Notes=[..Notes,$"長さの外にある {Outside} 個は、残してありますが流れません"];}
        var Sounds=DccTimelineAudio.Collect(Document,GameDir).SoundCount;
        var Subtitles=DccTimelineSubtitles.Read(Document.Sequence).Count;
        var Summary=$"演出を書き出しました: {Saved.RuntimePath}（{Document.LengthSeconds:0.0} 秒、カット {Document.CameraCuts.Count}、字幕 {Subtitles}、音 {Sounds}）"+PlacedText(PlaceInScene,Scene)+NotesText(Notes);
        return new(Saved.RuntimePath,Saved.Saved.RelativePath,Saved.SoundPath,Document.LengthSeconds,Document.CameraCuts.Count,Subtitles,Sounds,Notes,Summary);
    }

    /// <param name="RawLines">台本。空なら <paramref name="Preset"/> の見本を使う。</param>
    public static DccAiDialogueResult GenerateDialogueCutscene(
        GameWorkspace Workspace,
        string GameName,
        string Title="HeroAndSage",
        string Preset="hero_sage",
        string? RawLines=null,
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Script=DccDialogueScript.CreateSample(Preset);
        var Source="見本の台本から作りました: ";
        if(!string.IsNullOrWhiteSpace(RawLines)){
            Script=DccDialogueCutsceneBuilder.ParseSimpleScript(Title,RawLines);
            Source="台本から作りました: ";
        }
        if(!string.IsNullOrWhiteSpace(Title)){Script.Title=Title;}
        Script.Title=FreeTimelineName(GameDir,DccAssetBridge.SanitizeFileStem(Script.Title,"dcc_dialogue"),DccDialogueScript.Suffix);
        var Cutscene=DccDialogueCutsceneBuilder.Build(Script,GameDirectory:GameDir);
        var Written=DccAssetBridge.SaveTimelineAsset(GameDir,Cutscene.Document);
        var Saved=DccAssetBridge.SaveDialogueScriptAsset(GameDir,Script);
        var (Scene,Notes)=PlaceTimeline(Workspace,GameName,GameDir,Cutscene.Document,Written,PlaceInScene,ScenePath,OpenScene);
        return new(Saved.RelativePath,Written.RuntimePath,Script.Title,Script.Lines.Count,Cutscene.CameraCuts.Count,Cutscene.AudioTracks.Count,
            Source+Written.RuntimePath+"（"+Cutscene.Summary+"）"+PlacedText(PlaceInScene,Scene)+NotesText(Notes));
    }

    /// <param name="SubjectName">写す物の、シーンでの名前。空なら原点を写す。</param>
    public static DccAiCinematicCameraResult GenerateCinematicCamera(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="HeroRevealOrbit",
        string Preset="orbit",
        string SubjectName="",
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var SafeName=FreeTimelineName(GameDir,DccAssetBridge.SanitizeFileStem(AssetName,"cinema_cam"),DccCinematicCameraRecipe.Suffix,DccCinematicCameraRecipe.Folder);
        var Recipe=DccCinematicCameraRecipe.CreatePreset(Preset,SafeName);
        Recipe.SubjectName=SubjectName;
        var Eval=DccCinematicCameraEngine.Evaluate(Recipe);
        DccSavedAssetResult? Saved=null;
        IReadOnlyList<string> Notes=[];
        string? Scene=null;
        if(PlaceInScene){
            Scene=PlaceInto(Workspace,GameName,ScenePath,Doc=>{
                var (Written,Placed)=DccAssetBridge.PlaceCinematicCamera(GameDir,Recipe,Doc);
                (Saved,Notes)=(Written,Placed.Notes);
                return (Placed.Text,Placed.Id);
            },OpenScene);
        }
        if(Saved==null){
            if(SubjectName.Length>0){Notes=["シーンに置いていないため、写す物の場所に合わせていません"];}
            var Written=DccAssetBridge.SaveTimelineAsset(GameDir,DccCinematicCameraEngine.BuildTimeline(Recipe));
            Saved=DccAssetBridge.SaveCinematicCameraAsset(GameDir,Recipe) with{SidecarRelativePaths=[Written.RuntimePath]};
        }
        return new(Saved.RelativePath,SafeName,Recipe.RailKind.ToString(),Eval.VerticalFovDegrees,Eval.RuleOfThirdsScore,Eval.FramingPassed,
            "カメラワークを保存しました: "+Eval.Summary+PlacedText(PlaceInScene,Scene)+NotesText(Notes),Saved.SidecarRelativePaths[0]);
    }

    private static (string? Scene,IReadOnlyList<string> Notes) PlaceTimeline(GameWorkspace Workspace,string GameName,string GameDir,DccTimelineDocument Document,DccSavedTimeline Saved,bool PlaceInScene,string? ScenePath,DccOpenScenePlacer? OpenScene){
        if(!PlaceInScene){return (null,Saved.Notes);}
        var Notes=Saved.Notes;
        var Scene=PlaceInto(Workspace,GameName,ScenePath,Doc=>{
            var Placed=DccTimelineScene.Place(Doc,GameDir,Document,Saved,EngineRoot:Workspace.EngineRoot);
            Notes=Placed.Notes;
            return (Placed.Text,Placed.Id);
        },OpenScene);
        return (Scene,Notes);
    }

    /// <summary>編集データ、演出、時間割のどれとも重ならない名前。</summary>
    internal static string FreeTimelineName(string GameDir,string Name,string Suffix,string Folder=DccTimelineDocument.Folder){
        var Free=Name;
        for(var Number=2;File.Exists(DccRecipeFiles.Target(GameDir,Folder,Suffix,Free))
            ||File.Exists(DccRecipeFiles.Target(GameDir,DccTimelineDocument.Folder,DccTimelineDocument.Suffix,Free))
            ||File.Exists(DccRecipeFiles.Target(GameDir,DccTimelineDocument.Folder,DccTimelineDocument.RuntimeSuffix,Free));Number++){Free=Name+Number;}
        return Free;
    }

    private static string NotesText(IReadOnlyList<string> Notes){
        if(Notes.Count==0){return "";}
        return " · 注意: "+string.Join(" / ",Notes);
    }
}
