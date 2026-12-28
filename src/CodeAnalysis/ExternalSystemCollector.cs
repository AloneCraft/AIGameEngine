using System.Collections.Immutable;
using CSharpGameEngine.SceneAnalysis;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>
/// <c>[assembly: EcsSystemAssembly]</c> が付与された外部アセンブリから検出された <c>ISystem</c>・
/// <c>IRuntimeComponent&lt;T&gt;</c>・<c>[EcsRegisteredComponent]</c> と、自アセンブリの
/// <c>[assembly: EcsRegisteredComponent(typeof(...))]</c> を保持する増分キャッシュ向け値モデル。
/// </summary>
internal readonly struct ExternalEcsDiscovery(
    ImmutableArray<GameSystemResult>Systems,
    ImmutableArray<SceneRuntimeComponentPair>RuntimeComponentPairs,
    ImmutableArray<string>RegisteredComponents):IEquatable<ExternalEcsDiscovery> {
    internal readonly ImmutableArray<GameSystemResult>Systems=Systems;
    internal readonly ImmutableArray<SceneRuntimeComponentPair>RuntimeComponentPairs=RuntimeComponentPairs;
    internal readonly ImmutableArray<string>RegisteredComponents=RegisteredComponents;

    public bool Equals(ExternalEcsDiscovery Other){
        if(this.Systems.Length!=Other.Systems.Length
            ||this.RuntimeComponentPairs.Length!=Other.RuntimeComponentPairs.Length
            ||this.RegisteredComponents.Length!=Other.RegisteredComponents.Length){
            return false;
        }
        for(var Index=0;Index<this.RegisteredComponents.Length;Index++){
            if(!string.Equals(this.RegisteredComponents[Index],Other.RegisteredComponents[Index],StringComparison.Ordinal)){
                return false;
            }
        }
        for(var Index=0;Index<this.RuntimeComponentPairs.Length;Index++){
            var Left=this.RuntimeComponentPairs[Index];
            var Right=Other.RuntimeComponentPairs[Index];
            if(!string.Equals(Left.AuthoredFullyQualifiedName,Right.AuthoredFullyQualifiedName,StringComparison.Ordinal)
                ||!string.Equals(Left.RuntimeFullyQualifiedName,Right.RuntimeFullyQualifiedName,StringComparison.Ordinal)){
                return false;
            }
        }
        for(var Index=0;Index<this.Systems.Length;Index++){
            if(!string.Equals(this.Systems[Index].ClassFullyQualifiedName,Other.Systems[Index].ClassFullyQualifiedName,StringComparison.Ordinal)
                ||this.Systems[Index].Methods.Length!=Other.Systems[Index].Methods.Length
                ||this.Systems[Index].Phase!=Other.Systems[Index].Phase){
                return false;
            }
        }
        return true;
    }

    public override bool Equals(object?Other)=>Other is ExternalEcsDiscovery Discovery&&this.Equals(Discovery);

    public override int GetHashCode(){
        unchecked{
            var Hash=17;
            Hash=Hash*31+this.Systems.Length;
            Hash=Hash*31+this.RuntimeComponentPairs.Length;
            foreach(var Component in this.RegisteredComponents){
                Hash=Hash*31+StringComparer.Ordinal.GetHashCode(Component);
            }
            foreach(var System in this.Systems){
                Hash=Hash*31+StringComparer.Ordinal.GetHashCode(System.ClassFullyQualifiedName);
            }
            return Hash;
        }
    }
}

internal static class ExternalSystemCollector {
    internal const string SystemAssemblyAttributeMetadataName="CSharpGameEngine.Contracts.EcsSystemAssemblyAttribute";
    internal const string RegisteredComponentAttributeMetadataName="CSharpGameEngine.Contracts.EcsRegisteredComponentAttribute";

    internal static ExternalEcsDiscovery Collect(
        Compilation Compilation,
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions?GlobalOptions,
        CancellationToken Cancellation){
        var SystemAssemblyAttribute=Compilation.GetTypeByMetadataName(SystemAssemblyAttributeMetadataName);
        var RegisteredComponentAttribute=Compilation.GetTypeByMetadataName(RegisteredComponentAttributeMetadataName);

        var Systems=ImmutableArray.CreateBuilder<GameSystemResult>();
        var RuntimePairs=ImmutableArray.CreateBuilder<SceneRuntimeComponentPair>();
        var Registered=new SortedSet<string>(StringComparer.Ordinal);

        if(RegisteredComponentAttribute is not null){
            CollectAssemblyRegisteredComponents(Compilation.Assembly,RegisteredComponentAttribute,Registered);
        }

        string?SimulationOnlyOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeRuntimeSimulationOnly",out SimulationOnlyOption);
        string?DiscoverExternalOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeDiscoverExternalSystems",out DiscoverExternalOption);
        var SkipExternal=string.Equals(SimulationOnlyOption,"true",StringComparison.OrdinalIgnoreCase)
            ||string.Equals(DiscoverExternalOption,"false",StringComparison.OrdinalIgnoreCase);

        if(!SkipExternal&&SystemAssemblyAttribute is not null){
            List<IAssemblySymbol>MarkedAssemblies=[];
            foreach(var Assembly in Compilation.SourceModule.ReferencedAssemblySymbols){
                Cancellation.ThrowIfCancellationRequested();
                if(HasAttribute(Assembly,SystemAssemblyAttribute)){
                    MarkedAssemblies.Add(Assembly);
                }
            }
            MarkedAssemblies.Sort(static(A,B)=>string.CompareOrdinal(A.Identity.Name,B.Identity.Name));

            foreach(var Assembly in MarkedAssemblies){
                Cancellation.ThrowIfCancellationRequested();
                if(RegisteredComponentAttribute is not null){
                    CollectAssemblyRegisteredComponents(Assembly,RegisteredComponentAttribute,Registered);
                }
                VisitNamespace(Assembly.GlobalNamespace,Compilation,RegisteredComponentAttribute,Systems,RuntimePairs,Registered,Cancellation);
            }
        }

        return new ExternalEcsDiscovery(Systems.ToImmutable(),RuntimePairs.ToImmutable(),[.. Registered]);
    }

