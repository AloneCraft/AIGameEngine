using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace AIGameEngine.CodeAnalysis;

internal static partial class GameSystemParallelAnalyzer {
    private sealed class Walker(Facts Facts,Visit Visit,CancellationToken Cancellation) {
        private readonly List<Visit>Calls=[];
        private readonly List<string>Lookups=[];
        private SerialReason?Reason;
        private bool InThrow;

        internal Result Run(){
            this.CheckMethod(Visit.Method);
            if(this.Reason is not null){ return new(this.Reason,[],[]); }
            return new(null,[..this.Calls],[..this.Lookups]);
        }

        private void Fail(string Why,string Fix)=>this.Reason??=new(Why,Fix);
        private void FailWrite(IOperation Target)=>this.Fail($"it writes to '{Snippet(Target)}', which other rows can reach",WriteFix);
        private void FailUnknown(IOperation Operation)=>this.Fail($"it uses '{Snippet(Operation)}', which the generator cannot check",CallFix);
        private void FailCall(IMethodSymbol Method)=>this.Fail($"it calls '{Method.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)}', which the generator cannot check",CallFix);

        private static string Snippet(IOperation Operation){
            var Text=string.Join(" ",Operation.Syntax.ToString().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
            return Text.Length<=60?Text:Text.Substring(0,57)+"...";
        }

        private void CheckMethod(IMethodSymbol Method){
            Method=Method.PartialImplementationPart??Method;
            if(Method.IsAsync||Method.IsExtern){
                this.FailCall(Method);
                return;
            }
            // 暗黙のメンバーと自動プロパティには本体がない。書くのは this だけである。
            if(Method.MethodKind is MethodKind.PropertyGet or MethodKind.PropertySet&&IsAutoAccessor(Method)){
                if(Method.MethodKind==MethodKind.PropertySet&&!Visit.OwnsThis){ this.Fail($"it writes to '{Method.AssociatedSymbol!.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)}', which other rows can reach",WriteFix); }
                return;
            }
            if(Method.IsImplicitlyDeclared&&Method.MethodKind!=MethodKind.Constructor){
                if(!IsPlainValue(Method.ContainingType)){ this.FailCall(Method); }
                return;
            }
            if(Method.MethodKind==MethodKind.Constructor){
                this.CheckInitializers(Method.ContainingType);
                if(Method.IsImplicitlyDeclared||Method.DeclaringSyntaxReferences.Any(static Reference=>Reference.GetSyntax() is TypeDeclarationSyntax)){ return; }
            }
            var Body=Method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(Cancellation);
            var Operation=Body is null?null:Facts.Model(Body.SyntaxTree).GetOperation(Body,Cancellation);
            if(Operation is null){
                this.FailCall(Method);
                return;
            }
            this.Check(Operation);
        }

        private void CheckInitializers(INamedTypeSymbol Type){
            foreach(var Member in Type.GetMembers()){
                if(Member.IsStatic||Member is not (IFieldSymbol or IPropertySymbol)){ continue; }
                foreach(var Reference in Member.DeclaringSyntaxReferences){
                    var Initializer=Reference.GetSyntax(Cancellation) switch{
                        VariableDeclaratorSyntax Field=>Field.Initializer,
                        PropertyDeclarationSyntax Property=>Property.Initializer,
                        _=>null,
                    };
                    if(Initializer is not null){ this.Check(Facts.Model(Initializer.SyntaxTree).GetOperation(Initializer,Cancellation)); }
                }
            }
        }

        private void CheckAll(IOperation Operation){
            foreach(var Child in Operation.ChildOperations){ this.Check(Child); }
        }

        /// <summary>読み取りとして調べる。書き込む場所は <see cref="CheckTarget"/> で調べる。</summary>
        private void Check(IOperation?Operation){
            if(Operation is null||this.Reason is not null){ return; }
            Cancellation.ThrowIfCancellationRequested();
            if(ReachesWorld(Operation.Type)){
                this.Fail($"it uses '{Snippet(Operation)}', which reaches the whole World",WorldFix);
                return;
            }
            if(Operation.Type is IPointerTypeSymbol or IFunctionPointerTypeSymbol or IDynamicTypeSymbol){
                this.FailUnknown(Operation);
                return;
            }
            switch(Operation){
                case IInvocationOperation { Instance:{ }World }Call when IsEntitiesType(World.Type,"World"):
                    this.CheckWorldCall(Call,World);
                    break;
                case IInvocationOperation Call:
                    this.CheckCall(Call.TargetMethod,Call.Instance,Call);
                    this.CheckReceiver(Call.Instance);
                    this.CheckArguments(Call.Arguments);
                    break;
                // State と Entity の値を取り出すだけなら、どの行からも同じ値が見える。
                case IPropertyReferenceOperation { Instance:{ }Source } when IsEntitiesType(Source.Type,"State")||IsEntitiesType(Source.Type,"Entity"):
                    this.CheckReader(Source);
                    break;
                case IPropertyReferenceOperation Property:
                    if(Property.Property.GetMethod is { }Getter){ this.CheckCall(Getter,Property.Instance,Property); }
                    else{ this.FailUnknown(Property); }
                    this.CheckReceiver(Property.Instance);
                    this.CheckArguments(Property.Arguments);
                    break;
                case IObjectCreationOperation Creation:
                    if(!this.InThrow){ this.CheckCreation(Creation); }
                    this.CheckArguments(Creation.Arguments);
                    this.Check(Creation.Initializer);
                    break;
                case ISimpleAssignmentOperation Assignment:
                    if(Assignment.IsRef){
                        if(!this.Owns(Assignment.Value)){ this.FailWrite(Assignment.Value); }
                        this.CheckAll(Assignment);
                        break;
                    }
                    this.CheckTarget(Assignment.Target,Reads:false);
                    this.Check(Assignment.Value);
                    break;
                case ICompoundAssignmentOperation Assignment:
                    this.CheckOperator(Assignment.OperatorMethod,Assignment);
                    this.CheckOperator(Assignment.InConversion.MethodSymbol,Assignment);
                    this.CheckOperator(Assignment.OutConversion.MethodSymbol,Assignment);
                    this.CheckText(Assignment);
                    this.CheckTarget(Assignment.Target,Reads:true);
                    this.Check(Assignment.Value);
                    break;
                case ICoalesceAssignmentOperation Assignment:
                    this.CheckTarget(Assignment.Target,Reads:true);
                    this.Check(Assignment.Value);
                    break;
                case IIncrementOrDecrementOperation Increment:
                    this.CheckOperator(Increment.OperatorMethod,Increment);
                    this.CheckTarget(Increment.Target,Reads:true);
                    break;
                case IDeconstructionAssignmentOperation Deconstruction:
                    // 組以外の分解は、見えない Deconstruct を呼ぶ。
                    if(Deconstruction.Value.Type is not INamedTypeSymbol { IsTupleType:true }&&Unwrap(Deconstruction.Value) is not ITupleOperation){ this.FailUnknown(Deconstruction); }
                    this.CheckTarget(Deconstruction.Target,Reads:false);
                    this.Check(Deconstruction.Value);
                    break;
                case IVariableDeclaratorOperation Declarator:
                    if(Declarator.Symbol.RefKind==RefKind.Ref){
                        var Source=Declarator.Initializer?.Value??(Declarator.Parent as IVariableDeclarationOperation)?.Initializer?.Value;
                        if(Source is null||!this.Owns(Source)){ this.FailWrite(Source??Declarator); }
                    }
                    this.CheckAll(Declarator);
                    break;
                case IForEachLoopOperation Loop:
                    if(!IsPlainCollection(Unwrap(Loop.Collection).Type)||Loop.Locals.Any(static Local=>Local.RefKind==RefKind.Ref)||this.HidesCalls(Loop)){ this.FailUnknown(Loop.Collection); }
                    this.Check(Loop.Collection);
                    this.Check(Loop.LoopControlVariable);
                    this.Check(Loop.Body);
                    break;
                case IFieldReferenceOperation Field:
                    if(Field.Field.IsStatic&&Field.Field.GetAttributes().Any(static Attribute=>Attribute.AttributeClass?.ToDisplayString()=="System.ThreadStaticAttribute")){ this.FailUnknown(Field); }
                    this.CheckReceiver(Field.Instance);
                    break;
                case IBinaryOperation Binary:
                    this.CheckOperator(Binary.OperatorMethod,Binary);
                    this.CheckText(Binary);
                    this.CheckAll(Binary);
                    break;
                case IUnaryOperation Unary:
                    this.CheckOperator(Unary.OperatorMethod,Unary);
                    this.CheckAll(Unary);
                    break;
                case IConversionOperation Conversion:
                    this.CheckOperator(Conversion.OperatorMethod,Conversion);
                    this.CheckAll(Conversion);
                    break;
                case ITupleBinaryOperation Tuple:
                    if(!IsPlainValue(Tuple.LeftOperand.Type)||!IsPlainValue(Tuple.RightOperand.Type)){ this.FailUnknown(Tuple); }
                    this.CheckAll(Tuple);
                    break;
                case IWithOperation With:
                    if(With.Type?.IsValueType!=true){ this.FailUnknown(With); }
                    this.CheckAll(With);
                    break;
                case IRecursivePatternOperation Pattern:
                    if(Pattern.DeconstructSymbol is IMethodSymbol){ this.FailUnknown(Pattern); }
                    this.CheckAll(Pattern);
                    break;
                case IThrowOperation Throw:
                    // 失敗したティックは続けないので、例外の文章の作り方は結果に影響しない。
                    var Outer=this.InThrow;
                    this.InThrow=true;
                    this.CheckAll(Throw);
                    this.InThrow=Outer;
                    break;
                case IInterpolatedStringOperation or IInterpolatedStringTextOperation or IInterpolationOperation or IInterpolatedStringHandlerCreationOperation:
                    if(!this.InThrow){ this.Fail($"it formats text in '{Snippet(Operation)}', which depends on the thread's culture","Format text in a separate system"); }
                    this.CheckAll(Operation);
                    break;
                case IReturnOperation Return:
                    if(Return.Kind is OperationKind.YieldReturn or OperationKind.YieldBreak){ this.FailUnknown(Return); }
                    this.CheckAll(Return);
                    break;
                case IArgumentOperation Argument:
                    this.CheckArgument(Argument);
                    break;
                case IMethodBodyOperation or IConstructorBodyOperation or IBlockOperation or IExpressionStatementOperation or IEmptyOperation or ILabeledOperation or IBranchOperation
                    or IVariableDeclarationGroupOperation or IVariableDeclarationOperation or IVariableInitializerOperation or IFieldInitializerOperation or IPropertyInitializerOperation or IParameterInitializerOperation
                    or IForLoopOperation or IWhileLoopOperation or ISwitchOperation or ISwitchCaseOperation or ICaseClauseOperation or ISwitchExpressionOperation or ISwitchExpressionArmOperation
                    or IConditionalOperation or IConditionalAccessOperation or IConditionalAccessInstanceOperation or ICoalesceOperation or IParenthesizedOperation
                    or IIsPatternOperation or IConstantPatternOperation or IDeclarationPatternOperation or IDiscardPatternOperation or IRelationalPatternOperation or INegatedPatternOperation
                    or IBinaryPatternOperation or ITypePatternOperation or IPropertySubpatternOperation or IIsTypeOperation
                    or ILiteralOperation or IDefaultValueOperation or ILocalReferenceOperation or IParameterReferenceOperation or IInstanceReferenceOperation or ITypeOfOperation or ISizeOfOperation or INameOfOperation
                    or ITupleOperation or IDeclarationExpressionOperation or IDiscardOperation or IArrayElementReferenceOperation or IArrayCreationOperation or IArrayInitializerOperation or IInlineArrayAccessOperation
                    or IObjectOrCollectionInitializerOperation or IMemberInitializerOperation or ILocalFunctionOperation or ITryOperation or ICatchClauseOperation:
                    this.CheckAll(Operation);
                    break;
                default:
                    this.FailUnknown(Operation);
                    break;
            }
        }

        /// <summary>World のメソッドは、読むだけと分かっているものだけを許す。構成と行の並びは、フェーズの境目まで変わらない。</summary>
        private void CheckWorldCall(IInvocationOperation Call,IOperation World){
            this.CheckReader(World);
            switch(Call.TargetMethod.Name){
                case "IsAlive":
                    break;
                case "TryGetComponent" when Call.TargetMethod.Parameters.Length==2&&Call.TargetMethod.Parameters[1].Type is INamedTypeSymbol { TypeKind:TypeKind.Struct }Component:
                    this.Lookups.Add(Component.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                    break;
                default:
                    this.Fail($"it uses '{Snippet(Call)}', which reaches the whole World",WorldFix);
                    return;
            }
            this.CheckArguments(Call.Arguments);
        }

        /// <summary>読むだけの約束で受け取った State か World。変数などへ置いたものは、たどれないので許さない。</summary>
        private void CheckReader(IOperation Operation){
            Operation=Unwrap(Operation);
            switch(Operation){
                case IParameterReferenceOperation { Parameter.RefKind:RefKind.None or RefKind.In }Parameter when !this.IsCaptured(Parameter.Parameter):
                    return;
                case IPropertyReferenceOperation { Property.Name:"World",Instance:{ }Source } when IsEntitiesType(Source.Type,"State")||IsEntitiesType(Source.Type,"Entity"):
                    this.CheckReader(Source);
                    return;
                default:
                    this.Fail($"it uses '{Snippet(Operation)}', which reaches the whole World",WorldFix);
                    return;
            }
        }

        /// <summary>要素の変換や分解で、木に現れない利用者のメソッドを呼ぶか。</summary>
        private bool HidesCalls(IForEachLoopOperation Loop)=>
            Loop.Syntax is not ForEachStatementSyntax Statement||Facts.Model(Statement.SyntaxTree).GetForEachStatementInfo(Statement).ElementConversion.IsUserDefined;

        /// <summary>呼び出しの相手。書き換えられるかは <see cref="CheckCall"/> で調べるので、ここでは値の出どころだけを見る。</summary>
        private void CheckReceiver(IOperation?Instance)=>this.Check(Instance);

        private void CheckArguments(ImmutableArray<IArgumentOperation>Arguments){
            foreach(var Argument in Arguments){ this.CheckArgument(Argument); }
        }

        private void CheckArgument(IArgumentOperation Argument){
            if(Argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out){
                this.CheckTarget(Argument.Value,Reads:Argument.Parameter.RefKind==RefKind.Ref);
                return;
            }
            if(Argument.Parameter?.RefKind is RefKind.None or RefKind.In
                &&(IsEntitiesType(Argument.Parameter.Type,"State")||IsEntitiesType(Argument.Parameter.Type,"World"))){
                this.CheckReader(Argument.Value);
                return;
            }
            // 引数で受け取った口だけを渡してよい。ほかの場所に置いた口は、送る順番を保てない。
            if(IsEventWriter(Argument.Value.Type)&&Unwrap(Argument.Value) is not IParameterReferenceOperation){
                this.FailUnknown(Argument.Value);
                return;
            }
            this.Check(Argument.Value);
        }

        /// <summary>書き込む場所として調べる。</summary>
        private void CheckTarget(IOperation Target,bool Reads){
            if(this.Reason is not null){ return; }
            Target=Unwrap(Target);
            switch(Target){
                case IPropertyReferenceOperation Property when Property.Property.RefKind==RefKind.None:
                    if(Property.Property.SetMethod is { }Setter){ this.CheckCall(Setter,Property.Instance,Property); }
                    // 取得だけの自動プロパティへ書けるのはコンストラクターだけで、書く先は this である。
                    else if(!Visit.OwnsThis){ this.FailWrite(Property); }
                    if(Reads&&Property.Property.GetMethod is { }Getter){ this.CheckCall(Getter,Property.Instance,Property); }
                    this.CheckReceiver(Property.Instance);
                    this.CheckArguments(Property.Arguments);
                    return;
                case ITupleOperation Tuple:
                    foreach(var Element in Tuple.Elements){ this.CheckTarget(Element,Reads); }
                    return;
                case IDeclarationExpressionOperation Declaration:
                    this.CheckTarget(Declaration.Expression,Reads);
                    return;
                case IDiscardOperation:
                    return;
            }
            if(!this.Owns(Target)){
                this.FailWrite(Target);
                return;
            }
            this.Check(Target);
        }

        /// <summary>書いてよい場所か。ローカル変数、<c>ref</c> の引数、書いてよい <c>this</c> から、値型のフィールドだけをたどった先。</summary>
        private bool Owns(IOperation Operation){
            Operation=Unwrap(Operation);
            switch(Operation){
                case ILocalReferenceOperation Local:
                    return !Local.Local.IsStatic&&Local.Local.RefKind is RefKind.None or RefKind.Ref;
                case IParameterReferenceOperation Parameter:
                    // 主コンストラクターの引数を本体から使うと、フィールドと同じになる。
                    if(IsCaptured(Parameter.Parameter)){ return Visit.OwnsThis; }
                    return Parameter.Parameter.RefKind is RefKind.None or RefKind.Ref or RefKind.Out;
                case IInstanceReferenceOperation Instance:
                    return Instance.Type?.IsValueType==true&&(Instance.ReferenceKind==InstanceReferenceKind.ImplicitReceiver||Visit.OwnsThis);
                case IFieldReferenceOperation Field:
                    return !Field.Field.IsStatic&&Field.Field.RefKind==RefKind.None&&Field.Instance is { Type.IsValueType:true }&&this.Owns(Field.Instance);
                case IInlineArrayAccessOperation Element:
                    return this.Owns(Element.Instance);
                case IConditionalOperation { IsRef:true,WhenFalse:{ }Otherwise }Conditional:
                    return this.Owns(Conditional.WhenTrue)&&this.Owns(Otherwise);
                case IDeclarationExpressionOperation Declaration:
                    return this.Owns(Declaration.Expression);
                default:
                    return false;
            }
        }

        private bool IsCaptured(IParameterSymbol Parameter)=>
            Parameter.ContainingSymbol is IMethodSymbol { MethodKind:MethodKind.Constructor }Owner&&!SymbolEqualityComparer.Default.Equals(Owner,Visit.Method)
            &&Visit.Method.MethodKind!=MethodKind.Constructor;

        /// <summary>呼び出しの前に写しが作られる値か。写しなら、呼び出し先が this に書いても、ほかへは届かない。</summary>
        private static bool IsCopy(IOperation Operation){
            Operation=Unwrap(Operation);
            return Operation switch{
                IParameterReferenceOperation Parameter=>Parameter.Parameter.RefKind is RefKind.In or RefKind.RefReadOnlyParameter,
                ILocalReferenceOperation Local=>Local.Local.RefKind==RefKind.RefReadOnly,
                IFieldReferenceOperation Field=>Field.Field.IsReadOnly||Field.Instance is { Type.IsValueType:true }&&IsCopy(Field.Instance),
                IInvocationOperation Call=>Call.TargetMethod.RefKind==RefKind.None,
                IPropertyReferenceOperation Property=>Property.Property.RefKind==RefKind.None,
                IConditionalOperation Conditional=>!Conditional.IsRef,
                IObjectCreationOperation or IDefaultValueOperation or ILiteralOperation or IBinaryOperation or IUnaryOperation or IConversionOperation or IWithOperation
                    or ICoalesceOperation or ISwitchExpressionOperation or ITupleOperation or IConditionalAccessInstanceOperation=>true,
                _=>false,
            };
        }

        private void CheckOperator(IMethodSymbol?Method,IOperation Operation){
            if(Method is not null){ this.CheckCall(Method,null,Operation); }
        }

        /// <summary>文字列へのつなぎ込みは、数値などを今の言語設定で文字にする。</summary>
        private void CheckText(IOperation Operation){
            if(this.InThrow||Operation.Type?.SpecialType!=SpecialType.System_String){ return; }
            foreach(var Operand in Operation.ChildOperations){
                if(Unwrap(Operand).Type?.SpecialType is not (SpecialType.System_String or SpecialType.System_Char)&&!Operand.ConstantValue.HasValue){
                    this.Fail($"it formats text in '{Snippet(Operation)}', which depends on the thread's culture","Format text in a separate system");
                    return;
                }
            }
        }

        private void CheckCreation(IObjectCreationOperation Creation){
            if(Creation.Type is not { }Type||Creation.Constructor is not { }Constructor){
                this.FailUnknown(Creation);
                return;
            }
            // 引数のない値型の作成は、すべてを 0 にするだけである。
            if(Type.IsValueType&&Constructor.IsImplicitlyDeclared&&Constructor.Parameters.Length==0&&Constructor.DeclaringSyntaxReferences.Length==0){ return; }
            if(Type.IsValueType&&!IsEventWriter(Type)&&(IsPure(Constructor)||IsSource(Constructor))){
                if(!IsPure(Constructor)){ this.Calls.Add(new(Constructor.OriginalDefinition,OwnsThis:true)); }
                return;
            }
            this.FailUnknown(Creation);
        }

        private void CheckCall(IMethodSymbol Method,IOperation?Instance,IOperation Operation){
            if(this.Reason is not null){ return; }
            Method=Method.ReducedFrom??Method;
            var Type=Method.ContainingType;
            // 本体は、宣言した場所を通るときに一緒に調べる。
            if(Method.MethodKind==MethodKind.LocalFunction){ return; }
            if(IsEventWriter(Type)){
                // 生成されたループが渡した口だけは、行の順に並べ直せる。
                if(Method.Name!="Send"||Instance is null||Unwrap(Instance) is not IParameterReferenceOperation){ this.FailUnknown(Operation); }
                return;
            }
            if(IsPure(Method)||IsExceptionHelper(Method)){ return; }
            // Next は自分の State を書き換える。ローカル変数か自分の行の値、または呼び出しの前に作る写しだけを許す。
            if(Method.Name=="Next"&&IsEngineRandom(Type)){
                if(!this.Owns(Instance!)&&!IsCopy(Instance!)){ this.FailWrite(Instance!); }
                return;
            }
            if(Type.TypeKind is TypeKind.Interface or TypeKind.Delegate or TypeKind.TypeParameter
                ||!Type.IsValueType&&(Method.IsAbstract||Method.IsVirtual||Method.IsOverride)&&!Type.IsSealed&&!Method.IsSealed
                ||Instance?.Type?.TypeKind==TypeKind.TypeParameter){
                this.FailCall(Method);
                return;
            }
            if(!IsSource(Method)){
                this.FailCall(Method);
                return;
            }
            var OwnsThis=!Method.IsStatic&&Type.IsValueType&&Instance is not null&&(this.Owns(Instance)||IsCopy(Instance));
            this.Calls.Add(new(Method.OriginalDefinition,OwnsThis));
        }

        private static IOperation Unwrap(IOperation Operation){
            while(true){
                switch(Operation){
                    case IParenthesizedOperation Parenthesized:Operation=Parenthesized.Operand;break;
                    case IConversionOperation { OperatorMethod:null,Conversion.IsIdentity:true }Conversion:Operation=Conversion.Operand;break;
                    default:return Operation;
                }
            }
        }

        private static bool IsAutoAccessor(IMethodSymbol Method){
            if(Method.DeclaringSyntaxReferences.Length==0){ return true; }
            return Method.DeclaringSyntaxReferences[0].GetSyntax() is AccessorDeclarationSyntax { Body:null,ExpressionBody:null };
        }
    }
}
