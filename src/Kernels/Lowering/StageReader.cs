using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace AIGameEngine.Kernels;

/// <summary>段の引数 1 つの役割。</summary>
internal enum StageRole { Element,Index,Input,Event,Random,Age,Cell }

/// <summary>粒が生まれる段の、数の決め方。どれも、効果の値の名前か null。</summary>
internal sealed class KernelBirth(string?PerSecond,string?Count,KernelType?Event) {
    /// <summary>1 秒に生まれる数。</summary>
    internal string?PerSecond { get; }=PerSecond;
    /// <summary>置いたとき、または出来事 1 件につき生まれる数。</summary>
    internal string?Count { get; }=Count;
    internal KernelType?Event { get; }=Event;
}

/// <summary>状態を持たない粒の、数と寿命（秒）を持つ効果の値の名前。</summary>
internal sealed class KernelLoop(string Count,string Life) {
    internal string Count { get; }=Count;
    internal string Life { get; }=Life;
}

/// <summary>段 1 つ。</summary>
internal sealed class KernelStage(string Name,KernelFunction Function,ImmutableArray<(StageRole Role,KernelType Type)>Roles,KernelType?Drawn) {
    internal string Name { get; }=Name;
    internal KernelFunction Function { get; }=Function;
    /// <summary>関数の引数と同じ順。格子は入らない。</summary>
    internal ImmutableArray<(StageRole Role,KernelType Type)>Roles { get; }=Roles;
    internal KernelType?Drawn { get; }=Drawn;
    internal KernelBirth?Birth { get; set; }
    internal KernelLoop?Loop { get; set; }
    internal KernelLook Look { get; set; }
    /// <summary>描く形の名前。メッシュを描く段だけが持つ。</summary>
    internal string?Mesh { get; set; }
    /// <summary>描く前に並べ替えるか。煙は奥から順に、帯は線ごとに生まれた順に並べる。</summary>
    internal bool IsSorted=>this.Look is KernelLook.Smoke or KernelLook.Ribbon;
    internal HashSet<KernelGrid>ReadGrids { get; }=[];
    internal HashSet<KernelGrid>AddedGrids { get; }=[];
    /// <summary>立体の格子の目を 1 つずつ計算する段か。違えば、粒の段。</summary>
    internal bool IsOnCells { get; set; }
    /// <summary>立体の格子の、ほかの目を読むか、粒から足すか。</summary>
    internal bool ReadsVolume { get; set; }
    internal bool AddsVolume { get; set; }
    /// <summary>1 刻みに動かす回数。</summary>
    internal int Turns { get; set; }=1;
    internal bool IsCheckerboard { get; set; }
    /// <summary>煙や水の反射率と、炎の明るさか水の濁りを持つ、効果の値の名前。</summary>
    internal string?Color { get; set; }
    internal string?Strength { get; set; }
}

/// <summary>公開の静的メソッドを段として読む。役割は、引数の形だけで決める。</summary>
internal sealed class StageReader(KernelContext Context,INamedTypeSymbol Effect) {
    private readonly KernelContext Context=Context;
    private readonly INamedTypeSymbol Effect=Effect;
    private ITypeSymbol?ElementSymbol;
    private ITypeSymbol?CellSymbol;

    internal KernelType?Element { get; private set; }
    internal List<KernelStage>Stages { get; }=[];
    /// <summary>段が <c>in</c> で受ける、粒によらない値。使う順。</summary>
    internal List<KernelType>Inputs { get; }=[];
    /// <summary>粒が生まれる段があるか。あれば、粒の寿命と置き場をエンジンが受け持つ。</summary>
    internal bool HasBirth { get; private set; }
    /// <summary>番号と経過時間から粒を返す段があるか。あれば、粒の値を保存しない。</summary>
    internal bool IsStill { get; private set; }
    /// <summary>粒の数と、置いた物ごとの値を、エンジンが受け持つか。</summary>
    internal bool IsManaged=>this.HasBirth||this.IsStill;

