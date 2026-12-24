using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.Kernels;

/// <summary>段の引数 1 つの役割。</summary>
internal enum StageRole { Element,Index,Input }

/// <summary>段 1 つ。</summary>
internal sealed class KernelStage(string Name,KernelFunction Function,ImmutableArray<(StageRole Role,KernelType Type)>Roles,KernelType?Drawn) {
    internal string Name { get; }=Name;
    internal KernelFunction Function { get; }=Function;
    /// <summary>関数の引数と同じ順。格子は入らない。</summary>
    internal ImmutableArray<(StageRole Role,KernelType Type)>Roles { get; }=Roles;
    internal KernelType?Drawn { get; }=Drawn;
    internal HashSet<KernelGrid>ReadGrids { get; }=[];
    internal HashSet<KernelGrid>AddedGrids { get; }=[];
}

/// <summary>公開の静的メソッドを段として読む。役割は、引数の形だけで決める。</summary>
internal sealed class StageReader(KernelContext Context,INamedTypeSymbol Effect) {
    private readonly KernelContext Context=Context;
    private readonly INamedTypeSymbol Effect=Effect;
    private ITypeSymbol?ElementSymbol;

    internal KernelType?Element { get; private set; }
    internal List<KernelStage>Stages { get; }=[];
    /// <summary>段が <c>in</c> で受ける、粒によらない値。使う順。</summary>
    internal List<KernelType>Inputs { get; }=[];

    internal void Read(){
        var Methods=this.Effect.GetMembers().OfType<IMethodSymbol>().Where(static Method=>Method is { MethodKind:MethodKind.Ordinary,DeclaredAccessibility:Accessibility.Public,IsImplicitlyDeclared:false }).ToArray();
        // 粒は、効果の中で宣言した struct のうち、段が ref で受ける物。ref の段がなければ、in で受ける物。
        this.ElementSymbol=Methods.Where(static Method=>Method.IsStatic).SelectMany(static Method=>Method.Parameters)
            .Where(Parameter=>Parameter.RefKind is RefKind.Ref or RefKind.In&&SymbolEqualityComparer.Default.Equals(Parameter.Type.ContainingType,this.Effect))
            .OrderBy(static Parameter=>Parameter.RefKind!=RefKind.Ref).FirstOrDefault()?.Type;
        if(this.ElementSymbol==null){
            this.Fail(this.Effect.Locations[0],this.Effect.Name,"declare a struct inside the effect, and a public static method that takes it with 'ref'");
            return;
        }
        this.Element=this.Context.RequireType(this.ElementSymbol,this.ElementSymbol.Locations[0]);
        if(this.Element==null){ return; }
        foreach(var Method in Methods){ this.ReadStage(Method); }
    }

    private void Fail(Location Location,string Name,string Reason)=>this.Context.Problems.Report(KernelDiagnostics.StageShape,Location,Name,Reason);
    private bool IsElement(IParameterSymbol Parameter)=>SymbolEqualityComparer.Default.Equals(Parameter.Type,this.ElementSymbol);

    private void ReadStage(IMethodSymbol Method){
        var Elements=Method.Parameters.Where(this.IsElement).ToArray();
        if(!Method.IsStatic){
            if(Elements.Length>0){ this.Fail(Method.Locations[0],Method.Name,"make it static"); }
            return;
        }
        if(Elements.Length!=1||Elements[0].RefKind is not(RefKind.Ref or RefKind.In)){
            this.Fail(Method.Locations[0],Method.Name,$"take one '{this.ElementSymbol!.Name}' with 'ref' to change it or 'in' to read it; make helper methods private");
            return;
        }
        var Before=this.Context.Problems.Items.Count;
        var Roles=ImmutableArray.CreateBuilder<(StageRole,KernelType)>();
        var Read=new HashSet<KernelGrid>();
        var Added=new HashSet<KernelGrid>();
        foreach(var Parameter in Method.Parameters){ this.ReadParameter(Method,Parameter,Roles,Read,Added); }
        KernelType?Drawn=null;
        if(!Method.ReturnsVoid){
            Drawn=this.Context.RequireType(Method.ReturnType,Method.Locations[0]);
            if(Elements[0].RefKind==RefKind.Ref){ this.Fail(Method.Locations[0],Method.Name,"a stage that returns what to draw must take the particle with 'in'"); }
        }else if(Elements[0].RefKind==RefKind.In&&Added.Count==0){
            this.Fail(Method.Locations[0],Method.Name,"it changes nothing; take the particle with 'ref', add to a grid, or return what to draw");
        }
        if(this.Context.Problems.Items.Count>Before){ return; }
        if(this.Context.RequireFunction(Method,Method.Locations[0]) is not { } Function){ return; }
        var Stage=new KernelStage(Method.Name,Function,Roles.ToImmutable(),Drawn);
        Stage.ReadGrids.UnionWith(Read);
        Stage.AddedGrids.UnionWith(Added);
        this.Stages.Add(Stage);
    }

    private void ReadParameter(IMethodSymbol Method,IParameterSymbol Parameter,ImmutableArray<(StageRole,KernelType)>.Builder Roles,HashSet<KernelGrid>Read,HashSet<KernelGrid>Added){
        var Location=Parameter.Locations[0];
        if(this.IsElement(Parameter)){
            Roles.Add((StageRole.Element,this.Element!));
            return;
        }
        if(KernelContext.IsGrid(Parameter.Type)){
            if(this.Context.RequireGrid(Parameter.Type,Location) is not { } Grid){ return; }
            var Target=Read;
            if(Parameter.RefKind==RefKind.Ref){ Target=Added; }
            if(Read.Contains(Grid)||Added.Contains(Grid)){ this.Fail(Location,Method.Name,"it takes the same grid twice"); }
            Target.Add(Grid);
            return;
        }
        if(Parameter is { RefKind:RefKind.None,Type.SpecialType:SpecialType.System_UInt32 }){
            if(Roles.Any(static Item=>Item.Item1==StageRole.Index)){ this.Fail(Location,Method.Name,"only one 'uint' can receive the particle number"); }
            Roles.Add((StageRole.Index,KernelType.UInt));
            return;
        }
        if(Parameter.Type.AllInterfaces.Any(static Item=>Item.ToDisplayString()=="CSharpGameEngine.Entities.IEvent")){
            this.Fail(Location,Method.Name,"stages that create particles from events are not supported yet");
            return;
        }
        if(Parameter.RefKind is RefKind.Ref or RefKind.Out){
            this.Fail(Location,Method.Name,$"take '{Parameter.Name}' with 'in'; a stage can change only the particle and grids");
            return;
        }
        if(this.Context.RequireType(Parameter.Type,Location) is not { } Type){ return; }
        if(Type.Kind!=KernelKind.Struct){
            this.Fail(Location,Method.Name,$"put '{Parameter.Name}' in a struct and take it with 'in'");
            return;
        }
        if(!this.Inputs.Contains(Type)){ this.Inputs.Add(Type); }
        Roles.Add((StageRole.Input,Type));
    }
}
