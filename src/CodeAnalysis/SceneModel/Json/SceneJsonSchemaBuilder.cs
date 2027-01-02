using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
namespace AIGameEngine.SceneAnalysis.Json;
/// <summary>
/// <see cref="SceneJsonSceneAnalyzer"/> と同じ Roslyn 規則を使い、プロジェクトごとの Scene JSON 用 JSON Schema を生成する（
/// ADR-0070）。VS の JSON エディターが入力中の未定義コンポーネント型、メンバー、値の種類を警告し、名前を補完するために使う。ビルドでは引き続き正規の SCENE2xx エラーを報告する。
/// </summary>
internal static class SceneJsonSchemaBuilder{
    internal const string FileName="scene.schema.json";
    internal static string Build(Compilation Compilation){
        var Definitions=SceneJsonOut.Object(Multiline:true);
        var Defined=new HashSet<string>(StringComparer.Ordinal);
        var ComponentTypes=EnumerateComponentTypes(Compilation).OrderBy(static Type=>MetadataName(Type),StringComparer.Ordinal).ToArray();
        var TypeNames=SceneJsonOut.Array();
        var Conditions=SceneJsonOut.Array(Multiline:true);
        foreach(var Type in ComponentTypes){
            var Name=MetadataName(Type);
            TypeNames.Add(SceneJsonOut.String(Name));
            Conditions.Add(SceneJsonOut.Object()
                .Add("if",SceneJsonOut.Object().Add("properties",SceneJsonOut.Object().Add("type",SceneJsonOut.Object().Add("const",SceneJsonOut.String(Name)))))
                .Add("then",SceneJsonOut.Object().Add("properties",SceneJsonOut.Object().Add("members",Reference(Type,Compilation,Definitions,Defined)))));
        }
        Definitions.Add("node",SceneJsonOut.Object(Multiline:true)
            .Add("type",SceneJsonOut.String("object"))
            .Add("additionalProperties",SceneJsonOut.Boolean(false))
            .Add("properties",SceneJsonOut.Object(Multiline:true)
                .Add("id",Described(SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")),"Stable node identity used by the editor."))
                .Add("name",SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")))
                .Add("components",SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",SceneJsonOut.Object().Add("$ref",SceneJsonOut.String("#/definitions/component"))))
                .Add("scene",Described(SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")),"Full name (namespace.className) of the scene placed here. On the root node, the scene this one inherits."))
                .Add("removeComponents",Described(SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",SceneJsonOut.Object().Add("enum",TypeNames)),"Components of the placed scene's root to leave out."))
                .Add("overrides",Described(SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",SceneJsonOut.Object().Add("$ref",SceneJsonOut.String("#/definitions/override"))),"Changes to nodes inside the placed scene."))
                .Add("children",SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",SceneJsonOut.Object().Add("$ref",SceneJsonOut.String("#/definitions/node"))))));
        Definitions.Add("override",SceneJsonOut.Object(Multiline:true)
            .Add("type",SceneJsonOut.String("object"))
            .Add("required",SceneJsonOut.Array().Add(SceneJsonOut.String("node")))
            .Add("additionalProperties",SceneJsonOut.Boolean(false))
            .Add("properties",SceneJsonOut.Object(Multiline:true)
                .Add("node",Described(SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")),"Node id inside the placed scene; 'placed id/inner id' for a scene inside that scene."))
                .Add("name",SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")))
                .Add("removed",Described(SceneJsonOut.Object().Add("type",SceneJsonOut.String("boolean")),"Leaves out this node and its children."))
                .Add("removeComponents",SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",SceneJsonOut.Object().Add("enum",TypeNames)))
                .Add("components",SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",SceneJsonOut.Object().Add("$ref",SceneJsonOut.String("#/definitions/component"))))
                .Add("children",SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",SceneJsonOut.Object().Add("$ref",SceneJsonOut.String("#/definitions/node"))))));
        Definitions.Add("component",SceneJsonOut.Object(Multiline:true)
            .Add("type",SceneJsonOut.String("object"))
            .Add("required",SceneJsonOut.Array().Add(SceneJsonOut.String("type")))
            .Add("additionalProperties",SceneJsonOut.Boolean(false))
            .Add("properties",SceneJsonOut.Object(Multiline:true)
                .Add("type",Described(SceneJsonOut.Object().Add("enum",TypeNames),"Full name of the component's C# type."))
                .Add("members",SceneJsonOut.Object().Add("type",SceneJsonOut.String("object"))))
            .Add("allOf",Conditions));
        var Document=SceneJsonOut.Object(Multiline:true)
            .Add("$schema",SceneJsonOut.String("http://json-schema.org/draft-07/schema#"))
            .Add("title",SceneJsonOut.String("C# Game Engine scene ("+Compilation.AssemblyName+")"))
            .Add("type",SceneJsonOut.String("object"))
            .Add("required",SceneJsonOut.Array().Add(SceneJsonOut.String("schemaVersion")).Add(SceneJsonOut.String("className")).Add(SceneJsonOut.String("root")))
            .Add("additionalProperties",SceneJsonOut.Boolean(false))
            .Add("properties",SceneJsonOut.Object(Multiline:true)
                .Add("$schema",SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")))
                .Add("schemaVersion",Described(SceneJsonOut.Object().Add("enum",SceneJsonOut.Array().Add(SceneJsonOut.Number("3"))),
                    "3 stores every angle in turns (1 = one full rotation) under a key without the C# unit word. Run '"+SceneJsonSceneAnalyzer.UpgradeCommand+"' to convert versions 1 and 2."))
                .Add("namespace",SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")))
                .Add("className",SceneJsonOut.Object().Add("type",SceneJsonOut.String("string")))
                .Add("startupOrder",SceneJsonOut.Object().Add("type",SceneJsonOut.String("integer")))
                .Add("root",SceneJsonOut.Object().Add("$ref",SceneJsonOut.String("#/definitions/node"))))
            .Add("definitions",Definitions);
        return SceneJsonWriter.Write(Document);
    }
    /// <summary>
    /// コンポーネント候補。Scene JSON 検査で受け入れられる非ジェネリック構造体で、ゲームのコンパイル（エンジンの共有ランタイムソースとプラグイン Runtime モジュールを含む）、
    /// エンジンアセンブリ（Camera と PrimitiveMesh は AIGameEngine.Windows、StaticMesh は Entities ソース内）、またはプラグイン
    /// Library モジュール（<c>[assembly: PluginLibrary]</c>、ADR-0079）で宣言されている。
    /// </summary>
    internal static IEnumerable<INamedTypeSymbol>EnumerateComponentTypes(Compilation Compilation){
        var Assemblies=new List<IAssemblySymbol>{Compilation.Assembly};
        Assemblies.AddRange(Compilation.SourceModule.ReferencedAssemblySymbols.Where(static Assembly=>IsEngineAssembly(Assembly)||IsPluginLibrary(Assembly)));
        foreach(var Assembly in Assemblies){
            foreach(var Type in EnumerateTypes(Assembly.GlobalNamespace)){
                if(Type.TypeKind!=TypeKind.Struct||Type.IsGenericType||!IsVisibleTo(Type,Compilation)){continue;}
                if(SceneJsonSceneAnalyzer.TryResolveComponentType(MetadataName(Type),Compilation,out var Resolved,out _)
                    &&SymbolEqualityComparer.Default.Equals(Resolved,Type)){
                    yield return Type;
                }
            }
        }
    }
    /// <summary>
    /// 参照 DLL がエンジンのアセンブリか。DLL 名ではなく、エンジンの名前空間 <c>AIGameEngine</c> を持つかで判定する
    /// （DLL 名から接頭辞を外しても、スキーマの対象から黙って外れないようにするため。ADR-0099）。
    /// </summary>
    internal static bool IsEngineAssembly(IAssemblySymbol Assembly)=>
        Assembly.GlobalNamespace.GetNamespaceMembers().Any(static Namespace=>Namespace.Name=="AIGameEngine");
    internal const string PluginLibraryAttributeMetadataName="AIGameEngine.Authoring.PluginLibraryAttribute";
    /// <summary>参照 DLL がプラグイン Library モジュールか（<c>[assembly: PluginLibrary]</c>、ADR-0079）。</summary>
    internal static bool IsPluginLibrary(IAssemblySymbol Assembly)=>
        Assembly.GetAttributes().Any(static Attribute=>Attribute.AttributeClass?.ToDisplayString()==PluginLibraryAttributeMetadataName);
    private static IEnumerable<INamedTypeSymbol>EnumerateTypes(INamespaceSymbol Namespace){
        foreach(var Member in Namespace.GetMembers()){
            if(Member is INamespaceSymbol Child){
                foreach(var Type in EnumerateTypes(Child)){yield return Type;}
            }else if(Member is INamedTypeSymbol Type){
                yield return Type;
                foreach(var Nested in Type.GetTypeMembers()){yield return Nested;}
            }
        }
    }
    private static bool IsVisibleTo(INamedTypeSymbol Type,Compilation Compilation)=>
        Compilation.IsSymbolAccessibleWithin(Type,Compilation.Assembly);
    internal static string MetadataName(INamedTypeSymbol Type)=>
        SceneTypePredicates.ToFullyQualifiedName(Type).Replace("global::",string.Empty);
    private static SceneJsonOut Reference(INamedTypeSymbol Type,Compilation Compilation,SceneJsonOut Definitions,HashSet<string>Defined){
        var Key="type:"+MetadataName(Type);
        if(Defined.Add(Key)){
            var Properties=SceneJsonOut.Object(Multiline:true);
            var Names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var Constructor in Type.InstanceConstructors.Where(static Candidate=>Candidate.DeclaredAccessibility==Accessibility.Public)){
                foreach(var Parameter in Constructor.Parameters){
                    var ParameterKey=SceneJsonSceneAnalyzer.KeyOf(Parameter);
                    if(Names.Add(ParameterKey)){
                        Properties.Add(ParameterKey,Annotated(Described(ValueSchema(Parameter.Type,Compilation,Definitions,Defined),
                            AngleNote(Parameter)+"Constructor parameter of "+Type.Name+"."),Parameter,ParameterKey));
                    }
                }
            }
            foreach(var Member in SettableMembers(Type)){
                var MemberKey=SceneJsonSceneAnalyzer.KeyOf(Member.Symbol);
                if(!Names.Add(MemberKey)){continue;}
                var Schema=ValueSchema(Member.Type,Compilation,Definitions,Defined);
                Properties.Add(MemberKey,Annotated(AngleNote(Member.Symbol) is {Length:>0}Note?Described(Schema,Note.TrimEnd()):Schema,Member.Symbol,MemberKey));
            }
            var Definition=SceneJsonOut.Object(Multiline:true)
                .Add("type",SceneJsonOut.String("object"))
                .Add("additionalProperties",SceneJsonOut.Boolean(false))
                .Add("properties",Properties);
            AddNames(Definition,CommentOf(Type),Type);
            Definitions.Add(Key,Definition);
        }
        return SceneJsonOut.Object().Add("$ref",SceneJsonOut.String("#/definitions/"+Key));
    }
    /// <summary>
    /// Studio の詳細の欄だけが使う情報を足す。JSON Schema の検査には影響しない。<c>x-summary</c> は C# の説明文、<c>x-member</c> は
    /// JSON の名前と違うときの C# の名前、<c>x-angle</c> は角度の C# 側の単位。既定値（<c>default</c>）は、ビルド後に <c>Cge scene-schema</c> が足す。
    /// </summary>
    private static SceneJsonOut Annotated(SceneJsonOut Schema,ISymbol Symbol,string Key){
        var Comment=CommentOf(Symbol);
        var Summary=Clean(System.Text.RegularExpressions.Regex.Match(Comment,"<summary>(.*?)</summary>",System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value);
        if(Summary.Length>0){Schema.Add("x-summary",SceneJsonOut.String(Summary));}
        AddTranslatedNames(Schema,Comment,Symbol);
        AddTexts(Schema,"x-summaries",Comment,"<summary\\s+xml:lang=\"(ja|en|es|zh|ko)\"\\s*>(.*?)</summary>");
        if(Key!=Symbol.Name){Schema.Add("x-member",SceneJsonOut.String(Symbol.Name));}
        if(SceneJsonSceneAnalyzer.AngleUnitOf(Symbol) is {}Unit){
            Schema.Add("x-angle",SceneJsonOut.String(Unit==SceneAngleUnit.Radians?"radians":"degrees"));
        }
        return Schema;
    }
    /// <summary>
    /// 値の表示名を足す。コンストラクターの引数で出る値は、同じ名前のメンバーの説明コメントを読む。コメントを持てない値は、型の説明コメントの <c>of</c> を読む。
    /// </summary>
    private static void AddTranslatedNames(SceneJsonOut Schema,string Comment,ISymbol Symbol){
        var Named=Symbol;
        if(Symbol is IParameterSymbol&&Symbol.ContainingType is {} Type){
            var Member=Type.GetMembers().FirstOrDefault(Candidate=>Candidate is IFieldSymbol or IPropertySymbol&&string.Equals(Candidate.Name,Symbol.Name,StringComparison.OrdinalIgnoreCase));
            if(Member is not null){
                Named=Member;
                Comment=CommentOf(Member);
            }
        }
        //自分のコメントに名前がなければ、型のコメントから of が一致するものだけを読む。型自身の名前は付けない。
        if(!Comment.Contains("<name")){
            if(Named.ContainingType is not {} Owner){return;}
            Comment=CommentOf(Owner);
            if(!Comment.Contains("of=\""+Named.Name+"\"")){return;}
        }
        AddNames(Schema,Comment,Named);
    }
    /// <summary>
    /// 表示名を足す。1 つの宣言に値が複数あるときは <c>&lt;name of="値の名前" …/&gt;</c> で分ける。<c>of</c> のないものは、その宣言そのものの名前。
    /// </summary>
    private static void AddNames(SceneJsonOut Schema,string Comment,ISymbol Symbol){
        var Own=string.Empty;
        foreach(System.Text.RegularExpressions.Match Match in System.Text.RegularExpressions.Regex.Matches(Comment,"<name\\s([^>]*?)/>",System.Text.RegularExpressions.RegexOptions.Singleline)){
            var Of=System.Text.RegularExpressions.Regex.Match(Match.Groups[1].Value,"\\bof\\s*=\\s*\"([^\"]*)\"").Groups[1].Value;
            if(Of==Symbol.Name){
                Own=Match.Groups[1].Value;
                break;
            }
            if(Of.Length==0){Own=Match.Groups[1].Value;}
        }
        AddTexts(Schema,"x-names",Own,"\\b(ja|en|es|zh|ko)\\s*=\\s*\"([^\"]*)\"");
    }
    /// <summary>言語ごとの文を、言語の短い名前を鍵にして足す。1 つ目の組が言語、2 つ目の組が文。</summary>
    private static void AddTexts(SceneJsonOut Schema,string Key,string Source,string Pattern){
        var Texts=SceneJsonOut.Object();
        var Added=new HashSet<string>(StringComparer.Ordinal);
        foreach(System.Text.RegularExpressions.Match Match in System.Text.RegularExpressions.Regex.Matches(Source,Pattern,System.Text.RegularExpressions.RegexOptions.Singleline)){
            if(Added.Add(Match.Groups[1].Value)){Texts.Add(Match.Groups[1].Value,SceneJsonOut.String(Clean(Match.Groups[2].Value)));}
        }
        if(Added.Count>0){Schema.Add(Key,Texts);}
    }
    /// <summary>
    /// 宣言の説明コメントを読む。ゲームは XML 文書を出力しない設定でビルドするため、コンパイラーは説明文を普通のコメントとして扱う。
    /// その場合は宣言の前にあるコメントから読む。
    /// </summary>
    private static string CommentOf(ISymbol Symbol){
        var Text=Symbol.GetDocumentationCommentXml()??string.Empty;
        if(Text.Length==0){
            var Declaration=Symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
                .AncestorsAndSelf().FirstOrDefault(static Node=>Node is Microsoft.CodeAnalysis.CSharp.Syntax.MemberDeclarationSyntax);
            if(Declaration is null||Symbol is IParameterSymbol){return string.Empty;}
            Text=string.Join("\n",Declaration.GetLeadingTrivia().ToFullString().Split('\n')
                .Select(static Line=>Line.Trim()).Where(static Line=>Line.StartsWith("///",StringComparison.Ordinal)).Select(static Line=>Line.Substring(3)));
        }
        return Text;
    }
    /// <summary>説明コメントの中身を 1 行の文にする。</summary>
    private static string Clean(string Summary){
        // <see cref="T:Name.Space.Type"/> は、最後の名前だけを残す。
        Summary=System.Text.RegularExpressions.Regex.Replace(Summary,"<[a-z]+ (?:cref|langword|name|href)=\"(?:[^\"]*[.:])?([^\".:]+)\"\\s*/>","$1");
        Summary=System.Text.RegularExpressions.Regex.Replace(Summary,"<[^>]+>",string.Empty);
        Summary=System.Text.RegularExpressions.Regex.Replace(Summary,"\\s*\n\\s*",string.Empty);
        return Summary.Replace("&lt;","<").Replace("&gt;",">").Replace("&quot;","\"").Replace("&amp;","&").Trim();
    }
    /// <summary>ADR-0074：C# の単位にかかわらず、角度メンバーの値はドキュメント内で回転数。</summary>
    private static string AngleNote(ISymbol Symbol)=>
        SceneJsonSceneAnalyzer.AngleUnitOf(Symbol) is {}Unit
            ?"Angle in turns (1 = one full rotation; the C# member "+Symbol.Name+" is in "+(Unit==SceneAngleUnit.Radians?"radians":"degrees")+"). "
            :string.Empty;
    private static IEnumerable<(string Name,ITypeSymbol Type,ISymbol Symbol)>SettableMembers(INamedTypeSymbol Type){
        for(ITypeSymbol?Current=Type;Current is not null&&Current.SpecialType!=SpecialType.System_ValueType&&Current.SpecialType!=SpecialType.System_Object;Current=Current.BaseType){
            foreach(var Member in Current.GetMembers()){
                if(Member.DeclaredAccessibility!=Accessibility.Public||Member.IsStatic||Member.IsImplicitlyDeclared){continue;}
                if(Member is IFieldSymbol{IsReadOnly:false,IsConst:false}Field){yield return (Field.Name,Field.Type,Field);}
                if(Member is IPropertySymbol{SetMethod:{DeclaredAccessibility:Accessibility.Public},IsIndexer:false}Property){yield return (Property.Name,Property.Type,Property);}
            }
        }
    }
    private static SceneJsonOut ValueSchema(ITypeSymbol Type,Compilation Compilation,SceneJsonOut Definitions,HashSet<string>Defined){
        if(Type is INamedTypeSymbol{OriginalDefinition.SpecialType:SpecialType.System_Nullable_T}Nullable){
            return SceneJsonOut.Object().Add("anyOf",SceneJsonOut.Array().Add(ValueSchema(Nullable.TypeArguments[0],Compilation,Definitions,Defined)).Add(SceneJsonOut.Object().Add("type",SceneJsonOut.String("null"))));
        }
        if(Type.TypeKind==TypeKind.Enum){
            var Names=SceneJsonOut.Array();
            foreach(var Field in Type.GetMembers().OfType<IFieldSymbol>().Where(static Field=>Field.HasConstantValue)){Names.Add(SceneJsonOut.String(Field.Name));}
            var Enum=SceneJsonOut.Object().Add("enum",Names).Add("x-type",SceneJsonOut.String(Type.Name))
                //Studio がエンジンの列挙の訳を引くための、名前空間の付いた名前。
                .Add("x-full-type",SceneJsonOut.String(Type.ToDisplayString()));
            var Labels=SceneJsonOut.Object();
            var Any=false;
            foreach(var Field in Type.GetMembers().OfType<IFieldSymbol>().Where(static Field=>Field.HasConstantValue)){
                var Label=SceneJsonOut.Object();
                var Own=CommentOf(Field);
                if(!Own.Contains("<name ")){continue;}
                AddNames(Label,Own,Field);
                Labels.Add(Field.Name,Label);
                Any=true;
            }
            if(Any){Enum.Add("x-enum-names",Labels);}
            return Enum;
        }
        switch(Type.SpecialType){
            case SpecialType.System_Boolean:return Typed("boolean");
            case SpecialType.System_String:return SceneJsonOut.Object().Add("type",SceneJsonOut.Array().Add(SceneJsonOut.String("string")).Add(SceneJsonOut.String("null")));
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:return Typed("number");
            case SpecialType.System_SByte:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:return Typed("integer");
        }
        // ビルドが拒否する値（SCENE203）はどのスキーマにも一致しないため、入力中のエディターにもビルドと同じ警告が表示される。
        if(Type is IArrayTypeSymbol Array){
            return Array.Rank>1
                ?Unwritable("A multidimensional array cannot be written in scene JSON.")
                :SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",ValueSchema(Array.ElementType,Compilation,Definitions,Defined));
        }
        if(Type.SpecialType==SpecialType.None&&CollectionElement(Type,Compilation) is {}Element){
            return SceneJsonSceneAnalyzer.IsCollectionExpressionTarget(Type,Element,Compilation)
                ?SceneJsonOut.Object().Add("type",SceneJsonOut.String("array")).Add("items",ValueSchema(Element,Compilation,Definitions,Defined))
                :Unwritable("This collection type cannot be created from a list of elements.");
        }
        if(Type is INamedTypeSymbol{IsTupleType:true}){return Unwritable("A tuple cannot be written in scene JSON.");}
        if(Type is INamedTypeSymbol{IsAbstract:true,TypeKind:TypeKind.Class}){return Unwritable("An abstract type cannot be created.");}
        var AcceptsNumber=Compilation.ClassifyConversion(Compilation.GetSpecialType(SpecialType.System_Single),Type).IsImplicit;
        if(Type is INamedTypeSymbol Named&&Named.TypeKind is TypeKind.Struct or TypeKind.Class&&Named.SpecialType==SpecialType.None){
            var Object=Reference(Named,Compilation,Definitions,Defined);
            return AcceptsNumber?SceneJsonOut.Object().Add("anyOf",SceneJsonOut.Array().Add(Typed("number")).Add(Object)):Object;
        }
        return AcceptsNumber?Typed("number"):SceneJsonOut.Object();
    }
    /// <summary>スキーマ内のどの値にも一致しない理由。エディター警告に表示する。</summary>
    private static SceneJsonOut Unwritable(string Reason)=>Described(SceneJsonOut.Object().Add("not",SceneJsonOut.Object()),Reason);
    /// <summary>アナライザーが読み取った enumerable の要素型（メンバー自体が IEnumerable&lt;T&gt; の場合も含む）。</summary>
    private static ITypeSymbol?CollectionElement(ITypeSymbol Type,Compilation Compilation){
        var Enumerable=Compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);
        foreach(var Interface in Type.AllInterfaces.Prepend(Type as INamedTypeSymbol).OfType<INamedTypeSymbol>()){
            if(SymbolEqualityComparer.Default.Equals(Interface.OriginalDefinition,Enumerable)){return Interface.TypeArguments[0];}
        }
        return null;
    }
    private static SceneJsonOut Typed(string Name)=>SceneJsonOut.Object().Add("type",SceneJsonOut.String(Name));
    private static SceneJsonOut Described(SceneJsonOut Schema,string Description)=>Schema.Add("description",SceneJsonOut.String(Description));
}