    internal void Read(){
        var Methods=this.Effect.GetMembers().OfType<IMethodSymbol>().Where(static Method=>Method is { MethodKind:MethodKind.Ordinary,DeclaredAccessibility:Accessibility.Public,IsImplicitlyDeclared:false }).ToArray();
        // 粒は、効果の中で宣言した struct のうち、段が ref で受ける物。ref の段がなければ、in で受ける物。
        var Places=Methods.Where(static Method=>Method.IsStatic).SelectMany(static Method=>Method.Parameters)
            .Where(Parameter=>Parameter.RefKind is RefKind.Ref or RefKind.In&&SymbolEqualityComparer.Default.Equals(Parameter.Type.ContainingType,this.Effect))
            .OrderBy(static Parameter=>Parameter.RefKind!=RefKind.Ref).Select(static Parameter=>Parameter.Type).ToArray();
        this.CellSymbol=Array.Find(Places,static Type=>KernelContext.VolumeOf(Type)!=null);
        this.ElementSymbol=Array.Find(Places,static Type=>KernelContext.VolumeOf(Type)==null);
        if(this.CellSymbol!=null&&!this.ReadVolume(Methods)){ return; }
        if(this.Element!=null){ return; }
        if(this.ElementSymbol==null){
            this.Fail(this.Effect.FirstLocation(),this.Effect.Name,"declare a struct inside the effect, and a public static method that takes it with 'ref'");
            return;
        }
        this.Element=this.Context.RequireType(this.ElementSymbol,this.ElementSymbol.FirstLocation());
        if(this.Element==null){ return; }
        if(this.Element.HasCurve||this.Element.HasTable){
            this.Fail(this.ElementSymbol.FirstLocation(),this.ElementSymbol.Name,"a particle cannot keep a curve (OverLife) or a value read from the scene; take it with 'in' in a stage and call At");
            return;
        }
        this.HasBirth=Methods.Any(IsBirth);
        this.IsStill=Methods.Any(IsLoop);
        foreach(var Method in Methods){ this.ReadStage(Method); }
        if(this.IsManaged){ this.CheckLimits(Methods); }
        if(this.IsStill){ this.CheckStill(Methods); }
        if(this.Context.Volume!=null&&!this.HasBirth){
            this.Fail(this.ElementSymbol.FirstLocation(),this.ElementSymbol.Name,"an effect with an EffectVolume needs a stage with [EffectBirth] to create its particles");
            return;
        }
        if(!this.HasBirth||this.Element.Find("Age")?.Type==KernelType.Float&&this.Element.Find("Life")?.Type==KernelType.Float){ return; }
        var Born=Methods.First(IsBirth);
        this.Fail(Born.FirstLocation(),Born.Name,$"particles that are born need 'public float Age' and 'public float Life' in '{this.ElementSymbol.Name}'; a particle lives while Age is less than Life");
    }
    /// <summary>立体の格子を用意する。粒のない効果では、段も全部読み終える。エラーを出したら false。</summary>
    private bool ReadVolume(IMethodSymbol[]Methods){
        var Cell=this.CellSymbol!;
        if(this.Context.RequireVolume(Cell,Cell.FirstLocation()) is not { } Volume){ return false; }
        foreach(var (Name,IsSize) in new[]{ (Volume.Size,true),(Volume.Resolution,false) }){
            if(this.TypeOf(Name) is { } Type&&(IsSize&&Type.ToDisplayString()=="System.Numerics.Vector3"||!IsSize&&Type.SpecialType==SpecialType.System_Int32)){ continue; }
            this.Fail(Cell.FirstLocation(),Cell.Name,$"'{Name}' must be a Vector3 (Size) or an int (Resolution) of '{this.Effect.Name}'");
            return false;
        }
        if(Methods.Any(IsLoop)){
            this.Fail(Cell.FirstLocation(),Cell.Name,"an effect with [EffectLoop] keeps nothing between ticks, so it cannot have an EffectVolume");
            return false;
        }
        if(this.ElementSymbol!=null){ return true; }
        // 粒のない効果にも、空の粒の置き場を付ける。刻みの進め方を 1 つにするためである。
        this.Element=new(KernelKind.Struct,this.Context.NameOf("Nothing"),"(nothing)",[new(this.Context.NameOf("Age"),"Age",KernelType.Float),new(this.Context.NameOf("Life"),"Life",KernelType.Float)]);
        this.Context.StructTypes.Add(this.Element);
        this.HasBirth=true;
        foreach(var Method in Methods){ this.ReadStage(Method); }
        return true;
    }
    private ITypeSymbol?TypeOf(string Name)=>this.Effect.GetMembers(Name).Select(static Member=>Member switch{ IFieldSymbol Field=>Field.Type,IPropertySymbol Property=>Property.Type,_=>null }).FirstOrDefault();

