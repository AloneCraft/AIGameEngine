using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>式が使えない時に、場所と理由を持って抜ける。</summary>
internal sealed class BehaviorExpressionException(SyntaxNode Syntax,string Reason,bool IsAccess=false):Exception(Reason) {
    internal readonly SyntaxNode Syntax=Syntax;
    /// <summary>書き方は正しいが、呼び出した側のグラフからは見えない。</summary>
    internal readonly bool IsAccess=IsAccess;
}

/// <summary>
/// グラフの中の式を、毎ティック動くコードに書き直す。名前は全部ここで部品のフィールドや定数に決まり、実行時には探さない。
/// 知っている書き方だけを通す。読むだけで何も変えず、メモリも確保しない式にするため。
/// </summary>
/// <param name="Model">式があるファイルの意味。</param>
/// <param name="Graph">式を書いたグラフ。部品の宣言を持つ。</param>
/// <param name="Host">コードを置くグラフ。ほかのグラフを呼ぶ時は <paramref name="Graph"/> と違う。</param>
/// <param name="Parts">部品を受け取る場所。</param>
internal sealed class BehaviorExpressionWriter(SemanticModel Model,BehaviorGraphDeclaration Graph,INamedTypeSymbol Host,BehaviorPartTable Parts) {
    private const string NumericsNamespace="CSharpGameEngine.Numerics";

    internal string Write(ExpressionSyntax Expression){
        switch(Expression){
            case ParenthesizedExpressionSyntax Inner:
                return "("+this.Write(Inner.Expression)+")";
            case LiteralExpressionSyntax Literal:
                return Literal.IsKind(SyntaxKind.DefaultLiteralExpression)?"default("+this.TypeOf(Literal)+")":Literal.Token.Text;
            case DefaultExpressionSyntax Default:
                return "default("+this.TypeOf(Default)+")";
            case PrefixUnaryExpressionSyntax Prefix when Prefix.IsKind(SyntaxKind.UnaryMinusExpression)||Prefix.IsKind(SyntaxKind.UnaryPlusExpression)
                ||Prefix.IsKind(SyntaxKind.LogicalNotExpression)||Prefix.IsKind(SyntaxKind.BitwiseNotExpression):
                // -(-x) が --x にならないように空ける。
                return Prefix.OperatorToken.Text+" "+this.Write(Prefix.Operand);
            case BinaryExpressionSyntax Binary when IsPlainOperator(Binary.Kind()):
                if(Model.GetTypeInfo(Binary).Type?.SpecialType==SpecialType.System_String){ throw new BehaviorExpressionException(Binary,"joining text makes a new string every time"); }
                return this.Write(Binary.Left)+" "+Binary.OperatorToken.Text+" "+this.Write(Binary.Right);
            case ConditionalExpressionSyntax Choice:
                return this.Write(Choice.Condition)+" ? "+this.Write(Choice.WhenTrue)+" : "+this.Write(Choice.WhenFalse);
            case CastExpressionSyntax Cast:
                var Value=this.Write(Cast.Expression);
                return "("+this.TypeOf(Cast)+")"+Value;
            case IdentifierNameSyntax Name:
                return this.WriteName(Name,Name,null);
            case MemberAccessExpressionSyntax Access when Access.IsKind(SyntaxKind.SimpleMemberAccessExpression):
                return this.WriteName(Access,Access.Name,Access.Expression);
            case InvocationExpressionSyntax Call:
                return this.WriteCall(Call);
            case BaseObjectCreationExpressionSyntax Creation:
                return this.WriteCreation(Creation);
            case ElementAccessExpressionSyntax Element:
                this.Write(Element.Expression);
                throw new BehaviorExpressionException(Element,"it looks inside a collection");
            case AnonymousFunctionExpressionSyntax:
                throw new BehaviorExpressionException(Expression,"it is a function");
            default:
                throw new BehaviorExpressionException(Expression,"a graph cannot read this form of expression");
        }
    }

    /// <summary><c>Set</c> の書き先。<c>Write</c> の部品のフィールドだけ。</summary>
    internal string WriteTarget(ExpressionSyntax Expression){
        var Target=Expression is RefExpressionSyntax Reference?Reference.Expression:Expression;
        var Root=Target;
        while(Root is MemberAccessExpressionSyntax Access){
            if(Model.GetSymbolInfo(Root).Symbol is { }Found&&Graph.Parts.ContainsKey(Found)){ break; }
            Root=Access.Expression;
        }
        if(Model.GetSymbolInfo(Root).Symbol is not { }Symbol||!Graph.Parts.TryGetValue(Symbol,out var Part)||!Part.Writes){
            throw new BehaviorExpressionException(Target,"Set writes only fields of a component from Write");
        }
        return this.Write(Target);
    }

