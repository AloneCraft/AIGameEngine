using System.Collections.Immutable;
using CSharpGameEngine.Ui;
using Microsoft.CodeAnalysis;
namespace CSharpGameEngine.CodeAnalysis;
/// <summary>画面ファイルに書いた名前から、C# の型とその項目を探す。</summary>
internal sealed class UiBindingTypes(Compilation Compilation) {
    private const string EngineNamespace="CSharpGameEngine";
    private readonly Dictionary<string,ImmutableArray<INamedTypeSymbol>>Found=new(StringComparer.Ordinal);
    private INamedTypeSymbol[]?AllStructs;

    /// <summary>その名前の、コンポーネントに使える型。無いか、1 つに決まらなければ、理由を返す。</summary>
    internal INamedTypeSymbol?Component(string Name,out string Reason)=>this.Pick(Name,false,out Reason);
    internal INamedTypeSymbol?Event(string Name,out string Reason)=>this.Pick(Name,true,out Reason);
    private INamedTypeSymbol?Pick(string Name,bool IsEvent,out string Reason){
        var Same=this.Named(Name);
        var Right=Same.Where(Type=>IsUsable(Type,IsEvent)&&GameSystemAnalyzer.IsEventStruct(Type)==IsEvent).ToArray();
        // エンジンの中の名前と重なっても、ゲームの型を使えるようにする。
        var Own=Right.Where(static Type=>!IsEngine(Type)).ToArray();
        if(Own.Length>0){ Right=Own; }
        Reason="";
        if(Right.Length==1){ return Right[0]; }
        if(Right.Length>1){
            Reason=$"{Name} という名前の型が {Right.Length} つある（{string.Join("、",Right.Select(static Type=>Type.ToDisplayString()))}）。どれか分かるように、違う名前にする。";
            return null;
        }
        var What="コンポーネントの型";
        if(IsEvent){ What="イベント"; }
        if(Same.FirstOrDefault() is { }Wrong){
            Reason=$"{Name} は {What}に使えない。{WhyNot(Wrong,IsEvent)}";
            return null;
        }
        this.AllStructs??=[.. AllStructsIn(Compilation)];
        // 自分のゲームの型があるなら、直し方にエンジンの型を混ぜない。
        var Known=this.AllStructs.Where(Type=>IsUsable(Type,IsEvent)&&GameSystemAnalyzer.IsEventStruct(Type)==IsEvent).ToArray();
        var Mine=Known.Where(static Type=>!IsEngine(Type)).ToArray();
        if(Mine.Length>0){ Known=Mine; }
        Reason=$"{What} {Name} が C# に無い。{UiWords.Fix(Name,Known.Select(static Type=>Type.Name))}";
        return null;
    }
    private static string WhyNot(INamedTypeSymbol Type,bool IsEvent){
        if(Type.TypeKind!=TypeKind.Struct){ return "struct にする。"; }
        if(Type.IsGenericType){ return "型引数の無い struct にする。"; }
        if(!IsEvent&&!IsPublic(Type)){ return "コンポーネントの型は public にする。"; }
        if(!IsVisible(Type)){ return "internal か public にする。"; }
        if(IsEvent){ return "「:IEvent」を付けてイベントにする。"; }
        return "Entity に付ける struct の名前を書く。イベント、System、エンジンが渡す型は使えない。";
    }
    private ImmutableArray<INamedTypeSymbol>Named(string Name){
        if(!this.Found.TryGetValue(Name,out var Types)){
            List<INamedTypeSymbol>Matches=[.. Compilation.GetSymbolsWithName(Name,SymbolFilter.Type).OfType<INamedTypeSymbol>()];
            foreach(var Reference in Compilation.SourceModule.ReferencedAssemblySymbols){
                if(!IsRelevantAssembly(Reference)){ continue; }
                CollectNamedTypes(Reference.GlobalNamespace,Name,Matches);
            }
            Types=[.. Matches.Distinct(SymbolEqualityComparer.Default).OfType<INamedTypeSymbol>().OrderBy(static Type=>Type.ToDisplayString(),StringComparer.Ordinal)];
            this.Found.Add(Name,Types);
        }
        return Types;
    }
    private static bool IsRelevantAssembly(IAssemblySymbol Assembly){
        if(Assembly.Name is "Entities" or "Contracts" or "Numerics" or "World" or "Engine" or "Physics" or "Runtime.Core"){ return true; }
        if(Assembly.Name.StartsWith("AIGameEngine",StringComparison.Ordinal)||Assembly.Name.StartsWith("CSharpGameEngine",StringComparison.Ordinal)){ return true; }
        return Assembly.GetAttributes().Any(static Attr=>Attr.AttributeClass?.Name is "EcsSystemAssemblyAttribute" or "EcsRegisteredComponentAttribute");
    }
    private static void CollectNamedTypes(INamespaceSymbol Space,string Name,List<INamedTypeSymbol>Results){
        foreach(var Type in Space.GetTypeMembers(Name)){ Results.Add(Type); }
        foreach(var Nested in Space.GetNamespaceMembers()){ CollectNamedTypes(Nested,Name,Results); }
    }
    private static IEnumerable<INamedTypeSymbol>AllStructsIn(Compilation Compilation){
        foreach(var Type in StructsIn(Compilation.Assembly.GlobalNamespace)){ yield return Type; }
        foreach(var Reference in Compilation.SourceModule.ReferencedAssemblySymbols){
            if(!IsRelevantAssembly(Reference)){ continue; }
            foreach(var Type in StructsIn(Reference.GlobalNamespace)){ yield return Type; }
        }
    }
    private static bool IsUsable(INamedTypeSymbol Type,bool IsEvent)=>Type.TypeKind==TypeKind.Struct&&!Type.IsGenericType&&!Type.IsRefLikeType&&IsVisible(Type)&&(IsEvent||IsPublic(Type))
        &&!Type.AllInterfaces.Any(static Interface=>Interface.ToDisplayString()==GameSystemAnalyzer.SystemInterfaceMetadataName)
        &&(IsEvent||!IsGiven(Type));
    /// <summary>エンジンが System へ渡す型。Entity には付けられない。</summary>
    private static bool IsGiven(INamedTypeSymbol Type)=>Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) is GameSystemAnalyzer.EntityFullyQualifiedName or GameSystemAnalyzer.StateFullyQualifiedName
        ||Type.GetAttributes().Any(static Mark=>Mark.AttributeClass?.ToDisplayString()==InputActionsEmitter.AttributeMetadataName);
    /// <summary>生成されたコードから見えるか。</summary>
    private static bool IsVisible(INamedTypeSymbol Type){
        for(var Owner=Type;Owner is not null;Owner=Owner.ContainingType){
            if(Owner.IsFileLocal||Owner.IsGenericType||!IsVisible(Owner.DeclaredAccessibility)){ return false; }
        }
        return true;
    }
    /// <summary>コンポーネントは、生成される World の公開の口に出るので、公開の型でなければならない。</summary>
    private static bool IsPublic(INamedTypeSymbol Type){
        for(var Owner=Type;Owner is not null;Owner=Owner.ContainingType){
            if(Owner.DeclaredAccessibility!=Accessibility.Public){ return false; }
        }
        return true;
    }
    private static bool IsVisible(Accessibility Access)=>Access is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal;
    private static bool IsEngine(INamedTypeSymbol Type){
        var Name=Type.ContainingNamespace?.ToDisplayString()??"";
        return Name==EngineNamespace||Name.StartsWith(EngineNamespace+".",StringComparison.Ordinal);
    }
    private static IEnumerable<INamedTypeSymbol>StructsIn(INamespaceSymbol Space)=>Space.GetTypeMembers().Where(static Type=>Type.TypeKind==TypeKind.Struct).Concat(Space.GetNamespaceMembers().SelectMany(StructsIn));

    /// <summary>読める項目の全部。画面で扱えない型の項目も入れる。</summary>
    internal static IEnumerable<(string Name,ITypeSymbol Type)>Readable(INamedTypeSymbol Type){
        foreach(var Member in Type.GetMembers()){
            if(Member.IsStatic||Member.IsImplicitlyDeclared&&Member is IFieldSymbol||!IsVisible(Member.DeclaredAccessibility)){ continue; }
            if(Member is IFieldSymbol Field){ yield return (Field.Name,Field.Type); }
            if(Member is IPropertySymbol { IsIndexer:false,GetMethod:{ }Getter }Property&&IsVisible(Getter.DeclaredAccessibility)){ yield return (Property.Name,Property.Type); }
        }
    }
    /// <summary>作る時に値を決める項目。引数が一番多いコンストラクターと、残りの書ける項目に分ける。</summary>
    internal static (ImmutableArray<(string Name,ITypeSymbol Type)>Arguments,ImmutableArray<(string Name,ITypeSymbol Type)>Settable,ImmutableArray<(string Member,string Argument)>Repeated)Needed(INamedTypeSymbol Type){
        var Constructor=Type.InstanceConstructors.Where(static Method=>IsVisible(Method.DeclaredAccessibility)).OrderByDescending(static Method=>Method.Parameters.Length).First();
        var Arguments=Constructor.Parameters.Select(static Parameter=>(Parameter.Name,Parameter.Type)).ToImmutableArray();
        var Settable=ImmutableArray.CreateBuilder<(string,ITypeSymbol)>();
        var Repeated=ImmutableArray.CreateBuilder<(string,string)>();
        var WritesAll=Constructor.GetAttributes().Any(static Mark=>Mark.AttributeClass?.Name=="SetsRequiredMembersAttribute");
        foreach(var Member in Type.GetMembers()){
            if(Member.IsStatic||!IsVisible(Member.DeclaredAccessibility)){ continue; }
            if(Arguments.FirstOrDefault(Argument=>string.Equals(Argument.Name,Member.Name,StringComparison.OrdinalIgnoreCase)).Name is { }Same){
                if(!WritesAll&&Member is IFieldSymbol { IsRequired:true } or IPropertySymbol { IsRequired:true }){ Repeated.Add((Member.Name,Same)); }
                continue;
            }
            if(Member is IFieldSymbol { IsReadOnly:false,IsImplicitlyDeclared:false }Field){ Settable.Add((Field.Name,Field.Type)); }
            if(Member is IPropertySymbol { IsIndexer:false,SetMethod:{ }Setter }Property&&IsVisible(Setter.DeclaredAccessibility)){ Settable.Add((Property.Name,Property.Type)); }
        }
        return (Arguments,Settable.ToImmutable(),Repeated.ToImmutable());
    }
}