    /// <summary>粒の置き場、並べ替え、生まれた段の番号の、どれも表せる数に収まるか。</summary>
    private void CheckLimits(IMethodSymbol[]Methods){
        var Capacity=KernelProgram.CapacityOf(this.Effect);
        var Most=KernelProgram.MaximumCapacity;
        if(this.Stages.Any(static Stage=>Stage.IsSorted)){ Most=KernelProgram.MaximumSorted; }
        if(Capacity<1||Capacity>Most){
            this.Fail(this.Effect.FirstLocation(),this.Effect.Name,$"Capacity must be 1 to {KernelProgram.MaximumCapacity}, and 1 to {KernelProgram.MaximumSorted} when the particles are sorted (EffectLook.Smoke or EffectRibbon); it is {Capacity}");
        }
        var Born=Methods.Where(IsBirth).ToArray();
        if(Born.Length>KernelProgram.MaximumBirthStages){ this.Fail(Born[KernelProgram.MaximumBirthStages].FirstLocation(),Born[KernelProgram.MaximumBirthStages].Name,$"an effect can have up to {KernelProgram.MaximumBirthStages} stages that create particles"); }
    }
    /// <summary>状態を持たない粒は、粒を返す段 1 つと、描く段だけで作る。</summary>
    private void CheckStill(IMethodSymbol[]Methods){
        var Loops=Methods.Where(IsLoop).ToArray();
        if(Loops.Length>1){ this.Fail(Loops[1].FirstLocation(),Loops[1].Name,"an effect can have one [EffectLoop] stage"); }
        foreach(var Method in Methods.Where(static Method=>Method.IsStatic&&!IsLoop(Method)&&(Method.ReturnsVoid||IsBirth(Method)))){
            this.Fail(Method.FirstLocation(),Method.Name,"an effect with [EffectLoop] keeps no particles; only stages that return an EffectSprite can follow");
        }
        if(this.Stages.FirstOrDefault(static Stage=>Stage.ReadGrids.Count+Stage.AddedGrids.Count>0) is { } Gridded){ this.Fail(this.Effect.FirstLocation(),Gridded.Name,"an effect with [EffectLoop] has no grids"); }
    }
    private static AttributeData?Find(IMethodSymbol Method,string Name)=>Method.GetAttributes().FirstOrDefault(Item=>KernelContext.IsEffectType(Item.AttributeClass,Name));
    private static bool IsLoop(IMethodSymbol Method)=>Method.IsStatic&&Find(Method,"EffectLoopAttribute")!=null;
    private static bool IsBirth(IMethodSymbol Method)=>Method.IsStatic&&(Find(Method,"EffectBirthAttribute")!=null||Method.Parameters.Any(static Parameter=>KernelContext.IsEvent(Parameter.Type)));

    private void Fail(Location Location,string Name,string Reason)=>this.Context.Problems.Report(KernelDiagnostics.StageShape,Location,Name,Reason);
    private bool IsElement(IParameterSymbol Parameter)=>this.ElementSymbol!=null&&SymbolEqualityComparer.Default.Equals(Parameter.Type,this.ElementSymbol);
    private bool IsCell(IParameterSymbol Parameter)=>this.CellSymbol!=null&&SymbolEqualityComparer.Default.Equals(Parameter.Type,this.CellSymbol);
    private static bool IsPlace(IParameterSymbol Parameter)=>KernelContext.IsEffectType(Parameter.Type,"EffectCell");

