using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Content.Tiles;
using AIGameEngine.Numerics;
using AIGameEngine.World.Terrain;

namespace AIGameEngine.Studio;

/// <summary>
/// 地形の部品を、編集画面の粗い網目にする。形と高さの読み方はゲームと同じ部品（<see cref="TerrainCellMesh"/>）を使うので、
/// 描く表示、クリックの判定、視点を寄せる範囲がゲームの地形と重なる。
/// </summary>
internal sealed partial record ScenePreviewGeometry{
    /// <summary>平面は 8×8、球は 6 面をそれぞれ 2×2 のマスに分ける。マス 1 つの一辺は 16 の四角。</summary>
    private const int TerrainPreviewQuads=16;
    private const int TerrainPreviewPlanarDepth=3;
    private const int TerrainPreviewSphereDepth=1;
    private static readonly Vector3 TerrainColor=new(.5f,.5f,.47f);

    /// <param name="ResolveFile">高さのタイルの索引の、ファイルの場所を返す。見つからなければ平らな形にする。</param>
    private static IEnumerable<TerrainCellMesh> TerrainMeshes(JsonNode? Members,Vector3 Position,Func<string,string?>? ResolveFile,CancellationToken Token){
        var Shape=TerrainShape.Planar;
        if(string.Equals(Members?["Shape"]?.ToString(),nameof(TerrainShape.Sphere),StringComparison.Ordinal)||Members?["Shape"]?.ToString()=="1"){Shape=TerrainShape.Sphere;}
        var Size=(float?)Members?["SizeMeters"]??1000f;
        if(!(Size>0)||!float.IsFinite(Size)){yield break;}
        var Depth=TerrainPreviewPlanarDepth;
        if(Shape==TerrainShape.Sphere){Depth=TerrainPreviewSphereDepth;}
        var Settings=new TerrainSettings(Shape,new(LogicalScalar.FromSingle(Position.X),LogicalScalar.FromSingle(Position.Y),LogicalScalar.FromSingle(Position.Z)),
            LogicalScalar.FromSingle(Size),TerrainPreviewQuads,Depth);
        ITerrainHeightField Heights=FlatTerrainHeightField.Instance;
        using var Pyramid=OpenHeights((string?)Members?["HeightTiles"],ResolveFile);
        if(Pyramid!=null){Heights=new TilePyramidHeightField(Pyramid,(int?)Members?["HeightLevel"]??0);}
        var Faces=Settings.FaceCount;
        for(var Face=0;Face<Faces;Face++){
            for(var Y=0;Y<1<<Depth;Y++){
                for(var X=0;X<1<<Depth;X++){
                    Token.ThrowIfCancellationRequested();
                    yield return TerrainCellMesh.Build(Settings,new(new(Face,Depth,X,Y),0),Heights);
                }
            }
        }
    }

    private static TilePyramid? OpenHeights(string? Tiles,Func<string,string?>? ResolveFile){
        if(string.IsNullOrEmpty(Tiles)||ResolveFile?.Invoke(Tiles) is not {} PathName){return null;}
        try{return TilePyramid.Open(PathName);}
        catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException){return null;}
    }

    /// <summary>ゲームのフォルダーにある索引を読む。組み立てで作る地形は、作った先（obj\cge-content\tiles）にある。</summary>
    private static string? FindTiles(string GameDirectory,string? TemplateDirectory,string Tiles)=>
        FindAsset(GameDirectory,Tiles,".cgetiles")??FindAsset(TemplateDirectory,Tiles,".cgetiles")
            ??FindAsset(GameDirectory,"obj/cge-content/tiles/"+Path.GetFileName(Tiles),".cgetiles");
}
