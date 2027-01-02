using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>ドット絵の編集データ（<c>.pixel.json</c>）と、コマを横に並べた PNG を保存する。</summary>
    public static DccSavedAssetResult SavePixelAsset(string GameDirectory,DccPixelRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Full=DccRecipeFiles.Target(GameDirectory,DccPixelRecipe.Folder,DccPixelRecipe.Suffix,Recipe.Name);
        var Stem=Path.GetFileName(Full)[..^DccPixelRecipe.Suffix.Length];
        var Picture=PixelPicturePath(Stem);
        var Files=new DccOutputFiles(GameDirectory,Full);
        Files.RequireOwn(Picture,Files.HasRecipe);
        var Sheet=Recipe.Sheet();
        if(Sheet.Width>MaxPictureSize){
            throw new InvalidOperationException(T($"書き出す絵の幅が {Sheet.Width} 画素になります。{MaxPictureSize} 以下になるよう、コマを減らすか、1 点の大きさを小さくしてください。",$"The exported picture would be {Sheet.Width} pixels wide. Reduce frames or the dot size so it is at most {MaxPictureSize}.",$"La imagen exportada tendría {Sheet.Width} píxeles de ancho. Reduce los fotogramas o el tamaño del punto para que no supere {MaxPictureSize}.",$"导出图片的宽度将达到 {Sheet.Width} 像素。请减少帧数或缩小单个点的大小，使其不超过 {MaxPictureSize}。",$"내보낼 그림의 너비가 {Sheet.Width}픽셀이 됩니다. {MaxPictureSize} 이하가 되도록 프레임을 줄이거나 점 크기를 작게 하세요."));
        }
        DccVideoFileWriter.WritePngRgba8(Path.Combine(GameDirectory,Picture),Sheet.Width,Sheet.Height,Sheet.Rgba);
        Files.SaveRecipe(Recipe.ToJson(),[Picture]);
        return new DccSavedAssetResult(Picture,Path.Combine(GameDirectory,Picture),[$"{DccPixelRecipe.Folder}/{Path.GetFileName(Full)}"]);
    }

    internal static string PixelPicturePath(string Stem)=>$"{DccPixelRecipe.Folder}/{Stem}.png";

    /// <summary>
    /// 画像の編集データ（<c>.texstudio.json</c>）と、色・法線・粗さの画像を保存する。
    /// 継ぎ目のない画像なら、3 枚をまとめた材質（<c>.material.json</c>）、9 分割の枠なら、枠を使う画面の見た目（<c>.cgeuitheme</c>）も書き出す。
    /// </summary>
    public static DccSavedAssetResult SaveTextureStudioAsset(string GameDirectory,DccTextureStudioRecipe Recipe,DccGeneratedTextureSet Set){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        ArgumentNullException.ThrowIfNull(Set);
        var Full=DccRecipeFiles.Target(GameDirectory,DccTextureStudioRecipe.Folder,DccTextureStudioRecipe.Suffix,Recipe.Name);
        var Stem=Path.GetFileName(Full)[..^DccTextureStudioRecipe.Suffix.Length];
        var Files=new DccOutputFiles(GameDirectory,Full);
        var (Color,Normal,Rough)=($"{DccTextureStudioRecipe.Folder}/{Stem}_albedo.png",$"{DccTextureStudioRecipe.Folder}/{Stem}_normal.png",$"{DccTextureStudioRecipe.Folder}/{Stem}_roughness.png");
        var Material=$"{DccTextureStudioRecipe.Folder}/{Stem}.material.json";
        var Theme=$"Assets/Ui/{Stem}_9slice.cgeuitheme";
        var IsFrame=Recipe.Kind==DccTextureKind.OrnateUiNineSlice;
        foreach(var Picture in new[]{Color,Normal,Rough}){Files.RequireOwn(Picture,Files.HasRecipe);}
        if(IsFrame){Files.RequireOwn(Theme,IsUnreadableTheme);}
        else{Files.RequireOwn(Material);}
        foreach(var (Picture,Rgba) in new[]{(Color,Set.AlbedoRgba),(Normal,Set.NormalRgba),(Rough,Set.RoughnessRgba)}){
            DccVideoFileWriter.WritePngRgba8(Path.Combine(GameDirectory,Picture),Set.Width,Set.Height,Rgba);
        }
        var Outputs=new List<string>{Color,Normal,Rough};
        if(IsFrame){
            var Look=new JsonObject{
                ["schema"]="cge-ui-theme/2",
                ["rules"]=new JsonObject{["menu"]=new JsonObject{["padding"]=Recipe.SliceFor(Set.Width)/2,["face"]=new JsonObject{["source"]=Color,["slice"]=Recipe.SliceFor(Set.Width)}}}
            };
            Files.Write(Theme,Look.ToJsonString(JsonOptions)+"\n");
            Outputs.Add(Theme);
        }else{
            var Look=LookOf(System.Numerics.Vector3.One,1f,0f,System.Numerics.Vector3.Zero);
            Look["ColorMap"]=Color;
            Look["NormalMap"]=Normal;
            Look["RoughnessMetallicMap"]=Rough;
            Files.Write(Material,Look.ToJsonString(JsonOptions)+"\n");
            Outputs.Add(Material);
        }
        Files.SaveRecipe(Recipe.ToJson(),Outputs);
        return new DccSavedAssetResult($"{DccTextureStudioRecipe.Folder}/{Path.GetFileName(Full)}",Full,Outputs);
    }

    /// <summary>この道具が前に書いていた、ゲームをビルドできなくする見た目ファイル。</summary>
    private static bool IsUnreadableTheme(string FullPath)=>File.ReadAllText(FullPath).Contains("\"nineSliceTexture\"",StringComparison.Ordinal);

    private const int MaxPictureSize=8192;
}
