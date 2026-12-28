using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CSharpGameEngine.Kernels;

internal sealed partial class MethodLowering {
    /// <summary>作っている途中の struct。<c>new T{ … }</c> の中の名前が指す先。</summary>
    private readonly Stack<KernelExpression>Initialized=[];

    /// <summary>
    /// 左から順に計算した値の列。後の値が何かを書き換えるなら、前の値を先に変数へ移す。
    /// HLSL と GLSL は引数を計算する順番を決めていないが、C# は左からと決めている。
    /// </summary>
    private sealed class Operands(MethodLowering Owner) {
        private readonly List<bool>Movable=[];
        internal List<KernelExpression>Items { get; }=[];

        /// <param name="IsPlace">場所そのものを渡す。呼び出しの時点の中身が見えるので、変数へ移さない。</param>
        internal KernelExpression Add(Func<KernelExpression>Lower,bool IsPlace=false){
            var Mark=Owner.Output.Count;
            var Value=Lower();
            if(Owner.Output.Count>Mark){
                for(var Index=0;Index<this.Items.Count;Index++){
                    var Item=this.Items[Index];
                    if(!this.Movable[Index]||Item.IsSettled){ continue; }
                    var Kept=Owner.NewTemporary(Item.Type);
                    Owner.Output.Insert(Mark++,new DeclareStatement(Kept,Item));
                    this.Items[Index]=new VariableExpression(Kept);
                }
            }
            this.Items.Add(Value);
            this.Movable.Add(!IsPlace);
            return Value;
        }
    }

    private KernelVariable NewTemporary(KernelType Type)=>new(this.Context.NameOf("Kept"),Type){ IsSettled=true };
    /// <summary>何度使っても、いつ使っても同じになるように、変数へ入れる。</summary>
    private KernelExpression Keep(KernelExpression Value){
        if(Value.IsSettled){ return Value; }
        var Kept=this.NewTemporary(Value.Type);
        this.Output.Add(new DeclareStatement(Kept,Value));
        return new VariableExpression(Kept);
    }
    /// <summary>エラーを報告した後に、続きを調べるための仮の値。書き出すことはない。</summary>
    private KernelExpression Broken(ITypeSymbol?Type){
        var Known=this.Context.TypeOf(Type);
        if(Known==null||Known.Kind==KernelKind.Void){ Known=KernelType.Int; }
        return new ZeroExpression(Known);
    }
    private KernelExpression Unsupported(IOperation Operation){
        this.Problems.Report(KernelDiagnostics.UnsupportedCode,Operation.Syntax);
        return this.Broken(Operation.Type);
    }

    private KernelExpression Value(IOperation Operation){
        if(Operation.ConstantValue.HasValue){ return this.Constant(Operation); }
        switch(Operation){
            case ILocalReferenceOperation or IParameterReferenceOperation or IInstanceReferenceOperation or IFieldReferenceOperation:
                return this.Place(Operation)??this.Broken(Operation.Type);
            case IPropertyReferenceOperation Property:return this.Property(Property);
            case IParenthesizedOperation Inner:return this.Value(Inner.Operand);
            case IConversionOperation Conversion:return this.Conversion(Conversion);
            case IUnaryOperation Unary:return this.Unary(Unary);
            case IBinaryOperation Binary:return this.Binary(Binary);
            case IConditionalOperation { IsRef:false } Conditional:return this.Conditional(Conditional);
            case IDefaultValueOperation Default:
                if(this.Context.RequireType(Default.Type,Default.Syntax.GetLocation()) is { } Type){ return new ZeroExpression(Type); }
                return this.Broken(null);
            case IInvocationOperation Call:return this.Invocation(Call)??this.Broken(Call.Type);
            case IObjectCreationOperation Creation:return this.Creation(Creation);
            case ISimpleAssignmentOperation { IsRef:false } Assignment:return this.Assign(Assignment);
            case ICompoundAssignmentOperation Compound:return this.AssignCompound(Compound);
            case IIncrementOrDecrementOperation Change:return this.ChangeByOne(Change,true);
            default:return this.Unsupported(Operation);
        }
    }

