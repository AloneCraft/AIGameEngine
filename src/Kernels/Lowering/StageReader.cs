using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.Kernels;

/// <summary>段の引数 1 つの役割。</summary>
internal enum StageRole { Element,Index,Input,Event,Random }

/// <summary>粒が生まれる段の、数の決め方。どれも、効果の値の名前か null。</summary>
internal sealed class KernelBirth(string?PerSecond,string?Count,KernelType?Event) {
    /// <summary>1 秒に生まれる数。</summary>
    internal string?PerSecond { get; }=PerSecond;
    /// <summary>置いたとき、または出来事 1 件につき生まれる数。</summary>
    internal string?Count { get; }=Count;
    internal KernelType?Event { get; }=Event;
}

/// <summary>段 1 つ。</summary>
internal sealed class KernelStage(string Name,KernelFunction Function,ImmutableArray<(StageRole Role,KernelType Type)>Roles,KernelType?Drawn) {
    internal string Name { get; }=Name;
    internal KernelFunction Function { get; }=Function;
    /// <summary>関数の引数と同じ順。格子は入らない。</summary>
    internal ImmutableArray<(StageRole Role,KernelType Type)>Roles { get; }=Roles;
    internal KernelType?Drawn { get; }=Drawn;
    internal KernelBirth?Birth { get; set; }
    /// <summary>描く段が、奥から順に並べて後ろを隠すか。</summary>
    internal bool IsSorted { get; set; }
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
    /// <summary>粒が生まれる段があるか。あれば、粒の寿命と置き場をエンジンが受け持つ。</summary>
    internal bool HasBirth { get; private set; }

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
        if(this.Element.HasCurve){
            this.Fail(this.ElementSymbol.Locations[0],this.ElementSymbol.Name,"a particle cannot keep a curve (OverLife); put the curve in the effect and call At in a stage");
            return;
        }
        this.HasBirth=Methods.Any(IsBirth);
        foreach(var Method in Methods){ this.ReadStage(Method); }
        if(this.HasBirth){ this.CheckLimits(Methods); }
        if(!this.HasBirth||this.Element.Find("Age")?.Type==KernelType.Float&&this.Element.Find("Life")?.Type==KernelType.Float){ return; }
        var Born=Methods.First(IsBirth);
        this.Fail(Born.Locations[0],Born.Name,$"particles that are born need 'public float Age' and 'public float Life' in '{this.ElementSymbol.Name}'; a particle lives while Age is less than Life");
    }
    /// <summary>粒の置き場、並べ替え、生まれた段の番号の、どれも表せる数に収まるか。</summary>
    private void CheckLimits(IMethodSymbol[]Methods){
        var Capacity=KernelProgram.CapacityOf(this.Effect);
        var Most=KernelProgram.MaximumCapacity;
        if(this.Stages.Any(static Stage=>Stage.IsSorted)){ Most=KernelProgram.MaximumSorted; }
        if(Capacity<1||Capacity>Most){
            this.Fail(this.Effect.Locations[0],this.Effect.Name,$"Capacity must be 1 to {KernelProgram.MaximumCapacity}, and 1 to {KernelProgram.MaximumSorted} when the particles are sorted (EffectLook.Smoke); it is {Capacity}");
        }
        var Born=Methods.Where(IsBirth).ToArray();
        if(Born.Length>KernelProgram.MaximumBirthStages){ this.Fail(Born[KernelProgram.MaximumBirthStages].Locations[0],Born[KernelProgram.MaximumBirthStages].Name,$"an effect can have up to {KernelProgram.MaximumBirthStages} stages that create particles"); }
    }
    private static AttributeData?Find(IMethodSymbol Method,string Name)=>Method.GetAttributes().FirstOrDefault(Item=>KernelContext.IsEffectType(Item.AttributeClass,Name));
    private static bool IsBirth(IMethodSymbol Method)=>Method.IsStatic&&(Find(Method,"EffectBirthAttribute")!=null||Method.Parameters.Any(static Parameter=>KernelContext.IsEvent(Parameter.Type)));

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
            if(this.HasBirth&&!KernelContext.IsEffectType(Method.ReturnType,"EffectSprite")){ this.Fail(Method.Locations[0],Method.Name,"return an EffectSprite"); }
            if(Elements[0].RefKind==RefKind.Ref){ this.Fail(Method.Locations[0],Method.Name,"a stage that returns what to draw must take the particle with 'in'"); }
        }else if(Elements[0].RefKind==RefKind.In&&Added.Count==0){
            this.Fail(Method.Locations[0],Method.Name,"it changes nothing; take the particle with 'ref', add to a grid, or return what to draw");
        }
        var Birth=this.ReadBirth(Method,Elements[0],Roles,Read.Count+Added.Count>0);
        if(this.Context.Problems.Items.Count>Before){ return; }
        if(this.Context.RequireFunction(Method,Method.Locations[0]) is not { } Function){ return; }
        var Stage=new KernelStage(Method.Name,Function,Roles.ToImmutable(),Drawn);
        Stage.Birth=Birth;
        Stage.IsSorted=Find(Method,"EffectDrawAttribute")?.NamedArguments.FirstOrDefault(static Item=>Item.Key=="Look").Value.Value is not(null or 0);
        Stage.ReadGrids.UnionWith(Read);
        Stage.AddedGrids.UnionWith(Added);
        this.Stages.Add(Stage);
    }

    private KernelBirth?ReadBirth(IMethodSymbol Method,IParameterSymbol Element,IReadOnlyList<(StageRole Role,KernelType Type)>Roles,bool UsesGrids){
        if(!IsBirth(Method)){ return null; }
        if(Element.RefKind!=RefKind.Ref||UsesGrids){
            this.Fail(Method.Locations[0],Method.Name,"a stage that creates particles takes the particle with 'ref' and cannot use a grid");
            return null;
        }
        var Attribute=Find(Method,"EffectBirthAttribute");
        string?Named(string Name)=>Attribute?.NamedArguments.FirstOrDefault(Item=>Item.Key==Name).Value.Value as string;
        var (PerSecond,Count)=(Named("PerSecond"),Named("Count"));
        var Event=Roles.FirstOrDefault(static Item=>Item.Role==StageRole.Event).Type;
        if(Event!=null&&PerSecond!=null||Event==null&&(PerSecond==null)==(Count==null)){
            this.Fail(Method.Locations[0],Method.Name,"set PerSecond or Count in [EffectBirth]; a stage that takes an event can set only Count");
        }
        foreach(var Name in new[]{ PerSecond,Count }){
            if(Name==null){ continue; }
            var Type=this.Effect.GetMembers(Name).Select(static Member=>Member switch{ IFieldSymbol Field=>Field.Type,IPropertySymbol Property=>Property.Type,_=>null }).FirstOrDefault();
            if(Type?.SpecialType is not(SpecialType.System_Single or SpecialType.System_Int32)){ this.Fail(Method.Locations[0],Method.Name,$"'{Name}' must be a float or int of '{this.Effect.Name}'"); }
        }
        return new(PerSecond,Count,Event);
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
        if(KernelContext.IsEvent(Parameter.Type)){
            if(Parameter.RefKind!=RefKind.In||Roles.Any(static Item=>Item.Item1==StageRole.Event)){ this.Fail(Location,Method.Name,"take one event with 'in'"); }
            if(this.Context.RequireType(Parameter.Type,Location) is { } Event){ Roles.Add((StageRole.Event,Event)); }
            return;
        }
        if(this.HasBirth&&Parameter.RefKind==RefKind.Ref&&KernelContext.IsEffectType(Parameter.Type,"EffectRandom")){
            if(Roles.Any(static Item=>Item.Item1==StageRole.Random)){ this.Fail(Location,Method.Name,"only one EffectRandom can be used"); }
            if(this.Context.RequireType(Parameter.Type,Location) is { } Random){ Roles.Add((StageRole.Random,Random)); }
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
        if(Type.HasCurve&&!this.HasBirth){ this.Fail(Location,Method.Name,"curves (OverLife) can be used only in an effect with a stage that creates particles"); }
        if(!this.Inputs.Contains(Type)){ this.Inputs.Add(Type); }
        Roles.Add((StageRole.Input,Type));
    }
}
