using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Emit;

namespace AIGameEngine.Compiler;

/// <summary>
/// 2 つの版の違いが、メソッドの中身だけで表せるかを調べる。型、メソッド、値の置き場の数と並びが 1 つでも変わったら、全体を作り直す。
/// 変わっていない所の意味や、実行中に調べた型の一覧も変わりうるためである。
/// </summary>
internal sealed class MethodEdits {
    private readonly CSharpCompilation Old,New;
    private readonly Func<SyntaxTree,bool> Written;
    private readonly CancellationToken Token;
    private readonly List<SemanticEdit> Edits=[];
    private readonly HashSet<ISymbol> Updated=new(SymbolEqualityComparer.Default);
    /// <summary>行がずれた初期値を持つ型。初期値のコードはコンストラクターに入るので、それを作り直す。</summary>
    private readonly HashSet<(INamedTypeSymbol Was,INamedTypeSymbol Now,bool Static)> Initialized=[];

    private MethodEdits(CSharpCompilation Old,CSharpCompilation New,Func<SyntaxTree,bool> Written,CancellationToken Token)=>(this.Old,this.New,this.Written,this.Token)=(Old,New,Written,Token);

    /// <param name="Written">人が書いたファイルか。生成したコードは行番号を見せないので、行がずれただけなら作り直さない。</param>
    /// <returns>中身だけの違い。全体を作り直すなら null。</returns>
    internal static List<SemanticEdit>? Find(CSharpCompilation Old,CSharpCompilation New,Func<SyntaxTree,bool> Written,CancellationToken Token){
        var (Before,After)=(Old.SyntaxTrees,New.SyntaxTrees);
        if(Before.Length!=After.Length){return null;}
        var Made=new MethodEdits(Old,New,Written,Token);
        for(var Index=0;Index<Before.Length;Index++){
            Token.ThrowIfCancellationRequested();
            if(Before[Index]==After[Index]){continue;}
            if(Before[Index].FilePath!=After[Index].FilePath){return null;}
            if(!Before[Index].GetText(Token).ContentEquals(After[Index].GetText(Token))&&!Made.Tree(Before[Index],After[Index])){return null;}
        }
        return Made.Initialized.All(Made.Constructors)?Made.Edits:null;
    }

    private bool Tree(SyntaxTree Before,SyntaxTree After){
        var (OldRoot,NewRoot)=(Before.GetCompilationUnitRoot(this.Token),After.GetCompilationUnitRoot(this.Token));
        // #if などで読まれない所の変更は、読まれる所に出ない。
        return Directives(OldRoot).SequenceEqual(Directives(NewRoot))&&!this.LineInAttributes(After,NewRoot)
            &&SyntaxFactory.AreEquivalent(OldRoot.WithMembers(default),NewRoot.WithMembers(default))&&this.Members(OldRoot.Members,NewRoot.Members);
    }
    /// <summary>書いてある所から離れた所の意味を変える指示。#define は、[Conditional] の付いた処理を呼ぶかどうかを変える。</summary>
    private static IEnumerable<string> Directives(CompilationUnitSyntax Root){
        static bool Counts(DirectiveTriviaSyntax Item)=>Item.IsActive&&Item is not (ConditionalDirectiveTriviaSyntax or ElseDirectiveTriviaSyntax or EndIfDirectiveTriviaSyntax or RegionDirectiveTriviaSyntax or EndRegionDirectiveTriviaSyntax);
        for(var Item=Root.GetFirstDirective(Counts);Item!=null;Item=Item.GetNextDirective(Counts)){yield return Item.ToString();}
    }
    /// <summary>属性が、書いてある行を値として受け取るか。属性は、メソッドを作り直しても替わらない。</summary>
    private bool LineInAttributes(SyntaxTree In,CompilationUnitSyntax Root){
        if(!this.Written(In)){return false;}
        SemanticModel? Model=null;
        foreach(var Item in Root.DescendantNodes().OfType<AttributeSyntax>()){
            Model??=this.New.GetSemanticModel(In);
            if(Model.GetSymbolInfo(Item,this.Token).Symbol is IMethodSymbol Made
                &&Made.Parameters.Any(static To=>To.GetAttributes().Any(static Mark=>Mark.AttributeClass?.Name=="CallerLineNumberAttribute"))){return true;}
        }
        return false;
    }
    private bool Members(SyntaxList<MemberDeclarationSyntax> Before,SyntaxList<MemberDeclarationSyntax> After){
        if(Before.Count!=After.Count){return false;}
        for(var Index=0;Index<Before.Count;Index++){
            if((!Before[Index].IsEquivalentTo(After[Index])||this.Moved(Before[Index],After[Index]))&&!this.Pair(Before[Index],After[Index])){return false;}
        }
        return true;
    }
    /// <summary>誤りの表示に出る行がずれたかもしれない。途中に説明の行を足しただけでも、その下の行はずれる。</summary>
    private bool Shifted(SyntaxNode Before,SyntaxNode After)=>this.Written(After.SyntaxTree)&&(!Before.IsEquivalentTo(After)||this.Moved(Before,After));
    private bool Moved(SyntaxNode Before,SyntaxNode After)=>this.Written(After.SyntaxTree)
        &&Before.SyntaxTree.GetLineSpan(Before.Span).StartLinePosition.Line!=After.SyntaxTree.GetLineSpan(After.Span).StartLinePosition.Line;