    private void ReadStage(IMethodSymbol Method){
        var Elements=Method.Parameters.Where(this.IsElement).ToArray();
        if(!Method.IsStatic){
            if(Elements.Length>0){ this.Fail(Method.FirstLocation(),Method.Name,"make it static"); }
            return;
        }
        if(IsLoop(Method)){
            this.ReadLoop(Method,Elements.Length);
            return;
        }
        var Cells=Method.Parameters.Where(this.IsCell).ToArray();
        var IsOnCells=Cells.Length>0;
        if(IsOnCells){
            if(Elements.Length>0||Method.Parameters.Any(static Parameter=>KernelContext.IsEvent(Parameter.Type))||Find(Method,"EffectBirthAttribute")!=null){
                this.Fail(Method.FirstLocation(),Method.Name,"a stage works on one particle or one cell; split it into two stages");
                return;
            }
            Elements=Cells;
        }
        if(Elements.Length==0&&this.ElementSymbol==null){
            this.Fail(Method.FirstLocation(),Method.Name,$"take one '{this.CellSymbol!.Name}' with 'ref' to change it or 'in' to draw it; make helper methods private");
            return;
        }
        if(Elements.Length!=1||Elements[0].RefKind is not(RefKind.Ref or RefKind.In)){
            this.Fail(Method.FirstLocation(),Method.Name,$"take one '{this.ElementSymbol!.Name}' with 'ref' to change it or 'in' to read it; make helper methods private");
            return;
        }
        var Before=this.Context.Problems.Items.Count;
        var Roles=ImmutableArray.CreateBuilder<(StageRole,KernelType)>();
        var Read=new HashSet<KernelGrid>();
        var Added=new HashSet<KernelGrid>();
        foreach(var Parameter in Method.Parameters){ this.ReadParameter(Method,Parameter,Roles,Read,Added); }
        var Volumes=Method.Parameters.Where(static Parameter=>KernelContext.IsVolume(Parameter.Type)).ToArray();
        var AddsVolume=Volumes.Any(static Parameter=>Parameter.RefKind==RefKind.Ref);
        if(Volumes.Length>1||IsOnCells&&AddsVolume){ this.Fail(Method.FirstLocation(),Method.Name,"take one EffectVolume; only a stage that works on particles can take it with 'ref'"); }
        if(!IsOnCells&&Method.Parameters.Any(IsPlace)){ this.Fail(Method.FirstLocation(),Method.Name,"only a stage that works on cells can take an EffectCell; use CellAt of the EffectVolume"); }
        KernelType?Drawn=null;
        if(!Method.ReturnsVoid){
            Drawn=this.Context.RequireType(Method.ReturnType,Method.FirstLocation());
            if(this.IsManaged&&ShapeOf(Method.ReturnType)==null){ this.Fail(Method.FirstLocation(),Method.Name,"return an EffectSprite, an EffectRibbon, an EffectMesh, an EffectFog or an EffectLiquid"); }
            if(this.IsManaged&&IsOnCells!=(ShapeOf(Method.ReturnType) is KernelLook.Fog or KernelLook.Liquid)){ this.Fail(Method.FirstLocation(),Method.Name,"a stage that works on cells returns an EffectFog or an EffectLiquid, and only it can"); }
            if(Elements[0].RefKind==RefKind.Ref){ this.Fail(Method.FirstLocation(),Method.Name,"a stage that returns what to draw must take the particle with 'in'"); }
        }else if(Elements[0].RefKind==RefKind.In&&Added.Count==0&&!AddsVolume){
            this.Fail(Method.FirstLocation(),Method.Name,"it changes nothing; take the particle with 'ref', add to a grid, or return what to draw");
        }
        var Birth=this.ReadBirth(Method,Elements[0],Roles,Read.Count+Added.Count+Volumes.Length>0);
        if(this.Context.Problems.Items.Count>Before){ return; }
        if(this.Context.RequireFunction(Method,Method.FirstLocation()) is not { } Function){ return; }
        var Stage=new KernelStage(Method.Name,Function,Roles.ToImmutable(),Drawn);
        Stage.Birth=Birth;
        Stage.IsOnCells=IsOnCells;
        Stage.ReadsVolume=Volumes.Length>0&&!AddsVolume;
        Stage.AddsVolume=AddsVolume;
        if(IsOnCells&&new ElementAccess.Analyzer().Of(Function,Roles.ToList().FindIndex(static Item=>Item.Item1==StageRole.Element)).Writes.Any(KernelVolume.IsSum)){
            this.Fail(Method.FirstLocation(),Method.Name,"int and uint values of a cell are sums that particles add during a tick; a stage that works on cells can only read them, so set the float values one by one");
        }
        this.ReadTurns(Method,Stage);
        this.ReadLook(Method,Stage);
        if(this.Context.Problems.Items.Count>Before){ return; }
        Stage.ReadGrids.UnionWith(Read);
        Stage.AddedGrids.UnionWith(Added);
        this.Stages.Add(Stage);
    }

