using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CSharpGameEngine.Kernels;

internal sealed partial class MethodLowering {
    private static string SignatureOf(IMethodSymbol Method)=>
        Method.ContainingType.ToDisplayString()+"."+Method.Name+"("+string.Join(",",Method.Parameters.Select(static Parameter=>Parameter.Type.ToDisplayString()))+")";

    /// <summary>エラーを報告したときと、値を返さないときは null。</summary>
    private KernelExpression?Invocation(IInvocationOperation Call){
        if(KernelContext.IsGrid(Call.TargetMethod.ContainingType)){
            this.AddToGrid(Call);
            return null;
        }
        if(KernelContext.IsVolume(Call.TargetMethod.ContainingType)){ return this.UseVolume(Call); }
        // GPU の場所は、初めから置いた物の固定点からの差である。
        if(Call.TargetMethod is { Name:"Local",Parameters.Length:1 }&&KernelContext.IsEffectType(Call.TargetMethod.ContainingType,"EffectFrame")){ return this.Value(Call.Arguments[0].Value); }
        if(IntrinsicFragment.Find(SignatureOf(Call.TargetMethod)) is { } Fragment){ return this.Intrinsic(Call,Fragment); }
        return this.Call(Call,Call.TargetMethod,Call.Instance,Call.Arguments);
    }

    private KernelExpression Intrinsic(IInvocationOperation Call,IntrinsicFragment Fragment){
        var Type=this.Context.RequireType(Call.Type,Call.Syntax.GetLocation());
        var Values=new Operands(this);
        var Order=new List<int>();
        if(Call.Instance!=null){
            Values.Add(()=>this.Value(Call.Instance));
            Order.Add(0);
        }
        foreach(var Argument in Call.Arguments){
            Order.Add(Argument.Parameter!.Ordinal+Convert.ToInt32(Call.Instance!=null));
            Values.Add(()=>this.Value(Argument.Value));
        }
        var Arguments=new KernelExpression[Order.Count];
        for(var Index=0;Index<Arguments.Length;Index++){ Arguments[Order[Index]]=Values.Items[Index]; }
        if(Type==null){ return this.Broken(null); }
        // WGSL は、引数が全部定数だと翻訳の時に計算し、答えのない所をエラーにする。
        if(Arguments.All(static Argument=>Argument.IsConstant)){ Arguments[0]=this.KeepAlways(Arguments[0]); }
        for(var Index=0;Index<Arguments.Length;Index++){
            if(Fragment.Repeats(Index)){ Arguments[Index]=this.Keep(Arguments[Index]); }
        }
        return new IntrinsicExpression(Fragment,Arguments,Type);
    }

    private KernelExpression Property(IPropertyReferenceOperation Reference){
        var Property=Reference.Property;
        if(KernelContext.IsGrid(Property.ContainingType)){ return this.ReadGrid(Reference); }
        if(KernelContext.IsVolume(Property.ContainingType)){ return this.ReadVolume(Reference,Reference.Instance,VolumeRead.Cell,Reference.Arguments); }
        if(KernelContext.IsWords(Property.ContainingType)){ return this.Keep(this.Place(Reference)??this.Broken(Reference.Type)); }
        if(this.IsStored(Property)){ return this.Place(Reference)??this.Broken(Reference.Type); }
        if(Property is { IsStatic:true }&&this.Context.TypeOf(Property.ContainingType) is { Kind:KernelKind.Vector } Vector&&NamedVector(Vector,Property.Name) is { } Known){ return Known; }
        var SourceProperty=this.Context.ResolveSourceProperty(Property);
        if(SourceProperty is { IsStatic:true,DeclaringSyntaxReferences.IsEmpty:false }&&SourceProperty.ContainingType.GetMembers().Any(Item=>Item is IFieldSymbol Field&&SymbolEqualityComparer.Default.Equals(Field.AssociatedSymbol,SourceProperty))){
            this.Problems.Report(KernelDiagnostics.StaticValue,Reference.Syntax.GetLocation(),Property.ToDisplayString());
            return this.Broken(Reference.Type);
        }
        if(Property.GetMethod==null){ return this.Unsupported(Reference); }
        return this.Call(Reference,Property.GetMethod,Reference.Instance,Reference.Arguments)??this.Broken(Reference.Type);
    }
    /// <summary><c>Vector3.UnitX</c> のような、決まった値。</summary>
    private static KernelExpression?NamedVector(KernelType Type,string Name){
        if(Name=="Zero"){ return new ZeroExpression(Type); }
        if(Name!="One"&&!Type.Members.Any(Member=>Name=="Unit"+Member.SourceName)){ return null; }
        return new ConstructExpression(Type,[..Type.Members.Select(Member=>{
            var Size=0f;
            if(Name=="One"||Name=="Unit"+Member.SourceName){ Size=1f; }
            return new ConstantExpression(KernelType.Float,Size);
        })]);
    }

