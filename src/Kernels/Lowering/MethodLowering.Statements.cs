using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CSharpGameEngine.Kernels;

internal sealed partial class MethodLowering {
    /// <summary>くり返し 1 つの回数の上限。GPU は長く止まった計算を打ち切り、画面ごと失うことがある。</summary>
    private const long MostIterations=65536;
    /// <summary>外側のくり返しで数えている変数の範囲。</summary>
    private readonly Dictionary<ISymbol,LoopRange>Counters=new(SymbolEqualityComparer.Default);

    private void Statement(IOperation?Operation){
        this.Context.Token.ThrowIfCancellationRequested();
        switch(Operation){
            case null or IEmptyOperation:
                break;
            case IBlockOperation Block:
                // 名前は全部違うので、囲みを外しても混ざらない。
                foreach(var Item in Block.Operations){ this.Statement(Item); }
                break;
            case IVariableDeclarationGroupOperation Group:
                foreach(var Declarator in Group.Declarations.SelectMany(static Item=>Item.Declarators)){ this.Declare(Declarator); }
                break;
            case IExpressionStatementOperation Expression:
                this.Discard(Expression.Operation);
                break;
            case IReturnOperation { Kind:OperationKind.Return } Return:
                this.Return(Return);
                break;
            case IConditionalOperation If:
                var Condition=this.Value(If.Condition);
                this.Output.Add(new IfStatement(Condition,this.Nested(()=>this.Statement(If.WhenTrue)),this.Nested(()=>this.Statement(If.WhenFalse))));
                break;
            case IForLoopOperation For:
                this.Loop(For);
                break;
            case IBranchOperation { BranchKind:BranchKind.Break }:
                this.Output.Add(new BreakStatement());
                break;
            case IBranchOperation { BranchKind:BranchKind.Continue }:
                this.Output.Add(new ContinueStatement());
                break;
            default:
                this.Problems.Report(KernelDiagnostics.UnsupportedCode,Operation.Syntax);
                break;
        }
    }

    private List<KernelStatement>Nested(Action Body){
        var Outer=this.Output;
        this.Output=[];
        Body();
        var Inner=this.Output;
        this.Output=Outer;
        return Inner;
    }

    private void Declare(IVariableDeclaratorOperation Declarator){
        var Symbol=Declarator.Symbol;
        this.Variables[Symbol]=null;
        if(Symbol.RefKind!=RefKind.None){
            this.Problems.Report(KernelDiagnostics.UnsupportedCode,Declarator.Syntax);
            return;
        }
        var Type=this.Context.RequireType(Symbol.Type,Declarator.Syntax.GetLocation());
        if(Type==null){ return; }
        KernelExpression Value=new ZeroExpression(Type);
        if(Declarator.GetVariableInitializer() is { } Initializer){ Value=this.Value(Initializer.Value); }
        this.Output.Add(new DeclareStatement(this.AddLocal(Symbol,Type),Value));
    }
    private KernelVariable AddLocal(ILocalSymbol Symbol,KernelType Type){
        var Variable=new KernelVariable(this.Context.NameOf(Symbol.Name),Type);
        this.Variables[Symbol]=Variable;
        return Variable;
    }

    private void Return(IReturnOperation Return){
        if(this.Method.MethodKind==MethodKind.Constructor){
            this.Output.Add(new ReturnStatement(new VariableExpression(this.Self!)));
        }else if(Return.ReturnedValue==null){
            this.Output.Add(new ReturnStatement(null));
        }else{
            this.Output.Add(new ReturnStatement(this.Value(Return.ReturnedValue)));
        }
    }

    /// <summary>
    /// <c>for(var I=始め;I&lt;終わり;I+=定数)</c> の形だけを受け取る。始めと終わりは、範囲が分かる式なら定数でなくてもよい。
    /// </summary>
    private void Loop(IForLoopOperation For){
        // エラーは for の行に出す。
        var Location=For.Syntax.GetFirstToken().GetLocation();
        void Fail(string Reason)=>this.Problems.Report(KernelDiagnostics.UnboundedLoop,Location,Reason);
        if(CounterOf(For.Before) is not { } Declarator||Declarator.GetVariableInitializer() is not { } Start||Declarator.Symbol.Type.SpecialType is not(SpecialType.System_Int32 or SpecialType.System_UInt32)){
            Fail("declare one int or uint counter, as in for(var i=0;i<8;i++)");
            foreach(var Item in For.Before){ this.Statement(Item); }
            this.Nested(()=>this.Statement(For.Body));
            return;
        }
        var Symbol=Declarator.Symbol;
        var Type=this.Context.TypeOf(Symbol.Type)!;
        var StartValue=this.Value(Start.Value);
        var Counter=this.AddLocal(Symbol,Type);
        var Step=StepOf(For.AtLoopBottom,Symbol);
        if(Step==null){ Fail("change the counter by a constant, as in i++ or i-=2"); }
        if(IsChanged(For.Body,Symbol)){ Fail($"'{Symbol.Name}' must not change inside the loop"); }
        KernelExpression Condition=new ConstantExpression(KernelType.Bool,false);
        if(For.Condition is IBinaryOperation { OperatorMethod:null } Test&&IsLocal(Test.LeftOperand,Symbol)){
            if(Step!=null&&this.RangeOf(Symbol,Start.Value,Test,Step.Value,Fail) is { } Range){ this.Counters[Symbol]=Range; }
            if(this.Nested(()=>Condition=this.Value(Test)).Count>0){ Fail("the limit must not change any value"); }
        }else{
            Fail("compare the counter with a limit, as in i<8");
        }
        var Body=this.Nested(()=>this.Statement(For.Body));
        this.Counters.Remove(Symbol);
        var (Operator,Size)=(KernelOperator.Add,Step??1);
        if(Size<0){ (Operator,Size)=(KernelOperator.Subtract,-Size); }
        object Amount=(int)Size;
        if(Type.Kind==KernelKind.UInt){ Amount=(uint)Size; }
        this.Output.Add(new ForStatement(Counter,StartValue,Condition,new BinaryExpression(Operator,new VariableExpression(Counter),new ConstantExpression(Type,Amount),Type),Body));
    }

