using System.Collections.Immutable;
using AIGameEngine.SceneAnalysis;
using Microsoft.CodeAnalysis;

namespace AIGameEngine.CodeAnalysis;

/// <summary>
/// <c>[assembly: EcsSystemAssembly]</c> が付与された外部アセンブリから検出された <c>ISystem</c>・
/// <c>IRuntimeComponent&lt;T&gt;</c>・<c>[EcsRegisteredComponent]</c> と、自アセンブリの
/// <c>[assembly: EcsRegisteredComponent(typeof(...))]</c> を保持する増分キャッシュ向け値モデル。
/// </summary>
internal readonly struct ExternalEcsDiscovery(
    ImmutableArray<GameSystemResult>Systems,
    ImmutableArray<SceneRuntimeComponentPair>RuntimeComponentPairs,
    ImmutableArray<string>RegisteredComponents,
    ImmutableArray<string>BehaviorActions,
    ImmutableArray<EffectSystemEmitter.Output>Effects):IEquatable<ExternalEcsDiscovery>{
    internal readonly ImmutableArray<GameSystemResult>Systems=Systems;
    internal readonly ImmutableArray<SceneRuntimeComponentPair>RuntimeComponentPairs=RuntimeComponentPairs;
    internal readonly ImmutableArray<string>RegisteredComponents=RegisteredComponents;
    internal readonly ImmutableArray<string>BehaviorActions=BehaviorActions;
    internal readonly ImmutableArray<EffectSystemEmitter.Output>Effects=Effects;

    public bool Equals(ExternalEcsDiscovery Other){
        if(this.Systems.Length!=Other.Systems.Length
            ||this.RuntimeComponentPairs.Length!=Other.RuntimeComponentPairs.Length
            ||this.RegisteredComponents.Length!=Other.RegisteredComponents.Length
            ||this.BehaviorActions.Length!=Other.BehaviorActions.Length
            ||this.Effects.Length!=Other.Effects.Length){
            return false;
        }
        for(var Index=0;Index<this.RegisteredComponents.Length;Index++){
            if(!string.Equals(this.RegisteredComponents[Index],Other.RegisteredComponents[Index],StringComparison.Ordinal)){
                return false;
            }
        }
        for(var Index=0;Index<this.BehaviorActions.Length;Index++){
            if(!string.Equals(this.BehaviorActions[Index],Other.BehaviorActions[Index],StringComparison.Ordinal)){
                return false;
            }
        }
        for(var Index=0;Index<this.Effects.Length;Index++){
            if(!this.Effects[Index].Equals(Other.Effects[Index])){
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
            Hash=Hash*31+this.BehaviorActions.Length;
            Hash=Hash*31+this.Effects.Length;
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

internal static class ExternalSystemCollector{
    internal const string SystemAssemblyAttributeMetadataName="AIGameEngine.Contracts.EcsSystemAssemblyAttribute";
    internal const string RegisteredComponentAttributeMetadataName="AIGameEngine.Contracts.EcsRegisteredComponentAttribute";

    internal static ExternalEcsDiscovery Collect(
        Compilation Compilation,
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions?GlobalOptions,
        CancellationToken Cancellation){
        var SystemAssemblyAttribute=Compilation.GetTypeByMetadataName(SystemAssemblyAttributeMetadataName);
        var RegisteredComponentAttribute=Compilation.GetTypeByMetadataName(RegisteredComponentAttributeMetadataName);
        var EffectAttribute=Compilation.GetTypeByMetadataName(EffectSystemEmitter.AttributeMetadataName);

        var Systems=ImmutableArray.CreateBuilder<GameSystemResult>();
        var RuntimePairs=ImmutableArray.CreateBuilder<SceneRuntimeComponentPair>();
        var Registered=new SortedSet<string>(StringComparer.Ordinal);
        var BehaviorActions=new SortedSet<string>(StringComparer.Ordinal);
        var Effects=ImmutableArray.CreateBuilder<EffectSystemEmitter.Output>();

        if(RegisteredComponentAttribute is not null){
            CollectAssemblyRegisteredComponents(Compilation.Assembly,RegisteredComponentAttribute,Registered);
        }

        var (SkipExternal,SimulationOnly,AllowedAssemblies)=ReadFilter(Compilation,SystemAssemblyAttribute,GlobalOptions);

        if(!SkipExternal&&SystemAssemblyAttribute is not null){
            List<IAssemblySymbol>MarkedAssemblies=[];
            foreach(var Assembly in Compilation.SourceModule.ReferencedAssemblySymbols){
                Cancellation.ThrowIfCancellationRequested();
                if(AllowedAssemblies is not null&&!AllowedAssemblies.Contains(Assembly.Identity.Name)){
                    continue;
                }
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
                VisitNamespace(Assembly.GlobalNamespace,Compilation,SimulationOnly,RegisteredComponentAttribute,EffectAttribute,Systems,RuntimePairs,Registered,BehaviorActions,Effects,Cancellation);
            }
            if(SimulationOnly){
                RemoveHostDependentSystems(Systems);
            }
        }

        return new ExternalEcsDiscovery(Systems.ToImmutable(),RuntimePairs.ToImmutable(),[.. Registered],[.. BehaviorActions],Effects.ToImmutable());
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
        bool SimulationOnly,
        INamedTypeSymbol?RegisteredComponentAttribute,
        INamedTypeSymbol?EffectAttribute,
        ImmutableArray<GameSystemResult>.Builder Systems,
        ImmutableArray<SceneRuntimeComponentPair>.Builder RuntimePairs,
        SortedSet<string>Registered,
        SortedSet<string>BehaviorActions,
        ImmutableArray<EffectSystemEmitter.Output>.Builder Effects,
        CancellationToken Cancellation){
        foreach(var Type in Namespace.GetTypeMembers()){
            Cancellation.ThrowIfCancellationRequested();
            VisitType(Type,Compilation,SimulationOnly,RegisteredComponentAttribute,EffectAttribute,Systems,RuntimePairs,Registered,BehaviorActions,Effects,Cancellation);
        }
        foreach(var Child in Namespace.GetNamespaceMembers()){
            Cancellation.ThrowIfCancellationRequested();
            VisitNamespace(Child,Compilation,SimulationOnly,RegisteredComponentAttribute,EffectAttribute,Systems,RuntimePairs,Registered,BehaviorActions,Effects,Cancellation);
        }
    }

    private static void VisitType(
        INamedTypeSymbol Type,
        Compilation Compilation,
        bool SimulationOnly,
        INamedTypeSymbol?RegisteredComponentAttribute,
        INamedTypeSymbol?EffectAttribute,
        ImmutableArray<GameSystemResult>.Builder Systems,
        ImmutableArray<SceneRuntimeComponentPair>.Builder RuntimePairs,
        SortedSet<string>Registered,
        SortedSet<string>BehaviorActions,
        ImmutableArray<EffectSystemEmitter.Output>.Builder Effects,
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
                if(BehaviorGraphSymbols.IsAction(Type)){
                    BehaviorActions.Add(BehaviorGraphSymbols.Name(Type));
                }
                if(EffectAttribute is not null&&HasAttribute(Type,EffectAttribute)){
                    if(EffectSystemEmitter.TransformSymbol(Compilation,Type,null,Cancellation) is {} Output){
                        Effects.Add(Output);
                    }
                }
            }
        }

        foreach(var Nested in Type.GetTypeMembers()){
            Cancellation.ThrowIfCancellationRequested();
            VisitType(Nested,Compilation,SimulationOnly,RegisteredComponentAttribute,EffectAttribute,Systems,RuntimePairs,Registered,BehaviorActions,Effects,Cancellation);
        }
    }

    private static void RemoveHostDependentSystems(ImmutableArray<GameSystemResult>.Builder Systems){
        var AllNames=new HashSet<string>(Systems.Select(static System=>System.GlobalQualifiedName),StringComparer.Ordinal);
        var Excluded=new HashSet<string>(StringComparer.Ordinal);
        foreach(var System in Systems){
            if(UsesEngineHost(System)){
                Excluded.Add(System.GlobalQualifiedName);
            }
        }
        bool MissingOrExcluded(string Target)=>Excluded.Contains(Target)||!AllNames.Contains(Target);
        bool Changed;
        do{
            Changed=false;
            foreach(var System in Systems){
                if(Excluded.Contains(System.GlobalQualifiedName)){continue;}
                if(System.RunsAfterSystemFullyQualifiedNames.Any(MissingOrExcluded)
                    ||System.RunsBeforeSystemFullyQualifiedNames.Any(MissingOrExcluded)){
                    Excluded.Add(System.GlobalQualifiedName);
                    Changed=true;
                }
            }
        }while(Changed);
        if(Excluded.Count==0){return;}
        for(var Index=Systems.Count-1;Index>=0;Index--){
            if(Excluded.Contains(Systems[Index].GlobalQualifiedName)){
                Systems.RemoveAt(Index);
            }
        }
    }

    private static bool UsesEngineHost(GameSystemResult System){
        const string HostType="global::AIGameEngine.Runtime.Windows.EngineHost";
        foreach(var Method in System.Methods){
            if(Method.NeedsHost){return true;}
            foreach(var Context in Method.Contexts){
                if(Context.TypeFullyQualifiedName==HostType){return true;}
            }
        }
        return false;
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

    internal static bool IsSimulationOnly(Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions?GlobalOptions){
        string?SimulationOnlyOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeRuntimeSimulationOnly",out SimulationOnlyOption);
        return string.Equals(SimulationOnlyOption,"true",StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsAssemblyEnabled(
        Compilation Compilation,
        IAssemblySymbol Assembly,
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions?GlobalOptions){
        if(SymbolEqualityComparer.Default.Equals(Assembly,Compilation.Assembly)){
            return true;
        }
        var SystemAssemblyAttribute=Compilation.GetTypeByMetadataName(SystemAssemblyAttributeMetadataName);
        if(SystemAssemblyAttribute is null||!HasAttribute(Assembly,SystemAssemblyAttribute)){
            return false;
        }
        var (SkipExternal,_,AllowedAssemblies)=ReadFilter(Compilation,SystemAssemblyAttribute,GlobalOptions);
        if(SkipExternal){
            return false;
        }
        return AllowedAssemblies is null||AllowedAssemblies.Contains(Assembly.Identity.Name);
    }

    private static (bool SkipExternal,bool SimulationOnly,HashSet<string>?AllowedAssemblies)ReadFilter(
        Compilation Compilation,
        INamedTypeSymbol?SystemAssemblyAttribute,
        Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions?GlobalOptions){
        string?SimulationOnlyOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeRuntimeSimulationOnly",out SimulationOnlyOption);
        string?DiscoverExternalOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeDiscoverExternalSystems",out DiscoverExternalOption);
        string?AllowedAssembliesOption=null;
        GlobalOptions?.TryGetValue("build_property.CgeExternalSystemAssemblies",out AllowedAssembliesOption);
        HashSet<string>?AllowedAssemblies=null;
        if(!string.IsNullOrWhiteSpace(AllowedAssembliesOption)){
            AllowedAssemblies=new HashSet<string>(
                AllowedAssembliesOption!.Split([';',','],StringSplitOptions.RemoveEmptyEntries).Select(static Name=>Name.Trim()),
                StringComparer.Ordinal);
        }
        var SimulationOnly=string.Equals(SimulationOnlyOption,"true",StringComparison.OrdinalIgnoreCase);
        var IsMarkedSelf=SystemAssemblyAttribute is not null&&HasAttribute(Compilation.Assembly,SystemAssemblyAttribute);
        var SkipExternal=IsMarkedSelf
            ||string.Equals(DiscoverExternalOption,"false",StringComparison.OrdinalIgnoreCase)
            ||(AllowedAssemblies is null&&SimulationOnly);
        return (SkipExternal,SimulationOnly,AllowedAssemblies);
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
