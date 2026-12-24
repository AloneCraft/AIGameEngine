using System.Diagnostics;
using System.Text.Json.Nodes;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;

namespace AIGameEngine.EngineProbe;

internal static class NumericsProbe{
    private const int Count=4096;
    private const int Rounds=200;
    private const double WarmupSeconds=1.5;

    /// <summary>
    /// 流れの計算に近い割合で、掛け算、足し算、引き算、比較を行い、既定の 128 ビットと同じ入力で比べる。
    /// 絶対の時間は機械で変わるので、同じ実行の中の比を使う。交互に測り、いちばん速い回を採る。
    /// </summary>
    internal static JsonObject Fixed64Speed(){
        var Small=new Fixed64[Count];
        var Large=new LogicalScalar[Count];
        for(var Index=0;Index<Count;Index++){
            var Value=(long)(Index*2654435761L%(1L<<35))-(1L<<34);
            Small[Index]=new(new(Value));
            Large[Index]=LogicalScalar.FromRaw((Int128)Value<<32);
        }
        var SmallNanoseconds=double.MaxValue;
        var LargeNanoseconds=double.MaxValue;
        var SmallSum=Fixed64.Zero;
        var LargeSum=LogicalScalar.Zero;
        // JIT は、何度も呼ばれたコードを後から最適化する。最適化が済むまで動かしてから測る。
        for(var Started=Stopwatch.GetTimestamp();Stopwatch.GetElapsedTime(Started).TotalSeconds<WarmupSeconds;){
            SmallSum=Run(Small);
            LargeSum=Run(Large);
        }
        for(var Round=0;Round<Rounds;Round++){
            var Started=Stopwatch.GetTimestamp();
            SmallSum=Run(Small);
            SmallNanoseconds=Math.Min(SmallNanoseconds,Stopwatch.GetElapsedTime(Started).TotalNanoseconds/Count);
            Started=Stopwatch.GetTimestamp();
            LargeSum=Run(Large);
            LargeNanoseconds=Math.Min(LargeNanoseconds,Stopwatch.GetElapsedTime(Started).TotalNanoseconds/Count);
        }
        LargeSum.TryToSingle(out var Expected);
        return new(){
            ["timesFasterThanLogical128"]=LargeNanoseconds/SmallNanoseconds,["fixed64Nanoseconds"]=SmallNanoseconds,["logical128Nanoseconds"]=LargeNanoseconds,
            ["sumDifference"]=Math.Abs(SmallSum.Raw.Value/4294967296.0-Expected)
        };
    }

    private static Fixed64 Run(Fixed64[] Values){
        var Sum=Fixed64.Zero;
        for(var Index=2;Index<Values.Length;Index++){
            var Flow=Values[Index]*Values[Index-1]-Values[Index-2];
            if(Fixed64.Compare(Flow,Sum)>0){Sum=Sum+Values[Index];}else{Sum=Sum-Values[Index-1];}
        }
        return Sum;
    }

    private static LogicalScalar Run(LogicalScalar[] Values){
        var Sum=LogicalScalar.Zero;
        for(var Index=2;Index<Values.Length;Index++){
            var Flow=Values[Index]*Values[Index-1]-Values[Index-2];
            if(Flow>Sum){Sum=Sum+Values[Index];}else{Sum=Sum-Values[Index-1];}
        }
        return Sum;
    }
}
