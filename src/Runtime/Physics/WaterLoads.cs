using System.Runtime.InteropServices;
using CSharpGameEngine.Numerics;
using static CSharpGameEngine.Runtime.Physics.Fixed64Math;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>1 つのマスの中で水を押しのける物。<see cref="Bottom"/> から <see cref="Top"/> まで、面積の <see cref="Share"/> の割合を占める。</summary>
internal readonly record struct WaterLoad(int Column,int Row,Fixed64 Bottom,Fixed64 Top,Fixed64 Share);
/// <summary>
/// 1 つの範囲の中で動く物が、水を押しのける量と、水を引きずる力を渡す。物の今の場所だけから決まるので、保存する物は無い。
/// </summary>
internal sealed class WaterLoads {
    /// <summary>これより薄い物は、この厚みとして扱う（1 mm）。割り算の答えが大きくなりすぎないようにする。</summary>
    private static readonly Fixed64 Thinnest=Unit/Whole(1000);
    private readonly WaterShapes Shapes=new();
    private readonly List<WaterLoad>Loads=[];
    internal void Clear()=>this.Shapes.Clear();
    internal void Add(in PlacedShape Shape,in LogicalAffineTransform Place,in WaterFlowGrid Grid)=>this.Shapes.Add(in Shape,in Place,in Grid);
    /// <summary>集めた物を、水の計算へ渡す。今回 <see cref="Add"/> されなかった物は無くなったとみなす。</summary>
    /// <param name="Fresh">計算を作り直したので、物が動いていなくても渡し直す。</param>
    internal bool Apply(WaterFlowSolver Solver,bool Fresh){
        if(!this.Shapes.Sweep()&&!Fresh){ return false; }
        this.Loads.Clear();
        foreach(var Pieces in this.Shapes.All){
            foreach(ref readonly var Piece in Pieces.AsSpan()){ this.Loads.Add(Load(in Piece)); }
        }
        Solver.SetLoads(CollectionsMarshal.AsSpan(this.Loads));
        return true;
    }
    private static WaterLoad Load(in WaterPiece Piece)=>
        new(Piece.Column,Piece.Row,Piece.Bottom,Max(Piece.Top,Piece.Bottom+Thinnest),Min(Piece.Thick/Max(Piece.Top-Piece.Bottom,Thinnest),Unit));
    /// <summary>物の、水の中にある体積（m³）。</summary>
    internal Fixed64 Under(ulong StableId,WaterFlowSolver Solver){
        var Sum=default(Fixed64);
        foreach(ref readonly var Piece in this.Shapes.Of(StableId)){ Sum+=Solver.Under(Load(in Piece)); }
        return Sum*Solver.Grid.CellSize*Solver.Grid.CellSize;
    }
    /// <summary>物が水から受けた抵抗と同じ大きさの力で、反対に水を押す。</summary>
    /// <param name="PushR">押しのけている分の水だけが力を受けたときに、速さが変わる量（m/s）。範囲の向き。</param>
    /// <param name="SpeedR">物の速さ（m/s）。水は、これを追い越すほどには押されない。範囲の向き。</param>
    internal void Drive(ulong StableId,WaterFlowSolver Solver,Fixed64 PushR,Fixed64 PushF,Fixed64 SpeedR,Fixed64 SpeedF){
        foreach(ref readonly var Piece in this.Shapes.Of(StableId)){
            var Deep=Solver.Under(Load(in Piece));
            if(Deep.Raw.Value>0){ Solver.Drive(Piece.Column,Piece.Row,PushR*Deep,PushF*Deep,SpeedR,SpeedF); }
        }
    }
}
