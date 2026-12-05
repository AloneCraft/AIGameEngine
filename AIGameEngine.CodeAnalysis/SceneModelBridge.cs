using System.Collections.Immutable;
using AIGameEngine.SceneModel;
using AIGameEngine.SceneModel.Json;
using Microsoft.CodeAnalysis;
namespace AIGameEngine.CodeAnalysis;
/// <summary>
/// シーンJSON文書から<see cref="SceneEmitModel"/>を生成する（ADR-0070）。シーン解析とコード生成の間にある唯一の境界。
///
/// <para>
/// <b>シンボルを保持するオブジェクトをこのクラスの外へ渡さない。</b><c>ISymbol</c>は<c>Compilation</c>をルート参照し、値の等価性も持たない。
/// そのため<c>IncrementalValuesProvider</c>を経由させるとキャッシュが機能せず、メモリリークも起きる。
/// </para>
///
/// <para>
/// <b>診断は報告しない。</b>文書の問題は<see cref="SceneJsonDslAnalyzer"/>が報告する。ここではそれらの問題を、シーンを出力するかどうかの
/// 判定にのみ使う（<see cref="SceneEmitModel.HasErrors"/>）。
/// </para>
/// </summary>
internal static class SceneModelBridge{
    /// <summary>ADR-0070：シーンJSON文書。エンジンプロジェクト外、またはテキストがない場合は<c>null</c>。</summary>
    internal static SceneEmitModel?TryAnalyzeJson(AdditionalText File,Compilation Compilation,CancellationToken CancellationToken){
        if(Compilation.GetTypeByMetadataName(SceneDslWellKnownNames.SceneInterfaceMetadataName)is null
            ||File.GetText(CancellationToken)is not{}Text){
            return null;
        }
        var Scene=SceneJsonSceneAnalyzer.Analyze(Text.ToString(),Compilation);
        var AddSampleSpatialBounds=string.Equals(Scene.Namespace,"UserEcsProject.Scenes",StringComparison.Ordinal);
        SceneEmitNode?Root;
        if(Scene.Root is{}JsonRoot){
            Root=ToEmitNode(JsonRoot,AddSampleSpatialBounds);
        }else{
            Root=null;
        }
        string 選んだ値;
        if(Scene.Namespace is null){
            選んだ値=Scene.ClassName;
        }else{
            選んだ値=Scene.Namespace+"."+Scene.ClassName;
        }
        int 選んだ値2;
        if(Root is{}Emitted){
            選んだ値2=CountNodes(Emitted);
        }else{
            選んだ値2=0;
        }
        return new SceneEmitModel(
            Scene.Namespace,
            Scene.ClassName,
            選んだ値,
            Root,
            選んだ値2,
            Scene.StartupOrder.HasValue,
            Scene.StartupOrder??0,
            Scene.HasErrors,
            File.Path,
            DeclarationPosition:0);
    }
    private static int CountNodes(SceneEmitNode Node){
        var Count=1;
        foreach(var Child in Node.Children){Count+=CountNodes(Child);}
        return Count;
    }
    private static SceneEmitNode ToEmitNode(SceneJsonNode Node,bool AddSampleSpatialBounds){
        var Components=WithGeneratedComponents(Node.Components.Select(static Component=>new SceneEmitComponent(Component.TypeFullyQualifiedName,Component.EmitExpressionText)),AddSampleSpatialBounds);
        var Children=ImmutableArray.CreateBuilder<SceneEmitNode>(Node.Children.Length);
        foreach(var Child in Node.Children){
            Children.Add(ToEmitNode(Child,AddSampleSpatialBounds));
        }
        var Path=new NodePath(Node.Path);
        Guid.TryParse(Node.Id,out var NodeId);
        return new SceneEmitNode(BuildLocalName(Path),Path.ToDisplayString(),Node.Name,NodeId,Components,Children.ToImmutable());
    }
    /// <summary>宣言済みコンポーネントと、生成処理が追加するコンポーネント。</summary>
    private static ImmutableArray<SceneEmitComponent>WithGeneratedComponents(IEnumerable<SceneEmitComponent>Declared,bool AddSampleSpatialBounds){
        var Components=ImmutableArray.CreateBuilder<SceneEmitComponent>();
        bool HasTransform=false;
        bool HasRenderableMesh=false;
        bool HasSpatialBounds=false;
        foreach(var Component in Declared){
            Components.Add(Component);
            HasTransform|=string.Equals(Component.TypeFullyQualifiedName,"global::AIGameEngine.Entities.Transform",StringComparison.Ordinal);
            HasRenderableMesh|=string.Equals(Component.TypeFullyQualifiedName,"global::AIGameEngine.Runtime.Windows.StaticMesh",StringComparison.Ordinal)
                ||string.Equals(Component.TypeFullyQualifiedName,"global::AIGameEngine.Runtime.Windows.PrimitiveMesh",StringComparison.Ordinal);
            HasSpatialBounds|=string.Equals(Component.TypeFullyQualifiedName,"global::AIGameEngine.Entities.SpatialBounds",StringComparison.Ordinal);
        }
        // サンプル実行ファイルは、生成時にレンダリング可能なSceneノードをグローバルインデックスへ登録する。
        // 生成するコンポーネントは明示的かつ決定的である。実行時のメッシュ境界を推測して追加することはない。
        if(AddSampleSpatialBounds&&HasTransform&&HasRenderableMesh&&!HasSpatialBounds){
            Components.Add(new SceneEmitComponent(
                "global::AIGameEngine.Entities.SpatialBounds",
                "global::AIGameEngine.Entities.SpatialBounds.UnitCube"));
        }
        return Components.ToImmutable();
    }
    /// <summary>
    /// <c>NodePath</c>から生成コードのローカル変数名を作る(<c>Node</c>/<c>Node_0</c>/<c>Node_0_1</c>)。
    /// <c>Name</c>を使わないのは、識別子である保証がまったく無いため(省略可能で、空白も日本語も入る)。
    /// </summary>
    internal static string BuildLocalName(NodePath Path){
        if(Path.IsRoot){
            return"Node";
        }
        return"Node_"+string.Join("_",Path.Indices);
    }
}