    internal static string?TryExtractRegisteredStruct(GeneratorAttributeSyntaxContext Context){
        if(Context.TargetSymbol is not INamedTypeSymbol Type||Type.TypeKind!=TypeKind.Struct||Type.IsGenericType){
            return null;
        }
        return Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    private static void VisitNamespace(
        INamespaceSymbol Namespace,
        Compilation Compilation,
        INamedTypeSymbol?RegisteredComponentAttribute,
        ImmutableArray<GameSystemResult>.Builder Systems,
        ImmutableArray<SceneRuntimeComponentPair>.Builder RuntimePairs,
        SortedSet<string>Registered,
        CancellationToken Cancellation){
        foreach(var Type in Namespace.GetTypeMembers()){
            Cancellation.ThrowIfCancellationRequested();
            VisitType(Type,Compilation,RegisteredComponentAttribute,Systems,RuntimePairs,Registered,Cancellation);
        }
        foreach(var Child in Namespace.GetNamespaceMembers()){
            Cancellation.ThrowIfCancellationRequested();
            VisitNamespace(Child,Compilation,RegisteredComponentAttribute,Systems,RuntimePairs,Registered,Cancellation);
        }
    }

    private static void VisitType(
        INamedTypeSymbol Type,
        Compilation Compilation,
        INamedTypeSymbol?RegisteredComponentAttribute,
        ImmutableArray<GameSystemResult>.Builder Systems,
        ImmutableArray<SceneRuntimeComponentPair>.Builder RuntimePairs,
        SortedSet<string>Registered,
        CancellationToken Cancellation){
        if(Compilation.IsSymbolAccessibleWithin(Type,Compilation.Assembly)){
            if(Type.TypeKind!=TypeKind.Interface&&!Type.IsGenericType){
                var ImplementsISystem=Type.AllInterfaces.Any(static I=>
                    I.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)==GameSystemAnalyzer.SystemInterfaceFullyQualifiedName);
                if(ImplementsISystem){
                    Systems.Add(GameSystemAnalyzer.Analyze(Type,Compilation,Cancellation));
                }
            }
            if(Type.TypeKind==TypeKind.Struct&&!Type.IsGenericType){
                if(SceneTypePredicates.TryGetAuthoredComponentType(Type,Compilation,out var Authored)){
                    RuntimePairs.Add(new SceneRuntimeComponentPair(
                        SceneTypePredicates.ToFullyQualifiedName(Authored),
                        SceneTypePredicates.ToFullyQualifiedName(Type),
                        Location.None));
                }
                if(RegisteredComponentAttribute is not null&&HasAttribute(Type,RegisteredComponentAttribute)){
                    Registered.Add(Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                }
            }
        }

        foreach(var Nested in Type.GetTypeMembers()){
            Cancellation.ThrowIfCancellationRequested();
            VisitType(Nested,Compilation,RegisteredComponentAttribute,Systems,RuntimePairs,Registered,Cancellation);
        }
    }

    private static void CollectAssemblyRegisteredComponents(IAssemblySymbol Assembly,INamedTypeSymbol AttributeType,SortedSet<string>Registered){
        foreach(var Attribute in Assembly.GetAttributes()){
            if(!SymbolEqualityComparer.Default.Equals(Attribute.AttributeClass,AttributeType)){
                continue;
            }
            if(Attribute.ConstructorArguments.Length==1&&Attribute.ConstructorArguments[0].Value is INamedTypeSymbol ComponentType
                &&ComponentType.TypeKind==TypeKind.Struct&&!ComponentType.IsUnboundGenericType){
                Registered.Add(ComponentType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
            }
        }
    }

    private static bool HasAttribute(ISymbol Symbol,INamedTypeSymbol AttributeType){
        foreach(var Attribute in Symbol.GetAttributes()){
            if(SymbolEqualityComparer.Default.Equals(Attribute.AttributeClass,AttributeType)){
                return true;
            }
        }
        return false;
    }
}
