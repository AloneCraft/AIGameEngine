using System.Numerics;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAssetBridge{
    /// <summary>
    /// 造形の編集データ（<c>.shape.json</c>）と、ゲームが読む形（<c>.glb</c>）を保存する。
    /// この道具が書いた時から変わっている GLB や、ほかから取り込んだ GLB は上書きしない。
    /// </summary>
    public static DccSavedAssetResult SaveShapeAsset(string GameDirectory,DccShapeRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Full=DccRecipeFiles.Target(GameDirectory,DccShapeRecipe.Folder,DccShapeRecipe.Suffix,Recipe.Name);
        var Stem=Path.GetFileName(Full)[..^DccShapeRecipe.Suffix.Length];
        var Model=ShapeModelPath(Stem);
        var Files=new DccOutputFiles(GameDirectory,Full);
        Files.RequireOwn(Model,Files.HasRecipe);
        var Mesh=Recipe.BuildMesh();
        if(Mesh.TriangleCount==0){throw new InvalidOperationException(T("形が残っていません。削りすぎた所を戻してください。","No shape remains. Restore the areas that were carved too much.","No queda ninguna forma. Restaura las zonas talladas en exceso.","形状已不存在。请恢复削减过多的部分。","남은 형태가 없습니다. 너무 많이 깎은 부분을 되돌리세요."));}
        WriteGlb(ForGame(Mesh),Path.Combine(GameDirectory,Model));
        Files.SaveRecipe(Recipe.ToJson(),[Model]);
        return new DccSavedAssetResult(DccShapeRecipe.Folder+"/"+Stem+DccShapeRecipe.Suffix,Full,[Model]);
    }

    internal static string ShapeModelPath(string Stem)=>$"{DccShapeRecipe.Folder}/{Stem}.glb";

    /// <summary>動かした骨の姿勢を保存する。ゲームの動きとして読む仕組みはまだなく、続きから直すためのデータ。</summary>
    public static DccSavedAssetResult SavePoseAsset(string GameDirectory,DccPoseRecipe Recipe){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(Recipe);
        var Full=DccRecipeFiles.Target(GameDirectory,DccPoseRecipe.Folder,DccPoseRecipe.Suffix,Recipe.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,Recipe.ToJson()+"\n",new UTF8Encoding(false));
        return new DccSavedAssetResult(DccPoseRecipe.Folder+"/"+Path.GetFileName(Full),Full,[]);
    }

    /// <summary>
    /// 編集中の座標の形を、GLB に書く形に直す。GLB を読み込むと Z が逆の F になるので、先に逆にしておく（逆にした面は、表が裏返らないよう並びも替える）。
    /// 継ぎ目のない画像をそのまま貼れるよう、UV は 1 m で 1 枚になる箱の投影にする。
    /// </summary>
    private static DccMeshData ForGame(DccMeshData Mesh){
        var Slots=new Dictionary<(int Vertex,int Side),int>();
        var Positions=new List<Vector3>(Mesh.Positions.Length);
        var Normals=new List<Vector3>(Mesh.Positions.Length);
        var Uvs=new List<Vector2>(Mesh.Positions.Length);
        var Indices=new int[Mesh.Indices.Length];
        for(var First=0;First<Indices.Length;First+=3){
            var A=Mesh.Positions[Mesh.Indices[First]];
            var Face=Vector3.Cross(Mesh.Positions[Mesh.Indices[First+1]]-A,Mesh.Positions[Mesh.Indices[First+2]]-A);
            var Side=SideOf(Face);
            for(var Corner=0;Corner<3;Corner++){
                var Vertex=Mesh.Indices[First+Corner];
                if(!Slots.TryGetValue((Vertex,Side),out var Slot)){
                    Slot=Positions.Count;
                    Slots.Add((Vertex,Side),Slot);
                    var P=Mesh.Positions[Vertex];
                    var N=Mesh.Normals[Vertex];
                    Positions.Add(P with{Z=-P.Z});
                    Normals.Add(N with{Z=-N.Z});
                    Uvs.Add(SideUv(P,Side));
                }
                Indices[First+(3-Corner)%3]=Slot;
            }
        }
        return new DccMeshData{Positions=[..Positions],Normals=[..Normals],Uvs=[..Uvs],Indices=Indices};
    }

    private static int SideOf(Vector3 Face){
        var Size=Vector3.Abs(Face);
        if(Size.X>=Size.Y&&Size.X>=Size.Z){return Face.X>=0f?0:1;}
        if(Size.Y>=Size.Z){return Face.Y>=0f?2:3;}
        return Face.Z>=0f?4:5;
    }

    /// <summary>外から見て左右が逆にならない向きで、画像を貼る。画像の上は +U、上下の面では +F。</summary>
    private static Vector2 SideUv(Vector3 P,int Side)=>Side switch{
        0=>new(P.Z,-P.Y),
        1=>new(-P.Z,-P.Y),
        2=>new(P.X,-P.Z),
        3=>new(P.X,P.Z),
        4=>new(-P.X,-P.Y),
        _=>new(P.X,-P.Y)
    };
}