    private static bool IsPlainOperator(SyntaxKind Kind)=>Kind is SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or SyntaxKind.MultiplyExpression or SyntaxKind.DivideExpression or SyntaxKind.ModuloExpression
        or SyntaxKind.LeftShiftExpression or SyntaxKind.RightShiftExpression or SyntaxKind.UnsignedRightShiftExpression
        or SyntaxKind.BitwiseAndExpression or SyntaxKind.BitwiseOrExpression or SyntaxKind.ExclusiveOrExpression
        or SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression
        or SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression
        or SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression or SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression;

    private string TypeOf(ExpressionSyntax Expression){
        var Info=Model.GetTypeInfo(Expression);
        var Type=Expression is LiteralExpressionSyntax?Info.ConvertedType:Info.Type;
        if(Type is null or IErrorTypeSymbol){ throw new BehaviorExpressionException(Expression,"its type is not known"); }
        this.RequireAccess(Expression,Type);
        return BehaviorGraphSymbols.Name(Type);
    }

    private void RequireAccess(SyntaxNode Syntax,ISymbol Symbol){
        if(!Model.Compilation.IsSymbolAccessibleWithin(Symbol,Host)){ throw new BehaviorExpressionException(Syntax,$"'{Symbol.Name}' is not visible from '{Host.Name}'",IsAccess:true); }
    }

    private string WriteName(ExpressionSyntax Whole,SimpleNameSyntax Name,ExpressionSyntax?Receiver){
        var Symbol=Model.GetSymbolInfo(Whole).Symbol??throw new BehaviorExpressionException(Whole,"its name is not known");
        if(Graph.Parts.TryGetValue(Symbol,out var Part)){ return Parts.Take(Part.Type,Part.Writes); }
        if(Symbol is IFieldSymbol { IsConst:true }Constant){
            // 見えない定数は、値をそのまま書く。
            return Model.Compilation.IsSymbolAccessibleWithin(Constant,Host)
                ?BehaviorGraphSymbols.Name(Constant.ContainingType)+"."+BehaviorGraphSymbols.Identifier(Constant.Name)
                :ConstantText(Constant)??throw new BehaviorExpressionException(Whole,$"'{Constant.Name}' is not visible from '{Host.Name}'",IsAccess:true);
        }
        if(Symbol.IsStatic){
            var Fixed=Symbol is IFieldSymbol { IsReadOnly:true }Field&&IsPlainValue(Field.Type)||Symbol is IPropertySymbol Shared&&IsNumerics(Shared.ContainingType);
            if(!Fixed){ throw new BehaviorExpressionException(Whole,Symbol is IFieldSymbol?"it is shared data that can change outside the components":"it is computed outside the components"); }
            this.RequireAccess(Whole,Symbol);
            return BehaviorGraphSymbols.Name(Symbol.ContainingType)+"."+BehaviorGraphSymbols.Identifier(Symbol.Name);
        }
        if(Receiver is null||Symbol is not (IFieldSymbol or IPropertySymbol)){ throw new BehaviorExpressionException(Whole,"it is not a field of a component"); }
        var From=this.Write(Receiver);
        var Type=Symbol is IFieldSymbol Member?Member.Type:((IPropertySymbol)Symbol).Type;
        if(Symbol is IPropertySymbol Property&&!IsNumerics(Property.ContainingType)&&!IsStored(Property)){ throw new BehaviorExpressionException(Whole,"it is computed each time. Only stored fields and properties can be read"); }
        if(!IsPlainValue(Type)){ throw new BehaviorExpressionException(Whole,$"it is a '{Type.Name}', which holds data outside the component"); }
        this.RequireAccess(Whole,Symbol);
        return From+"."+BehaviorGraphSymbols.Identifier(Name.Identifier.ValueText);
    }

    private string WriteCall(InvocationExpressionSyntax Call){
        if(Model.GetSymbolInfo(Call).Symbol is not IMethodSymbol Method){ throw new BehaviorExpressionException(Call,"its function is not known"); }
        if(Method.Name=="Exists"&&BehaviorGraphSymbols.IsWord(Method)){ return "this.State.World.IsAlive("+this.Write(Call.ArgumentList.Arguments[0].Expression)+")"; }
        // 呼ぶ相手の中に使えない式があれば、そちらを先に知らせる。
        if(Method.MethodKind==MethodKind.DelegateInvoke){ this.Write(Call.Expression); }
        if(!IsNumerics(Method.ContainingType)||Method.ReturnsVoid||Method.IsGenericMethod||Method.Parameters.Any(static Parameter=>Parameter.RefKind is RefKind.Ref or RefKind.Out)){
            throw new BehaviorExpressionException(Call,"it runs a function");
        }
        var Receiver=Method.IsStatic?BehaviorGraphSymbols.Name(Method.ContainingType):Call.Expression is MemberAccessExpressionSyntax Access?this.Write(Access.Expression):throw new BehaviorExpressionException(Call,"it runs a function");
        return Receiver+"."+BehaviorGraphSymbols.Identifier(Method.Name)+this.WriteArguments(Call.ArgumentList);
    }

