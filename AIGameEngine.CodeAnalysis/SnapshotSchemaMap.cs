using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace AIGameEngine.CodeAnalysis;
/// <summary>増分生成へ渡すのは式の文字列だけ。シンボルを保持しない。</summary>
internal readonly struct SnapshotSchemaMap(Dictionary<string,string>Expressions,Dictionary<string,string>Writers,Dictionary<string,string>Readers,Dictionary<string,string>TypeIds,HashSet<string>TransientTypes,bool SnapshotRequired,Dictionary<string,string>ProfileExpressions,string?ProfileVectorName):IEquatable<SnapshotSchemaMap>{
    private readonly Dictionary<string,string>Expressions=Expressions;
    private readonly Dictionary<string,string>Writers=Writers;
    private readonly Dictionary<string,string>Readers=Readers;
    private readonly Dictionary<string,string>TypeIds=TypeIds;
    private readonly HashSet<string>TransientTypes=TransientTypes;
    internal readonly bool SnapshotRequired=SnapshotRequired;
    internal readonly string?ProfileVectorName=ProfileVectorName;
    private readonly Dictionary<string,string>ProfileExpressions=ProfileExpressions;
    internal string?ProfileExpression(string Type){
        if(this.ProfileExpressions.TryGetValue(Type,out var Expression)){
            return Expression;
        }else{
            return null;
        }
    }
    private readonly string Key=ProfileVectorName+"\n"+SnapshotRequired+"\n"+string.Join("\n",Expressions.Concat(Writers).Concat(Readers).Concat(ProfileExpressions).OrderBy(static Pair=>Pair.Key,StringComparer.Ordinal).Select(static Pair=>Pair.Key+"="+Pair.Value));
    internal string?Reader(string Type){
        if(this.Readers.TryGetValue(Type,out var Body)){
            return Body;
        }else{
            return null;
        }
    }
    internal string?Writer(string Type){
        if(this.Writers.TryGetValue(Type,out var Body)){
            return Body;
        }else{
            return null;
        }
    }
    internal string Get(string Type){
        if(this.Expressions.TryGetValue(Type,out var Expression)){
            return Expression;
        }else{
            return"new global::AIGameEngine.Entities.EcsSnapshotComponentDescriptor("+SymbolDisplay.FormatLiteral(this.TypeId(Type),true)+", false, \"unsupported\")";
        }
    }
    internal string TypeId(string Type){
        if(this.TypeIds.TryGetValue(Type,out var Id)){
            return Id;
        }else{
            return Type.Replace("global::",string.Empty);
        }
    }
    internal bool IsTransient(string Type)=>this.TransientTypes.Contains(Type);
    internal string?Issue(string Type){
        if(!this.Expressions.ContainsKey(Type)){
            return"its saved structure could not be resolved";
        }else if(!this.IsTransient(Type)&&(!this.Writers.ContainsKey(Type)||!this.Readers.ContainsKey(Type))){
            return"its members or JSON rules need an explicit static codec";
        }else{
            return null;
        }
    }
    public bool Equals(SnapshotSchemaMap Other)=>this.Key==Other.Key;
    public override bool Equals(object?Other)=>Other is SnapshotSchemaMap Map&&this.Equals(Map);
    public override int GetHashCode()=>StringComparer.Ordinal.GetHashCode(this.Key);
    internal static SnapshotSchemaMap Build(Compilation Compilation,ImmutableArray<GameSystemResult>Systems,ImmutableArray<SceneEmitModel>Scenes,ImmutableArray<SceneRuntimeComponentPair>Pairs){
        var Names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var System in Systems){foreach(var Method in System.Methods){foreach(var Component in Method.Components){Names.Add(Component.TypeFullyQualifiedName);}foreach(var Relation in Method.Relations){Names.Add(Relation.ComponentTypeFullyQualifiedName);}}}
        Names.Add(GameSystemEntryPointEmitter.BootstrapComponentFullyQualifiedName);
        var RuntimeComponents=SceneRuntimeComponentMap.Build(Pairs,out _);
        foreach(var Scene in Scenes){
            foreach(var Set in SceneComponentSetCollector.Collect(Scene,RuntimeComponents)){foreach(var Name in Set){Names.Add(Name);}}
            if(Scene.CanEmit&&Scene.IsStartupScene){
                foreach(var Method in SceneStartupSystemEmitter.BuildSyntheticSystemResult(Scene).Methods){foreach(var Component in Method.Components){Names.Add(Component.TypeFullyQualifiedName);}}
            }
        }
        foreach(var Pair in Pairs){Names.Add(Pair.AuthoredFullyQualifiedName);Names.Add(Pair.RuntimeFullyQualifiedName);}
        var Expressions=new Dictionary<string,string>(StringComparer.Ordinal);
        var Writers=new Dictionary<string,string>(StringComparer.Ordinal);
        var Readers=new Dictionary<string,string>(StringComparer.Ordinal);
        var TypeIds=new Dictionary<string,string>(StringComparer.Ordinal);
        var TransientTypes=new HashSet<string>(StringComparer.Ordinal);
        var ProfileExpressions=new Dictionary<string,string>(StringComparer.Ordinal);
        var ProfileVector=SnapshotShapeBuilder.FixedProfileVector(Compilation);
        var ProfileName=ProfileVector?.ToDisplayString();
        var ConstructedTypes=SnapshotShapeBuilder.ResolveConstructedTypes(Compilation,Names.Where(static Name=>Name.IndexOf('<')>=0));
        foreach(var Name in Names){
            INamedTypeSymbol?Type;
            if(ConstructedTypes.TryGetValue(Name,out var Constructed)){
                Type=Constructed;
            }else{
                Type=SnapshotShapeBuilder.Resolve(Compilation,Name);
            }
            if(Type is null){continue;}
            try{
                var Shape=SnapshotShapeBuilder.Build(Type,ProfileVector);
                var Marker=SnapshotShapeBuilder.ProfileVectorMarker.ToString();
                var Id=Shape.TypeId.Replace(Marker,ProfileName??string.Empty);
                TypeIds[Name]=Id;
                if(Shape.Transient){TransientTypes.Add(Name);}
                string Descriptor(string IdExpression,string ShapeExpression){
                    string 前の値="new global::AIGameEngine.Entities.EcsSnapshotComponentDescriptor("+IdExpression+", ";
                    string 選んだ値;
                    if(Shape.Transient){
                        選んだ値="true";
                    }else{
                        選んだ値="false";
                    }
                    return 前の値+選んだ値+", "+ShapeExpression+")";
                }
                Expressions[Name]=Descriptor(SymbolDisplay.FormatLiteral(Id,true),SymbolDisplay.FormatLiteral(Shape.Shape.Replace(Marker,ProfileName??string.Empty),true));
                if(Shape.TypeId.Contains(Marker)||Shape.Shape.Contains(Marker)){
                    ProfileExpressions[Name]=Descriptor(ProfileExpressionPart(Shape.TypeId),ProfileExpressionPart(Shape.Shape));
                }
                if(!Shape.Transient){
                    if(SnapshotGraphCodecBuilder.BuildPortable(Type,ProfileVector)is{}Graph){Writers[Name]=Graph.Writer;Readers[Name]=Graph.Reader;}
                }
            }catch(NotSupportedException){
                // 出力対象のComponentに限り、Emitterがビルド診断にする。
            }
        }
        var Required=Compilation.SyntaxTrees.Any(Tree=>RequiresSnapshot(Compilation,Tree));
        return new SnapshotSchemaMap(Expressions,Writers,Readers,TypeIds,TransientTypes,Required,ProfileExpressions,ProfileName);
    }
    private static ITypeSymbol?条件付きの受け手の型(InvocationExpressionSyntax 呼び出し,SemanticModel 意味){
        if(呼び出し.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault()is{}条件付き){
            return 意味.GetTypeInfo(条件付き.Expression).Type;
        }else{
            return null;
        }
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
            if(!IsSnapshotMethod(Name)){continue;}
            Model??=Compilation.GetSemanticModel(Tree);
            ITypeSymbol?Receiver=Invocation.Expression switch{
                MemberAccessExpressionSyntax Access=>Model.GetTypeInfo(Access.Expression).Type,
                MemberBindingExpressionSyntax=>条件付きの受け手の型(Invocation,Model),
                IdentifierNameSyntax=>Model.GetEnclosingSymbol(Invocation.SpanStart)?.ContainingType,
                _=>null,
            };
            if(Receiver is INamedTypeSymbol Nullable&&Nullable.OriginalDefinition.SpecialType==SpecialType.System_Nullable_T){Receiver=Nullable.TypeArguments[0];}
            if(Receiver?.ToDisplayString()=="AIGameEngine.Entities.World"){return true;}
        }
        return false;
    }
    private static bool IsSnapshotMethod(string Name)=>Name is"CaptureSnapshot"or"UpdateSnapshot"or"RestoreSnapshot"or"ApplyPendingSnapshot";
}
