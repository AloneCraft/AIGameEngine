using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.CodeAnalysis;

/// <summary>グラフが受け取る部品 1 つ。</summary>
internal sealed class BehaviorPart(int Index,string TypeFullyQualifiedName) {
    internal readonly int Index=Index;
    internal readonly string TypeFullyQualifiedName=TypeFullyQualifiedName;
    internal bool Writes;
    /// <summary>行っている間だけ有効にする部品。</summary>
    internal bool IsAction;
    internal bool IsWritable=>this.Writes||this.IsAction;
}

/// <summary>
/// グラフが使う部品の一覧。同じ型は 1 つにまとめ、使った順に番号を付ける。生成するコードでは <c>this.Part番号</c> になる。
/// </summary>
internal sealed class BehaviorPartTable {
    internal readonly List<BehaviorPart>Parts=[];
    internal IEnumerable<BehaviorPart>Actions=>this.Parts.Where(static Part=>Part.IsAction);

    internal string Take(ITypeSymbol Type,bool Writes)=>"this.Part"+this.Find(Type,Writes,IsAction:false).Index;
    internal BehaviorPart TakeAction(ITypeSymbol Type)=>this.Find(Type,Writes:false,IsAction:true);

    private BehaviorPart Find(ITypeSymbol Type,bool Writes,bool IsAction){
        var Name=BehaviorGraphSymbols.Name(Type);
        var Part=this.Parts.FirstOrDefault(Part=>Part.TypeFullyQualifiedName==Name);
        if(Part is null){
            Part=new(this.Parts.Count,Name);
            this.Parts.Add(Part);
        }
        Part.Writes|=Writes;
        Part.IsAction|=IsAction;
        return Part;
    }
}
