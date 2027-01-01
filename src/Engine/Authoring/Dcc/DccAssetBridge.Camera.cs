using System.Numerics;
using System.Text;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>カメラワークの編集データだけを保存する。</summary>
    public static DccSavedAssetResult SaveCinematicCameraAsset(string GameDirectory,DccCinematicCameraRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        DccCinematicCameraEngine.Check(Recipe);
        var Rel=$"{DccCinematicCameraRecipe.Folder}/{SanitizeFileStem(Recipe.Name,"cinema_cam")}{DccCinematicCameraRecipe.Suffix}";
        var Full=Path.Combine(GameDirectory,Rel);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        return new(Rel,Full,[]);
    }

    /// <summary>
    /// カメラワークを保存し、ゲームで流せる演出にしてシーンに置く。被写体の名前があれば、シーンでの場所と向きに合わせる。
    /// </summary>
    public static (DccSavedAssetResult Saved,ScenePlacedSequence Placed) PlaceCinematicCamera(string GameDirectory,DccCinematicCameraRecipe Recipe,Document Doc){
        DccCinematicCameraEngine.Check(Recipe);
        var (Subject,Turn)=(Vector3.Zero,0f);
        if(Recipe.SubjectName.Length>0){
            var Found=DccTimelineScene.PlaceOf(Doc.Text,Recipe.SubjectName)??throw new InvalidOperationException($"写す物「{Recipe.SubjectName}」がシーンにありません。");
            (Subject,Turn)=(Found.Position,Found.TurnDegrees.Y);
        }
        var Document=DccCinematicCameraEngine.BuildTimeline(Recipe,Subject,Turn);
        var Written=SaveTimelineAsset(GameDirectory,Document);
        var Saved=SaveCinematicCameraAsset(GameDirectory,Recipe);
        var Placed=DccTimelineScene.Place(Doc,GameDirectory,Document,Written);
        var (Text,Focused)=SceneEditing.PlaceCameraFocus(new(Doc.Path,Placed.Text,Doc.Revision),DccCinematicCameraEngine.CameraName(Recipe),
            Math.Round((decimal)Recipe.FocusDistanceMeters,3),Math.Round((decimal)Recipe.ApertureFStop,3));
        List<string> Notes=[..Placed.Notes];
        if(!Focused){Notes.Add("シーンに画面全体の設定（PostProcessVolume）がないため、ピントと F 値は効きません");}
        return (Saved with{SidecarRelativePaths=[Written.RuntimePath,Written.Saved.RelativePath]},Placed with{Text=Text,Notes=Notes});
    }
}