    private string WriteCreation(BaseObjectCreationExpressionSyntax Creation){
        var Type=this.TypeOf(Creation);
        if(Model.GetSymbolInfo(Creation).Symbol is not IMethodSymbol Constructor){ throw new BehaviorExpressionException(Creation,"its constructor is not known"); }
        // 値を並べるだけの作り方は通す。中身を書いたコンストラクターは、何をするか分からない。
        var Plain=Constructor.IsImplicitlyDeclared||IsNumerics(Constructor.ContainingType)
            ||Constructor.DeclaringSyntaxReferences.Length>0&&Constructor.DeclaringSyntaxReferences[0].GetSyntax() is TypeDeclarationSyntax;
        if(!Constructor.ContainingType.IsValueType||!Plain){ throw new BehaviorExpressionException(Creation,Constructor.ContainingType.IsValueType?"its constructor runs code":"it makes a new object every time"); }
        this.RequireAccess(Creation,Constructor);
        var Text="new "+Type+(Creation.ArgumentList is { }Arguments?this.WriteArguments(Arguments):"()");
        if(Creation.Initializer is not { }Initializer){ return Text; }
        List<string>Members=[];
        foreach(var Item in Initializer.Expressions){
            if(Item is not AssignmentExpressionSyntax { Left:IdentifierNameSyntax Left,Right:not InitializerExpressionSyntax }Assignment){ throw new BehaviorExpressionException(Item,"write each field as 'Name=value'"); }
            var Member=Model.GetSymbolInfo(Left).Symbol??throw new BehaviorExpressionException(Left,"its name is not known");
            this.RequireAccess(Left,Member);
            Members.Add(BehaviorGraphSymbols.Identifier(Member.Name)+" = "+this.Write(Assignment.Right));
        }
        return Text+" { "+string.Join(", ",Members)+" }";
    }

    private string WriteArguments(ArgumentListSyntax Arguments)=>"("+string.Join(", ",Arguments.Arguments.Select(Argument=>{
        if(!Argument.RefKindKeyword.IsKind(SyntaxKind.None)&&!Argument.RefKindKeyword.IsKind(SyntaxKind.InKeyword)){ throw new BehaviorExpressionException(Argument.Expression,"it can be changed by the function"); }
        var Name=Argument.NameColon is { }Colon?BehaviorGraphSymbols.Identifier(Colon.Name.Identifier.ValueText)+": ":string.Empty;
        return Name+this.Write(Argument.Expression);
    }))+")";

    private static string?ConstantText(IFieldSymbol Constant){
        if(Constant.ConstantValue is not { }Value){ return null; }
        var Text=SymbolDisplay.FormatPrimitive(Value,quoteStrings:true,useHexadecimalNumbers:false);
        var Suffix=Value switch{ float=>"f",double=>"d",decimal=>"m",long=>"L",ulong=>"UL",_=>string.Empty };
        // 無限大や非数は、文字にすると別の名前になる。
        if(Value is float Single&&(float.IsNaN(Single)||float.IsInfinity(Single))||Value is double Double&&(double.IsNaN(Double)||double.IsInfinity(Double))){ return null; }
        return Value is string or bool?Text:"(("+BehaviorGraphSymbols.Name(Constant.Type)+")("+Text+Suffix+"))";
    }

    /// <summary>中身が値だけの型か。文字は書き換わらないので、読むだけなら値と同じ。</summary>
    private static bool IsPlainValue(ITypeSymbol Type)=>Type.IsValueType||Type.SpecialType==SpecialType.System_String;
    /// <summary>エンジンの数値の型か。計算するだけで、何も書き換えない。<c>Logical.Vector3</c> は、精度ごとに別の名前空間にある。</summary>
    private static bool IsNumerics(INamedTypeSymbol?Type)=>Type?.ContainingNamespace?.ToDisplayString() is NumericsNamespace or "Logical64" or "Logical128" or "Logical192" or "LogicalFloat" or "LogicalDouble";

    /// <summary><c>{get;set;}</c> のように、値を置いておくだけのプロパティか。</summary>
    private static bool IsStored(IPropertySymbol Property){
        if(Property.DeclaringSyntaxReferences.Length==0){ return Property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(Field=>SymbolEqualityComparer.Default.Equals(Field.AssociatedSymbol,Property)); }
        return Property.DeclaringSyntaxReferences[0].GetSyntax() switch{
            PropertyDeclarationSyntax Declared=>Declared.ExpressionBody is null&&Declared.AccessorList is { }Accessors&&Accessors.Accessors.All(static Accessor=>Accessor.Body is null&&Accessor.ExpressionBody is null),
            ParameterSyntax=>true,
            _=>false,
        };
    }
}