    private KernelExpression ReadGrid(IPropertyReferenceOperation Reference){
        var Access=this.GridOf(Reference.Instance);
        var At=this.Value(Reference.Arguments[0].Value);
        if(Access.CanAdd){
            this.Problems.Report(KernelDiagnostics.GridUse,Reference.Syntax.GetLocation(),Reference.Syntax.ToString(),"this stage adds to the grid, so other particles may not have added yet; read it with 'in' in a later stage");
        }
        if(Access.Grid==null){ return this.Broken(null); }
        this.Function.ReadGrids.Add(Access.Grid);
        return new CellExpression(Access.Grid,At);
    }
    private void AddToGrid(IInvocationOperation Call){
        var Access=this.GridOf(Call.Instance);
        if(Call.TargetMethod.Name!="Add"){
            this.Problems.Report(KernelDiagnostics.GridUse,Call.Syntax.GetLocation(),Call.Syntax.ToString(),"a stage can only read a cell or add to it");
            return;
        }
        var Values=new Operands(this);
        foreach(var Argument in Call.Arguments){ Values.Add(()=>this.Value(Argument.Value)); }
        if(!Access.CanAdd){
            this.Problems.Report(KernelDiagnostics.GridUse,Call.Syntax.GetLocation(),Call.Syntax.ToString(),"receive the grid with 'ref' to add to it");
        }
        if(Access.Grid==null){ return; }
        this.Function.AddedGrids.Add(Access.Grid);
        var (At,Value)=(Values.Items[0],Values.Items[1]);
        if(Call.Arguments[0].Parameter!.Ordinal!=0){ (At,Value)=(Value,At); }
        this.Output.Add(new AddCellStatement(Access.Grid,At,Value));
    }
    private KernelExpression?UseVolume(IInvocationOperation Call){
        VolumeRead Read;
        switch(Call.TargetMethod.Name){
            case "At":Read=VolumeRead.Place;break;
            case "CellAt":Read=VolumeRead.CellAt;break;
            case "Contains":Read=VolumeRead.Contains;break;
            case "Add":
                this.AddToVolume(Call);
                return null;
            default:return this.Unsupported(Call);
        }
        return this.ReadVolume(Call,Call.Instance,Read,Call.Arguments);
    }
    private KernelExpression ReadVolume(IOperation Operation,IOperation?Instance,VolumeRead Read,IReadOnlyList<IArgumentOperation>Arguments){
        var (Volume,CanAdd)=this.VolumeOf(Instance);
        var Values=this.Ordered(Arguments);
        if(CanAdd&&Read is VolumeRead.Cell or VolumeRead.Place){
            this.Problems.Report(KernelDiagnostics.GridUse,Operation.Syntax.GetLocation(),Operation.Syntax.ToString(),"this stage adds to the volume, so other particles may not have added yet; read it with 'in' in another stage");
        }
        var Type=this.Context.RequireType(Operation.Type,Operation.Syntax.GetLocation());
        if(Volume==null||Type==null){ return this.Broken(Operation.Type); }
        return new VolumeExpression(Volume,Read,Values,Type);
    }
    private void AddToVolume(IInvocationOperation Call){
        var (Volume,CanAdd)=this.VolumeOf(Call.Instance);
        var Values=this.Ordered(Call.Arguments);
        if(!CanAdd){ this.Problems.Report(KernelDiagnostics.GridUse,Call.Syntax.GetLocation(),Call.Syntax.ToString(),"receive the volume with 'ref' to add to it"); }
        if(Volume==null){ return; }
        this.Function.AddsVolume=true;
        this.Output.Add(new AddVolumeStatement(Volume,Values));
    }
    private KernelExpression[]Ordered(IReadOnlyList<IArgumentOperation>Arguments){
        var Values=new Operands(this);
        foreach(var Argument in Arguments){ Values.Add(()=>this.Value(Argument.Value)); }
        var Result=new KernelExpression[Arguments.Count];
        for(var Index=0;Index<Result.Length;Index++){ Result[Arguments[Index].Parameter!.Ordinal]=Values.Items[Index]; }
        return Result;
    }
    private (KernelVolume?Volume,bool CanAdd)VolumeOf(IOperation?Operation){
        if(Operation is IParameterReferenceOperation Parameter&&this.Volumes.TryGetValue(Parameter.Parameter,out var Access)){ return Access; }
        if(Operation!=null){ this.Unsupported(Operation); }
        return (null,false);
    }
    private GridAccess GridOf(IOperation?Operation){
        if(Operation is IParameterReferenceOperation Parameter&&this.Grids.TryGetValue(Parameter.Parameter,out var Access)){ return Access; }
        if(Operation!=null){ this.Unsupported(Operation); }
        return new(null,true);
    }

