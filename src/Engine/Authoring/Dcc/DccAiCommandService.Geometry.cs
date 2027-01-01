using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAiCommandService{
    /// <summary>決まった形を元にした粘土を作る。編集データも残すので、Studio の粘土で続きから直せる。</summary>
    public static DccAiGeometryResult GenerateGeometry(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        string ShapeKind="smooth_union",
        float Scale=1.0f,
        float Blend=0.22f,
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        if(!(Scale>=0.25f&&Scale<=4f)){throw new ArgumentOutOfRangeException(nameof(Scale),$"大きさは 0.25 から 4 までです。指定された値: {Scale}");}
        if(!(Blend>=0.02f&&Blend<=0.6f)){throw new ArgumentOutOfRangeException(nameof(Blend),$"なじませる幅は 0.02 から 0.6 までです。指定された値: {Blend}");}
        var GameDir=Workspace.GameDirectory(GameName);
        var Recipe=new DccShapeRecipe{
            Name=FreeShapeName(GameDir,DccAssetBridge.SanitizeFileStem(AssetName,"dcc_model")),
            BaseShape=NormalizeShapeKind(ShapeKind),
            Scale=Scale,
            Blend=Blend
        };
        var Mesh=Recipe.BuildMesh();
        // 原点の床の上に、沈まずに立つ高さ。
        Recipe.Anchor=new Vector3(0f,-Mesh.Positions.Min(static Point=>Point.Y),0f);
        var Saved=DccAssetBridge.SaveShapeAsset(GameDir,Recipe);
        var Model=Saved.SidecarRelativePaths[0];

        string? PlacedScene=null;
        string? PlacedId=null;
        string? Revision=null;
        if(PlaceInScene){
            PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>{
                var Placed=SceneEditing.PlaceGenerated(Doc,Recipe.Name,Model,At:PlaceOf(Recipe.Anchor));
                PlacedId=Placed.Id;
                return Placed;
            },OpenScene);
            if(PlacedScene!=null){Revision=Workspace.Read(GameName,PlacedScene).Revision;}
        }
        var Colliders=0;
        if(PlacedScene!=null){Colliders=1;}
        var Summary=$"3D モデルを作りました: {Model}（{Recipe.BaseShape}、{Mesh.TriangleCount} 三角形）。続きは Studio の粘土で「{Recipe.Name}」を開いて直せます"+PlacedText(PlaceInScene,PlacedScene);
        return new DccAiGeometryResult(Model,Recipe.Name,Recipe.BaseShape,Mesh.Positions.Length,Mesh.TriangleCount,
            (Mesh.TriangleCount+127)/128,Colliders,PlacedScene,PlacedId,Revision,Summary);
    }

    /// <summary>形の種類を、決まった名前にそろえる。知らない形は、別の形で代わりにせず断る。</summary>
    public static string NormalizeShapeKind(string? ShapeKind){
        var Key=ShapeKind?.Trim().ToLowerInvariant()??"";
        if(Key=="cube"){return "box";}
        if(Key=="column"){return "pillar";}
        if(Key=="hollow"){return "hollow_box";}
        if(Key.Length==0){return "smooth_union";}
        if(DccShapeRecipe.BaseShapes.Contains(Key)){return Key;}
        throw new ArgumentException($"形「{ShapeKind}」はありません。使える形: {string.Join(", ",DccShapeRecipe.BaseShapes)}");
    }

    internal static (decimal R,decimal U,decimal F) PlaceOf(Vector3 Anchor)=>
        ((decimal)MathF.Round(Anchor.X,3),(decimal)MathF.Round(Anchor.Y,3),(decimal)MathF.Round(Anchor.Z,3));

    private static DccSdfNode BuildSdf(string ShapeKind,float Scale,float Blend)=>
        new DccShapeRecipe{Name=ShapeKind,BaseShape=ShapeKind,Scale=Scale,Blend=Blend}.BuildSdf();

    /// <summary>編集データも、取り込んだ GLB も上書きしない名前。</summary>
    private static string FreeShapeName(string GameDirectory,string Name){
        var Free=Name;
        for(var Number=2;File.Exists(DccRecipeFiles.Target(GameDirectory,DccShapeRecipe.Folder,DccShapeRecipe.Suffix,Free))||
            File.Exists(Path.Combine(GameDirectory,DccAssetBridge.ShapeModelPath(Free)));Number++){
            Free=Name+Number;
        }
        return Free;
    }
}
