using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace CSharpGameEngine.CodeAnalysis;
/// <summary>保存構造をビルド時に抽出する。返す値は文字列だけで、Compilationを保持しない。</summary>
internal static class SnapshotShapeBuilder {
    internal static Dictionary<string,INamedTypeSymbol>ResolveConstructedTypes(Compilation Compilation,IEnumerable<string>Names){
        var NamesToBind=Names.OrderBy(static Name=>Name,StringComparer.Ordinal).ToArray();
        var Types=new Dictionary<string,INamedTypeSymbol>(StringComparer.Ordinal);
        if(NamesToBind.Length==0){ return Types; }

        // 完全修飾のC#型名を一度だけ束縛する。この構文木はソースの生成結果には含めない。
        var Source="file class __CgeSnapshotBindings {\n"+string.Join("\n",NamesToBind.Select(static (Name,Index)=>$"{Name} Type{Index};"))+"\n}";
        var Tree=CSharpSyntaxTree.ParseText(Source,Compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions);
        var Extended=Compilation.AddSyntaxTrees(Tree);
        var Model=Extended.GetSemanticModel(Tree);
        var Fields=Tree.GetRoot().DescendantNodes().OfType<FieldDeclarationSyntax>().ToArray();
        for(var Index=0;Index<Fields.Length;Index++){
            if(Model.GetTypeInfo(Fields[Index].Declaration.Type).Type is INamedTypeSymbol {TypeKind:not TypeKind.Error}Type){
                Types.Add(NamesToBind[Index],Type);
            }
        }
        return Types;
    }
    internal static INamedTypeSymbol?Resolve(Compilation Compilation,string Name){
        var MetadataName=Name.StartsWith("global::",StringComparison.Ordinal)?Name.Substring(8):Name;
        while(true){
            if(Compilation.GetTypeByMetadataName(MetadataName) is {}Type){ return Type; }
            var Separator=MetadataName.LastIndexOf('.');
            if(Separator<0){ return null; }
            MetadataName=MetadataName.Substring(0,Separator)+"+"+MetadataName.Substring(Separator+1);
        }
    }
    /// <summary>実数は数値設定によらない共通の識別子にする（ADR-0095）。数値設定の違う Snapshot も同じ形として読める。</summary>
    private const string RealTypeId="CSharpGameEngine.Numerics.NumericValue";
    private const string FixedTypeId="CSharpGameEngine.Numerics.LogicalScalar";
    internal const char ProfileVectorMarker='\u0001';
    internal static INamedTypeSymbol?FixedProfileVector(Compilation Compilation){
        var Numerics=Compilation.GetTypeByMetadataName(FixedTypeId)?.ContainingAssembly;
        return Numerics?.GetTypeByMetadataName("Logical64.Vector3")??Numerics?.GetTypeByMetadataName("Logical128.Vector3")??Numerics?.GetTypeByMetadataName("Logical192.Vector3");
    }
    internal static (string TypeId,bool Transient,string Shape)Build(INamedTypeSymbol Type,INamedTypeSymbol?ProfileVector){
        bool Marked(string Name)=>Type.GetAttributes().Any(Attribute=>Attribute.AttributeClass is {}AttributeType&&TypeId(AttributeType)==Name);
        var Transient=Type.AllInterfaces.Any(static Interface=>TypeId(Interface)=="CSharpGameEngine.Entities.IRuntimeComponent")&&!Marked("CSharpGameEngine.Entities.EcsSnapshotSavedAttribute")
            ||Marked("CSharpGameEngine.Entities.EcsSnapshotTransientAttribute");
        return(TypeId(Type,ProfileVector:ProfileVector),Transient,Transient?"transient":Describe(Type,new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default),ProfileVector));
    }
    /// <summary>区画に属さない Entity でだけ値を保存する。</summary>
    internal static bool SavedOutsideCells(INamedTypeSymbol Type)=>
        Type.GetAttributes().Any(static Attribute=>Attribute.AttributeClass is {}AttributeType&&TypeId(AttributeType)=="CSharpGameEngine.Entities.EcsSnapshotOutsideCellsAttribute");
    /// <summary>
    /// 作者が置く部品と組になっていない実行中の部品。エンジンがほかの物から作り、GPU などの番号を持つ。
    /// これを持つ Entity は、作り直す元の側が作るので、保存しない。
    /// </summary>
    internal static bool Derived(INamedTypeSymbol Type)=>Type.AllInterfaces.Any(static Interface=>TypeId(Interface)=="CSharpGameEngine.Entities.IRuntimeComponent")
        &&!Type.AllInterfaces.Any(static Interface=>TypeId(Interface,IncludeTypeArguments:false)=="CSharpGameEngine.Entities.IRuntimeComponent`1");
    private static string Describe(ITypeSymbol Type,HashSet<ITypeSymbol>Stack,INamedTypeSymbol?ProfileVector){
        // 既存のコンポーネントが持つ値メンバーの記述を維持する。実体化した型引数はコンポーネント自体のIDに含める。
        var Id=TypeId(Type,IncludeTypeArguments:false,ProfileVector);
        if(IsReal(Type)){ return RealTypeId; }
        if(IsTerminal(Type,Id)){ return Id; }
        if(Type is INamedTypeSymbol {OriginalDefinition.SpecialType:SpecialType.System_Nullable_T}Nullable){ return "nullable("+Describe(Nullable.TypeArguments[0],Stack,ProfileVector)+")"; }
        if(Type is INamedTypeSymbol {TypeKind:TypeKind.Enum}Enum){ return "enum("+Id+":"+TypeId(Enum.EnumUnderlyingType!)+")"; }
        if(IsFixedSeries(Type)){ return "series("+TypeId(Type)+")"; }
        if(Type is not INamedTypeSymbol {IsValueType:true}Value||!Stack.Add(Type)){ throw new NotSupportedException("Snapshot field must be a nonrecursive value or string: "+Id); }
        try{
            var Fields=Value.GetMembers().OfType<IFieldSymbol>().Where(static Field=>!Field.IsStatic&&Field.DeclaredAccessibility==Accessibility.Public).ToArray();
            var AllProperties=Value.GetMembers().OfType<IPropertySymbol>().Where(static Property=>!Property.IsStatic&&Property.DeclaredAccessibility==Accessibility.Public&&!Property.IsIndexer).ToArray();
            var Properties=AllProperties.Where(static Property=>Property.GetMethod?.DeclaredAccessibility==Accessibility.Public).ToArray();
            var Constructors=Value.InstanceConstructors.Where(static Constructor=>!Constructor.IsImplicitlyDeclared&&Constructor.DeclaredAccessibility==Accessibility.Public).ToArray();
            var Constructed=Fields.Length==0&&AllProperties.All(static Property=>Property.SetMethod is null)&&Constructors.Length==1&&Constructors[0].Parameters.Length>0;
            var Members=new List<(string Name,ITypeSymbol Type,ISymbol Declaration)>();
            if(Constructed){
                foreach(var Parameter in Constructors[0].Parameters){
                    var Property=Properties.FirstOrDefault(Candidate=>string.Equals(Candidate.Name,Parameter.Name,StringComparison.OrdinalIgnoreCase)&&SymbolEqualityComparer.Default.Equals(Candidate.Type,Parameter.Type));
                    if(Property is null){ Constructed=false;break; }
                    Members.Add((Property.Name,Property.Type,Property));
                }
            }
            if(!Constructed){
                Members.Clear();
                Members.AddRange(Fields.Select(static Field=>(Field.Name,Field.Type,(ISymbol)Field)));
                Members.AddRange(Properties.Select(static Property=>(Property.Name,Property.Type,(ISymbol)Property)));
            }
            return Id+"{"+string.Join(";",Members.OrderBy(static Member=>Member.Name,StringComparer.Ordinal).Select(Member=>Member.Name+":"+Describe(Member.Type,Stack,ProfileVector)))+"}";
        }finally{ Stack.Remove(Type); }
    }
    /// <summary>精度の設定によらない固定小数点（<c>FixedScalar&lt;TFormat&gt;</c>）の 1 次元の並びか。</summary>
    internal static bool IsFixedSeries(ITypeSymbol Type)=>Type is IArrayTypeSymbol {Rank:1,ElementType:INamedTypeSymbol {Arity:1}Element}&&TypeId(Element,IncludeTypeArguments:false)=="CSharpGameEngine.Numerics.FixedScalar`1";
    private static bool IsReal(ITypeSymbol Type)=>Type.SpecialType is SpecialType.System_Single or SpecialType.System_Double||TypeId(Type)==FixedTypeId;
    private static bool IsTerminal(ITypeSymbol Type,string Id)=>Type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Byte or SpecialType.System_SByte
        or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
        or SpecialType.System_Char or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_String
        ||Id is "System.Int128" or "System.UInt128" or "CSharpGameEngine.Numerics.LogicalScalar" or "CSharpGameEngine.Core.StableId"
        or "CSharpGameEngine.Contracts.ReferenceFrameId" or "CSharpGameEngine.Contracts.WorldCellId" or "CSharpGameEngine.Contracts.PersistentEntityId"
        or "CSharpGameEngine.Contracts.Hash256" or "CSharpGameEngine.Contracts.AssetId" or "CSharpGameEngine.Contracts.SubAssetId"
        or "CSharpGameEngine.Entities.Entity" or "CSharpGameEngine.Entities.SceneInstance";
    private static string TypeId(ITypeSymbol Type,bool IncludeTypeArguments=true,INamedTypeSymbol?ProfileVector=null){
        if(SymbolEqualityComparer.Default.Equals(Type,ProfileVector)){ return ProfileVectorMarker.ToString(); }
        if(Type is IArrayTypeSymbol Array){ return TypeId(Array.ElementType,IncludeTypeArguments,ProfileVector)+"["+new string(',',Array.Rank-1)+"]"; }
        var Name=Type.MetadataName;
        if(IncludeTypeArguments&&Type is INamedTypeSymbol {Arity:>0}Named){
            Name+="["+string.Join(",",Named.TypeArguments.Select(Argument=>TypeId(Argument,ProfileVector:ProfileVector)))+"]";
        }
        if(Type.ContainingType is {}Parent){ return TypeId(Parent,IncludeTypeArguments,ProfileVector)+"+"+Name; }
        var Namespace=Type.ContainingNamespace is {IsGlobalNamespace:false}Owner?Owner.ToDisplayString():null;
        return string.IsNullOrEmpty(Namespace)?Name:Namespace+"."+Name;
    }
}