    /// <summary>
    /// ソースのある関数を呼ぶ。何かを書き換える関数なら文に出し、答えを変数で返す。
    /// <paramref name="Operands"/> は演算子の値で、<paramref name="Arguments"/> の代わりに使う。
    /// </summary>
    private KernelExpression?Call(IOperation Operation,IMethodSymbol Target,IOperation?Instance,IReadOnlyList<IArgumentOperation>Arguments,params IOperation[]Operands){
        var Location=Operation.Syntax.GetLocation();
        var Function=this.Context.RequireFunction(Target,Location);
        var Values=new Operands(this);
        var Order=new List<int>();
        var First=Convert.ToInt32(Instance!=null);
        if(Instance!=null){
            Order.Add(0);
            this.AddReceiver(Values,Target,Instance);
        }
        // 格子は引数の列に入れないので、その分だけ番号を詰める。
        int Position(IParameterSymbol Parameter)=>First+Target.Parameters.Take(Parameter.Ordinal).Count(static Item=>!KernelContext.IsGrid(Item.Type)&&!KernelContext.IsVolume(Item.Type)&&!KernelContext.IsWords(Item.Type));
        foreach(var Argument in Arguments){
            var Parameter=Argument.Parameter!;
            if(KernelContext.IsGrid(Parameter.Type)){
                this.PassGrid(Argument,Parameter);
                continue;
            }
            if(KernelContext.IsVolume(Parameter.Type)){
                var Access=this.VolumeOf(Argument.Value);
                if(Access.Volume!=null&&Access.CanAdd!=(Parameter.RefKind==RefKind.Ref)){
                    this.Problems.Report(KernelDiagnostics.GridUse,Argument.Syntax.GetLocation(),Argument.Syntax.ToString(),"pass a volume the same way the stage received it, with 'ref' to add or 'in' to read");
                }
                continue;
            }
            if(KernelContext.IsWords(Parameter.Type)){
                if(Argument.Value is not IParameterReferenceOperation Buffer||Buffer.Parameter.Name!=Parameter.Name){ this.Unsupported(Argument.Value); }
                continue;
            }
            Order.Add(Position(Parameter));
            this.AddArgument(Values,Argument.Value,Parameter.RefKind);
        }
        for(var Index=0;Index<Operands.Length;Index++){
            Order.Add(Index);
            this.AddArgument(Values,Operands[Index],Target.Parameters[Index].RefKind);
        }
        if(Function==null){ return null; }
        var Sorted=new KernelExpression[Order.Count];
        for(var Index=0;Index<Sorted.Length;Index++){ Sorted[Order[Index]]=Values.Items[Index]; }
        if(Overlaps(Function,Sorted)){ this.Problems.Report(KernelDiagnostics.OverlappingReferences,Location,Target.Name); }
        if(!this.Function.Calls.Contains(Function)){ this.Function.Calls.Add(Function); }
        for(var Index=0;Index<Sorted.Length;Index++){
            if(Function.Parameters[Index].IsReference){ MarkAssigned(Sorted[Index]); }
        }
        if(!Function.HasEffects){
            if(Function.Type.Kind==KernelKind.Void){ return null; }
            return new CallExpression(Function,Sorted);
        }
        KernelVariable?Result=null;
        if(Function.Type.Kind!=KernelKind.Void){ Result=this.NewTemporary(Function.Type); }
        this.Output.Add(new CallStatement(Function,Sorted,Result));
        if(Result==null){ return null; }
        return new VariableExpression(Result);
    }

    private void AddReceiver(Operands Values,IMethodSymbol Target,IOperation Instance){
        if(this.IsReadOnly(Target)){
            this.AddArgument(Values,Instance,RefKind.In);
        }else if(this.IsPlace(Instance)&&this.IsWritable(Instance)){
            this.AddArgument(Values,Instance,RefKind.Ref);
        }else{
            // C# は、書き換えてはいけない値のメソッドを、写しに対して呼ぶ。
            Values.Add(()=>{
                var Value=this.Value(Instance);
                var Copy=new KernelVariable(this.Context.NameOf("Copy"),Value.Type);
                this.Output.Add(new DeclareStatement(Copy,Value));
                return new VariableExpression(Copy);
            },true);
        }
    }
    private void AddArgument(Operands Values,IOperation Argument,RefKind Kind){
        var ByPlace=Kind!=RefKind.None&&(this.IsPlace(Argument)&&!HasProperty(Argument)||Argument is IDeclarationExpressionOperation or IDiscardOperation);
        if(ByPlace){
            Values.Add(()=>this.Place(Argument)??this.Broken(Argument.Type),true);
        }else if(Kind!=RefKind.None){
            Values.Add(()=>this.Keep(this.Value(Argument)));
        }else{
            Values.Add(()=>this.Value(Argument));
        }
    }
    private void PassGrid(IArgumentOperation Argument,IParameterSymbol Parameter){
        var Access=this.GridOf(Argument.Value);
        if(Access.Grid!=null&&Access.CanAdd!=(Parameter.RefKind==RefKind.Ref)){
            this.Problems.Report(KernelDiagnostics.GridUse,Argument.Syntax.GetLocation(),Argument.Syntax.ToString(),"pass a grid the same way the stage received it, with 'ref' to add or 'in' to read");
        }
    }