    /// <summary>値を使わない式。書き換えだけを残す。</summary>
    private void Discard(IOperation Operation){
        switch(Operation){
            case IInvocationOperation Call:
                this.Invocation(Call);
                break;
            case IIncrementOrDecrementOperation Change:
                this.ChangeByOne(Change,false);
                break;
            default:
                this.Value(Operation);
                break;
        }
    }

    private KernelExpression Constant(IOperation Operation){
        var Type=this.Context.RequireType(Operation.Type,Operation.Syntax.GetLocation());
        var Value=Operation.ConstantValue.Value;
        if(Type==null||Value==null){ return this.Broken(null); }
        // WGSL は、無限大と NaN になる定数を受け付けない。
        if(Value is float Number&&(float.IsNaN(Number)||float.IsInfinity(Number))){ return this.Unsupported(Operation); }
        return new ConstantExpression(Type,Value);
    }

    /// <summary>書き込める場所か、値の一部を指す式。</summary>
    private KernelExpression?Place(IOperation Operation){
        switch(Operation){
            case ILocalReferenceOperation Local:
                if(this.Variables.TryGetValue(Local.Local,out var Variable)){
                    if(Variable==null){ return null; }
                    return new VariableExpression(Variable);
                }
                break;
            case IParameterReferenceOperation Parameter:
                if(this.Variables.TryGetValue(Parameter.Parameter,out var Given)){
                    if(Given==null){ return null; }
                    return new VariableExpression(Given);
                }
                break;
            case IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ImplicitReceiver }:
                return this.Initialized.Peek();
            case IInstanceReferenceOperation { ReferenceKind:InstanceReferenceKind.ContainingTypeInstance }:
                if(this.Self==null){ return null; }
                return new VariableExpression(this.Self);
            case IFieldReferenceOperation { Instance:null } Static:
                this.Problems.Report(KernelDiagnostics.StaticValue,Static.Syntax.GetLocation(),Static.Field.ToDisplayString());
                return null;
            case IFieldReferenceOperation Field:
                return this.Member(Field.Instance!,Field.Field.Name);
            case IPropertyReferenceOperation { Instance:IParameterReferenceOperation Buffer } Word when this.Words.Contains(Buffer.Parameter):
                return new WordExpression(Buffer.Parameter.Name,this.Keep(this.Value(Word.Arguments[0].Value)));
            case IPropertyReferenceOperation { Instance:{ } Instance } Property when IsStored(Property.Property):
                return this.Member(Instance,Property.Property.Name);
            case IDeclarationExpressionOperation { Expression:ILocalReferenceOperation New }:{
                var Type=this.Context.RequireType(New.Local.Type,New.Syntax.GetLocation());
                this.Variables[New.Local]=null;
                if(Type==null){ return null; }
                var Local=this.AddLocal(New.Local,Type);
                this.Output.Add(new DeclareStatement(Local,new ZeroExpression(Type)));
                return new VariableExpression(Local);
            }
            case IDiscardOperation Ignored:{
                var Type=this.Context.RequireType(Ignored.Type,Ignored.Syntax.GetLocation());
                if(Type==null){ return null; }
                var Unused=new KernelVariable(this.Context.NameOf("Unused"),Type);
                this.Output.Add(new DeclareStatement(Unused,new ZeroExpression(Type)));
                return new VariableExpression(Unused);
            }
        }
        this.Unsupported(Operation);
        return null;
    }
    private KernelExpression?Member(IOperation Instance,string Name){
        KernelExpression?Target;
        if(IsPlace(Instance)){
            Target=this.Place(Instance);
        }else{
            Target=this.Value(Instance);
        }
        if(Target==null){ return null; }
        if(Target.Type.Find(Name) is { } Member){ return new MemberExpression(Target,Member); }
        // GPU に送れない型の値。効果と出来事では、使わない限り持っていてよい。
        this.Problems.Report(KernelDiagnostics.UnsupportedType,Instance.Syntax.Parent!.GetLocation(),Instance.Type+"."+Name);
        return null;
    }
    private bool IsPlace(IOperation Operation)=>!Operation.ConstantValue.HasValue&&Operation switch{
        ILocalReferenceOperation or IParameterReferenceOperation or IInstanceReferenceOperation=>true,
        IFieldReferenceOperation Field=>Field.Instance!=null&&this.IsPlace(Field.Instance),
        IPropertyReferenceOperation Property=>Property.Instance!=null&&this.IsStored(Property.Property)&&this.IsPlace(Property.Instance),
        _=>false
    };
    /// <summary>道の途中にプロパティがあるか。C# は、プロパティの値を渡すときに写しを作る。</summary>
    private static bool HasProperty(IOperation?Operation)=>Operation switch{
        IPropertyReferenceOperation=>true,
        IFieldReferenceOperation Field=>HasProperty(Field.Instance),
        _=>false
    };
    /// <summary>値をそのまま持つプロパティ（<c>{ get; set; }</c>）。フィールドと同じに扱う。</summary>
    private bool IsStored(IPropertySymbol Property){
        if(Property.IsStatic){ return false; }
        var Resolved=this.Context.ResolveSourceProperty(Property);
        if(!Resolved.ContainingType.GetMembers().Any(Item=>Item is IFieldSymbol Field&&SymbolEqualityComparer.Default.Equals(Field.AssociatedSymbol,Resolved))){ return false; }
        if(Resolved.DeclaringSyntaxReferences.IsEmpty){ return true; }
        return Resolved.DeclaringSyntaxReferences[0].GetSyntax() is Microsoft.CodeAnalysis.CSharp.Syntax.PropertyDeclarationSyntax { AccessorList.Accessors:var Accessors }
            &&Accessors.All(static Accessor=>Accessor.Body==null&&Accessor.ExpressionBody==null);
    }

    /// <summary>メソッドが中身を直接書き換えてよい場所か。違うときの C# は、写しを作って書き換える。</summary>
    private bool IsWritable(IOperation Operation)=>Operation switch{
        ILocalReferenceOperation=>true,
        IParameterReferenceOperation Parameter=>Parameter.Parameter.RefKind is RefKind.None or RefKind.Ref or RefKind.Out,
        IInstanceReferenceOperation=>this.Method.MethodKind==MethodKind.Constructor||!this.IsReadOnly(this.Method),
        IFieldReferenceOperation { Instance:{ } Instance } Field=>(!Field.Field.IsReadOnly||this.Method.MethodKind==MethodKind.Constructor&&Instance is IInstanceReferenceOperation)&&this.IsWritable(Instance),
        _=>false
    };
    private static void MarkAssigned(KernelExpression Place){
        while(Place is MemberExpression Member){ Place=Member.Target; }
        if(Place is VariableExpression Whole){ Whole.Variable.IsAssigned=true; }
    }

    private KernelExpression Conversion(IConversionOperation Conversion){
        if(Conversion.OperatorMethod!=null){ return this.Call(Conversion,Conversion.OperatorMethod,null,[],Conversion.Operand)??this.Broken(Conversion.Type); }
        if(Conversion.IsChecked){ return this.Unsupported(Conversion); }
        var Location=Conversion.Syntax.GetLocation();
        var (From,To)=(this.Context.RequireType(Conversion.Operand.Type,Location),this.Context.RequireType(Conversion.Type,Location));
        if(From==null||To==null){ return this.Broken(Conversion.Type); }
        var Value=this.Value(Conversion.Operand);
        if(From==To){ return Value; }
        if(!IsNumber(From)||!IsNumber(To)){ return this.Unsupported(Conversion); }
        return new ConvertExpression(Value,To);
    }
    private static bool IsNumber(KernelType Type)=>Type.Kind is KernelKind.Int or KernelKind.UInt or KernelKind.Float;

    private KernelExpression Unary(IUnaryOperation Unary){
        if(Unary.OperatorMethod is { } Method&&!IsVector(Method)){ return this.Call(Unary,Method,null,[],Unary.Operand)??this.Broken(Unary.Type); }
        var Location=Unary.Syntax.GetLocation();
        if(this.Context.RequireType(Unary.Operand.Type,Location)==null||this.Context.RequireType(Unary.Type,Location)==null){ return this.Broken(Unary.Type); }
        if(Unary.IsChecked||Unary.OperatorMethod!=null&&Unary.OperatorKind is not(UnaryOperatorKind.Plus or UnaryOperatorKind.Minus)){ return this.Unsupported(Unary); }
        switch(Unary.OperatorKind){
            case UnaryOperatorKind.Plus:return this.Value(Unary.Operand);
            case UnaryOperatorKind.Minus:return new UnaryExpression(KernelOperator.Negate,this.Value(Unary.Operand));
            case UnaryOperatorKind.Not:return new UnaryExpression(KernelOperator.Not,this.Value(Unary.Operand));
            case UnaryOperatorKind.BitwiseNegation:return new UnaryExpression(KernelOperator.Complement,this.Value(Unary.Operand));
            default:return this.Unsupported(Unary);
        }
    }
    private static bool IsVector(IMethodSymbol Operator)=>Operator.ContainingType.ToDisplayString() is "System.Numerics.Vector2" or "System.Numerics.Vector3" or "System.Numerics.Vector4";

    private KernelExpression Binary(IBinaryOperation Binary){
        if(Binary.OperatorMethod is { } Method&&!IsVector(Method)){ return this.Call(Binary,Method,null,[],Binary.LeftOperand,Binary.RightOperand)??this.Broken(Binary.Type); }
        var Location=Binary.Syntax.GetLocation();
        if(this.Context.RequireType(Binary.LeftOperand.Type,Location)==null||this.Context.RequireType(Binary.RightOperand.Type,Location)==null){ return this.Broken(Binary.Type); }
        if(Binary.IsChecked){ return this.Unsupported(Binary); }
        if(Binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr){ return this.ShortCircuit(Binary); }
        var Both=new Operands(this);
        Both.Add(()=>this.Value(Binary.LeftOperand));
        Both.Add(()=>this.Value(Binary.RightOperand));
        return this.Operate(Binary.OperatorKind,Both.Items[0],Both.Items[1])??this.Unsupported(Binary);
    }

    /// <summary>両方の値がそろった後の計算。使えない演算なら null。</summary>
    private KernelExpression?Operate(BinaryOperatorKind Kind,KernelExpression Left,KernelExpression Right){
        KernelExpression Same(KernelOperator Operator)=>new BinaryExpression(Operator,Left,Right,Left.Type);
        KernelExpression Test(KernelOperator Operator)=>new BinaryExpression(Operator,Left,Right,KernelType.Bool);
        KernelExpression Arithmetic(KernelOperator Operator){
            var Type=Left.Type;
            if(Right.Type.Kind==KernelKind.Vector){ Type=Right.Type; }
            return new BinaryExpression(Operator,Left,Right,Type);
        }
        // C# は、ずらす幅の下の 5 ビットだけを使う。
        KernelExpression Width()=>new BinaryExpression(KernelOperator.And,AsUInt(Right),new ConstantExpression(KernelType.UInt,31u),KernelType.UInt);
        static KernelExpression AsUInt(KernelExpression Value){
            if(Value.Type==KernelType.UInt){ return Value; }
            if(Value is ConstantExpression { Value:int Known }){ return new ConstantExpression(KernelType.UInt,unchecked((uint)Known)); }
            return new ConvertExpression(Value,KernelType.UInt);
        }
        KernelExpression Shift(KernelOperator Operator,KernelExpression Value){
            var By=Width();
            if(Right is ConstantExpression){ By=new ConstantExpression(KernelType.UInt,(uint)((ConstantExpression)AsUInt(Right)).Value&31u); }
            return new BinaryExpression(Operator,Value,By,Value.Type);
        }
        var IsBool=Left.Type==KernelType.Bool;
        var IsVector=Left.Type.Kind==KernelKind.Vector||Right.Type.Kind==KernelKind.Vector;
        if(IsVector&&Kind is not(BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals)){ return null; }
        // WGSL は、定数だけの計算を翻訳の時に行い、あふれや 0 で割る所をエラーにする。C# が定数にしなかった計算は、動かす時に行わせる。
        if(Left.IsConstant&&Right.IsConstant){ Right=this.KeepAlways(Right); }
        switch(Kind){
            case BinaryOperatorKind.Add:return Arithmetic(KernelOperator.Add);
            case BinaryOperatorKind.Subtract:return Arithmetic(KernelOperator.Subtract);
            case BinaryOperatorKind.Multiply:return Arithmetic(KernelOperator.Multiply);
            case BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder:
                if(Kind==BinaryOperatorKind.Divide){ return Arithmetic(KernelOperator.Divide); }
                return Same(KernelOperator.Remainder);
            // 値はもう両方とも計算してあるので、bool の & と | は && と || に置き換えてよい。
            case BinaryOperatorKind.And when IsBool:return Same(KernelOperator.LogicalAnd);
            case BinaryOperatorKind.Or when IsBool:return Same(KernelOperator.LogicalOr);
            case BinaryOperatorKind.ExclusiveOr when IsBool:return Same(KernelOperator.NotEqual);
            case BinaryOperatorKind.And:return Same(KernelOperator.And);
            case BinaryOperatorKind.Or:return Same(KernelOperator.Or);
            case BinaryOperatorKind.ExclusiveOr:return Same(KernelOperator.Xor);
            case BinaryOperatorKind.LeftShift:return Shift(KernelOperator.ShiftLeft,Left);
            case BinaryOperatorKind.RightShift:return Shift(KernelOperator.ShiftRight,Left);
            case BinaryOperatorKind.UnsignedRightShift:{
                var Shifted=Shift(KernelOperator.ShiftRight,AsUInt(Left));
                if(Left.Type==KernelType.UInt){ return Shifted; }
                return new ConvertExpression(Shifted,Left.Type);
            }
            case BinaryOperatorKind.Equals:return Test(KernelOperator.Equal);
            case BinaryOperatorKind.NotEquals:return Test(KernelOperator.NotEqual);
            case BinaryOperatorKind.LessThan:return Test(KernelOperator.Less);
            case BinaryOperatorKind.LessThanOrEqual:return Test(KernelOperator.LessEqual);
            case BinaryOperatorKind.GreaterThan:return Test(KernelOperator.Greater);
            case BinaryOperatorKind.GreaterThanOrEqual:return Test(KernelOperator.GreaterEqual);
            default:return null;
        }
    }
    /// <summary>定数でも変数に入れ、翻訳する時の計算を止める。</summary>
    private KernelExpression KeepAlways(KernelExpression Value){
        var Kept=this.NewTemporary(Value.Type);
        this.Output.Add(new DeclareStatement(Kept,Value));
        return new VariableExpression(Kept);
    }

    private KernelExpression ShortCircuit(IBinaryOperation Binary){
        var IsAnd=Binary.OperatorKind==BinaryOperatorKind.ConditionalAnd;
        var Left=this.Value(Binary.LeftOperand);
        KernelExpression Right=Left;
        var Steps=this.Nested(()=>Right=this.Value(Binary.RightOperand));
        if(Steps.Count==0){
            var Operator=KernelOperator.LogicalOr;
            if(IsAnd){ Operator=KernelOperator.LogicalAnd; }
            return new BinaryExpression(Operator,Left,Right,KernelType.Bool);
        }
        // 右が何かを書き換えるなら、必要なときだけ計算する。
        var Result=this.NewTemporary(KernelType.Bool);
        KernelExpression Needed=new VariableExpression(Result);
        this.Output.Add(new DeclareStatement(Result,Left));
        Steps.Add(new AssignStatement(Needed,Right));
        if(!IsAnd){ Needed=new UnaryExpression(KernelOperator.Not,Needed); }
        this.Output.Add(new IfStatement(Needed,Steps,[]));
        return new VariableExpression(Result);
    }

    /// <summary><c>条件?左:右</c>。選ばれた側だけを計算する。</summary>
    private KernelExpression Conditional(IConditionalOperation Conditional){
        var Type=this.Context.RequireType(Conditional.Type,Conditional.Syntax.GetLocation());
        if(Type==null||Conditional.WhenFalse==null){ return this.Broken(Conditional.Type); }
        var Condition=this.Value(Conditional.Condition);
        var Result=this.NewTemporary(Type);
        var Place=new VariableExpression(Result);
        var Then=this.Nested(()=>this.Output.Add(new AssignStatement(Place,this.Value(Conditional.WhenTrue))));
        var Else=this.Nested(()=>this.Output.Add(new AssignStatement(Place,this.Value(Conditional.WhenFalse))));
        this.Output.Add(new DeclareStatement(Result,new ZeroExpression(Type)));
        this.Output.Add(new IfStatement(Condition,Then,Else));
        return Place;
    }

    private KernelExpression Assign(ISimpleAssignmentOperation Assignment){
        if(Assignment.Target is IDiscardOperation){ return this.Value(Assignment.Value); }
        var Place=this.Place(Assignment.Target);
        var Value=this.Value(Assignment.Value);
        return this.Store(Place,Value,Assignment);
    }
    /// <summary>書いた値を返す。</summary>
    private KernelExpression Store(KernelExpression?Place,KernelExpression Value,IOperation Operation){
        if(Place==null){ return this.Broken(Operation.Type); }
        MarkAssigned(Place);
        this.Function.WritesWords|=Place is WordExpression;
        if(Operation.Parent is not IExpressionStatementOperation){ Value=this.Keep(Value); }
        this.Output.Add(new AssignStatement(Place,Value));
        return Value;
    }

    private KernelExpression AssignCompound(ICompoundAssignmentOperation Compound){
        var Place=this.Place(Compound.Target);
        // static でない演算子は、写しを作らずに左の値を書き換える。
        if(Compound.IsChecked||Compound.OperatorMethod is { IsStatic:false }){ return this.Unsupported(Compound); }
        if(Place==null){
            this.Value(Compound.Value);
            return this.Broken(Compound.Type);
        }
        if(Compound.OperatorMethod is { } Method&&!IsVector(Method)){
            var Made=this.Call(Compound,Method,null,[],Compound.Target,Compound.Value);
            if(Made==null){ return this.Broken(Compound.Type); }
            return this.Store(Place,Made,Compound);
        }
        if(Place is WordExpression){ return this.Unsupported(Compound); }
        // x+=F(ref x) の左は、呼び出しが書き換える前の x を使う。
        var Both=new Operands(this);
        Both.Add(()=>Place);
        Both.Add(()=>this.Value(Compound.Value));
        var IsShift=Compound.OperatorKind is BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift or BinaryOperatorKind.UnsignedRightShift;
        var Right=Both.Items[1];
        if(!IsShift&&Right.Type!=Place.Type&&!(Place.Type.Kind==KernelKind.Vector&&Right.Type==KernelType.Float)){ return this.Unsupported(Compound); }
        if(this.Operate(Compound.OperatorKind,Both.Items[0],Right) is not { } Result){ return this.Unsupported(Compound); }
        return this.Store(Place,Result,Compound);
    }

    private KernelExpression ChangeByOne(IIncrementOrDecrementOperation Change,bool IsUsed){
        if(Change.IsChecked||Change.OperatorMethod!=null){ return this.Unsupported(Change); }
        var Place=this.Place(Change.Target);
        if(Place==null){ return this.Broken(Change.Type); }
        object One=Place.Type.Kind switch{ KernelKind.Int=>(object)1,KernelKind.UInt=>1u,_=>1f };
        if(!IsNumber(Place.Type)||Place is WordExpression){ return this.Unsupported(Change); }
        var Operator=KernelOperator.Add;
        if(Change.Kind==OperationKind.Decrement){ Operator=KernelOperator.Subtract; }
        KernelExpression Before=Place;
        if(IsUsed&&Change.IsPostfix){ Before=this.Keep(Place); }
        KernelExpression After=new BinaryExpression(Operator,Before,new ConstantExpression(Place.Type,One),Place.Type);
        if(IsUsed&&!Change.IsPostfix){ After=this.Keep(After); }
        MarkAssigned(Place);
        this.Output.Add(new AssignStatement(Place,After));
        if(Change.IsPostfix){ return Before; }
        return After;
    }
}
