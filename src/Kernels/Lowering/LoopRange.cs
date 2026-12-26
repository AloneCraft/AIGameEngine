using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CSharpGameEngine.Kernels;

/// <summary>整数の式が取りうる範囲。くり返しの回数に、翻訳する時に分かる上限があるかを調べる。</summary>
internal readonly struct LoopRange(long Low,long High) {
    internal long Low { get; }=Low;
    internal long High { get; }=High;

    /// <summary>型の全体。</summary>
    internal static LoopRange All(ITypeSymbol?Type){
        if(Type?.SpecialType==SpecialType.System_UInt32){ return new(0,uint.MaxValue); }
        return new(int.MinValue,int.MaxValue);
    }

    internal static LoopRange Of(IOperation Value,IReadOnlyDictionary<ISymbol,LoopRange>Counters){
        var Whole=All(Value.Type);
        if(Value.ConstantValue is { HasValue:true,Value:int or uint }){
            var Known=Convert.ToInt64(Value.ConstantValue.Value);
            return new(Known,Known);
        }
        switch(Value){
            case ILocalReferenceOperation Local when Counters.TryGetValue(Local.Local,out var Counter):
                return Counter;
            case IBinaryOperation { OperatorMethod:null } Binary when Value.Type?.SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32:{
                var (Left,Right)=(Of(Binary.LeftOperand,Counters),Of(Binary.RightOperand,Counters));
                switch(Binary.OperatorKind){
                    case BinaryOperatorKind.Add:return new LoopRange(Left.Low+Right.Low,Left.High+Right.High).Within(Whole);
                    case BinaryOperatorKind.Subtract:return new LoopRange(Left.Low-Right.High,Left.High-Right.Low).Within(Whole);
                    case BinaryOperatorKind.And when Right.Low>=0:return new(0,Right.High);
                    case BinaryOperatorKind.And when Left.Low>=0:return new(0,Left.High);
                }
                break;
            }
            case IInvocationOperation Call when Call.TargetMethod.ContainingType.ToDisplayString()=="System.Math":{
                var Parts=Call.Arguments.OrderBy(static Item=>Item.Parameter?.Ordinal).Select(Item=>Of(Item.Value,Counters)).ToArray();
                switch(Call.TargetMethod.Name){
                    case "Min" when Parts.Length==2:return new(Math.Min(Parts[0].Low,Parts[1].Low),Math.Min(Parts[0].High,Parts[1].High));
                    case "Max" when Parts.Length==2:return new(Math.Max(Parts[0].Low,Parts[1].Low),Math.Max(Parts[0].High,Parts[1].High));
                    case "Clamp" when Parts.Length==3:return new(Parts[1].Low,Parts[2].High);
                }
                break;
            }
        }
        return Whole;
    }
    /// <summary>桁があふれるなら、何も分からないとみなす。</summary>
    private LoopRange Within(LoopRange Whole){
        if(this.Low<Whole.Low||this.High>Whole.High){ return Whole; }
        return this;
    }
}
