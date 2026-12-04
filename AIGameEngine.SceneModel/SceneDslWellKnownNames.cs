namespace AIGameEngine.SceneModel;

/// <summary>
/// Scene DSLが参照するランタイム型の名前。<b>型そのものへは決して参照しない</b> —
/// CSharpGameEngine.SceneModelからCSharpGameEngine.Entities/Coreへのアセンブリ参照を発生させないため
/// (ADR-0001、既存の全ジェネレータと同じ方針)。
/// </summary>
internal static class SceneDslWellKnownNames {
    /// <summary><c>Compilation.GetTypeByMetadataName</c>用(<c>global::</c>接頭辞を付けない)。</summary>
    internal const string SceneInterfaceMetadataName="AIGameEngine.Entities.IScene";

    /// <summary><c>SymbolDisplayFormat.FullyQualifiedFormat</c>の出力と比較する用。</summary>
    internal const string SceneInterfaceFullyQualifiedName="global::AIGameEngine.Entities.IScene";

    internal const string NodeMetadataName="AIGameEngine.Entities.Node";

    internal const string NodeFullyQualifiedName="global::AIGameEngine.Entities.Node";

    /// <summary>非RootノードへSGが自動付与する。ユーザーが明示するとSCENE115。</summary>
    internal const string ParentFullyQualifiedName="global::AIGameEngine.Entities.Parent";

    /// <summary>Component数0のノードへSGが自動付与する(Archetypeは最低1Componentを要求する)。</summary>
    internal const string SceneNodeTagFullyQualifiedName="global::AIGameEngine.Entities.SceneNodeTag";

    /// <summary>
    /// 宣言的subsetの明示的な脱出口(ADR-0040)。Rendering.View.RenderCamera.CreateFirstPersonのような
    /// 既存staticファクトリを許可するために使う。EntitiesではなくCoreに置くのは、Windowsが
    /// Entitiesを参照していないため。
    /// </summary>
    internal const string SceneFactoryAttributeMetadataName="AIGameEngine.Engine.Core.Authoring.SceneFactoryAttribute";

    /// <summary>静的Asset参照(<c>Assets.Floor</c>)を許可する静的クラスに付ける。</summary>
    internal const string SceneAssetsAttributeMetadataName="AIGameEngine.Engine.Core.Authoring.SceneAssetsAttribute";

    internal const string StartupSceneAttributeMetadataName="AIGameEngine.Entities.StartupSceneAttribute";

    /// <summary>
    /// <c>SymbolDisplayFormat.FullyQualifiedFormat</c>の出力と比較する用。ECSの<c>[GameSystem]</c>構造体は
    /// これを実装するので、構造的には非nullable structでComponentの形をしていても、Scene Componentとして
    /// 追加できてはならない(<c>SceneComponentCatalog.IsAddable</c>が使う)。
    /// </summary>
    internal const string SystemInterfaceFullyQualifiedName="global::AIGameEngine.Entities.ISystem";

    /// <summary>
    /// <c>Compilation.GetTypeByMetadataName</c>用。エンジンが実行時に埋めるComponentの印で、
    /// 作者がScene DSLへ書くことはできない(SCENE119)。
    /// </summary>
    internal const string RuntimeComponentInterfaceMetadataName="AIGameEngine.Entities.IRuntimeComponent";

    /// <summary>
    /// 随伴付与される実行時Componentの印。<c>GetTypeByMetadataName</c>のarity付き表記なので
    /// バッククォート1が必要(<c>IRuntimeComponent&lt;TAuthored&gt;</c>)。
    /// </summary>
    internal const string RuntimeComponentOfInterfaceMetadataName="AIGameEngine.Entities.IRuntimeComponent`1";

    internal const string RootPropertyName="Root";

    internal const string NameMemberName="Name";

    internal const string ComponentsMemberName="Components";

    internal const string ChildrenMemberName="Children";

    /// <summary>
    /// Nodeの入れ子とオブジェクト初期化子の再帰上限。生成コードや悪意ある入力でスタックオーバーフローを
    /// 起こさないための安全弁であり、実用上のScene階層がこれを超えることはない。
    /// </summary>
    internal const int MaxRecursionDepth=64;
}
