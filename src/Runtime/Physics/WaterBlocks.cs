using System.Runtime.InteropServices;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using static CSharpGameEngine.Runtime.Physics.Fixed64Math;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>マスの上に浮いている物。<see cref="Bottom"/> と <see cref="Top"/> の間を、水は通れない。高さは範囲の中心が 0。</summary>
internal readonly record struct WaterGate(int Column,int Row,Fixed64 Bottom,Fixed64 Top);
/// <summary>
/// 1 つの範囲の中で、水をせき止める物を、マスごとの底と門に直す。
/// 少しでも重なるマスは全部ふさぐので、マスより薄い板も、斜めの板も漏れない。床に着いた物は底になり、床から浮いた物は、下のすき間と上だけを水が通る。
/// </summary>
internal sealed class WaterBlocks {
    /// <summary>床とのすき間がこれ以下なら、床に着いているとみなす（1 cm）。</summary>
    private static readonly Fixed64 Closed=Unit/Whole(100);
    private readonly WaterShapes Shapes=new();
    private readonly List<WaterGate>Gates=[];
    private int Columns;
    /// <summary>地形だけの底と、物を重ねた底。</summary>
    private Fixed64[]Bare=[];
    private Fixed64[]Beds=[];
    /// <summary>底と門を作り直した回数。</summary>
    internal int Version { get;private set; }
    /// <summary>せき止める物の、出っ張った形ごとの角。描くときに使う。</summary>
    internal IEnumerable<Fixed64Vector[]>Corners=>this.Shapes.Corners;
    /// <summary>範囲の置き方か地形が変わった。続けて全部のマスに <see cref="SetGround"/> を呼ぶ。物も読み直す。</summary>
    internal void Reset(int Columns,int Rows){
        this.Columns=Columns;
        if(this.Bare.Length!=Columns*Rows){
            this.Bare=new Fixed64[Columns*Rows];
            this.Beds=new Fixed64[Columns*Rows];
        }
        this.Shapes.Clear();
    }
    internal void SetGround(int Column,int Row,Fixed64 Level)=>this.Bare[Row*this.Columns+Column]=Level;
    internal void Add(in PlacedShape Shape,in LogicalAffineTransform Place,in WaterFlowGrid Grid)=>this.Shapes.Add(in Shape,in Place,in Grid);
    /// <summary>集めた物から、底と門を作り直す。変わったら true。今回 <see cref="Add"/> されなかった物は無くなったとみなす。</summary>
    /// <param name="Fresh">計算を作り直したので、物が動いていなくても渡し直す。</param>
    internal bool Apply(WaterFlowSolver Solver,bool Fresh){
        if(!this.Shapes.Sweep()&&!Fresh){ return false; }
        this.Bare.CopyTo(this.Beds,0);
        // 床に着いた物を積み上げる。積んだ物の上に着いている物も、底になる。底は上がるだけなので、必ず終わる。
        bool Raised;
        do{
            Raised=false;
            foreach(var Pieces in this.Shapes.All){
                foreach(ref readonly var Piece in Pieces.AsSpan()){
                    ref var Bed=ref this.Beds[Piece.Row*this.Columns+Piece.Column];
                    if(Piece.Top<=Bed||Piece.Bottom>Bed+Closed){ continue; }
                    Bed=Piece.Top;
                    Raised=true;
                }
            }
        }while(Raised);
        this.Version++;
        this.Gates.Clear();
        foreach(var Pieces in this.Shapes.All){
            foreach(ref readonly var Piece in Pieces.AsSpan()){
                if(Piece.Top>this.Beds[Piece.Row*this.Columns+Piece.Column]){ this.Gates.Add(new(Piece.Column,Piece.Row,Piece.Bottom,Piece.Top)); }
            }
        }
        Solver.SetBeds(this.Beds);
        Solver.SetGates(CollectionsMarshal.AsSpan(this.Gates));
        return true;
    }
}
