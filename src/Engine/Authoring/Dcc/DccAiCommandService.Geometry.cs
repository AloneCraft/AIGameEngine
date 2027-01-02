using System.Numerics;
using static AIGameEngine.Contracts.UiText;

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
        if(!(Scale>=0.25f&&Scale<=4f)){throw new ArgumentOutOfRangeException(nameof(Scale),T($"大きさは 0.25 から 4 までです。指定された値: {Scale}",$"Size must be 0.25 to 4. Given: {Scale}",$"El tamaño va de 0.25 a 4. Valor indicado: {Scale}",$"大小范围为 0.25 到 4。指定的值: {Scale}",$"크기는 0.25에서 4까지입니다. 지정한 값: {Scale}"));}
        if(!(Blend>=0.02f&&Blend<=0.6f)){throw new ArgumentOutOfRangeException(nameof(Blend),T($"なじませる幅は 0.02 から 0.6 までです。指定された値: {Blend}",$"Blend width must be 0.02 to 0.6. Given: {Blend}",$"El ancho de fusión va de 0.02 a 0.6. Valor indicado: {Blend}",$"融合宽度范围为 0.02 到 0.6。指定的值: {Blend}",$"섞는 폭은 0.02에서 0.6까지입니다. 지정한 값: {Blend}"));}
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
        var Summary=T($"3D モデルを作りました: {Model}（{Recipe.BaseShape}、{Mesh.TriangleCount} 三角形）。続きは Studio の粘土で「{Recipe.Name}」を開いて直せます",$"Created a 3D model: {Model} ({Recipe.BaseShape}, {Mesh.TriangleCount} triangles). To keep editing, open “{Recipe.Name}” in Studio's Clay",$"Modelo 3D creado: {Model} ({Recipe.BaseShape}, {Mesh.TriangleCount} triángulos). Para seguir, abre «{Recipe.Name}» en Arcilla de Studio",$"已生成 3D 模型: {Model}（{Recipe.BaseShape}，{Mesh.TriangleCount} 个三角形）。可在 Studio 的黏土中打开“{Recipe.Name}”继续修改",$"3D 모델을 만들었습니다: {Model} ({Recipe.BaseShape}, 삼각형 {Mesh.TriangleCount}개). 이어서 Studio의 점토에서 ‘{Recipe.Name}’을(를) 열어 고칠 수 있습니다")+PlacedText(PlaceInScene,PlacedScene);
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
        throw new ArgumentException(T($"形「{ShapeKind}」はありません。使える形: {string.Join(", ",DccShapeRecipe.BaseShapes)}",$"There is no shape “{ShapeKind}”. Available shapes: {string.Join(", ",DccShapeRecipe.BaseShapes)}",$"No existe la forma «{ShapeKind}». Formas disponibles: {string.Join(", ",DccShapeRecipe.BaseShapes)}",$"没有形状“{ShapeKind}”。可用的形状: {string.Join(", ",DccShapeRecipe.BaseShapes)}",$"‘{ShapeKind}’ 형태는 없습니다. 사용할 수 있는 형태: {string.Join(", ",DccShapeRecipe.BaseShapes)}"));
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