    /// <summary>描く物の型から決まる描き方。描く物でなければ null。</summary>
    private static KernelLook?ShapeOf(ITypeSymbol Type){
        if(KernelContext.IsEffectType(Type,"EffectSprite")){ return KernelLook.Glow; }
        if(KernelContext.IsEffectType(Type,"EffectRibbon")){ return KernelLook.Ribbon; }
        if(KernelContext.IsEffectType(Type,"EffectMesh")){ return KernelLook.Mesh; }
        if(KernelContext.IsEffectType(Type,"EffectFog")){ return KernelLook.Fog; }
        if(KernelContext.IsEffectType(Type,"EffectLiquid")){ return KernelLook.Liquid; }
        return null;
    }
    private void ReadTurns(IMethodSymbol Method,KernelStage Stage){
        if(Find(Method,"EffectRepeatAttribute") is not { } Repeat){ return; }
        const int Most=256;
        Stage.Turns=Repeat.ConstructorArguments.FirstOrDefault().Value as int? ??0;
        Stage.IsCheckerboard=Repeat.NamedArguments.FirstOrDefault(static Item=>Item.Key=="Checkerboard").Value.Value is true;
        if(!Stage.IsOnCells||Stage.Drawn!=null||Stage.Turns is <1 or >Most){ this.Fail(Method.FirstLocation(),Method.Name,$"[EffectRepeat] repeats a stage that changes cells, 1 to {Most} times"); }
    }
    private void ReadLook(IMethodSymbol Method,KernelStage Stage){
        if(Stage.Drawn==null||ShapeOf(Method.ReturnType) is not { } Look){ return; }
        var Draw=Find(Method,"EffectDrawAttribute");
        object?Named(string Name)=>Draw?.NamedArguments.FirstOrDefault(Item=>Item.Key==Name).Value.Value;
        Stage.Look=Look;
        if(Named("Look") is not(null or 0)){
            if(Look!=KernelLook.Glow){ this.Fail(Method.FirstLocation(),Method.Name,"Look can be set only for an EffectSprite"); }
            Stage.Look=KernelLook.Smoke;
        }
        Stage.Mesh=Named("Mesh") as string;
        if(Look==KernelLook.Mesh==string.IsNullOrEmpty(Stage.Mesh)){ this.Fail(Method.FirstLocation(),Method.Name,"set Mesh in [EffectDraw] for an EffectMesh, and only for it"); }
        string?Value(string Name,string For,bool IsFor,Func<ITypeSymbol,bool>Fits,string Kind){
            if(Named(Name) is not string Found){ return null; }
            if(!IsFor||this.TypeOf(Found) is not { } Type||!Fits(Type)){ this.Fail(Method.FirstLocation(),Method.Name,$"{Name} is for an {For}, and names a {Kind} of '{this.Effect.Name}'"); }
            return Found;
        }
        Stage.Color=Value("Color","EffectFog or an EffectLiquid",Look is KernelLook.Fog or KernelLook.Liquid,static Type=>Type.ToDisplayString()=="System.Numerics.Vector3","Vector3");
        static bool IsFloat(ITypeSymbol Type)=>Type.SpecialType==SpecialType.System_Single;
        Stage.Strength=Value("Fire","EffectFog",Look==KernelLook.Fog,IsFloat,"float")??Value("Murk","EffectLiquid",Look==KernelLook.Liquid,IsFloat,"float");
        // 帯の線は、保存した粒を生まれた順につなぐ。
        if(Look==KernelLook.Ribbon&&this.IsStill){ this.Fail(Method.FirstLocation(),Method.Name,"an effect with [EffectLoop] keeps no particles, so a ribbon cannot join them"); }
    }

    private void ReadLoop(IMethodSymbol Method,int Elements){
        var Before=this.Context.Problems.Items.Count;
        var Roles=ImmutableArray.CreateBuilder<(StageRole,KernelType)>();
        var Grids=new HashSet<KernelGrid>();
        foreach(var Parameter in Method.Parameters){
            if(Parameter is { RefKind:RefKind.None,Type.SpecialType:SpecialType.System_Single }){
                Roles.Add((StageRole.Age,KernelType.Float));
            }else{
                this.ReadParameter(Method,Parameter,Roles,Grids,Grids);
            }
        }
        if(Elements>0||Grids.Count>0||!SymbolEqualityComparer.Default.Equals(Method.ReturnType,this.ElementSymbol)||Roles.Any(static Item=>Item.Item1==StageRole.Event)||Roles.Count(static Item=>Item.Item1==StageRole.Age)!=1){
            this.Fail(Method.FirstLocation(),Method.Name,$"return a '{this.ElementSymbol!.Name}', and take 'float Age' (seconds since the particle started), 'uint Index', values with 'in' and 'ref EffectRandom'");
        }
        var Attribute=Find(Method,"EffectLoopAttribute")!;
        string Named(string Name){
            var Value=Attribute.NamedArguments.FirstOrDefault(Item=>Item.Key==Name).Value.Value as string;
            if(Value==null||!this.IsNumber(Value)){ this.Fail(Method.FirstLocation(),Method.Name,$"set {Name} in [EffectLoop] to the name of a float or int of '{this.Effect.Name}'"); }
            return Value??string.Empty;
        }
        var Loop=new KernelLoop(Named("Count"),Named("Life"));
        if(this.Context.Problems.Items.Count>Before){ return; }
        if(this.Context.RequireFunction(Method,Method.FirstLocation()) is not { } Function){ return; }
        this.Stages.Add(new(Method.Name,Function,Roles.ToImmutable(),null){ Loop=Loop });
    }
    /// <summary>効果の値のうち、数として読める物か。</summary>
    private bool IsNumber(string Name)=>this.Effect.GetMembers(Name).Select(static Member=>Member switch{ IFieldSymbol Field=>Field.Type,IPropertySymbol Property=>Property.Type,_=>null })
        .FirstOrDefault()?.SpecialType is SpecialType.System_Single or SpecialType.System_Int32;

