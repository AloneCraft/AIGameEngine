using System.Numerics;
using System.Text;
using static AIGameEngine.Contracts.UiText;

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
            var Found=DccTimelineScene.PlaceOf(Doc.Text,Recipe.SubjectName)??throw new InvalidOperationException(T($"写す物「{Recipe.SubjectName}」がシーンにありません。",$"The subject “{Recipe.SubjectName}” is not in the scene.",$"El sujeto “{Recipe.SubjectName}” no está en la escena.",$"场景中没有拍摄对象“{Recipe.SubjectName}”。",$"촬영 대상 '{Recipe.SubjectName}'이(가) 씬에 없습니다."));
            (Subject,Turn)=(Found.Position,Found.TurnDegrees.Y);
        }
        var Document=DccCinematicCameraEngine.BuildTimeline(Recipe,Subject,Turn);
        var Written=SaveTimelineAsset(GameDirectory,Document);
        var Saved=SaveCinematicCameraAsset(GameDirectory,Recipe);
        var Placed=DccTimelineScene.Place(Doc,GameDirectory,Document,Written);
        var (Text,Focused)=SceneEditing.PlaceCameraFocus(new(Doc.Path,Placed.Text,Doc.Revision),DccCinematicCameraEngine.CameraName(Recipe),
            Math.Round((decimal)Recipe.FocusDistanceMeters,3),Math.Round((decimal)Recipe.ApertureFStop,3));
        List<string> Notes=[..Placed.Notes];
        if(!Focused){Notes.Add(T("シーンに画面全体の設定（PostProcessVolume）がないため、ピントと F 値は効きません","The scene has no full-screen settings (PostProcessVolume), so focus and F-number have no effect","La escena no tiene ajustes de pantalla (PostProcessVolume), así que el enfoque y el número F no tienen efecto","场景中没有全屏设置（PostProcessVolume），因此对焦和光圈值不起作用","씬에 화면 전체 설정(PostProcessVolume)이 없어 초점과 F값이 적용되지 않습니다"));}
        return (Saved with{SidecarRelativePaths=[Written.RuntimePath,Written.Saved.RelativePath]},Placed with{Text=Text,Notes=Notes});
    }
}
