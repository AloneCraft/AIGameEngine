using CSharpGameEngine.Numerics;
using static CSharpGameEngine.Runtime.Physics.Fixed64Math;
using Fixed64=CSharpGameEngine.Numerics.FixedScalar<CSharpGameEngine.Numerics.Q32_32>;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>当たりの、今の形と置き方。</summary>
internal readonly record struct PlacedShape(ulong StableId,ColliderShape Shape,Logical.Vector3 Center,Logical.Vector3 HalfExtents,LogicalScalar Radius,LogicalScalar HalfHeight,
    PhysicsShapeAsset?Asset,Logical.Vector3 Position,LogicalQuaternion Rotation);
/// <summary>形が 1 つのマスの中で占める高さ。範囲の中心が 0。</summary>
/// <param name="Thick">そのマスの中の体積を、マスの面積で割った値。</param>
internal readonly record struct WaterPiece(int Column,int Row,Fixed64 Bottom,Fixed64 Top,Fixed64 Thick);
/// <summary>1 つの範囲に重なる物を、切り分けた形のまま覚える。動いていない物は、切り分け直さない。</summary>
internal sealed class WaterShapes {
    private sealed class Solid {
        internal PlacedShape Shape;
        internal WaterPiece[]Pieces=[];
        /// <summary>切り分けたときの、形の中心の高さ。</summary>
        internal Fixed64 Level;
        internal bool Seen;
    }
    private readonly SortedDictionary<ulong,Solid>Solids=[];
    private readonly List<ulong>Gone=[];
    private bool Stale;
    private LogicalAffineTransform Place;
    private WaterFlowGrid Grid;
    /// <summary>物ごとの、切り分けた形。いつも同じ順に並ぶ。</summary>
    internal IEnumerable<WaterPiece[]>All=>this.Solids.Values.Select(static Solid=>Solid.Pieces);
    /// <summary>出っ張った形ごとの角。R は列、F は行を表す。三角形の面だけの形は入らない。描くときだけに使う。</summary>
    internal IEnumerable<Fixed64Vector[]>Corners=>this.Solids.Values.SelectMany(Solid=>WaterPieces.CornersOf(in Solid.Shape,in this.Place,in this.Grid));
    internal ReadOnlySpan<WaterPiece>Of(ulong StableId){
        if(this.Solids.TryGetValue(StableId,out var Solid)){ return Solid.Pieces; }
        return [];
    }
    /// <summary>範囲の置き方が変わったので、全部を読み直す。</summary>
    internal void Clear(){
        this.Solids.Clear();
        this.Stale=true;
    }
    /// <summary>物を 1 つ読む。前のティックから動いていなければ、何もしない。上下に動いただけなら、切り口は同じなので、高さだけをずらす。</summary>
    internal void Add(in PlacedShape Shape,in LogicalAffineTransform Place,in WaterFlowGrid Grid){
        (this.Place,this.Grid)=(Place,Grid);
        if(!this.Solids.TryGetValue(Shape.StableId,out var Solid)){ this.Solids.Add(Shape.StableId,Solid=new()); }
        else if(Solid.Shape==Shape){
            Solid.Seen=true;
            return;
        }
        var Level=WaterPieces.LevelOf(in Shape,in Place);
        if(Solid.Shape with{ Position=Solid.Shape.Position with{ U=Shape.Position.U } }==Shape){ WaterPieces.Raise(Solid.Pieces,Level-Solid.Level); }
        else{ Solid.Pieces=WaterPieces.Cut(in Shape,in Place,in Grid); }
        Solid.Shape=Shape;
        Solid.Level=Level;
        Solid.Seen=true;
        this.Stale=true;
    }
    /// <summary>今回 <see cref="Add"/> されなかった物を忘れる。前に呼んだ時から、どれかが変わっていたら true。</summary>
    internal bool Sweep(){
        this.Gone.Clear();
        foreach(var (Id,Solid) in this.Solids){
            if(!Solid.Seen){ this.Gone.Add(Id); }
            Solid.Seen=false;
        }
        foreach(var Id in this.Gone){
            this.Solids.Remove(Id);
            this.Stale=true;
        }
        var Changed=this.Stale;
        this.Stale=false;
        return Changed;
    }
}
/// <summary>形を、水のマスごとに切り分ける。少しでも重なるマスは、全部数える。</summary>
internal static class WaterPieces {
    /// <summary>三角形の面だけの形は、上の面から床まで詰まっているとみなす。</summary>
    private static readonly Fixed64 Ground=Of(long.MinValue);
    /// <summary>マスの境目ちょうどに置いた面が、丸めで隣のマスへはみ出さないための幅（マスの大きさが 1）。</summary>
    private static readonly Fixed64 Sliver=Unit/Whole(1000);
    private static readonly Fixed64 Sixth=Unit/Whole(6);
    /// <summary>形の中心の高さ。形は、ここを 0 として切り分ける。だから、上下に動かしてから切っても、切ってから <see cref="Raise"/> しても、1 ビットも違わない。</summary>
    internal static Fixed64 LevelOf(in PlacedShape Body,in LogicalAffineTransform Place)=>Fixed64Math.Narrow(Body.Position.U-Place.Translation.U);
    /// <summary>切り分けた形を、上へ動かす。</summary>
    internal static void Raise(Span<WaterPiece>Pieces,Fixed64 Rise){
        foreach(ref var Piece in Pieces){
            var Bottom=Piece.Bottom;
            if(Bottom!=Ground){ Bottom+=Rise; }
            Piece=Piece with{ Bottom=Bottom,Top=Piece.Top+Rise };
        }
    }
    internal static WaterPiece[]Cut(in PlacedShape Body,in LogicalAffineTransform Place,in WaterFlowGrid Grid){
        var Open=IsOpen(in Body);
        var Surfaces=new List<(Fixed64Vector[]Points,int[]Faces)>();
        var (Left,Right,Back,Front)=(Grid.Columns,-1,Grid.Rows,-1);
        foreach(var (Points,Faces) in Placed(Body,Place,Grid)){
            var (FirstColumn,LastColumn)=Reach(Points,false);
            var (FirstRow,LastRow)=Reach(Points,true);
            (Left,Right)=(Math.Min(Left,Math.Max(FirstColumn,0)),Math.Max(Right,Math.Min(LastColumn,Grid.Columns-1)));
            (Back,Front)=(Math.Min(Back,Math.Max(FirstRow,0)),Math.Max(Front,Math.Min(LastRow,Grid.Rows-1)));
            Surfaces.Add((Points,Faces));
        }
        if(Left>Right||Back>Front){ return []; }
        var Cells=new Sheet(Left,Back,Right-Left+1,Front-Back+1);
        Span<Fixed64Vector>Room=stackalloc Fixed64Vector[Most*5];
        foreach(var (Points,Faces) in Surfaces){
            for(var Face=0;Face<Faces.Length;Face+=3){
                (Room[0],Room[1],Room[2])=(Points[Faces[Face]],Points[Faces[Face+1]],Points[Faces[Face+2]]);
                Cut(Room,in Cells);
            }
        }
        var Result=new List<WaterPiece>();
        for(var Index=0;Index<Cells.Found.Length;Index++){
            ref readonly var Found=ref Cells.Found[Index];
            if(Found.Top<Found.Bottom){ continue; }
            var Bottom=Found.Bottom;
            if(Open){ Bottom=Ground; }
            Result.Add(new(Left+Index%Cells.Columns,Back+Index/Cells.Columns,Bottom,Found.Top,Abs(Found.Thick)));
        }
        WaterPiece[]Pieces=[..Result];
        Raise(Pieces,LevelOf(in Body,in Place));
        return Pieces;
    }
    internal static IEnumerable<Fixed64Vector[]>CornersOf(in PlacedShape Body,in LogicalAffineTransform Place,in WaterFlowGrid Grid){
        if(IsOpen(in Body)){ return []; }
        return Placed(Body,Place,Grid).Select(static Surface=>Surface.Points);
    }
    private static bool IsOpen(in PlacedShape Body)=>Body.Asset is{ Kind:PhysicsShapeAssetKind.StaticTriangleMesh };
    /// <summary>形の面を、R は列、F は行、U は形の中心からの高さ（m）になるように、範囲の格子の上へ移す。</summary>
    private static IEnumerable<(Fixed64Vector[]Points,int[]Faces)>Placed(PlacedShape Body,LogicalAffineTransform Place,WaterFlowGrid Grid){
        var Axes=Fixed64Axes.Narrow(Body.Rotation);
        var Centre=(Fixed64Vector.Narrow(Body.Position-Place.Translation) with{ U=default })+Axes.Rotate(Fixed64Vector.Narrow(Body.Center));
        var (AcrossR,AcrossF,AlongR,AlongF)=(Fixed64Math.Narrow(Place.RAxis.R),Fixed64Math.Narrow(Place.RAxis.F),Fixed64Math.Narrow(Place.FAxis.R),Fixed64Math.Narrow(Place.FAxis.F));
        var (HalfColumns,HalfRows)=(Of((long)Grid.Columns<<31),Of((long)Grid.Rows<<31));
        foreach(var (Corners,Faces) in WaterFloat.SurfacesOf(in Body)){
            var Points=new Fixed64Vector[Corners.Length];
            for(var Index=0;Index<Points.Length;Index++){
                var Corner=Axes.Rotate(Corners[Index])+Centre;
                Points[Index]=new((Corner.R*AcrossR+Corner.F*AcrossF)/Grid.CellSize+HalfColumns,Corner.U,(Corner.R*AlongR+Corner.F*AlongF)/Grid.CellSize+HalfRows);
            }
            yield return (Points,Faces);
        }
    }
    /// <summary>物が届くマスだけの表。上が下より低いマスには、まだ何も無い。</summary>
    private readonly struct Sheet {
        internal readonly int Left;
        internal readonly int Back;
        internal readonly int Columns;
        internal readonly int Rows;
        internal readonly (Fixed64 Bottom,Fixed64 Top,Fixed64 Thick)[]Found;
        internal Sheet(int Left,int Back,int Columns,int Rows){
            (this.Left,this.Back,this.Columns,this.Rows)=(Left,Back,Columns,Rows);
            this.Found=new (Fixed64 Bottom,Fixed64 Top,Fixed64 Thick)[Columns*Rows];
            Array.Fill(this.Found,(Of(long.MaxValue),Of(long.MinValue),default));
        }
    }
    /// <summary>三角形を、行と列で切り分ける。切った所の一番低い点と高い点が、そのマスで占める高さになる。面の下の体積を、面の向きの符号を付けて足すと、形の体積になる。</summary>
    /// <param name="Room">作業場所。始めの 3 つに、三角形の角を入れて渡す。</param>
    private static void Cut(Span<Fixed64Vector>Room,in Sheet Cells){
        var Rest=new Piece(Room[..(Most*2)]) { Count=3 };
        var Band=new Piece(Room.Slice(Most*2,Most*2));
        var Cell=Room.Slice(Most*4,Most);
        if(!Enter(ref Rest,Cell,true,Cells.Back,Cells.Rows,out var Row,out var LastRow)){ return; }
        for(;Row<=LastRow;Row++){
            Band.Count=Take(ref Rest,Band.Points,true,Row,Row==LastRow);
            if(Band.Count==0||!Enter(ref Band,Cell,false,Cells.Left,Cells.Columns,out var Column,out var LastColumn)){ continue; }
            for(;Column<=LastColumn;Column++){
                var Kept=Take(ref Band,Cell,false,Column,Column==LastColumn);
                if(Kept>0){ Add(Cell[..Kept],ref Cells.Found[(Row-Cells.Back)*Cells.Columns+Column-Cells.Left]); }
            }
        }
    }
    /// <summary>切っている途中の面。残りを書く場所を別に持ち、切るたびに入れ替える。</summary>
    private ref struct Piece(Span<Fixed64Vector>Room) {
        internal Span<Fixed64Vector>Points=Room[..Most];
        internal Span<Fixed64Vector>Spare=Room[Most..];
        internal int Count;
        /// <summary>線 <paramref name="Edge"/> より上（下）だけを残し、反対側を <paramref name="Result"/> へ書く。</summary>
        internal int Split(bool Rows,Fixed64 Edge,scoped Span<Fixed64Vector>Result,bool KeepAbove){
            int Taken;
            if(KeepAbove){ WaterPieces.Split(this.Points[..this.Count],Rows,Edge,Result,out Taken,this.Spare,out this.Count); }
            else{ WaterPieces.Split(this.Points[..this.Count],Rows,Edge,this.Spare,out this.Count,Result,out Taken); }
            var Written=this.Spare;
            this.Spare=this.Points;
            this.Points=Written;
            return Taken;
        }
    }
    /// <summary>三角形を 4 本の線で切ると、点は多くて 7 つになる。</summary>
    private const int Most=8;
    private static void Add(ReadOnlySpan<Fixed64Vector>Points,ref (Fixed64 Bottom,Fixed64 Top,Fixed64 Thick)Found){
        foreach(ref readonly var Point in Points){ (Found.Bottom,Found.Top)=(Min(Found.Bottom,Point.U),Max(Found.Top,Point.U)); }
        for(var Index=2;Index<Points.Length;Index++){
            var (Side,Next)=(Points[Index-1]-Points[0],Points[Index]-Points[0]);
            Found.Thick+=(Side.F*Next.R-Side.R*Next.F)*(Points[0].U+Points[Index-1].U+Points[Index].U)*Sixth;
        }
    }
    /// <summary>面が重なる行（列）の始めと終わりを求め、範囲の外へ出た部分を切り落とす。重ならなければ false。</summary>
    private static bool Enter(ref Piece Face,scoped Span<Fixed64Vector>Waste,bool Rows,int Start,int Size,out int First,out int Last){
        (First,Last)=Reach(Face.Points[..Face.Count],Rows);
        if(Last<Start||First>=Start+Size){ return false; }
        if(First<Start){
            Face.Split(Rows,Whole(Start),Waste,true);
            First=Start;
        }
        if(Last>=Start+Size){
            Last=Start+Size-1;
            Face.Split(Rows,Whole(Start+Size),Waste,false);
        }
        return Face.Count>0;
    }
    /// <summary>行（列）1 つ分を <paramref name="Result"/> へ取り出し、残りを <paramref name="Face"/> に残す。</summary>
    private static int Take(ref Piece Face,scoped Span<Fixed64Vector>Result,bool Rows,int Here,bool Last){
        if(Last){
            Face.Points[..Face.Count].CopyTo(Result);
            return Face.Count;
        }
        return Face.Split(Rows,Whole(Here+1),Result,true);
    }
    /// <summary>点の並びが重なる行（列）の、始めと終わり。</summary>
    private static (int First,int Last)Reach(ReadOnlySpan<Fixed64Vector>Points,bool Rows){
        var Low=Along(in Points[0],Rows);
        var High=Low;
        foreach(ref readonly var Point in Points){
            var Value=Along(in Point,Rows);
            (Low,High)=(Min(Low,Value),Max(High,Value));
        }
        // 境目にちょうど接する面は、内側のマスだけに入れる。薄い板でも、中心がある側のマスは必ず残す。
        var First=(Low+Sliver).Raw.Value>>32;
        var Last=(High-Sliver).Raw.Value>>32;
        if(Last<First){ First=Last=((Low+High)*OneHalf).Raw.Value>>32; }
        return ((int)First,(int)Last);
    }
    private static Fixed64 Along(in Fixed64Vector Point,bool Rows){
        if(Rows){ return Point.F; }
        return Point.R;
    }
    /// <summary>面を、線 <paramref name="Edge"/> で 2 つに分ける。書き込む先は、元の点の並びと重ならないこと。</summary>
    private static void Split(ReadOnlySpan<Fixed64Vector>Points,bool Rows,Fixed64 Edge,Span<Fixed64Vector>Below,out int BelowCount,Span<Fixed64Vector>Above,out int AboveCount){
        BelowCount=AboveCount=0;
        if(Points.Length==0){ return; }
        var Near=(Along(in Points[0],Rows)-Edge).Raw.Value;
        for(var Index=0;Index<Points.Length;Index++){
            ref readonly var Here=ref Points[Index];
            var After=Index+1;
            if(After==Points.Length){ After=0; }
            ref readonly var Next=ref Points[After];
            var Far=(Along(in Next,Rows)-Edge).Raw.Value;
            if(Near<=0){ Below[BelowCount++]=Here; }
            if(Near>=0){ Above[AboveCount++]=Here; }
            if(Near>0&&Far<0||Near<0&&Far>0){
                var Middle=Here+(Next-Here)*(Of(Near)/Of(Near-Far));
                Below[BelowCount++]=Middle;
                Above[AboveCount++]=Middle;
            }
            Near=Far;
        }
    }
}
