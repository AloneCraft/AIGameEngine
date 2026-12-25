namespace CSharpGameEngine.Kernels;

internal enum KernelOperator {
    Add,Subtract,Multiply,Divide,Remainder,And,Or,Xor,ShiftLeft,ShiftRight,LogicalAnd,LogicalOr,
    Equal,NotEqual,Less,LessEqual,Greater,GreaterEqual,Negate,Not,Complement
}

/// <summary>
/// 値を読むだけの式。書き換えを伴う計算は、必ず <see cref="KernelStatement"/> に出しておく。
/// 計算の順番の決まりが言語ごとに違っても、答えが変わらないようにするためである。
/// </summary>
internal abstract class KernelExpression(KernelType Type) {
    internal KernelType Type { get; }=Type;
    internal virtual IEnumerable<KernelExpression>Children=>[];
    /// <summary>いつ計算しても同じ値になる。</summary>
    internal virtual bool IsSettled=>false;
    /// <summary>翻訳する時に値が決まる。</summary>
    internal virtual bool IsConstant=>false;
}

internal sealed class ConstantExpression(KernelType Type,object Value):KernelExpression(Type) {
    internal object Value { get; }=Value;
    internal override bool IsSettled=>true;
    internal override bool IsConstant=>true;
}

/// <summary>全部が 0 の値。</summary>
internal sealed class ZeroExpression(KernelType Type):KernelExpression(Type) {
    internal override bool IsSettled=>true;
    internal override bool IsConstant=>true;
}

internal sealed class VariableExpression(KernelVariable Variable):KernelExpression(Variable.Type) {
    internal KernelVariable Variable { get; }=Variable;
    internal override bool IsSettled=>this.Variable.IsSettled;
}

internal sealed class MemberExpression(KernelExpression Target,KernelMember Member):KernelExpression(Member.Type) {
    internal KernelExpression Target { get; }=Target;
    internal KernelMember Member { get; }=Member;
    internal override IEnumerable<KernelExpression>Children=>[this.Target];
    internal override bool IsSettled=>this.Target.IsSettled;
    internal override bool IsConstant=>this.Target.IsConstant;
}

internal sealed class UnaryExpression(KernelOperator Operator,KernelExpression Operand):KernelExpression(Operand.Type) {
    internal KernelOperator Operator { get; }=Operator;
    internal KernelExpression Operand { get; }=Operand;
    internal override IEnumerable<KernelExpression>Children=>[this.Operand];
    internal override bool IsConstant=>this.Operand.IsConstant;
}

internal sealed class BinaryExpression(KernelOperator Operator,KernelExpression Left,KernelExpression Right,KernelType Type):KernelExpression(Type) {
    internal KernelOperator Operator { get; }=Operator;
    internal KernelExpression Left { get; }=Left;
    internal KernelExpression Right { get; }=Right;
    internal override IEnumerable<KernelExpression>Children=>[this.Left,this.Right];
    internal override bool IsConstant=>this.Left.IsConstant&&this.Right.IsConstant;
}

/// <summary><c>int</c>、<c>uint</c>、<c>float</c> の間の変換。</summary>
internal sealed class ConvertExpression(KernelExpression Operand,KernelType Type):KernelExpression(Type) {
    internal KernelExpression Operand { get; }=Operand;
    internal override IEnumerable<KernelExpression>Children=>[this.Operand];
    internal override bool IsConstant=>this.Operand.IsConstant;
}

/// <summary>成分を並べてベクトルを作る。</summary>
internal sealed class ConstructExpression(KernelType Type,IReadOnlyList<KernelExpression>Parts):KernelExpression(Type) {
    internal IReadOnlyList<KernelExpression>Parts { get; }=Parts;
    internal override IEnumerable<KernelExpression>Children=>this.Parts;
    internal override bool IsConstant=>this.Parts.All(static Part=>Part.IsConstant);
}

/// <summary>GPU の言語が最初から持つ関数。</summary>
internal sealed class IntrinsicExpression(IntrinsicFragment Fragment,IReadOnlyList<KernelExpression>Arguments,KernelType Type):KernelExpression(Type) {
    internal IntrinsicFragment Fragment { get; }=Fragment;
    internal IReadOnlyList<KernelExpression>Arguments { get; }=Arguments;
    internal override IEnumerable<KernelExpression>Children=>this.Arguments;
}

/// <summary>何も書き換えない関数の呼び出し。</summary>
internal sealed class CallExpression(KernelFunction Function,IReadOnlyList<KernelExpression>Arguments):KernelExpression(Function.Type) {
    internal KernelFunction Function { get; }=Function;
    internal IReadOnlyList<KernelExpression>Arguments { get; }=Arguments;
    internal override IEnumerable<KernelExpression>Children=>this.Arguments;
}

/// <summary>格子の目を 1 つ読む。範囲の外は 0。</summary>
internal sealed class CellExpression(KernelGrid Grid,KernelExpression At):KernelExpression(Grid.Cell) {
    internal KernelGrid Grid { get; }=Grid;
    internal KernelExpression At { get; }=At;
    internal override IEnumerable<KernelExpression>Children=>[this.At];
}

/// <summary>立体の格子の、読み方。</summary>
internal enum VolumeRead {
    /// <summary>番号で選んだ目の値。</summary>
    Cell,
    /// <summary>場所の値。周りの 8 つの間を補う。</summary>
    Place,
    /// <summary>場所を含む目の番号と中心。</summary>
    CellAt,
    /// <summary>場所が箱の中か。</summary>
    Contains
}
/// <summary>立体の格子を読む。値の 1 つだけを使うときは、その値だけを置き場から読む。</summary>
internal sealed class VolumeExpression(KernelVolume Volume,VolumeRead Read,IReadOnlyList<KernelExpression>Arguments,KernelType Type):KernelExpression(Type) {
    internal KernelVolume Volume { get; }=Volume;
    internal VolumeRead Read { get; }=Read;
    internal IReadOnlyList<KernelExpression>Arguments { get; }=Arguments;
    internal override IEnumerable<KernelExpression>Children=>this.Arguments;
}

/// <summary>語の置き場の 1 語。読んだ値は、すぐ変数へ移してから使う。</summary>
internal sealed class WordExpression(string Buffer,KernelExpression At):KernelExpression(KernelType.UInt) {
    internal string Buffer { get; }=Buffer;
    internal KernelExpression At { get; }=At;
    internal override IEnumerable<KernelExpression>Children=>[this.At];
}
