using System.Collections.Immutable;
using AIGameEngine.SceneAnalysis;
using AIGameEngine.SceneAnalysis.Json;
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
    internal static SceneEmitModel?TryAnalyzeJson(AdditionalText File,Compilation Compilation,SceneJsonLibrary Library,CancellationToken CancellationToken){
        if(Compilation.GetTypeByMetadataName(SceneDslWellKnownNames.SceneInterfaceMetadataName) is null
            ||File.GetText(CancellationToken) is not {}Text){
            return null;
        }
        var Scene=SceneJsonSceneAnalyzer.Analyze(Text.ToString(),Compilation,Library);
        SceneEmitNode?Root=Scene.Root is {}JsonRoot?ToEmitNode(JsonRoot):null;
        return new SceneEmitModel(
            Scene.Namespace,
            Scene.ClassName,
            Scene.Namespace is null?Scene.ClassName:Scene.Namespace+"."+Scene.ClassName,
            Root,
            Root is {}Emitted?CountNodes(Emitted):0,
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

    private static SceneEmitNode ToEmitNode(SceneJsonNode Node){
        var Components=Node.Components.Select(static Component=>new SceneEmitComponent(Component.TypeFullyQualifiedName,Component.EmitExpressionText)).ToImmutableArray();
        var Children=ImmutableArray.CreateBuilder<SceneEmitNode>(Node.Children.Length);
        foreach(var Child in Node.Children){
            Children.Add(ToEmitNode(Child));
        }
        var Path=new NodePath(Node.Path);
        return new SceneEmitNode(BuildLocalName(Path),Path.ToDisplayString(),Node.Name,Components,Children.ToImmutable());
    }

    /// <summary>
    /// <c>NodePath</c>から生成コードのローカル変数名を作る(<c>Node</c>/<c>Node_0</c>/<c>Node_0_1</c>)。
    /// <c>Name</c>を使わないのは、識別子である保証がまったく無いため(省略可能で、空白も日本語も入る)。
    /// </summary>
    internal static string BuildLocalName(NodePath Path){
        if(Path.IsRoot){
            return "Node";
        }

        return "Node_"+string.Join("_",Path.Indices);
    }
}