    /// <summary>書き換える引数と、ほかの参照の引数が、同じ値か、全体とその一部か。</summary>
    private static bool Overlaps(KernelFunction Function,KernelExpression[]Arguments){
        for(var Index=0;Index<Arguments.Length;Index++){
            if(!Function.Parameters[Index].IsReference){ continue; }
            var Written=PathOf(Arguments[Index]);
            for(var Other=0;Other<Arguments.Length;Other++){
                if(Other==Index||!Function.Parameters[Other].IsByPlace){ continue; }
                var Read=PathOf(Arguments[Other]);
                if(Read.Length>0&&Written.Take(Read.Length).SequenceEqual(Read.Take(Written.Length))){ return true; }
            }
        }
        return false;
    }
    /// <summary>変数から、中の値までの道。場所でなければ空。</summary>
    private static object[]PathOf(KernelExpression Value){
        var Path=new List<object>();
        while(Value is MemberExpression Member){
            Path.Insert(0,Member.Member);
            Value=Member.Target;
        }
        if(Value is not VariableExpression Whole){ return []; }
        Path.Insert(0,Whole.Variable);
        return [..Path];
    }

    private KernelExpression Creation(IObjectCreationOperation Creation){
        var Type=this.Context.RequireType(Creation.Type,Creation.Syntax.GetLocation());
        if(Type==null){ return this.Broken(null); }
        if(Type.HasCurve||Type.HasTable){ return this.Unsupported(Creation); }
        KernelExpression Value=new ZeroExpression(Type);
        if(Type.Kind==KernelKind.Vector){
            if(Creation.Arguments.Length>0){ Value=this.Vector(Creation,Type); }
        }else if(Creation.Constructor is { IsImplicitlyDeclared:false } Constructor){
            Value=this.Call(Creation,Constructor,null,Creation.Arguments)??this.Broken(Creation.Type);
        }
        if(Creation.Initializer==null){ return Value; }
        var Made=new KernelVariable(this.Context.NameOf("Made"),Type);
        this.Output.Add(new DeclareStatement(Made,Value));
        var Place=new VariableExpression(Made);
        this.Initialize(Place,Creation.Initializer);
        // ここから後は書き換えない。
        Made.IsSettled=true;
        return Place;
    }
    private void Initialize(KernelExpression Place,IObjectOrCollectionInitializerOperation Initializer){
        this.Initialized.Push(Place);
        foreach(var Item in Initializer.Initializers){
            switch(Item){
                case ISimpleAssignmentOperation { IsRef:false } Assignment when Assignment.Target is IFieldReferenceOperation or IPropertyReferenceOperation:{
                    var Target=this.Place(Assignment.Target);
                    var Value=this.Value(Assignment.Value);
                    if(Target!=null){ this.Output.Add(new AssignStatement(Target,Value)); }
                    break;
                }
                case IMemberInitializerOperation Inner:
                    if(this.Place(Inner.InitializedMember) is { } Part){ this.Initialize(Part,Inner.Initializer); }
                    break;
                default:
                    this.Unsupported(Item);
                    break;
            }
        }
        this.Initialized.Pop();
    }
    private KernelExpression Vector(IObjectCreationOperation Creation,KernelType Type){
        var Values=new Operands(this);
        var Parts=new KernelExpression[Creation.Arguments.Length];
        foreach(var Argument in Creation.Arguments){ Values.Add(()=>this.Value(Argument.Value)); }
        for(var Index=0;Index<Parts.Length;Index++){ Parts[Creation.Arguments[Index].Parameter!.Ordinal]=Values.Items[Index]; }
        // new Vector3(1f) は、全部の成分に同じ値を入れる。
        if(Parts.Length==1&&Parts[0].Type.Kind==KernelKind.Float){ Parts=[..Enumerable.Repeat(this.Keep(Parts[0]),Type.Words)]; }
        if(Parts.Any(static Part=>Part.Type.Kind is not(KernelKind.Float or KernelKind.Vector))||Parts.Sum(static Part=>Part.Type.Words)!=Type.Words){ return this.Unsupported(Creation); }
        return new ConstructExpression(Type,Parts);
    }
}
