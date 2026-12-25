namespace CSharpGameEngine.Kernels;

internal abstract class KernelStatement {
    /// <summary>この文が直接読む式。書き込む先と、呼び出しの引数は含まない。</summary>
    internal virtual IEnumerable<KernelExpression>Reads=>[];
    internal virtual IEnumerable<IReadOnlyList<KernelStatement>>Bodies=>[];
}

internal sealed class DeclareStatement(KernelVariable Variable,KernelExpression Value):KernelStatement {
    internal KernelVariable Variable { get; }=Variable;
    internal KernelExpression Value { get; }=Value;
    internal override IEnumerable<KernelExpression>Reads=>[this.Value];
}

internal sealed class AssignStatement(KernelExpression Place,KernelExpression Value):KernelStatement {
    internal KernelExpression Place { get; }=Place;
    internal KernelExpression Value { get; }=Value;
    internal override IEnumerable<KernelExpression>Reads=>[this.Value];
}

/// <summary>何かを書き換える関数の呼び出し。<see cref="Result"/> があれば、ここで作って答えを入れる。</summary>
internal sealed class CallStatement(KernelFunction Function,IReadOnlyList<KernelExpression>Arguments,KernelVariable?Result):KernelStatement {
    internal KernelFunction Function { get; }=Function;
    internal IReadOnlyList<KernelExpression>Arguments { get; }=Arguments;
    internal KernelVariable?Result { get; }=Result;
}

internal sealed class AddCellStatement(KernelGrid Grid,KernelExpression At,KernelExpression Value):KernelStatement {
    internal KernelGrid Grid { get; }=Grid;
    internal KernelExpression At { get; }=At;
    internal KernelExpression Value { get; }=Value;
    internal override IEnumerable<KernelExpression>Reads=>[this.At,this.Value];
}

/// <summary>立体の格子の目 1 つへ、整数の値を足す。</summary>
internal sealed class AddVolumeStatement(KernelVolume Volume,IReadOnlyList<KernelExpression>Arguments):KernelStatement {
    internal KernelVolume Volume { get; }=Volume;
    /// <summary>R、U、F の番号と、足す値。</summary>
    internal IReadOnlyList<KernelExpression>Arguments { get; }=Arguments;
    internal override IEnumerable<KernelExpression>Reads=>this.Arguments;
}

internal sealed class IfStatement(KernelExpression Condition,IReadOnlyList<KernelStatement>Then,IReadOnlyList<KernelStatement>Else):KernelStatement {
    internal KernelExpression Condition { get; }=Condition;
    internal IReadOnlyList<KernelStatement>Then { get; }=Then;
    internal IReadOnlyList<KernelStatement>Else { get; }=Else;
    internal override IEnumerable<KernelExpression>Reads=>[this.Condition];
    internal override IEnumerable<IReadOnlyList<KernelStatement>>Bodies=>[this.Then,this.Else];
}

internal sealed class ForStatement(KernelVariable Counter,KernelExpression Start,KernelExpression Condition,KernelExpression Next,IReadOnlyList<KernelStatement>Body):KernelStatement {
    internal KernelVariable Counter { get; }=Counter;
    internal KernelExpression Start { get; }=Start;
    internal KernelExpression Condition { get; }=Condition;
    /// <summary>数える変数の、次の値。</summary>
    internal KernelExpression Next { get; }=Next;
    internal IReadOnlyList<KernelStatement>Body { get; }=Body;
    internal override IEnumerable<KernelExpression>Reads=>[this.Start,this.Condition,this.Next];
    internal override IEnumerable<IReadOnlyList<KernelStatement>>Bodies=>[this.Body];
}

internal sealed class ReturnStatement(KernelExpression?Value):KernelStatement {
    internal KernelExpression?Value { get; }=Value;
    internal override IEnumerable<KernelExpression>Reads {
        get {
            if(this.Value==null){ return []; }
            return [this.Value];
        }
    }
}

internal sealed class BreakStatement:KernelStatement;

internal sealed class ContinueStatement:KernelStatement;