    /// <summary>数える変数が中で取る範囲。回数に上限がなければ、理由を報告して null を返す。</summary>
    private LoopRange?RangeOf(ISymbol Counter,IOperation Start,IBinaryOperation Test,long Step,Action<string>Fail){
        var (First,Limit,Whole)=(LoopRange.Of(Start,this.Counters),LoopRange.Of(Test.RightOperand,this.Counters),LoopRange.All(Start.Type));
        long Low,High,Exit;
        switch(Test.OperatorKind){
            case BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual when Step>0:
                (Low,High)=(First.Low,Limit.High);
                if(Test.OperatorKind==BinaryOperatorKind.LessThan){ High--; }
                Exit=ExitOf(First,High,Step);
                break;
            case BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual when Step<0:
                (Low,High)=(Limit.Low,First.High);
                if(Test.OperatorKind==BinaryOperatorKind.GreaterThan){ Low++; }
                Exit=ExitOf(First,Low,Step);
                break;
            default:
                Fail($"'{Test.Syntax}' does not end a loop that changes '{Counter.Name}' by {Step}");
                return null;
        }
        if(High>=Low&&(High-Low)/Math.Abs(Step)>=MostIterations){
            Fail($"it can repeat more than {MostIterations} times; limit both ends with constants, Math.Min or Math.Clamp");
            return null;
        }
        if(Exit<Whole.Low||Exit>Whole.High){
            Fail($"'{Counter.Name}' wraps around before the loop ends");
            return null;
        }
        return new(Low,High);
    }

    /// <summary>くり返しが終わる時の、数える変数の値。始めが定数なら正確に分かる。</summary>
    private static long ExitOf(LoopRange First,long Last,long Step){
        if(First.Low!=First.High){ return Last+Step; }
        // 1 回も回らなければ、始めの値のまま終わる。
        if((Last-First.Low)*Math.Sign(Step)<0){ return First.Low; }
        return First.Low+((Last-First.Low)/Step+1)*Step;
    }

    private static IVariableDeclaratorOperation?CounterOf(IReadOnlyList<IOperation>Before){
        var Found=Before.SelectMany(static Item=>Item.DescendantsAndSelf()).OfType<IVariableDeclaratorOperation>().ToArray();
        if(Before.Count!=1||Found.Length!=1||Before[0] is not IVariableDeclarationGroupOperation){ return null; }
        return Found[0];
    }
    private static long?StepOf(IReadOnlyList<IOperation>AtBottom,ISymbol Counter){
        if(AtBottom.Count!=1){ return null; }
        switch((AtBottom[0] as IExpressionStatementOperation)?.Operation){
            case IIncrementOrDecrementOperation Single when IsLocal(Single.Target,Counter)&&!Single.IsChecked:
                if(Single.Kind==OperationKind.Decrement){ return -1; }
                return 1;
            case ICompoundAssignmentOperation { IsChecked:false,Value.ConstantValue:{ HasValue:true,Value:int or uint } Constant } Compound when IsLocal(Compound.Target,Counter):{
                var Size=Convert.ToInt64(Constant.Value);
                if(Size==0){ return null; }
                return Compound.OperatorKind switch{ BinaryOperatorKind.Add=>Size,BinaryOperatorKind.Subtract=>-Size,_=>null };
            }
        }
        return null;
    }
    private static bool IsLocal(IOperation Operation,ISymbol Symbol)=>Operation is ILocalReferenceOperation Local&&SymbolEqualityComparer.Default.Equals(Local.Local,Symbol);
    private static bool IsChanged(IOperation Body,ISymbol Symbol)=>Body.DescendantsAndSelf().Any(Item=>Item switch{
        IAssignmentOperation Assignment=>IsLocal(Assignment.Target,Symbol),
        IIncrementOrDecrementOperation Change=>IsLocal(Change.Target,Symbol),
        IArgumentOperation { Parameter.RefKind:RefKind.Ref or RefKind.Out } Argument=>IsLocal(Argument.Value,Symbol),
        IDeconstructionAssignmentOperation or IVariableDeclaratorOperation { Symbol.RefKind:not RefKind.None }=>true,
        _=>false
    });
}
