using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CSharpGameEngine.Kernels;

/// <summary>
/// メソッド 1 つを関数に直す。ここは入口と引数だけを持ち、文は <c>Statements</c>、式は <c>Values</c>、呼び出しは <c>Calls</c> に分ける。
/// </summary>
internal sealed partial class MethodLowering(KernelContext Context,IMethodSymbol Method,KernelFunction Function) {
    /// <summary>格子の引数。<see cref="CanAdd"/> は <c>ref</c> で受けたことを表す。</summary>
    private readonly struct GridAccess(KernelGrid?Grid,bool CanAdd) {
        internal KernelGrid?Grid { get; }=Grid;
        internal bool CanAdd { get; }=CanAdd;
    }

    private readonly KernelContext Context=Context;
    private readonly KernelProblems Problems=Context.Problems;
    private readonly IMethodSymbol Method=Method;
    private readonly KernelFunction Function=Function;
    /// <summary>変数と引数。値が null の物は、宣言した所でエラーを出してある。</summary>
    private readonly Dictionary<ISymbol,KernelVariable?>Variables=new(SymbolEqualityComparer.Default);
    private readonly Dictionary<ISymbol,GridAccess>Grids=new(SymbolEqualityComparer.Default);
    /// <summary>立体の格子の引数。</summary>
    private readonly Dictionary<ISymbol,(KernelVolume?Volume,bool CanAdd)>Volumes=new(SymbolEqualityComparer.Default);
    /// <summary>語の置き場の引数。引数の名前が、どの置き場かを決める。</summary>
    private readonly HashSet<ISymbol>Words=new(SymbolEqualityComparer.Default);
    private KernelVariable?Self;
    private List<KernelStatement>Output=Function.Body;

    internal void Lower(){
        var IsConstructor=this.Method.MethodKind==MethodKind.Constructor;
        if(!this.Method.IsStatic&&!IsConstructor){
            var Type=this.Context.RequireType(this.Method.ContainingType,this.Method.Locations[0]);
            if(Type!=null){
                this.Self=new(this.Context.NameOf("Self"),Type){ IsReference=!this.IsReadOnly(this.Method),IsByPlace=true };
                this.Function.Parameters.Add(this.Self);
            }
        }
        foreach(var Parameter in this.Method.Parameters){ this.AddParameter(Parameter); }
        if(IsConstructor){
            this.LowerConstructor();
            return;
        }
        var Syntax=this.Method.DeclaringSyntaxReferences[0].GetSyntax(this.Context.Token);
        if(this.Method.PartialImplementationPart is { } Implementation){ Syntax=Implementation.DeclaringSyntaxReferences[0].GetSyntax(this.Context.Token); }
        var Body=this.OperationOf(Syntax);
        if(Body is IMethodBodyOperation Whole){ Body=Whole.BlockBody??Whole.ExpressionBody; }
        if(Body is not IBlockOperation Block){
            this.Problems.Report(KernelDiagnostics.UnsupportedCall,this.Method.Locations[0],this.Method.ToDisplayString());
            return;
        }
        this.Statement(Block);
        if(this.Function.Type.Kind!=KernelKind.Void&&this.Output.LastOrDefault() is not ReturnStatement){
            // WGSL は、どの道を通っても値を返すことを、見ただけで分かる形で求める。
            this.Output.Add(new ReturnStatement(new ZeroExpression(this.Function.Type)));
        }
    }

    private IOperation?OperationOf(SyntaxNode Syntax)=>this.Context.Compilation.GetSemanticModel(Syntax.SyntaxTree).GetOperation(Syntax,this.Context.Token);
    private bool IsReadOnly(IMethodSymbol Called)=>Called.IsReadOnly||Called.ContainingType.IsReadOnly;

    private void AddParameter(IParameterSymbol Parameter){
        var Location=Parameter.Locations[0];
        if(KernelContext.IsGrid(Parameter.Type)){
            this.Grids[Parameter]=new(this.Context.RequireGrid(Parameter.Type,Location),Parameter.RefKind==RefKind.Ref);
            return;
        }
        if(KernelContext.IsVolume(Parameter.Type)){
            this.Volumes[Parameter]=(this.Context.RequireVolume(((INamedTypeSymbol)Parameter.Type).TypeArguments[0],Location),Parameter.RefKind==RefKind.Ref);
            return;
        }
        if(KernelContext.IsWords(Parameter.Type)){
            this.Words.Add(Parameter);
            this.Function.Buffers.Add(Parameter.Name);
            return;
        }
        var Type=this.Context.RequireType(Parameter.Type,Location);
        if(Type==null){
            this.Variables[Parameter]=null;
            return;
        }
        var Variable=new KernelVariable(this.Context.NameOf(Parameter.Name),Type){ IsReference=Parameter.RefKind is RefKind.Ref or RefKind.Out,IsByPlace=Parameter.RefKind!=RefKind.None };
        this.Variables[Parameter]=Variable;
        this.Function.Parameters.Add(Variable);
    }

    /// <summary>コンストラクターは、作った値を返す関数になる。</summary>
    private void LowerConstructor(){
        var Type=this.Function.Type;
        if(Type.Kind==KernelKind.Void){ return; }
        this.Self=new(this.Context.NameOf("Self"),Type){ IsAssigned=true };
        this.Output.Add(new DeclareStatement(this.Self,new ZeroExpression(Type)));
        var Syntax=this.Method.DeclaringSyntaxReferences[0].GetSyntax(this.Context.Token);
        var Body=this.OperationOf(Syntax) as IConstructorBodyOperation;
        if(Body?.Initializer is IExpressionStatementOperation { Operation:IInvocationOperation First }){
            // : this(…) を呼ぶと、フィールドの初期値はそちらで入る。
            if(this.Call(First,First.TargetMethod,null,First.Arguments) is { } Made){ this.Output.Add(new AssignStatement(new VariableExpression(this.Self),Made)); }
        }else{
            this.InitializeFields();
        }
        if(Body!=null){
            this.Statement(Body.BlockBody??Body.ExpressionBody);
        }else if(Syntax is not TypeDeclarationSyntax){
            this.Problems.Report(KernelDiagnostics.UnsupportedCall,this.Method.Locations[0],this.Method.ToDisplayString());
        }
        this.Output.Add(new ReturnStatement(new VariableExpression(this.Self)));
    }
    private void InitializeFields(){
        foreach(var Field in this.Method.ContainingType.GetMembers().OfType<IFieldSymbol>().Where(static Field=>!Field.IsStatic)){
            var Owner=(ISymbol?)Field.AssociatedSymbol??Field;
            var Initializer=Owner.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(this.Context.Token) switch{
                VariableDeclaratorSyntax Declarator=>Declarator.Initializer,
                PropertyDeclarationSyntax Property=>Property.Initializer,
                _=>null
            };
            if(Initializer==null){ continue; }
            if(this.OperationOf(Initializer) is not ISymbolInitializerOperation Operation){
                this.Problems.Report(KernelDiagnostics.UnsupportedCode,Initializer);
                continue;
            }
            var Value=this.Value(Operation.Value);
            if(this.Function.Type.Find(Owner.Name) is { } Member){ this.Output.Add(new AssignStatement(new MemberExpression(new VariableExpression(this.Self!),Member),Value)); }
        }
    }
}
