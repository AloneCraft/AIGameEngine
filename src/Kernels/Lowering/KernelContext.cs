using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpGameEngine.Kernels;

/// <summary>翻訳 1 回の間に共有する表。型、格子、関数を、C# の記号から 1 度だけ作る。</summary>
internal sealed class KernelContext(Compilation Compilation,CancellationToken Token) {
    internal const string KernelSourceMetadataPrefix="CgeKernelSource:";
    private const string EffectsNamespace="CSharpGameEngine.Effects";
    private readonly Dictionary<string,KernelType?>Structs=new(StringComparer.Ordinal);
    private readonly Dictionary<string,KernelGrid?>GridsByCell=new(StringComparer.Ordinal);
    private readonly Dictionary<string,KernelFunction>Functions=new(StringComparer.Ordinal);
    private readonly HashSet<string>Unfinished=new(StringComparer.Ordinal);
    private CSharpCompilation?ExternalCompilation;
    private bool ExternalLoaded;
    private readonly Dictionary<string,IMethodSymbol>ExternalMethods=new(StringComparer.Ordinal);
    private readonly Dictionary<string,IPropertySymbol>ExternalProperties=new(StringComparer.Ordinal);
    private readonly Dictionary<SyntaxTree,SemanticModel>ExternalModels=[];
    private int Names;
    private int CellWords;

    internal Compilation Compilation { get; }=Compilation;
    internal CancellationToken Token { get; }=Token;
    internal KernelProblems Problems { get; }=new();
    /// <summary>使う struct。中に入る物から並ぶ。</summary>
    internal List<KernelType>StructTypes { get; }=[];
    internal List<KernelGrid>Grids { get; }=[];
    /// <summary>効果が持つ立体の格子。なければ null。</summary>
    internal KernelVolume?Volume { get; private set; }

    /// <summary>
    /// 書き出す名前。どの言語の予約語とも、ほかの名前とも重ならないように、最後に番号を付ける。
    /// 英数字でない文字は落とす。GLSL は下線の連続を禁じるので、下線も落とす。
    /// </summary>
    internal string NameOf(string Source){
        var Letters=string.Concat(Source.Where(static Letter=>Letter is >='a' and <='z' or >='A' and <='Z' or >='0' and <='9'));
        // GLSL は、gl_ で始まる名前も自分用に取ってある。
        if(Letters.Length==0||char.IsDigit(Letters[0])||Letters=="gl"){ Letters="v"+Letters; }
        return Letters+"_"+this.Names++;
    }

    internal SemanticModel SemanticModelOf(SyntaxTree Tree){
        if(this.Compilation.ContainsSyntaxTree(Tree)){ return this.Compilation.GetSemanticModel(Tree); }
        if(this.ExternalCompilation is not null){
            if(!this.ExternalModels.TryGetValue(Tree,out var Model)){
                Model=this.ExternalCompilation.GetSemanticModel(Tree);
                this.ExternalModels[Tree]=Model;
            }
            return Model;
        }
        return this.Compilation.GetSemanticModel(Tree);
    }

    internal IMethodSymbol ResolveSourceMethod(IMethodSymbol Method){
        if(!Method.DeclaringSyntaxReferences.IsEmpty){ return Method; }
        this.EnsureExternalSourcesLoaded();
        if(this.ExternalMethods.TryGetValue(MethodKey(Method),out var Found)){ return Found; }
        return Method;
    }

    internal IPropertySymbol ResolveSourceProperty(IPropertySymbol Property){
        if(!Property.DeclaringSyntaxReferences.IsEmpty){ return Property; }
        this.EnsureExternalSourcesLoaded();
        if(this.ExternalProperties.TryGetValue(PropertyKey(Property),out var Found)){ return Found; }
        return Property;
    }

