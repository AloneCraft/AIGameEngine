using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace AIGameEngine.SceneModel;
/// <summary>
/// Scene DSLで許可される値式の<b>唯一の実装</b>。判定は<b>whitelist(default-deny)</b>であり、
/// <see cref="Read"/>が認識する形以外はすべてSCENE110/111/112になる(ADR-0040)。
///
/// <para>
/// 禁止構文(<c>if</c>/<c>for</c>/LINQ/lambda/<c>await</c>/reflection/…)を列挙して弾く方式は採らない。
/// C#の構文は増え続けるため、列挙方式では<c>with</c>式・パターン・非定数の補間文字列といった
/// 「後から増えた合法な構文」が素通りしてしまう。許可する形だけを数え上げれば、未知の構文は自動的に落ちる。
/// </para>
///
/// <para>
/// <b>不完全な構文で例外を投げてはならない</b>(VSIXがユーザーの入力途中にこれを呼ぶため)。
/// 型が未解決の場合は診断を出さずに<see cref="SceneValueKind.Unsupported"/>を返す —
/// 別のコンパイルエラーが既に出ているので、その上に赤線を重ねない。
/// </para>
/// </summary>
internal sealed class SceneValueReader(
    SemanticModel SemanticModel,
    ImmutableArray<Diagnostic>.Builder Diagnostics,
    CancellationToken CancellationToken){
    private readonly SemanticModel SemanticModel=SemanticModel;
    private readonly ImmutableArray<Diagnostic>.Builder Diagnostics=Diagnostics;
    private readonly CancellationToken CancellationToken=CancellationToken;
    internal SceneValue Read(ExpressionSyntax Expression,int Depth){
        this.CancellationToken.ThrowIfCancellationRequested();
        if(Depth>SceneDslWellKnownNames.MaxRecursionDepth){
            this.ReportUnsupported(Expression,"nesting depth limit");
            return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
        }
        // 1) 入力途中。診断は出さない(R2)。
        if(Expression.IsMissing){
            return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
        }
        var Info=this.SemanticModel.GetTypeInfo(Expression,this.CancellationToken);
        var ResolvedType=Info.Type??Info.ConvertedType;
        switch(Expression){
            // 2) default / default(T) による既定値
            case LiteralExpressionSyntax DefaultLiteral when DefaultLiteral.IsKind(SyntaxKind.DefaultLiteralExpression):
                return this.Create(SceneValueKind.Default,Expression,ResolvedType,ConstantValue:null,ReferencedSymbol:null,"default");
            case DefaultExpressionSyntax:
                return this.Create(SceneValueKind.Default,Expression,ResolvedType,ConstantValue:null,ReferencedSymbol:null,"default");
            // 3) リテラル。トークンテキストをそのまま出して接尾辞(1.5f)・基数(0x1F)・区切り(1_000)を保存する。
            //    参照型への null は null! で出す。生成ファイルは #nullable enable なので、null 許容でない参照型への null は
            //    CS8625 の警告になる(警告をエラーにするプロジェクトではビルドが止まる)。この式は null 許容の文脈の外で
            //    読まれ、宣言の注釈が見えないので、参照型には常に付ける(string? にも無害)。値は同じ null。
            case LiteralExpressionSyntax Literal:
                object?前の値=this.SemanticModel.GetConstantValue(Expression,this.CancellationToken).Value;
                ISymbol?前の値2=null;
                string 選んだ値;
                if(Literal.IsKind(SyntaxKind.NullLiteralExpression)&&ResolvedType is{IsReferenceType:true}){
                    選んだ値="null!";
                }else{
                    選んだ値=Literal.Token.Text;
                }
                return this.Create(
                    SceneValueKind.Literal,
                    Expression,
                    ResolvedType,
                    前の値,
                    ReferencedSymbol:前の値2,
                    選んだ値);
            // 3b) null!。シーン JSON は参照型の null をこう書く(上と同じ理由)。null のリテラルとして読み、Inspector に出す
            //     元の式は null にする(定数式として読むと、null の文字列メンバーが読み取り専用になる)。
            case PostfixUnaryExpressionSyntax{Operand:LiteralExpressionSyntax NullLiteral}Suppressed
                when Suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression)&&NullLiteral.IsKind(SyntaxKind.NullLiteralExpression):
                return new SceneValue(
                    SceneValueKind.Literal,
                    ResolvedType,
                    ConstantValue:null,
                    ReferencedSymbol:null,
                    ImmutableArray<SceneComponentMember>.Empty,
                    ImmutableArray<SceneValue>.Empty,
                    ImmutableArray<SceneValue>.Empty,
                    "null!",
                    NullLiteral.Token.Text,
                    SceneSourceLocation.FromNode(Expression));
            // 4) 符号付きリテラル(-1.5f)。GetConstantValueでも取れるが、接尾辞を保存するためこちらで扱う。
            case PrefixUnaryExpressionSyntax{Operand:LiteralExpressionSyntax SignedLiteral}Prefix
                when Prefix.IsKind(SyntaxKind.UnaryMinusExpression)||Prefix.IsKind(SyntaxKind.UnaryPlusExpression):
                return this.Create(
                    SceneValueKind.Literal,
                    Expression,
                    ResolvedType,
                    this.SemanticModel.GetConstantValue(Expression,this.CancellationToken).Value,
                    ReferencedSymbol:null,
                    Prefix.OperatorToken.Text+SignedLiteral.Token.Text);
            // 4b) 整数のリテラルを整数型へキャストしたもの((byte)(200)、(long)(-5))。シーン JSON は int 以外の整数を
            //     この形で書く(型が決まらない文脈で別のオーバーロードを選ばないため)。リテラルと同じく編集でき、
            //     書き出す式はキャストのまま、Inspector に出す元の式はリテラルの部分にする。
            case CastExpressionSyntax Cast when IntegerCastLiteral(Cast)is{}LiteralText:
                return new SceneValue(
                    SceneValueKind.Literal,
                    ResolvedType,
                    this.SemanticModel.GetConstantValue(Expression,this.CancellationToken).Value,
                    ReferencedSymbol:null,
                    ImmutableArray<SceneComponentMember>.Empty,
                    ImmutableArray<SceneValue>.Empty,
                    ImmutableArray<SceneValue>.Empty,
                    Cast.ToString(),
                    LiteralText,
                    SceneSourceLocation.FromNode(Expression));
            case ObjectCreationExpressionSyntax:
            case ImplicitObjectCreationExpressionSyntax:
                return this.ReadObjectCreation(Expression,ResolvedType,Depth);
            case CollectionExpressionSyntax:
            case ArrayCreationExpressionSyntax:
            case ImplicitArrayCreationExpressionSyntax:
                return this.ReadCollection(Expression,ResolvedType,Depth);
            case InvocationExpressionSyntax Invocation:
                return this.ReadInvocation(Invocation,ResolvedType,Depth);
            case MemberAccessExpressionSyntax:
            case IdentifierNameSyntax:
                return this.ReadMemberReference(Expression,ResolvedType,Depth);
        }
        // 5) 上記の形に当てはまらないが、コンパイル時定数として畳み込める式
        //    (12f*MathF.PI/180f、$"{Const} - Stage"、nameof(X)、const参照)。
        var Constant=this.SemanticModel.GetConstantValue(Expression,this.CancellationToken);
        if(Constant.HasValue){
            return this.Create(
                SceneValueKind.ConstantExpression,
                Expression,
                ResolvedType,
                Constant.Value,
                ReferencedSymbol:null,
                SceneEmitExpressionWriter.WriteConstant(Constant.Value));
        }
        // 6) whitelist外。型が未解決なら入力途中なので黙る(R2)。
        if(SceneTypePredicates.IsUnresolved(ResolvedType)){
            return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
        }
        this.ReportUnsupported(Expression,Expression.Kind().ToString());
        return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
    }
    /// <summary>
    /// <c>new Vector3(0, 0, 0)</c> / <c>new Transform { Position = … }</c> / <c>new(…)</c>。
    /// 値型に限定する — 参照型の生成を許すとVSIXが値を静的に評価できず、Componentから参照型を排除する
    /// 方針とも衝突するため。参照型が必要な場合は<c>[SceneFactory]</c>で明示的にオプトインする。
    /// </summary>
    private SceneValue ReadObjectCreation(ExpressionSyntax Expression,ITypeSymbol?ResolvedType,int Depth){
        if(SceneTypePredicates.IsUnresolved(ResolvedType)){
            return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
        }
        if(ResolvedType!.TypeKind!=TypeKind.Struct&&ResolvedType.TypeKind!=TypeKind.Enum){
            this.ReportUnsupported(Expression,"reference type construction");
            return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
        }
        var Creation=(BaseObjectCreationExpressionSyntax)Expression;
        (var Arguments,var ArgumentTexts)=this.ReadArguments(Creation.ArgumentList,Depth);
        (var Members,var MemberTexts)=this.ReadInitializer(Creation.Initializer,Depth);
        var TypeText=SceneEmitExpressionWriter.WriteTypeReference(ResolvedType);
        var EmitText=SceneEmitExpressionWriter.WriteObjectCreation(TypeText,ArgumentTexts,MemberTexts);
        return new SceneValue(
            SceneValueKind.ObjectCreation,
            ResolvedType,
            ConstantValue:null,
            ReferencedSymbol:this.SemanticModel.GetSymbolInfo(Expression,this.CancellationToken).Symbol,
            Members,
            Arguments,
            ImmutableArray<SceneValue>.Empty,
            EmitText,
            Expression.ToString(),
            SceneSourceLocation.FromNode(Expression));
    }
    private SceneValue ReadCollection(ExpressionSyntax Expression,ITypeSymbol?ResolvedType,int Depth){
        // `new bool[3]` のような「サイズ指定だけで初期化子が無い配列生成」は要素を静的に確定できない。
        // 黙って空配列として扱うと、書いた内容と生成される内容が食い違うため明示的に弾く。
        if(Expression is ArrayCreationExpressionSyntax{Initializer:null}){
            this.ReportUnsupported(Expression,"array creation without an initializer");
            return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
        }
        // コレクション式 [ … ] はターゲット型付けなので Type が null になる。ConvertedType が唯一の手がかり。
        if(ResolvedType is not IArrayTypeSymbol){
            if(SceneTypePredicates.IsUnresolved(ResolvedType)){
                return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
            }
            // ADR-0070：Scene JSON の配列は、スキーマと JSON アナライザーが許可する List<T> などの IEnumerable<T> 型の
            // コレクションメンバーに、配列要素と同様に読み取るコレクション式で値を設定する。コレクション
            // 初期化子や実行時に構築されるコレクションは、依然としてコンパイル時には決定できない。
            if(Expression is not CollectionExpressionSyntax||ResolvedType is not INamedTypeSymbol){
                this.ReportUnsupported(Expression,"non-array collection");
                return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
            }
        }
        var Elements=ImmutableArray.CreateBuilder<SceneValue>();
        List<string>ElementTexts=[];
        foreach(var Element in EnumerateCollectionElements(Expression)){
            var Value=this.Read(Element,Depth+1);
            Elements.Add(Value);
            ElementTexts.Add(Value.EmitExpressionText);
        }
        string EmitText;
        if(ResolvedType is IArrayTypeSymbol ArrayType){
            EmitText=SceneEmitExpressionWriter.WriteArrayCreation(SceneEmitExpressionWriter.WriteTypeReference(ArrayType.ElementType),ElementTexts);
        }else{
            EmitText="["+string.Join(", ",ElementTexts)+"]";
        }
        return new SceneValue(
            SceneValueKind.Collection,
            ResolvedType,
            ConstantValue:null,
            ReferencedSymbol:null,
            ImmutableArray<SceneComponentMember>.Empty,
            ImmutableArray<SceneValue>.Empty,
            Elements.ToImmutable(),
            EmitText,
            Expression.ToString(),
            SceneSourceLocation.FromNode(Expression));
    }
    /// <summary><c>[SceneFactory]</c>を付けた静的メソッドの呼び出しだけを許可する。</summary>
    private SceneValue ReadInvocation(InvocationExpressionSyntax Invocation,ITypeSymbol?ResolvedType,int Depth){
        // 呼び出しの形をしていてもコンパイル時定数になるもの(nameof(...)、const引数の畳み込み)が先。
        var Constant=this.SemanticModel.GetConstantValue(Invocation,this.CancellationToken);
        if(Constant.HasValue){
            return this.Create(
                SceneValueKind.ConstantExpression,
                Invocation,
                ResolvedType,
                Constant.Value,
                ReferencedSymbol:null,
                SceneEmitExpressionWriter.WriteConstant(Constant.Value));
        }
        var Symbol=this.SemanticModel.GetSymbolInfo(Invocation,this.CancellationToken).Symbol;
        if(Symbol is IMethodSymbol{IsStatic:true,Name:"ParseInvariant",Parameters.Length:1}Numeric
            &&SceneTypePredicates.ToFullyQualifiedName(Numeric.ContainingType)=="global::AIGameEngine.Numerics.LogicalScalar"
            &&SymbolEqualityComparer.Default.Equals(Numeric.ReturnType,Numeric.ContainingType)
            &&Numeric.Parameters[0].Type.SpecialType==SpecialType.System_String&&Invocation.ArgumentList.Arguments.Count==1
            &&this.SemanticModel.GetConstantValue(Invocation.ArgumentList.Arguments[0].Expression,this.CancellationToken).Value is string Text
            &&Json.SceneJsonFixedValue.TryExpression(Numeric.ContainingType,Text,out var NumericExpression,out _,out var Normalized)){
            return this.Create(SceneValueKind.Literal,Invocation,ResolvedType,Normalized,Numeric,NumericExpression);
        }
        if(Symbol is not IMethodSymbol Method
            ||!SceneTypePredicates.HasAttribute(Method,SceneDslWellKnownNames.SceneFactoryAttributeMetadataName)){
            if(SceneTypePredicates.IsUnresolved(ResolvedType)){
                return SceneValue.Unsupported(Invocation.ToString(),SceneSourceLocation.FromNode(Invocation));
            }
            this.Report(SceneDslDiagnostics.MethodInvocationRequiresSceneFactory,Invocation,Invocation.ToString());
            return SceneValue.Unsupported(Invocation.ToString(),SceneSourceLocation.FromNode(Invocation));
        }
        if(!Method.IsStatic){
            this.Report(SceneDslDiagnostics.InvalidSceneFactoryTarget,Invocation,Method.Name);
            return SceneValue.Unsupported(Invocation.ToString(),SceneSourceLocation.FromNode(Invocation));
        }
        (var Arguments,var ArgumentTexts)=this.ReadArguments(Invocation.ArgumentList,Depth);
        var EmitText=SceneEmitExpressionWriter.WriteInvocation(SceneEmitExpressionWriter.WriteSymbolReference(Method),ArgumentTexts);
        return new SceneValue(
            SceneValueKind.FactoryCall,
            ResolvedType,
            ConstantValue:null,
            ReferencedSymbol:Method,
            ImmutableArray<SceneComponentMember>.Empty,
            Arguments,
            ImmutableArray<SceneValue>.Empty,
            EmitText,
            Invocation.ToString(),
            SceneSourceLocation.FromNode(Invocation));
    }
    /// <summary>
    /// enumメンバー参照(<c>PrimitiveType.Cube</c>)と、<c>[SceneAssets]</c>クラスの静的メンバー参照
    /// (<c>Assets.Floor</c>)だけを許可する。
    ///
    /// <para>
    /// enumとAsset参照は<b>定数畳み込みより先に</b>判定する。<c>PrimitiveType.Cube</c>は
    /// <c>GetConstantValue</c>で<c>1</c>になってしまい、生成コードの可読性とAssetの参照関係が失われるため。
    /// </para>
    /// </summary>
    private SceneValue ReadMemberReference(ExpressionSyntax Expression,ITypeSymbol?ResolvedType,int Depth){
        var Symbol=this.SemanticModel.GetSymbolInfo(Expression,this.CancellationToken);
        if(Symbol.Symbol is IFieldSymbol{IsConst:true}EnumField
            &&EnumField.ContainingType is{TypeKind:TypeKind.Enum}){
            return this.Create(
                SceneValueKind.EnumMember,
                Expression,
                ResolvedType,
                EnumField.ConstantValue,
                EnumField,
                SceneEmitExpressionWriter.WriteSymbolReference(EnumField));
        }
        if(Symbol.Symbol is{IsStatic:true}StaticMember
            &&StaticMember.ContainingType is{}Container
            &&SceneTypePredicates.HasAttribute(Container,SceneDslWellKnownNames.SceneAssetsAttributeMetadataName)
            &&IsReadOnlyMember(StaticMember)){
            // [SceneAssets] の const string は、Source Generator ではシンボル参照のまま
            // 出力しつつ、VSIX では実ファイルを解決する必要がある。参照種別を失わずに
            // ConstantValue も保持し、両者が同じ SceneModel を共有できるようにする。
            var StaticMemberConstant=this.SemanticModel.GetConstantValue(Expression,this.CancellationToken);
            object?選んだ値;
            if(StaticMemberConstant.HasValue){
                選んだ値=StaticMemberConstant.Value;
            }else{
                選んだ値=null;
            }
            return this.Create(
                SceneValueKind.StaticMemberRef,
                Expression,
                ResolvedType,
                選んだ値,
                StaticMember,
                SceneEmitExpressionWriter.WriteSymbolReference(StaticMember));
        }
        // const参照や static readonly の定数畳み込みはここで拾う。
        var Constant=this.SemanticModel.GetConstantValue(Expression,this.CancellationToken);
        if(Constant.HasValue){
            return this.Create(
                SceneValueKind.ConstantExpression,
                Expression,
                ResolvedType,
                Constant.Value,
                ReferencedSymbol:null,
                SceneEmitExpressionWriter.WriteConstant(Constant.Value));
        }
        if(SceneTypePredicates.IsUnresolved(ResolvedType)||Symbol.Symbol is null){
            return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
        }
        this.Report(SceneDslDiagnostics.MemberAccessRequiresSceneAssets,Expression,Expression.ToString());
        return SceneValue.Unsupported(Expression.ToString(),SceneSourceLocation.FromNode(Expression));
    }
    private(ImmutableArray<SceneValue>Values,List<string>Texts)ReadArguments(ArgumentListSyntax?ArgumentList,int Depth){
        var Values=ImmutableArray.CreateBuilder<SceneValue>();
        List<string>Texts=[];
        if(ArgumentList is null){
            return(Values.ToImmutable(),Texts);
        }
        foreach(var Argument in ArgumentList.Arguments){
            var Value=this.Read(Argument.Expression,Depth+1);
            Values.Add(Value);
            Texts.Add(SceneEmitExpressionWriter.WriteArgument(Argument.NameColon?.Name.Identifier.Text,Value.EmitExpressionText));
        }
        return(Values.ToImmutable(),Texts);
    }
    /// <summary>オブジェクト初期化子の<c>Member = value</c>だけを受理する。コレクション初期化子はSCENE110。</summary>
    private(ImmutableArray<SceneComponentMember>Members,List<string>Texts)ReadInitializer(InitializerExpressionSyntax?Initializer,int Depth){
        var Members=ImmutableArray.CreateBuilder<SceneComponentMember>();
        List<string>Texts=[];
        if(Initializer is null){
            return(Members.ToImmutable(),Texts);
        }
        foreach(var Element in Initializer.Expressions){
            if(Element is not AssignmentExpressionSyntax{Left:IdentifierNameSyntax MemberName}Assignment){
                this.ReportUnsupported(Element,Element.Kind().ToString());
                continue;
            }
            var Value=this.Read(Assignment.Right,Depth+1);
            Members.Add(new SceneComponentMember(
                MemberName.Identifier.Text,
                this.SemanticModel.GetSymbolInfo(MemberName,this.CancellationToken).Symbol,
                Value,
                SceneSourceLocation.FromNode(Assignment)));
            Texts.Add(SceneEmitExpressionWriter.WriteMemberAssignment(MemberName.Identifier.Text,Value.EmitExpressionText));
        }
        return(Members.ToImmutable(),Texts);
    }
    /// <summary><c>[ … ]</c> / <c>new[] { … }</c> / <c>new T[] { … }</c>の3形から要素式を取り出す。</summary>
    internal static IEnumerable<ExpressionSyntax>EnumerateCollectionElements(ExpressionSyntax Expression){
        switch(Expression){
            case CollectionExpressionSyntax Collection:
                foreach(var Element in Collection.Elements){
                    // スプレッド要素(..source)は静的に確定できないため、式として渡してSCENE110に落とす。
                    if(Element is ExpressionElementSyntax ExpressionElement){
                        yield return ExpressionElement.Expression;
                    }else if(Element is SpreadElementSyntax Spread){
                        yield return Spread.Expression;
                    }
                }
                break;
            case ArrayCreationExpressionSyntax{Initializer:{}ArrayInitializer}:
                foreach(var Element in ArrayInitializer.Expressions){
                    yield return Element;
                }
                break;
            case ImplicitArrayCreationExpressionSyntax ImplicitArray:
                foreach(var Element in ImplicitArray.Initializer.Expressions){
                    yield return Element;
                }
                break;
        }
    }
    /// <summary>
    /// <c>(byte)(200)</c> や <c>(long)-5</c> のように整数型へキャストした(符号付き)整数リテラルなら、そのリテラルの
    /// テキスト。それ以外は null。
    /// </summary>
    private static string?IntegerCastLiteral(CastExpressionSyntax Cast){
        if(Cast.Type is not PredefinedTypeSyntax Predefined||!Predefined.Keyword.IsKind(SyntaxKind.SByteKeyword)
            &&!Predefined.Keyword.IsKind(SyntaxKind.ByteKeyword)&&!Predefined.Keyword.IsKind(SyntaxKind.ShortKeyword)
            &&!Predefined.Keyword.IsKind(SyntaxKind.UShortKeyword)&&!Predefined.Keyword.IsKind(SyntaxKind.IntKeyword)
            &&!Predefined.Keyword.IsKind(SyntaxKind.UIntKeyword)&&!Predefined.Keyword.IsKind(SyntaxKind.LongKeyword)
            &&!Predefined.Keyword.IsKind(SyntaxKind.ULongKeyword)){
            return null;
        }
        var Inner=Cast.Expression;
        while(Inner is ParenthesizedExpressionSyntax Parenthesized){Inner=Parenthesized.Expression;}
        return Inner switch{
            LiteralExpressionSyntax Literal when Literal.IsKind(SyntaxKind.NumericLiteralExpression)=>Literal.Token.Text,
            PrefixUnaryExpressionSyntax{Operand:LiteralExpressionSyntax Literal}Prefix
                when Literal.IsKind(SyntaxKind.NumericLiteralExpression)
                    &&(Prefix.IsKind(SyntaxKind.UnaryMinusExpression)||Prefix.IsKind(SyntaxKind.UnaryPlusExpression))
                =>Prefix.OperatorToken.Text+Literal.Token.Text,
            _=>null,
        };
    }
    /// <summary>この式が<see cref="EnumerateCollectionElements"/>で要素を取り出せる形かどうか。</summary>
    internal static bool IsCollectionLike(ExpressionSyntax Expression){
        return Expression is CollectionExpressionSyntax
            or ArrayCreationExpressionSyntax
            or ImplicitArrayCreationExpressionSyntax;
    }
    private static bool IsReadOnlyMember(ISymbol Symbol){
        return Symbol switch{
            IFieldSymbol Field=>Field.IsReadOnly||Field.IsConst,
            IPropertySymbol Property=>Property.SetMethod is null&&Property.GetMethod is not null,
            _=>false,
        };
    }
    private SceneValue Create(
        SceneValueKind Kind,
        ExpressionSyntax Expression,
        ITypeSymbol?Type,
        object?ConstantValue,
        ISymbol?ReferencedSymbol,
        string EmitExpressionText){
        return new SceneValue(
            Kind,
            Type,
            ConstantValue,
            ReferencedSymbol,
            ImmutableArray<SceneComponentMember>.Empty,
            ImmutableArray<SceneValue>.Empty,
            ImmutableArray<SceneValue>.Empty,
            EmitExpressionText,
            Expression.ToString(),
            SceneSourceLocation.FromNode(Expression));
    }
    private void ReportUnsupported(SyntaxNode Node,string KindDescription){
        this.Report(SceneDslDiagnostics.UnsupportedExpression,Node,Node.ToString(),KindDescription);
    }
    private void Report(DiagnosticDescriptor Descriptor,SyntaxNode Node,params object?[]Arguments){
        this.Diagnostics.Add(Diagnostic.Create(Descriptor,Node.GetLocation(),Arguments));
    }
}