    private bool Pair(MemberDeclarationSyntax Before,MemberDeclarationSyntax After){
        switch((Before,After)){
            case (BaseNamespaceDeclarationSyntax Left,BaseNamespaceDeclarationSyntax Right):
                return SyntaxFactory.AreEquivalent(Left.WithMembers(default),Right.WithMembers(default))&&this.Members(Left.Members,Right.Members);
            // 実際に呼ばれるのは、外側の型に作られる別のメソッドである。最上位の文も、コンパイラーが作るメソッドに入る。
            case (ExtensionBlockDeclarationSyntax or GlobalStatementSyntax,_):
                return SyntaxFactory.AreEquivalent(Before,After)&&!this.Shifted(Before,After);
            // 元になる型へ渡す式は、コンパイラーが作るコンストラクターに入る。
            case (TypeDeclarationSyntax {BaseList:{ } Left},TypeDeclarationSyntax {BaseList:{ } Right})when Right.Types.Any(static Item=>Item is PrimaryConstructorBaseTypeSyntax)&&this.Shifted(Left,Right):
                return false;
            case (TypeDeclarationSyntax Left,TypeDeclarationSyntax Right):
                return SyntaxFactory.AreEquivalent(Left.WithMembers(default),Right.WithMembers(default))&&this.Members(Left.Members,Right.Members);
            case (BaseMethodDeclarationSyntax Left,BaseMethodDeclarationSyntax Right):
                return SyntaxFactory.AreEquivalent(Bare(Left),Bare(Right))&&this.Body(Left,Right);
            case (BasePropertyDeclarationSyntax Left,BasePropertyDeclarationSyntax Right):
                return this.Property(Left,Right);
            case (BaseFieldDeclarationSyntax Left,BaseFieldDeclarationSyntax Right):
                return SyntaxFactory.AreEquivalent(Left,Right)&&(Left.Modifiers.Any(SyntaxKind.ConstKeyword)
                    ||Right.Declaration.Variables.All(static Item=>Item.Initializer==null)||this.Initializer(Left,Right,Left.Declaration.Variables[0],Right.Declaration.Variables[0]));
            default:return SyntaxFactory.AreEquivalent(Before,After);
        }
    }
    private static BaseMethodDeclarationSyntax Bare(BaseMethodDeclarationSyntax Of)=>Of.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default);
    private bool Property(BasePropertyDeclarationSyntax Before,BasePropertyDeclarationSyntax After){
        static ArrowExpressionClauseSyntax? Arrow(SyntaxNode Of)=>Of switch{PropertyDeclarationSyntax Item=>Item.ExpressionBody,IndexerDeclarationSyntax Item=>Item.ExpressionBody,_=>null};
        static SyntaxNode Bare(BasePropertyDeclarationSyntax Of){
            BasePropertyDeclarationSyntax Made=Of switch{PropertyDeclarationSyntax Item=>Item.WithExpressionBody(null),IndexerDeclarationSyntax Item=>Item.WithExpressionBody(null),_=>Of};
            if(Made.AccessorList is not { } List){return Made;}
            return Made.WithAccessorList(List.WithAccessors(SyntaxFactory.List(List.Accessors.Select(Item=>Item.WithBody(null).WithExpressionBody(null).WithSemicolonToken(default)))));
        }
        if(!SyntaxFactory.AreEquivalent(Bare(Before),Bare(After))){return false;}
        if(After is PropertyDeclarationSyntax {Initializer:not null}&&!this.Initializer(Before,After,Before,After)){return false;}
        var (Left,Right)=(Arrow(Before),Arrow(After));
        if(Left==null!=(Right==null)){return false;}
        if(Left!=null&&!this.Body(Left,Right!)){return false;}
        var (Olds,News)=(Before.AccessorList?.Accessors??default,After.AccessorList?.Accessors??default);
        for(var Index=0;Index<Olds.Count;Index++){
            // 中身の有無が変わると、値の置き場も変わる。
            if(HasBody(Olds[Index])!=HasBody(News[Index])||(HasBody(Olds[Index])&&!this.Body(Olds[Index],News[Index]))){return false;}
        }
        return true;
    }
    private static bool HasBody(AccessorDeclarationSyntax Of)=>Of.Body!=null||Of.ExpressionBody!=null;

    private bool Body(SyntaxNode Before,SyntaxNode After){
        if(Before.IsEquivalentTo(After)&&!this.Moved(Before,After)){return true;}
        if(this.Symbol(this.Old,Before) is not { } Was||this.Symbol(this.New,After) is not { } Now){return false;}
        // 分けて書いたメソッドは、宣言と中身のどちらを変えたかを区別しない。中身がないものは、比べるだけにする。
        if(Now.IsExtern||Now.IsAbstract){return SyntaxFactory.AreEquivalent(Before,After);}
        if(Now.IsPartialDefinition||Now.PartialDefinitionPart!=null){return SyntaxFactory.AreEquivalent(Before,After)&&!this.Shifted(Before,After);}
        this.Update(Was,Now);
        return true;
    }
    private void Update(IMethodSymbol Was,IMethodSymbol Now){
        if(this.Updated.Add(Now)){this.Edits.Add(new(SemanticEditKind.Update,Was,Now));}
    }
    private IMethodSymbol? Symbol(CSharpCompilation In,SyntaxNode Of){
        var Model=In.GetSemanticModel(Of.SyntaxTree);
        if(Of is ArrowExpressionClauseSyntax){return (Model.GetDeclaredSymbol(Of.Parent!,this.Token) as IPropertySymbol)?.GetMethod;}
        return Model.GetDeclaredSymbol(Of,this.Token) as IMethodSymbol;
    }

    /// <summary>中身が同じ初期値の行がずれたなら、作り直すコンストラクターを覚える。</summary>
    private bool Initializer(SyntaxNode Before,SyntaxNode After,SyntaxNode Old,SyntaxNode New){
        if(!this.Shifted(Before,After)){return true;}
        if(this.Old.GetSemanticModel(Old.SyntaxTree).GetDeclaredSymbol(Old,this.Token) is not { } Was||this.New.GetSemanticModel(New.SyntaxTree).GetDeclaredSymbol(New,this.Token) is not { } Now){return false;}
        this.Initialized.Add((Was.ContainingType,Now.ContainingType,Now.IsStatic));
        return true;
    }
    private bool Constructors((INamedTypeSymbol Was,INamedTypeSymbol Now,bool Static) Of){
        var (Before,After)=(Of.Was.InstanceConstructors,Of.Now.InstanceConstructors);
        if(Of.Static){(Before,After)=(Of.Was.StaticConstructors,Of.Now.StaticConstructors);}
        // record と、型に引数のあるものは、コンパイラーが作るコンストラクターが混ざる。
        else if(Of.Now.IsRecord||After.Any(static Item=>Item.DeclaringSyntaxReferences.Any(static From=>From.GetSyntax() is TypeDeclarationSyntax))){return false;}
        if(After.Length==0||Before.Length!=After.Length){return false;}
        for(var Index=0;Index<After.Length;Index++){this.Update(Before[Index],After[Index]);}
        return true;
    }
}