    private void EnsureExternalSourcesLoaded(){
        if(this.ExternalLoaded){ return; }
        this.ExternalLoaded=true;
        var SourceAssemblies=new HashSet<string>(StringComparer.Ordinal);
        var Trees=new List<SyntaxTree>();
        var ParseOptions=this.Compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions??new CSharpParseOptions(LanguageVersion.Preview);
        void CollectFrom(IAssemblySymbol Assembly){
            var AddedAny=false;
            foreach(var Attribute in Assembly.GetAttributes()){
                if(Attribute.AttributeClass?.ToDisplayString()!="System.Reflection.AssemblyMetadataAttribute"
                    ||Attribute.ConstructorArguments.Length!=2
                    ||Attribute.ConstructorArguments[0].Value is not string Key
                    ||!Key.StartsWith(KernelSourceMetadataPrefix,StringComparison.Ordinal)
                    ||Attribute.ConstructorArguments[1].Value is not string Encoded
                    ||string.IsNullOrEmpty(Encoded)){
                    continue;
                }
                string Text;
                try{ Text=Encoding.UTF8.GetString(Convert.FromBase64String(Encoded)); }
                catch(FormatException){ continue; }
                var Path=Key.Substring(KernelSourceMetadataPrefix.Length);
                Trees.Add(CSharpSyntaxTree.ParseText(Text,ParseOptions,Path,Encoding.UTF8,this.Token));
                AddedAny=true;
            }
            if(AddedAny){ SourceAssemblies.Add(Assembly.Identity.Name); }
        }
        foreach(var Assembly in this.Compilation.SourceModule.ReferencedAssemblySymbols){
            this.Token.ThrowIfCancellationRequested();
            CollectFrom(Assembly);
        }
        if(Trees.Count==0){ return; }
        // 数値プロファイル等の global using 宣言を元コンパイルから引き継ぐ。
        var GlobalUsings=new StringBuilder();
        foreach(var Tree in this.Compilation.SyntaxTrees){
            if(Tree.GetRoot(this.Token) is not CompilationUnitSyntax Unit){ continue; }
            foreach(var Using in Unit.Usings){
                if(!Using.GlobalKeyword.IsKind(SyntaxKind.None)){
                    GlobalUsings.AppendLine(Using.ToFullString().Trim());
                }
            }
        }
        if(GlobalUsings.Length>0){
            Trees.Add(CSharpSyntaxTree.ParseText(GlobalUsings.ToString(),ParseOptions,"__KernelExternalGlobalUsings.g.cs",Encoding.UTF8,this.Token));
        }
        var References=new List<MetadataReference>();
        foreach(var Reference in this.Compilation.References){
            if(this.Compilation.GetAssemblyOrModuleSymbol(Reference) is IAssemblySymbol Assembly
                &&SourceAssemblies.Contains(Assembly.Identity.Name)){
                continue;
            }
            References.Add(Reference);
        }
        this.ExternalCompilation=CSharpCompilation.Create(
            "CgeKernelExternalSources",
            Trees,
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:true));
        this.IndexNamespace(this.ExternalCompilation.Assembly.GlobalNamespace);
    }

    private void IndexNamespace(INamespaceSymbol Namespace){
        foreach(var Type in Namespace.GetTypeMembers()){ this.IndexType(Type); }
        foreach(var Child in Namespace.GetNamespaceMembers()){ this.IndexNamespace(Child); }
    }

    private void IndexType(INamedTypeSymbol Type){
        foreach(var Member in Type.GetMembers()){
            if(Member is IMethodSymbol Method&&!Method.DeclaringSyntaxReferences.IsEmpty){
                this.ExternalMethods[MethodKey(Method)]=Method;
            }else if(Member is IPropertySymbol Property&&!Property.DeclaringSyntaxReferences.IsEmpty){
                this.ExternalProperties[PropertyKey(Property)]=Property;
            }else if(Member is INamedTypeSymbol Nested){
                this.IndexType(Nested);
            }
        }
    }

    internal static string TypeKey(ITypeSymbol Symbol)=>Symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    internal static string MethodKey(IMethodSymbol Method)=>
        TypeKey(Method.ContainingType)+"."+Method.Name+"("+string.Join(",",Method.Parameters.Select(static Parameter=>Parameter.RefKind+":"+TypeKey(Parameter.Type)))+")";
    internal static string PropertyKey(IPropertySymbol Property)=>
        TypeKey(Property.ContainingType)+"."+Property.Name+"["+string.Join(",",Property.Parameters.Select(static Parameter=>TypeKey(Parameter.Type)))+"]";

    private static bool IsFrameworkAssembly(IAssemblySymbol?Assembly){
        var Name=Assembly?.Identity.Name;
        if(Name is null||Name.Length==0){ return false; }
        return Name is "mscorlib" or "netstandard" or "System"
            ||Name.StartsWith("System.",StringComparison.Ordinal)
            ||Name.StartsWith("Microsoft.",StringComparison.Ordinal);
    }

    /// <summary>GPU で使えない型なら null。エラーは出さない。</summary>
    internal KernelType?TypeOf(ITypeSymbol?Symbol){
        switch(Symbol?.SpecialType){
            case null:return null;
            case SpecialType.System_Void:return KernelType.Void;
            case SpecialType.System_Boolean:return KernelType.Bool;
            case SpecialType.System_Int32:return KernelType.Int;
            case SpecialType.System_UInt32:return KernelType.UInt;
            case SpecialType.System_Single:return KernelType.Float;
        }
        if(Symbol is not INamedTypeSymbol { IsValueType:true } Named){ return null; }
        if(Named.TypeKind==TypeKind.Enum){ return this.TypeOf(Named.EnumUnderlyingType); }
        switch(Named.ToDisplayString()){
            case "System.Numerics.Vector2":return KernelType.Vector2;
            case "System.Numerics.Vector3":return KernelType.Vector3;
            case "System.Numerics.Vector4":return KernelType.Vector4;
            case "CSharpGameEngine.Effects.OverLife":return KernelType.Curve;
            case "CSharpGameEngine.Effects.OverLife3":return KernelType.Curve3;
            case "CSharpGameEngine.Effects.EffectTable":return KernelType.Table;
        }
        var Key=TypeKey(Named);
        if(!this.Structs.TryGetValue(Key,out var Found)){
            Found=this.CreateStruct(Named);
            this.Structs[Key]=Found;
        }
        return Found;
    }

    /// <summary>使えない型なら、エラーを出して null を返す。</summary>
    internal KernelType?RequireType(ITypeSymbol?Symbol,Location Location){
        var Type=this.TypeOf(Symbol);
        if(Type==null){ this.Problems.Report(KernelDiagnostics.UnsupportedType,Location,Symbol?.ToDisplayString()??"?"); }
        return Type;
    }

    private KernelType?CreateStruct(INamedTypeSymbol Symbol){
        // 効果、出来事、EffectFrame は CPU のための値も持つ。GPU に送れない値は、使ったときだけエラーにする。
        var IsPartial=IsEvent(Symbol)||IsEffectType(Symbol,"EffectFrame")||Symbol.GetAttributes().Any(static Item=>IsEffectType(Item.AttributeClass,"EffectAttribute"));
        if(Symbol.TypeKind!=TypeKind.Struct||Symbol.IsGenericType||Symbol.IsRefLikeType||IsFrameworkAssembly(Symbol.ContainingAssembly)){ return null; }
        // 重なった置き方では、書いた値を別の型で読める。GPU の値は重ねられない。
        if(Symbol.GetAttributes().Any(static Item=>Item.AttributeClass?.ToDisplayString()=="System.Runtime.InteropServices.StructLayoutAttribute"&&Item.ConstructorArguments.FirstOrDefault().Value is (int)LayoutKind.Explicit)){ return null; }
        var Members=ImmutableArray.CreateBuilder<KernelMember>();
        foreach(var Field in Symbol.GetMembers().OfType<IFieldSymbol>().Where(static Field=>!Field.IsStatic)){
            var Type=this.TypeOf(Field.Type);
            if(Type==null&&IsPartial){
                // 世界の場所は、固定点からの差にして送る。固定点そのものは送らない。
                if(!IsPlace(Field.Type)||IsEffectType(Symbol,"EffectFrame")){ continue; }
                Type=KernelType.Vector3;
            }
            if(Type==null||Field.RefKind!=RefKind.None||Field.IsFixedSizeBuffer){ return null; }
            var Name=Field.Name;
            if(Field.AssociatedSymbol is { } Owner){ Name=Owner.Name; }
            Members.Add(new(this.NameOf(Name),Name,Type));
        }
        // 値のない struct は WGSL で書けない。
        if(Members.Count==0){ return null; }
        var Result=new KernelType(KernelKind.Struct,this.NameOf(Symbol.Name),Symbol.ToDisplayString(),Members.ToImmutable());
        this.StructTypes.Add(Result);
        return Result;
    }

    internal static bool IsEffectType(ITypeSymbol?Symbol,string Name)=>Symbol is INamedTypeSymbol Named&&Named.Name==Name&&Named.ContainingNamespace?.ToDisplayString()==EffectsNamespace;
    /// <summary>寿命の間に変わる値か。</summary>
    internal static bool IsCurve(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"OverLife")||IsEffectType(Symbol,"OverLife3");
    /// <summary>場面から集めた値（風、近くの形など）か。</summary>
    internal static bool IsSource(ITypeSymbol Symbol)=>Symbol.AllInterfaces.Any(static Item=>IsEffectType(Item,"IEffectSource"));
    internal static bool IsWords(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"EffectWords");
    internal static bool IsEvent(ITypeSymbol Symbol)=>Symbol.AllInterfaces.Any(static Item=>Item.ToDisplayString()=="CSharpGameEngine.Entities.IEvent");
    /// <summary>世界の場所（<c>Logical.Vector3</c>）か。名前空間は、ゲームが選んだ精度ごとに違う。</summary>
    internal static bool IsPlace(ITypeSymbol?Symbol)=>Symbol is INamedTypeSymbol { Name:"Vector3",ContainingNamespace.Name:"Logical64" or "Logical128" or "Logical192" or "LogicalFloat" or "LogicalDouble" };
    internal static bool IsGrid(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"EffectGrid");

    /// <summary>使えない目なら、エラーを出して null を返す。</summary>
    internal KernelGrid?RequireGrid(ITypeSymbol Symbol,Location Location){
        var Cell=((INamedTypeSymbol)Symbol).TypeArguments[0];
        var Key=TypeKey(Cell);
        if(!this.GridsByCell.TryGetValue(Key,out var Grid)){
            Grid=this.CreateGrid(Cell);
            this.GridsByCell[Key]=Grid;
        }
        if(Grid==null){ this.Problems.Report(KernelDiagnostics.GridUse,Location,Symbol.ToDisplayString(),"the cell must be a struct of int and uint values with [EffectCells(count)]"); }
        return Grid;
    }
    private KernelGrid?CreateGrid(ITypeSymbol Cell){
        var Attribute=Cell.GetAttributes().FirstOrDefault(static Item=>IsEffectType(Item.AttributeClass,"EffectCellsAttribute"));
        if(Attribute?.ConstructorArguments.FirstOrDefault().Value is not int Count||Count<=0||this.TypeOf(Cell) is not { } Type||!IsWhole(Type)){ return null; }
        var Grid=new KernelGrid(this.Grids.Count,Type,Count,this.CellWords);
        this.CellWords+=Count*Type.Words;
        this.Grids.Add(Grid);
        return Grid;
    }
    internal static bool IsVolume(ITypeSymbol?Symbol)=>IsEffectType(Symbol,"EffectVolume");
    /// <summary>立体の格子の目の型に付いた印。</summary>
    internal static AttributeData?VolumeOf(ITypeSymbol?Cell)=>Cell?.GetAttributes().FirstOrDefault(static Item=>IsEffectType(Item.AttributeClass,"EffectVolumeAttribute"));
    /// <summary>使えない目なら、エラーを出して null を返す。</summary>
    internal KernelVolume?RequireVolume(ITypeSymbol Cell,Location Location){
        var Attribute=VolumeOf(Cell);
        object?Named(string Name)=>Attribute?.NamedArguments.FirstOrDefault(Item=>Item.Key==Name).Value.Value;
        KernelVolume?Fail(string Reason){
            this.Problems.Report(KernelDiagnostics.GridUse,Location,Cell.Name,Reason);
            return null;
        }
        if(Attribute==null){ return Fail("a cell of an EffectVolume needs [EffectVolume(Size=…,Resolution=…)]"); }
        if(this.TypeOf(Cell) is not { Kind:KernelKind.Struct } Type||!Type.Members.All(static Member=>Member.Type.Kind is KernelKind.Float or KernelKind.Vector||KernelVolume.IsSum(Member))||Type.HasCurve||Type.HasTable){
            return Fail("a cell can hold only float, Vector2, Vector3, Vector4, int and uint values");
        }
        if(this.Volume is { } Known){
            if(Known.Cell==Type){ return Known; }
            return Fail("an effect can have one EffectVolume");
        }
        var Cells=Named("Cells") as int? ??500_000;
        var Boxes=Named("Boxes") as int? ??1;
        // 値の置き場を入れ替えるときは 2 倍になる。
        if(Cells is <64 or >MostCells||Boxes<1||(long)Cells*Boxes*Type.Words*2>MostVolumeWords){ return Fail($"Cells must be 64 to {MostCells}, Boxes 1 or more, and all boxes together can hold up to {MostVolumeWords/2} values"); }
        if(Named("Size") is not string Size||Named("Resolution") is not string Resolution){ return Fail("set Size and Resolution in [EffectVolume] to the names of a Vector3 and an int of the effect"); }
        return this.Volume=new(Type,Cells,Boxes,Size,Resolution);
    }
    /// <summary>1 度の呼び出しで動かせる、組の数の上限（65,535）に合わせた、目の数の上限。</summary>
    private const int MostCells=4_000_000;
    /// <summary>箱の置き場の、語の上限（256 MB）。1 度の呼び出しで、箱 1 つを 0 に戻せる大きさでもある。</summary>
    private const long MostVolumeWords=1L<<26;
    private static bool IsWhole(KernelType Type)=>Type.Kind is KernelKind.Int or KernelKind.UInt||Type.Kind==KernelKind.Struct&&Type.Members.All(static Member=>IsWhole(Member.Type));

    /// <summary>
    /// ソースのあるメソッドを関数にする。翻訳できないときは、理由を報告して null を返す。
    /// 呼ぶ先を先に作り終えるので、関数は使う順に並ぶ。
    /// </summary>
    internal KernelFunction?RequireFunction(IMethodSymbol Method,Location Location){
        var Key=MethodKey(Method);
        if(this.Functions.TryGetValue(Key,out var Known)){
            if(this.Unfinished.Contains(Key)){
                this.Problems.Report(KernelDiagnostics.Recursion,Location,Method.Name);
                return null;
            }
            if(Known.IsBroken){ return null; }
            return Known;
        }
        this.Token.ThrowIfCancellationRequested();
        var Resolved=this.ResolveSourceMethod(Method);
        var Callable=!Resolved.IsGenericMethod&&!Resolved.IsAsync&&!Resolved.IsExtern&&!Resolved.ContainingType.IsGenericType&&!Resolved.ReturnsByRef&&!Resolved.ReturnsByRefReadonly
            &&Resolved.ContainingType.TypeKind is TypeKind.Struct or TypeKind.Class&&(Resolved.IsStatic||Resolved.ContainingType.IsValueType)&&!Resolved.DeclaringSyntaxReferences.IsEmpty;
        if(!Callable){
            this.Problems.Report(KernelDiagnostics.UnsupportedCall,Location,Method.ToDisplayString());
            return null;
        }
        var ReturnType=Resolved.ReturnType;
        var Name=Resolved.Name;
        if(Resolved.MethodKind==MethodKind.Constructor){
            ReturnType=Resolved.ContainingType;
            Name=ReturnType.Name;
        }
        var Function=new KernelFunction(this.NameOf(Name),this.RequireType(ReturnType,Resolved.Locations[0])??KernelType.Void);
        this.Functions[Key]=Function;
        this.Unfinished.Add(Key);
        var Before=this.Problems.Items.Count;
        new MethodLowering(this,Resolved,Function).Lower();
        this.Unfinished.Remove(Key);
        Function.IsBroken=this.Problems.Items.Count>Before;
        if(Function.IsBroken){ return null; }
        return Function;
    }
}
