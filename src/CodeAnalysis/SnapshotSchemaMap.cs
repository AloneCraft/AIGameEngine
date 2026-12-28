using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace CSharpGameEngine.CodeAnalysis;
/// <summary>増分生成へ渡すのは式の文字列だけ。シンボルを保持しない。</summary>
internal readonly struct SnapshotSchemaMap(Dictionary<string,string>Expressions,Dictionary<string,string>Writers,Dictionary<string,string>Readers,Dictionary<string,string>TypeIds,HashSet<string>TransientTypes,HashSet<string>OutsideCellTypes,HashSet<string>DerivedTypes,bool SnapshotRequired,Dictionary<string,string>ProfileExpressions,string?ProfileVectorName):IEquatable<SnapshotSchemaMap> {
    private readonly Dictionary<string,string>Expressions=Expressions;
    private readonly Dictionary<string,string>Writers=Writers;
    private readonly Dictionary<string,string>Readers=Readers;
    private readonly Dictionary<string,string>TypeIds=TypeIds;
    private readonly HashSet<string>TransientTypes=TransientTypes;
    private readonly HashSet<string>OutsideCellTypes=OutsideCellTypes;
    private readonly HashSet<string>DerivedTypes=DerivedTypes;
    internal readonly bool SnapshotRequired=SnapshotRequired;
    internal readonly string?ProfileVectorName=ProfileVectorName;
    private readonly Dictionary<string,string>ProfileExpressions=ProfileExpressions;
    internal string?ProfileExpression(string Type)=>this.ProfileExpressions.TryGetValue(Type,out var Expression)?Expression:null;
    private readonly string Key=ProfileVectorName+"\n"+SnapshotRequired+"\n"+string.Join("\n",OutsideCellTypes.OrderBy(static Name=>Name,StringComparer.Ordinal))+"\n"+string.Join("\n",DerivedTypes.OrderBy(static Name=>Name,StringComparer.Ordinal))+"\n"+string.Join("\n",Expressions.Concat(Writers).Concat(Readers).Concat(ProfileExpressions).OrderBy(static Pair=>Pair.Key,StringComparer.Ordinal).Select(static Pair=>Pair.Key+"="+Pair.Value));
    internal string?Reader(string Type)=>this.Readers.TryGetValue(Type,out var Body)?Body:null;
    internal string?Writer(string Type)=>this.Writers.TryGetValue(Type,out var Body)?Body:null;
    internal string Get(string Type)=>this.Expressions.TryGetValue(Type,out var Expression)?Expression:
        "new global::CSharpGameEngine.Entities.EcsSnapshotComponentDescriptor("+SymbolDisplay.FormatLiteral(this.TypeId(Type),true)+", false, \"unsupported\")";
    internal string TypeId(string Type)=>this.TypeIds.TryGetValue(Type,out var Id)?Id:Type.Replace("global::",string.Empty);
    internal bool IsTransient(string Type)=>this.TransientTypes.Contains(Type);
    /// <summary>区画の Entity では保存せず、区画に属さない Entity では保存する。</summary>
    internal bool IsOutsideCells(string Type)=>this.OutsideCellTypes.Contains(Type);
    internal bool IsSaved(string Type)=>!this.IsTransient(Type)||this.IsOutsideCells(Type);
    /// <summary>これを持つ Entity は、エンジンが作り直すので保存しない。</summary>
    internal bool IsDerived(string Type)=>this.DerivedTypes.Contains(Type);
    internal string?Issue(string Type)=>!this.Expressions.ContainsKey(Type)?"its saved structure could not be resolved"
        :this.IsSaved(Type)&&(!this.Writers.ContainsKey(Type)||!this.Readers.ContainsKey(Type))?"its members or JSON rules need an explicit static codec":null;
    public bool Equals(SnapshotSchemaMap Other)=>this.Key==Other.Key;
    public override bool Equals(object?Other)=>Other is SnapshotSchemaMap Map&&this.Equals(Map);
    public override int GetHashCode()=>StringComparer.Ordinal.GetHashCode(this.Key);
    internal static SnapshotSchemaMap Build(Compilation Compilation,ImmutableArray<GameSystemResult>Systems,ImmutableArray<SceneEmitModel>Scenes,ImmutableArray<SceneRuntimeComponentPair>Pairs,bool?SnapshotRequiredOverride=null,ImmutableArray<string>RegisteredComponents=default){
        var Names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var System in Systems){ foreach(var Method in System.Methods){ foreach(var Component in Method.Components){ Names.Add(Component.TypeFullyQualifiedName); }foreach(var Relation in Method.Relations){ Names.Add(Relation.ComponentTypeFullyQualifiedName); } } }
        Names.Add(GameSystemEntryPointEmitter.BootstrapComponentFullyQualifiedName);
        if(!RegisteredComponents.IsDefaultOrEmpty){
            foreach(var Component in RegisteredComponents){ Names.Add(Component); }
        }
        var RuntimeComponents=SceneRuntimeComponentMap.Build(Pairs,out _);
        foreach(var Scene in Scenes){
            foreach(var Set in SceneComponentSetCollector.Collect(Scene,RuntimeComponents)){ foreach(var Name in Set){ Names.Add(Name); } }
            if(Scene.CanEmit&&Scene.IsStartupScene){
                foreach(var Method in SceneStartupSystemEmitter.BuildSyntheticSystemResult(Scene).Methods){ foreach(var Component in Method.Components){ Names.Add(Component.TypeFullyQualifiedName); } }
            }
        }
        foreach(var Pair in Pairs){ Names.Add(Pair.AuthoredFullyQualifiedName);Names.Add(Pair.RuntimeFullyQualifiedName); }
        var Expressions=new Dictionary<string,string>(StringComparer.Ordinal);
        var Writers=new Dictionary<string,string>(StringComparer.Ordinal);
        var Readers=new Dictionary<string,string>(StringComparer.Ordinal);
        var TypeIds=new Dictionary<string,string>(StringComparer.Ordinal);
        var TransientTypes=new HashSet<string>(StringComparer.Ordinal);
        var OutsideCellTypes=new HashSet<string>(StringComparer.Ordinal);
        var DerivedTypes=new HashSet<string>(StringComparer.Ordinal);
        var ProfileExpressions=new Dictionary<string,string>(StringComparer.Ordinal);
        var ProfileVector=SnapshotShapeBuilder.FixedProfileVector(Compilation);
        var ProfileName=ProfileVector?.ToDisplayString();
        var ConstructedTypes=SnapshotShapeBuilder.ResolveConstructedTypes(Compilation,Names.Where(static Name=>Name.IndexOf('<')>=0));
        foreach(var Name in Names){
            var Type=ConstructedTypes.TryGetValue(Name,out var Constructed)?Constructed:SnapshotShapeBuilder.Resolve(Compilation,Name);
            if(Type is null){ continue; }
            try{
                var Shape=SnapshotShapeBuilder.Build(Type,ProfileVector);
                var Marker=SnapshotShapeBuilder.ProfileVectorMarker.ToString();
                var Id=Shape.TypeId.Replace(Marker,ProfileName??string.Empty);
                TypeIds[Name]=Id;
                if(Shape.Transient){ TransientTypes.Add(Name); }
                var OutsideCells=Shape.Transient&&SnapshotShapeBuilder.SavedOutsideCells(Type);
                if(OutsideCells){ OutsideCellTypes.Add(Name); }
                if(SnapshotShapeBuilder.Derived(Type)){ DerivedTypes.Add(Name); }
                string Descriptor(string IdExpression,string ShapeExpression)=>"new global::CSharpGameEngine.Entities.EcsSnapshotComponentDescriptor("+IdExpression+", "+(Shape.Transient?"true":"false")+", "+ShapeExpression+")";
                Expressions[Name]=Descriptor(SymbolDisplay.FormatLiteral(Id,true),SymbolDisplay.FormatLiteral(Shape.Shape.Replace(Marker,ProfileName??string.Empty),true));
                if(Shape.TypeId.Contains(Marker)||Shape.Shape.Contains(Marker)){
                    ProfileExpressions[Name]=Descriptor(ProfileExpressionPart(Shape.TypeId),ProfileExpressionPart(Shape.Shape));
                }
                if(SnapshotGraphCodecBuilder.BuildPortable(Type,ProfileVector) is {}Graph){
                    // 保存しない部品も実行中の状態なので、要約値のために書き出しだけは作る。
                    Writers[Name]=Graph.Writer;
                    if(!Shape.Transient||OutsideCells){ Readers[Name]=Graph.Reader; }
                }
            }catch(NotSupportedException){
                // 出力対象のComponentに限り、Emitterがビルド診断にする。
            }
        }
        bool Required;
        if(SnapshotRequiredOverride.HasValue){
            Required=SnapshotRequiredOverride.Value;
        }else{
            Required=Compilation.SyntaxTrees.Any(Tree=>RequiresSnapshot(Compilation,Tree));
        }
        return new SnapshotSchemaMap(Expressions,Writers,Readers,TypeIds,TransientTypes,OutsideCellTypes,DerivedTypes,Required,ProfileExpressions,ProfileName);
    }
    internal static bool IsSnapshotInvocationCandidate(SyntaxNode Node){
        if(Node is not InvocationExpressionSyntax Invocation){ return false; }
        var Name=Invocation.Expression switch{
            MemberAccessExpressionSyntax Access=>Access.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax Binding=>Binding.Name.Identifier.ValueText,
            IdentifierNameSyntax Identifier=>Identifier.Identifier.ValueText,
            _=>string.Empty,
        };
        return IsSnapshotMethod(Name);
    }
    internal static bool IsWorldSnapshotInvocation(GeneratorSyntaxContext Context,CancellationToken CancellationToken){
        if(Context.Node is not InvocationExpressionSyntax Invocation){ return false; }
        ITypeSymbol?Receiver=Invocation.Expression switch{
            MemberAccessExpressionSyntax Access=>Context.SemanticModel.GetTypeInfo(Access.Expression,CancellationToken).Type,
            MemberBindingExpressionSyntax=>Invocation.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault() is {}Conditional?Context.SemanticModel.GetTypeInfo(Conditional.Expression,CancellationToken).Type:null,
            IdentifierNameSyntax=>Context.SemanticModel.GetEnclosingSymbol(Invocation.SpanStart,CancellationToken)?.ContainingType,
            _=>null,
        };
        if(Receiver is INamedTypeSymbol Nullable&&Nullable.OriginalDefinition.SpecialType==SpecialType.System_Nullable_T){ Receiver=Nullable.TypeArguments[0]; }
        return Receiver?.ToDisplayString()=="CSharpGameEngine.Entities.World";
    }
    private static string ProfileExpressionPart(string Template)=>string.Join(" + VectorName + ",Template.Split(SnapshotShapeBuilder.ProfileVectorMarker).Select(static Part=>SymbolDisplay.FormatLiteral(Part,true)));
    private static bool RequiresSnapshot(Compilation Compilation,SyntaxTree Tree){
        SemanticModel?Model=null;
        foreach(var Invocation in Tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()){
            var Name=Invocation.Expression switch{
                MemberAccessExpressionSyntax Access=>Access.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax Binding=>Binding.Name.Identifier.ValueText,
                IdentifierNameSyntax Identifier=>Identifier.Identifier.ValueText,
                _=>string.Empty,
            };
            if(!IsSnapshotMethod(Name)){ continue; }
            Model??=Compilation.GetSemanticModel(Tree);
            ITypeSymbol?Receiver=Invocation.Expression switch{
                MemberAccessExpressionSyntax Access=>Model.GetTypeInfo(Access.Expression).Type,
                MemberBindingExpressionSyntax=>Invocation.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault() is {}Conditional?Model.GetTypeInfo(Conditional.Expression).Type:null,
                IdentifierNameSyntax=>Model.GetEnclosingSymbol(Invocation.SpanStart)?.ContainingType,
                _=>null,
            };
            if(Receiver is INamedTypeSymbol Nullable&&Nullable.OriginalDefinition.SpecialType==SpecialType.System_Nullable_T){ Receiver=Nullable.TypeArguments[0]; }
            if(Receiver?.ToDisplayString()=="CSharpGameEngine.Entities.World"){ return true; }
        }
        return false;
    }
    private static bool IsSnapshotMethod(string Name)=>Name is "CaptureSnapshot" or "UpdateSnapshot" or "RestoreSnapshot" or "ApplyPendingSnapshot";
}