    private KernelBirth?ReadBirth(IMethodSymbol Method,IParameterSymbol Element,IReadOnlyList<(StageRole Role,KernelType Type)>Roles,bool UsesGrids){
        if(!IsBirth(Method)){ return null; }
        if(Element.RefKind!=RefKind.Ref||UsesGrids){
            this.Fail(Method.FirstLocation(),Method.Name,"a stage that creates particles takes the particle with 'ref' and cannot use a grid");
            return null;
        }
        var Attribute=Find(Method,"EffectBirthAttribute");
        string?Named(string Name)=>Attribute?.NamedArguments.FirstOrDefault(Item=>Item.Key==Name).Value.Value as string;
        var (PerSecond,Count)=(Named("PerSecond"),Named("Count"));
        var Event=Roles.FirstOrDefault(static Item=>Item.Role==StageRole.Event).Type;
        if(Event!=null&&PerSecond!=null||Event==null&&(PerSecond==null)==(Count==null)){
            this.Fail(Method.FirstLocation(),Method.Name,"set PerSecond or Count in [EffectBirth]; a stage that takes an event can set only Count");
        }
        foreach(var Name in new[]{ PerSecond,Count }){
            if(Name!=null&&!this.IsNumber(Name)){ this.Fail(Method.FirstLocation(),Method.Name,$"'{Name}' must be a float or int of '{this.Effect.Name}'"); }
        }
        return new(PerSecond,Count,Event);
    }

    private void ReadParameter(IMethodSymbol Method,IParameterSymbol Parameter,ImmutableArray<(StageRole,KernelType)>.Builder Roles,HashSet<KernelGrid>Read,HashSet<KernelGrid>Added){
        var Location=Parameter.FirstLocation();
        if(this.IsElement(Parameter)){
            Roles.Add((StageRole.Element,this.Element!));
            return;
        }
        if(this.IsCell(Parameter)){
            Roles.Add((StageRole.Element,this.Context.Volume!.Cell));
            return;
        }
        if(KernelContext.IsVolume(Parameter.Type)){
            if(Parameter.RefKind is not(RefKind.Ref or RefKind.In)){ this.Fail(Location,Method.Name,"take the EffectVolume with 'in' to read it or 'ref' to add to it"); }
            this.Context.RequireVolume(((INamedTypeSymbol)Parameter.Type).TypeArguments[0],Location);
            return;
        }
        if(IsPlace(Parameter)){
            if(Parameter.RefKind!=RefKind.In||Roles.Any(static Item=>Item.Item1==StageRole.Cell)){ this.Fail(Location,Method.Name,"take one EffectCell with 'in'"); }
            if(this.Context.RequireType(Parameter.Type,Location) is { } Place){ Roles.Add((StageRole.Cell,Place)); }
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
        if(this.IsManaged&&Parameter.RefKind==RefKind.Ref&&KernelContext.IsEffectType(Parameter.Type,"EffectRandom")){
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
        if(KernelContext.IsSource(Parameter.Type)&&!(Type.Members.Length==1&&Type.Members[0].Type==KernelType.Table)){ this.Fail(Location,Method.Name,$"'{Type.SourceName}' is an IEffectSource, so it must keep one EffectTable and nothing else"); }
        if((Type.HasCurve||Type.HasTable)&&!this.IsManaged){ this.Fail(Location,Method.Name,"curves (OverLife) and values read from the scene can be used only in an effect with a stage that creates particles"); }
        if(!this.Inputs.Contains(Type)){ this.Inputs.Add(Type); }
        Roles.Add((StageRole.Input,Type));
    }
}
