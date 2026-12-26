using System.Numerics;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>段差を落ちる水の、マス 1 つ分。</summary>
/// <param name="Along">落ちる向きと直角の方向での、マスの番号。</param>
/// <param name="Line">段差がある境目の番号。</param>
/// <param name="Height">落ちる高さ（m）。</param>
/// <param name="Flow">1 秒に落ちる量（m³）。</param>
/// <param name="Landing">落ちる先の場所（範囲の中心から）。</param>
internal readonly record struct WaterFall(int Side,int Line,int Along,float Height,float Flow,Vector3 Landing);
/// <summary>
/// 描く水面。水の計算の写し（float）だけから作り、計算へは何も書き戻さない。
/// マスごとに、中心と 4 つの角の点を持つ。角は、つながっている水面だけの平均にするので、段差の上と下の水面は混ざらない。
/// 段差を落ちる水には帯を足す。せき止める物がマスの一部だけを占める所では、物の輪郭でマスを切り、物の際まで水面を張る。
/// 点には、材質の計算（<c>.cgesurface</c>）が読む値を付ける。貼り位置 0 は範囲の中の場所（m）、貼り位置 1 は流れの速さ（m/s）、
/// 色は、赤が泡（0～1）、緑が深さ（m）、青が落ちる水なら 1、透明度が流れの速さ。
/// </summary>
internal sealed class WaterFlowSheet {
    /// <summary>これより浅い水（m）は描かない。</summary>
    private const float Thin=0.0015f;
    /// <summary>乾いた所の点を、地面からこれだけ下げる（m）。水際は、地面との交わりで斜めに切れる。</summary>
    private const float Sink=0.05f;
    /// <summary>重力の強さ（m/s²）。</summary>
    private static readonly float Strength=-GravityQuery.Visual.Y;
    private const int CellPoints=5;
    /// <summary>帯の点の数。落ちる向きに 4 段、横に 2 つ。物の輪郭で切った水面にも、同じ帯を使う。</summary>
    private const int StripRows=4;
    private const int StripPoints=StripRows*2;
    private const byte Dry=0;
    private const byte Wet=1;
    /// <summary>乾いていて、まわりの水より高い物が、一部だけを占めるマス。全部を占める物は、岸の地面と同じように扱う。</summary>
    private const byte Solid=2;
    /// <summary>角のまわりのマス。並びは -R-F、+R-F、-R+F、+R+F。マスから見た角も、同じ並びで数える。</summary>
    private struct Corner {
        internal float Height;
        /// <summary>まわりの、一番低い底。</summary>
        internal float Low;
        internal Vector2 Slope;
        internal Vector2 Flow;
        internal float Foam;
        internal float Depth;
        internal byte Count;
        /// <summary>段差で分かれた水面が集まっている。</summary>
        internal bool Split;
    }
    private WaterFlowPicture Picture;
    private readonly float[]Tops;
    private readonly byte[]Kinds;
    private readonly Corner[]Corners;
    /// <summary>マスから見た、4 つの角の高さ。水につながらない角は NaN。</summary>
    private readonly float[]Edges;
    /// <summary>水のある角が 1 つでもあり、水面を描くマス。</summary>
    private readonly bool[]Drawn;
    /// <summary>角の点。高さだけは、マスごとに決める。</summary>
    private readonly StageDynamicVertex[]Points;
    private readonly StageVertexExtra[]PointExtras;
    private readonly WaterFoam Foam;
    private float Step;
    private int Cells;
    private int Strips;
    private int CellCapacity;
    private int StripCapacity;
    private int DrawnCells;
    private int DrawnStrips;
    /// <summary>静まった水面を、もう描き終えている。</summary>
    private bool Settled;
    private ulong DrawnChange;
    private int DrawnOutlines=-1;
    /// <summary>物が一部だけを占めるマスの、物の外側。出っ張った形に分けてある。X は列、Y は行。</summary>
    private readonly Dictionary<int,List<Vector2[]>>Outsides=[];
    internal readonly int Columns;
    internal readonly int Rows;
    internal StageDynamicVertex[]Vertices { get;private set; }=[];
    internal StageVertexExtra[]Extras { get;private set; }=[];
    /// <summary>今の水面で、段差を落ちている水。</summary>
    internal List<WaterFall>Falls { get; }=[];
    internal WaterFlowSheet(WaterFlowPicture Picture){
        this.Picture=Picture;
        this.Columns=Picture.Columns;
        this.Rows=Picture.Rows;
        this.Tops=new float[this.Columns*this.Rows];
        this.Kinds=new byte[this.Columns*this.Rows];
        this.Corners=new Corner[(this.Columns+1)*(this.Rows+1)];
        this.Edges=new float[this.Tops.Length*4];
        this.Drawn=new bool[this.Tops.Length];
        this.Points=new StageDynamicVertex[this.Corners.Length];
        this.PointExtras=new StageVertexExtra[this.Corners.Length];
        this.Foam=new(this.Columns,this.Rows);
    }
    /// <summary>段差とみなす高さ。これより低い段は、斜めの水面でつなぐ。</summary>
    internal static float StepOf(WaterFlowPicture Picture)=>MathF.Max(0.12f,Picture.CellSize*0.6f);
    /// <summary>最初に渡す形。点の数を増やしたときにも渡し直す。</summary>
    internal StageMeshCreateInfo Mesh(){
        var Indices=new uint[(this.CellCapacity*4+this.StripCapacity*(StripRows-1)*2)*3];
        var Next=0;
        for(var Cell=0;Cell<this.CellCapacity;Cell++){
            var First=(uint)(Cell*CellPoints);
            // 中心（4 番）と、となり合う角 2 つ。上から見て、表が上を向く順に並べる。
            foreach(var Index in (ReadOnlySpan<uint>)[0,1,4,1,3,4,3,2,4,2,0,4]){ Indices[Next++]=First+Index; }
        }
        for(var Strip=0;Strip<this.StripCapacity;Strip++){
            var First=(uint)(this.CellCapacity*CellPoints+Strip*StripPoints);
            for(var Row=0u;Row<StripRows-1;Row++){
                foreach(var Index in (ReadOnlySpan<uint>)[0,1,2,1,3,2]){ Indices[Next++]=First+Row*2+Index; }
            }
        }
        return new(){
            Positions=[..this.Vertices.Select(static Vertex=>Vertex.Position)],Normals=[..this.Vertices.Select(static Vertex=>Vertex.Normal)],Tangents=[..this.Vertices.Select(static Vertex=>Vertex.Tangent)],
            Uvs=[..this.Vertices.Select(static Vertex=>Vertex.Uv)],Indices=Indices,
        };
    }
    /// <summary>今の水から、形を作り直す。</summary>
    /// <param name="Alpha">前のティック（0）と今のティック（1）の間のどこを描くか。</param>
    /// <param name="Resized">点の数が変わった。<see cref="Mesh"/> を渡し直す。</param>
    /// <returns>前に描いた形から変わっていなければ false。</returns>
    internal bool Update(WaterFlowPicture Picture,float Alpha,int TickRate,out bool Resized){
        Resized=false;
        this.Picture=Picture;
        this.Foam.Advance(Picture,this.Falls,TickRate);
        var Still=!Picture.Changing&&this.Foam.IsGone;
        if(Still&&this.Settled&&this.DrawnChange==Picture.ChangedTick){ return false; }
        this.Settled=Still;
        this.DrawnChange=Picture.ChangedTick;
        this.Step=StepOf(Picture);
        if(this.DrawnOutlines!=Picture.OutlinesVersion){
            this.DrawnOutlines=Picture.OutlinesVersion;
            WaterOutline.Cut(Picture,this.Outsides);
        }
        Read(Picture,Alpha,this.Tops,this.Kinds);
        foreach(var Cell in this.Outsides.Keys){
            if(this.Kinds[Cell]==Dry&&!this.Covered(Cell)){ this.Kinds[Cell]=Solid; }
        }
        this.ReadCorners();
        this.Cells=this.Strips=0;
        this.Falls.Clear();
        this.Count(out var CellCount,out var StripCount);
        if(CellCount>this.CellCapacity||StripCount>this.StripCapacity||this.CellCapacity==0){
            Resized=true;
            this.CellCapacity=Math.Max(this.CellCapacity,(int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(CellCount,64)));
            this.CellCapacity=Math.Min(this.CellCapacity,this.Columns*this.Rows);
            this.StripCapacity=Math.Max(this.StripCapacity,(int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(StripCount,32)));
            this.Vertices=new StageDynamicVertex[this.CellCapacity*CellPoints+this.StripCapacity*StripPoints];
            this.Extras=new StageVertexExtra[this.Vertices.Length];
            this.DrawnCells=this.CellCapacity;
            this.DrawnStrips=this.StripCapacity;
        }
        for(var Row=0;Row<this.Rows;Row++){
            for(var Column=0;Column<this.Columns;Column++){ this.WriteCell(Column,Row); }
        }
        this.Clear();
        return true;
    }
    /// <summary>角の高さだけを求める。</summary>
    internal static void Place(WaterFlowPicture Picture,float Alpha,Span<Vector3>Points){
        var Count=Picture.Columns*Picture.Rows;
        var (Tops,Kinds)=(new float[Count],new byte[Count]);
        Read(Picture,Alpha,Tops,Kinds);
        for(var Row=0;Row<=Picture.Rows;Row++){
            for(var Column=0;Column<=Picture.Columns;Column++){
                var Corner=CornerOf(Picture,Tops,Kinds,Column,Row);
                Points[Row*(Picture.Columns+1)+Column]=new((Column-Picture.Columns*0.5f)*Picture.CellSize,Corner.Height,(Row-Picture.Rows*0.5f)*Picture.CellSize);
            }
        }
    }
    private static void Read(WaterFlowPicture Picture,float Alpha,float[]Tops,byte[]Kinds){
        for(var Index=0;Index<Tops.Length;Index++){
            var Depth=Picture.PreviousValues[Index]+(Picture.DepthValues[Index]-Picture.PreviousValues[Index])*Alpha;
            Tops[Index]=Picture.BedValues[Index];
            Kinds[Index]=Dry;
            if(Depth>Thin){
                Tops[Index]+=Depth;
                Kinds[Index]=Wet;
            }
        }
    }
    /// <summary>まわりに、このマスの底より高い水面があるか。</summary>
    private bool Covered(int Cell){
        var (Row,Column)=Math.DivRem(Cell,this.Columns);
        for(var Back=Math.Max(Row-1,0);Back<=Math.Min(Row+1,this.Rows-1);Back++){
            for(var Left=Math.Max(Column-1,0);Left<=Math.Min(Column+1,this.Columns-1);Left++){
                var Near=Back*this.Columns+Left;
                if(this.Kinds[Near]==Wet&&this.Tops[Near]>this.Picture.BedValues[Cell]){ return true; }
            }
        }
        return false;
    }
    private static Corner CornerOf(WaterFlowPicture Picture,float[]Tops,byte[]Kinds,int Column,int Row){
        var Result=new Corner{ Low=float.MaxValue };
        var (Sum,HighestBed,LowestTop)=(0f,float.MinValue,float.MaxValue);
        for(var Back=Math.Max(Row-1,0);Back<=Math.Min(Row,Picture.Rows-1);Back++){
            for(var Left=Math.Max(Column-1,0);Left<=Math.Min(Column,Picture.Columns-1);Left++){
                var Index=Back*Picture.Columns+Left;
                Result.Low=MathF.Min(Result.Low,Picture.BedValues[Index]);
                if(Kinds[Index]==Solid){ continue; }
                LowestTop=MathF.Min(LowestTop,Tops[Index]);
                if(Kinds[Index]!=Wet){ continue; }
                Result.Count++;
                Sum+=Tops[Index];
                HighestBed=MathF.Max(HighestBed,Picture.BedValues[Index]);
            }
        }
        Result.Height=Result.Low-Sink;
        if(Result.Count==0){ return Result; }
        Result.Height=Sum/Result.Count;
        Result.Split=HighestBed-LowestTop>StepOf(Picture);
        return Result;
    }
    private void ReadCorners(){
        for(var Row=0;Row<=this.Rows;Row++){
            for(var Column=0;Column<=this.Columns;Column++){ this.Corners[Row*(this.Columns+1)+Column]=CornerOf(this.Picture,this.Tops,this.Kinds,Column,Row); }
        }
        // 水面の傾きは、水のあるマスだけから求める。水際の点を沈めた分で、面の向きを曲げない。
        for(var Row=0;Row<this.Rows;Row++){
            for(var Column=0;Column<this.Columns;Column++){
                var Cell=Row*this.Columns+Column;
                var Heights=this.Edges.AsSpan(Cell*4,4);
                this.Drawn[Cell]=this.HeightsOf(Column,Row,Heights);
                if(this.Kinds[Cell]!=Wet){ continue; }
                var Slope=SlopeOf(Heights,this.Picture.CellSize);
                var Flow=new Vector2(this.Picture.SpeedRValues[Cell],this.Picture.SpeedFValues[Cell]);
                for(var Index=0;Index<4;Index++){
                    ref var Corner=ref this.Corners[this.CornerIndex(Column,Row,Index)];
                    var Share=1f/Corner.Count;
                    Corner.Slope+=Slope*Share;
                    Corner.Flow+=Flow*Share;
                    Corner.Foam+=this.Foam.Values[Cell]*Share;
                    Corner.Depth+=this.Picture.DepthValues[Cell]*Share;
                }
            }
        }
        for(var Row=0;Row<=this.Rows;Row++){
            for(var Column=0;Column<=this.Columns;Column++){
                var Index=Row*(this.Columns+1)+Column;
                ref readonly var Corner=ref this.Corners[Index];
                (this.Points[Index],this.PointExtras[Index])=PointOf(new((Column-this.Columns*0.5f)*this.Picture.CellSize,Corner.Height,(Row-this.Rows*0.5f)*this.Picture.CellSize),Corner.Slope,Corner.Flow,Corner.Foam,Corner.Depth);
            }
        }
    }
    private static Vector2 SlopeOf(ReadOnlySpan<float>Heights,float CellSize)=>new((Heights[1]+Heights[3]-Heights[0]-Heights[2])/(2f*CellSize),(Heights[2]+Heights[3]-Heights[0]-Heights[1])/(2f*CellSize));
    private int CornerIndex(int Column,int Row,int Index)=>(Row+(Index>>1))*(this.Columns+1)+Column+(Index&1);
    /// <summary>マスから見た、4 つの角の高さ。水につながらない角には NaN を入れる。</summary>
    /// <returns>水のある角が 1 つも無ければ false。</returns>
    private bool HeightsOf(int Column,int Row,Span<float>Heights){
        var Any=false;
        for(var Index=0;Index<4;Index++){
            ref readonly var Corner=ref this.Corners[this.CornerIndex(Column,Row,Index)];
            Heights[Index]=float.NaN;
            if(Corner.Count==0){ continue; }
            if(!Corner.Split){ Heights[Index]=Corner.Height; }
            else if(this.TryJoin(Column,Row,Column+(Index&1),Row+(Index>>1),out var Height)){ Heights[Index]=Height; }
            Any|=!float.IsNaN(Heights[Index]);
        }
        return Any;
    }
    /// <summary>角のまわりのうち、このマスと段差で分かれていない水面の平均。</summary>
    private bool TryJoin(int Column,int Row,int CornerColumn,int CornerRow,out float Height){
        var Here=Row*this.Columns+Column;
        var (Sum,Count)=(0f,0);
        for(var Back=Math.Max(CornerRow-1,0);Back<=Math.Min(CornerRow,this.Rows-1);Back++){
            for(var Left=Math.Max(CornerColumn-1,0);Left<=Math.Min(CornerColumn,this.Columns-1);Left++){
                var Near=Back*this.Columns+Left;
                if(this.Kinds[Near]!=Wet||!this.Joined(Here,Near)){ continue; }
                Sum+=this.Tops[Near];
                Count++;
            }
        }
        Height=Sum/Math.Max(Count,1);
        return Count>0;
    }
    /// <param name="Near">水のあるマス。</param>
    private bool Joined(int Here,int Near){
        // 乾いた岸へは、水面を延ばして地面と交わらせる。乾いた低い所へは、落ちるだけでつながらない。
        if(this.Kinds[Here]!=Wet){ return this.Picture.BedValues[Near]-this.Tops[Here]<=this.Step; }
        return MathF.Max(this.Picture.BedValues[Here],this.Picture.BedValues[Near])-MathF.Min(this.Tops[Here],this.Tops[Near])<=this.Step;
    }
    /// <summary>描くマスと帯の数。</summary>
    private void Count(out int CellCount,out int StripCount){
        (CellCount,StripCount)=(0,0);
        for(var Row=0;Row<this.Rows;Row++){
            for(var Column=0;Column<this.Columns;Column++){
                var Cell=Row*this.Columns+Column;
                if(!this.Drawn[Cell]){ continue; }
                if(this.Kinds[Cell]==Solid){
                    StripCount+=this.Outsides[Cell].Count;
                    continue;
                }
                CellCount++;
                if(this.Kinds[Cell]!=Wet){ continue; }
                for(var Side=0;Side<4;Side++){
                    if(this.TryFall(Column,Row,Side,out _)){ StripCount++; }
                }
            }
        }
    }
    /// <summary>水のあるマスから、ある向きの隣へ、水が段差を落ちているか。</summary>
    /// <param name="Side">-R、+R、-F、+F。</param>
    private bool TryFall(int Column,int Row,int Side,out int Near){
        var (Beside,Along)=Side switch{ 0=>(Column-1,Row),1=>(Column+1,Row),2=>(Column,Row-1),_=>(Column,Row+1) };
        Near=Along*this.Columns+Beside;
        if((uint)Beside>=(uint)this.Columns||(uint)Along>=(uint)this.Rows){ return false; }
        var Here=Row*this.Columns+Column;
        return this.Picture.BedValues[Here]-this.Tops[Near]>this.Step&&this.SpeedToward(Here,Side)>0.02f;
    }
    private float SpeedToward(int Cell,int Side)=>Side switch{ 0=>-this.Picture.SpeedRValues[Cell],1=>this.Picture.SpeedRValues[Cell],2=>-this.Picture.SpeedFValues[Cell],_=>this.Picture.SpeedFValues[Cell] };
    private void WriteCell(int Column,int Row){
        var Cell=Row*this.Columns+Column;
        var Kind=this.Kinds[Cell];
        if(!this.Drawn[Cell]){ return; }
        var Heights=this.Edges.AsSpan(Cell*4,4);
        if(Kind==Solid){
            foreach(var Outside in this.Outsides[Cell]){ this.WriteOutside(Column,Row,Outside,Heights); }
            return;
        }
        var Picture=this.Picture;
        var Middle=this.Tops[Cell];
        if(Kind==Dry){
            var (Sum,Count)=(0f,0);
            foreach(var Height in Heights){
                if(!float.IsNaN(Height)){ (Sum,Count)=(Sum+Height,Count+1); }
            }
            // 岸では水平に延ばして地面と交わらせ、低い床では沈める。深いほど、交わる所は遠くなる。
            Middle=MathF.Min(Sum/Count,Picture.BedValues[Cell]-Sink);
            for(var Index=0;Index<4;Index++){
                if(float.IsNaN(Heights[Index])){ Heights[Index]=MathF.Min(Sum/Count,this.Corners[this.CornerIndex(Column,Row,Index)].Low-Sink); }
            }
        }
        var First=this.Cells++*CellPoints;
        var (Slope,Flow)=(default(Vector2),default(Vector2));
        var (Foam,Depth)=(0f,0f);
        for(var Index=0;Index<4;Index++){
            ref readonly var Corner=ref this.Corners[this.CornerIndex(Column,Row,Index)];
            this.WriteCorner(First+Index,this.CornerIndex(Column,Row,Index),Heights[Index]);
            if(Kind==Wet){ continue; }
            Slope+=Corner.Slope/4f;
            Flow+=Corner.Flow/4f;
            Foam+=Corner.Foam/4f;
            Depth+=Corner.Depth/4f;
        }
        if(Kind==Wet){
            Slope=SlopeOf(Heights,Picture.CellSize);
            Flow=new(Picture.SpeedRValues[Cell],Picture.SpeedFValues[Cell]);
            (Foam,Depth)=(this.Foam.Values[Cell],Picture.DepthValues[Cell]);
        }
        this.Write(First+4,new((Column+0.5f-this.Columns*0.5f)*Picture.CellSize,Middle,(Row+0.5f-this.Rows*0.5f)*Picture.CellSize),Slope,Flow,Foam,Depth);
        if(Kind!=Wet){ return; }
        for(var Side=0;Side<4;Side++){
            if(this.TryFall(Column,Row,Side,out var Near)){ this.WriteFall(Column,Row,Side,Near,Heights); }
        }
    }
    private void WriteCorner(int Index,int Corner,float Height){
        this.Vertices[Index]=this.Points[Corner];
        this.Vertices[Index].Position=this.Points[Corner].Position with{ Y=Height };
        this.Extras[Index]=this.PointExtras[Corner];
    }
    private void Write(int Index,Vector3 Place,Vector2 Slope,Vector2 Flow,float Foam,float Depth){
        (this.Vertices[Index],this.Extras[Index])=PointOf(Place,Slope,Flow,Foam,Depth);
    }
    private static (StageDynamicVertex,StageVertexExtra)PointOf(Vector3 Place,Vector2 Slope,Vector2 Flow,float Foam,float Depth)=>
        (new(Place,Vector3.Normalize(new(-Slope.X,1f,-Slope.Y)),new(Vector3.Normalize(new(1f,Slope.X,0f)),1f),new(Place.X,Place.Z)),new(){ Color=new(Foam,Depth,0f,Flow.Length()),Uv1=Flow });
    /// <summary>物の外側に残った所へ、水面を張る。水のあるマスにつながっていなければ、何も描かない。</summary>
    private void WriteOutside(int Column,int Row,Vector2[]Outside,ReadOnlySpan<float>Heights){
        // 輪郭の点のうち、マスの角にある点から、この側の水面の高さを決める。
        Span<int>Known=stackalloc int[StripPoints];
        var (Sum,Count,Mix)=(0f,0,default(Corner));
        for(var Index=0;Index<Outside.Length;Index++){
            Known[Index]=-1;
            for(var Corner=0;Corner<4;Corner++){
                if(float.IsNaN(Heights[Corner])||Vector2.DistanceSquared(Outside[Index],new(Column+(Corner&1),Row+(Corner>>1)))>1e-6f){ continue; }
                Known[Index]=Corner;
                ref readonly var Found=ref this.Corners[this.CornerIndex(Column,Row,Corner)];
                (Sum,Count)=(Sum+Heights[Corner],Count+1);
                (Mix.Slope,Mix.Flow,Mix.Foam,Mix.Depth)=(Mix.Slope+Found.Slope,Mix.Flow+Found.Flow,Mix.Foam+Found.Foam,Mix.Depth+Found.Depth);
            }
        }
        if(Count==0){ return; }
        var First=this.CellCapacity*CellPoints+this.Strips++*StripPoints;
        for(var Index=0;Index<StripPoints;Index++){
            // 輪郭の両側から交互に取ると、帯の三角形で埋まる。余った点は、最後の点に重ねる。
            var Turn=Math.Min(Index,Outside.Length-1);
            var Point=Turn/2+1;
            if((Turn&1)==0){ Point=(Outside.Length-Turn/2)%Outside.Length; }
            var Place=new Vector3((Outside[Point].X-this.Columns*0.5f)*this.Picture.CellSize,Sum/Count,(Outside[Point].Y-this.Rows*0.5f)*this.Picture.CellSize);
            if(Known[Point]<0){
                this.Write(First+Index,Place,Mix.Slope/Count,Mix.Flow/Count,Mix.Foam/Count,Mix.Depth/Count);
                continue;
            }
            this.WriteCorner(First+Index,this.CornerIndex(Column,Row,Known[Point]),Heights[Known[Point]]);
        }
    }
    private void WriteFall(int Column,int Row,int Side,int Near,ReadOnlySpan<float>Heights){
        // 辺の 2 つの角。この順に取ると、表が上（落ちる帯では外）を向く。
        var (Start,End)=Side switch{ 0=>(0,2),1=>(3,1),2=>(1,0),_=>(2,3) };
        var Cell=Row*this.Columns+Column;
        var Out=Side switch{ 0=>-Vector3.UnitX,1=>Vector3.UnitX,2=>-Vector3.UnitZ,_=>Vector3.UnitZ };
        // 縁に沿う向きと、縁の場所。
        var (Width,Line,Along)=(Vector3.UnitX,Row,Column);
        if(Side<2){ (Width,Line,Along)=(Vector3.UnitZ,Column,Row); }
        var Size=this.Picture.CellSize;
        Vector3 CornerPlace(int Index,float Height)=>new((Column+(Index&1)-this.Columns*0.5f)*Size,Height,(Row+(Index>>1)-this.Rows*0.5f)*Size);
        var (From,To)=(CornerPlace(Start,Heights[Start]),CornerPlace(End,Heights[End]));
        var First=this.CellCapacity*CellPoints+this.Strips++*StripPoints;
        ref readonly var StartCorner=ref this.Corners[this.CornerIndex(Column,Row,Start)];
        ref readonly var EndCorner=ref this.Corners[this.CornerIndex(Column,Row,End)];
        var Speed=this.SpeedToward(Cell,Side);
        for(var Edge=0;Edge<2;Edge++){
            var (Top,Foam,Index)=(From,StartCorner.Foam,Start);
            if(Edge==1){ (Top,Foam,Index)=(To,EndCorner.Foam,End); }
            var (Thrown,Landing)=this.EdgeOf(Column,Row,Side,Index,Speed,this.Tops[Near]);
            // 縁を離れた水は、流れの速さのまま、放物線を描いて落ちる。
            var Longest=FallTime(Top.Y-Landing);
            for(var Step=0;Step<StripRows;Step++){
                var Time=Longest*Step/(StripRows-1);
                var Fallen=0.5f*Strength*Time*Time;
                var Place=Top+Out*(Thrown*Time);
                Place.Y=MathF.Max(Top.Y-Fallen,MathF.Min(Landing,Top.Y));
                var Tilt=Vector3.Normalize(Out*(Strength*Time+1e-3f)+Vector3.UnitY*Thrown);
                this.Vertices[First+Step*2+Edge]=new(Place,Tilt,new(Vector3.Normalize(To-From),1f),new(Vector3.Dot(Top,Width),Fallen));
                this.Extras[First+Step*2+Edge]=new(){ Color=new(Math.Clamp(Foam+Step/(StripRows-1f)*0.8f,0f,1f),this.Picture.DepthValues[Cell],1f,Speed),Uv1=new(0f,Strength*Time) };
            }
        }
        var Height=(From.Y+To.Y)*0.5f-this.Tops[Near];
        var Middle=(From+To)*0.5f+Out*(ThrownAt(Speed)*FallTime(Height));
        this.Falls.Add(new(Side,Line,Along,Height,this.Picture.DepthValues[Cell]*Speed*Size,Middle with{ Y=this.Tops[Near] }));
    }
    private static float FallTime(float Height)=>MathF.Sqrt(2f*MathF.Max(Height,0f)/Strength);
    private static float ThrownAt(float Speed)=>Math.Clamp(Speed,0.3f,4f);
    /// <summary>帯の端の、飛び出す速さと着く高さ。となりのマスも同じ向きに落ちていれば、2 つの平均にして、帯をぴったりつなぐ。</summary>
    /// <param name="Corner">端にある、マスの角の番号。</param>
    private (float Thrown,float Landing)EdgeOf(int Column,int Row,int Side,int Corner,float Speed,float Landing){
        if(Side<2){ Row+=(Corner>>1)*2-1; }
        else{ Column+=(Corner&1)*2-1; }
        if((uint)Column>=(uint)this.Columns||(uint)Row>=(uint)this.Rows||this.Kinds[Row*this.Columns+Column]!=Wet||!this.TryFall(Column,Row,Side,out var Near)){ return (ThrownAt(Speed),Landing); }
        return (ThrownAt((Speed+this.SpeedToward(Row*this.Columns+Column,Side))*0.5f),(Landing+this.Tops[Near])*0.5f);
    }
    /// <summary>前に使って、今は使わない点を、1 か所へつぶす。</summary>
    private void Clear(){
        var Nowhere=default(StageDynamicVertex)! with{ Normal=Vector3.UnitY,Tangent=new(1f,0f,0f,1f) };
        if(this.Cells>0){ Nowhere=this.Vertices[0]; }
        this.Vertices.AsSpan(this.Cells*CellPoints,Math.Max(this.DrawnCells-this.Cells,0)*CellPoints).Fill(Nowhere);
        this.Vertices.AsSpan(this.CellCapacity*CellPoints+this.Strips*StripPoints,Math.Max(this.DrawnStrips-this.Strips,0)*StripPoints).Fill(Nowhere);
        (this.DrawnCells,this.DrawnStrips)=(this.Cells,this.Strips);
    }
}
/// <summary>物を真上から見た輪郭で、水のマスを切る。輪郭はどれも出っ張った形で、上から見て +R から +F へ回る順に並ぶ。</summary>
internal static class WaterOutline {
    /// <summary>これより小さい所は無いとみなす（マスの面積が 1）。</summary>
    private const float Speck=1e-4f;
    /// <summary>1 つの所の点の数の上限。</summary>
    private const int Most=8;
    /// <summary>点を全部囲む、一番小さい輪郭。</summary>
    internal static Vector2[]Around(Vector2[]Points){
        Array.Sort(Points,static(Left,Right)=>(Left.X,Left.Y).CompareTo((Right.X,Right.Y)));
        List<Vector2>Found=[];
        for(var Way=0;Way<2;Way++){
            var First=Found.Count;
            foreach(var Point in Points){
                while(Found.Count>First+1&&Cross(Found[^2],Found[^1],Point)<=0f){ Found.RemoveAt(Found.Count-1); }
                Found.Add(Point);
            }
            Found.RemoveAt(Found.Count-1);
            Array.Reverse(Points);
        }
        return [..Found];
    }
    /// <summary>物が一部だけを占めるマスについて、物の外側を求める。物が全部を占めるマスは入れない。</summary>
    internal static void Cut(WaterFlowPicture Picture,Dictionary<int,List<Vector2[]>>Outsides){
        Outsides.Clear();
        HashSet<int>Full=[];
        foreach(var Outline in Picture.Outlines){
            if(Outline.Length<3){ continue; }
            var (Low,High)=(Outline.Aggregate(Vector2.Min),Outline.Aggregate(Vector2.Max));
            for(var Row=Math.Max((int)MathF.Floor(Low.Y),0);Row<=Math.Min((int)MathF.Floor(High.Y),Picture.Rows-1);Row++){
                for(var Column=Math.Max((int)MathF.Floor(Low.X),0);Column<=Math.Min((int)MathF.Floor(High.X),Picture.Columns-1);Column++){
                    var Cell=Row*Picture.Columns+Column;
                    if(Full.Contains(Cell)){ continue; }
                    Vector2[]Square=[new(Column,Row),new(Column+1,Row),new(Column+1,Row+1),new(Column,Row+1)];
                    if(!Outsides.TryGetValue(Cell,out var Left)){ Left=[Square]; }
                    List<Vector2[]>Kept=[];
                    foreach(var Part in Left){ Remove(Part,Outline,Kept); }
                    if(Kept.Count==0){
                        Full.Add(Cell);
                        Outsides.Remove(Cell);
                    // 輪郭が触れていないマスは、切らない。
                    }else if(Kept.Sum(Area)<Left.Sum(Area)-Speck){ Outsides[Cell]=Kept; }
                }
            }
        }
    }
    /// <summary>輪郭の辺ごとに、外側を切り取っていく。最後に残った所が、物の中になる。</summary>
    private static void Remove(Vector2[]Part,Vector2[]Outline,List<Vector2[]>Kept){
        for(var Index=0;Index<Outline.Length;Index++){
            var (From,To)=(Outline[Index],Outline[(Index+1)%Outline.Length]);
            var Outside=Half(Part,To,From);
            if(Area(Outside)>Speck){ Kept.Add(Outside); }
            Part=Half(Part,From,To);
            if(Area(Part)<=Speck){ return; }
        }
    }
    /// <summary>線の左側（+R から +F へ回る側）に残る所。</summary>
    private static Vector2[]Half(Vector2[]Part,Vector2 From,Vector2 To){
        List<Vector2>Found=[];
        for(var Index=0;Index<Part.Length;Index++){
            var (Here,Next)=(Part[Index],Part[(Index+1)%Part.Length]);
            var (Side,NextSide)=(Cross(From,To,Here),Cross(From,To,Next));
            if(Side>=0f){ Found.Add(Here); }
            if(Side>0f&&NextSide<0f||Side<0f&&NextSide>0f){ Found.Add(Here+(Next-Here)*(Side/(Side-NextSide))); }
        }
        // 角がとても多い形では、はみ出した点を捨てる。
        return [..Found.Take(Most)];
    }
    private static float Area(Vector2[]Part){
        var Sum=0f;
        for(var Index=2;Index<Part.Length;Index++){ Sum+=Cross(Part[0],Part[Index-1],Part[Index]); }
        return Sum*0.5f;
    }
    private static float Cross(Vector2 From,Vector2 To,Vector2 Point)=>(To.X-From.X)*(Point.Y-From.Y)-(To.Y-From.Y)*(Point.X-From.X);
}
/// <summary>水面の泡の量（0～1）。見た目だけに使い、保存しない。流れがぶつかる所と、水が落ちる所で増え、流れに乗って運ばれ、やがて消える。</summary>
internal sealed class WaterFoam(int Columns,int Rows) {
    /// <summary>泡が消える速さ（1 秒あたり）。</summary>
    private const float Fading=0.7f;
    private float[]Before=new float[Columns*Rows];
    private ulong Tick;
    internal float[]Values { get;private set; }=new float[Columns*Rows];
    internal bool IsGone { get;private set; }=true;
    internal void Advance(WaterFlowPicture Picture,List<WaterFall>Falls,int TickRate){
        if(Picture.Tick==this.Tick){ return; }
        var Seconds=Math.Clamp((float)(Picture.Tick-Math.Min(this.Tick,Picture.Tick))/TickRate,1f/TickRate,0.1f);
        this.Tick=Picture.Tick;
        if(this.IsGone&&!Picture.Changing){ return; }
        (this.Before,this.Values)=(this.Values,this.Before);
        var (SpeedR,SpeedF,Depth)=(Picture.SpeedRValues,Picture.SpeedFValues,Picture.DepthValues);
        var Shift=Seconds/Picture.CellSize;
        var Kept=MathF.Exp(-Fading*Seconds);
        var Most=0f;
        for(var Row=0;Row<Rows;Row++){
            for(var Column=0;Column<Columns;Column++){
                var Cell=Row*Columns+Column;
                this.Values[Cell]=0f;
                if(Depth[Cell]<0.004f){ continue; }
                var Foam=this.Sample(Column-SpeedR[Cell]*Shift,Row-SpeedF[Cell]*Shift)*Kept;
                // 流れが集まる速さ（1 秒あたり）。水位が急に上がる所で、水が砕けて白くなる。
                var Meeting=0f;
                if(Column>0&&Column<Columns-1&&Depth[Cell-1]>0.004f&&Depth[Cell+1]>0.004f){ Meeting+=SpeedR[Cell-1]-SpeedR[Cell+1]; }
                if(Row>0&&Row<Rows-1&&Depth[Cell-Columns]>0.004f&&Depth[Cell+Columns]>0.004f){ Meeting+=SpeedF[Cell-Columns]-SpeedF[Cell+Columns]; }
                Foam+=MathF.Max(Meeting/(2f*Picture.CellSize)-1f,0f)*Seconds;
                this.Values[Cell]=MathF.Min(Foam,1f);
                Most=MathF.Max(Most,Foam);
            }
        }
        foreach(var Fall in Falls){
            var Column=Math.Clamp((int)MathF.Floor(Fall.Landing.X/Picture.CellSize+Columns*0.5f),0,Columns-1);
            var Row=Math.Clamp((int)MathF.Floor(Fall.Landing.Z/Picture.CellSize+Rows*0.5f),0,Rows-1);
            ref var Foam=ref this.Values[Row*Columns+Column];
            // 落ちる水の勢い（1 m あたりの流量 × 落ちる高さ）に比べて増える。
            Foam=MathF.Min(Foam+Fall.Flow/Picture.CellSize*Fall.Height*30f*Seconds,1f);
            Most=MathF.Max(Most,Foam);
        }
        this.IsGone=Most<0.004f;
        if(this.IsGone){ Array.Clear(this.Values); }
    }
    private float Sample(float Column,float Row){
        Column=Math.Clamp(Column,0f,Columns-1.001f);
        Row=Math.Clamp(Row,0f,Rows-1.001f);
        var (Left,Back)=((int)Column,(int)Row);
        var (Across,Along)=(Column-Left,Row-Back);
        var First=Back*Columns+Left;
        return float.Lerp(float.Lerp(this.Before[First],this.Before[First+1],Across),float.Lerp(this.Before[First+Columns],this.Before[First+Columns+1],Across),Along);
    }
}
/// <summary>描いている水面。</summary>
[EngineService]
public sealed class WaterFlowSheets {
    internal readonly Dictionary<Entity,(WaterFlowSheet Sheet,WaterFlowSpray Spray)>Sheets=[];
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(GpuEffectsBegin))]
[RunsBefore(typeof(GpuEffectsSubmit))]
[RunsBefore(typeof(TransformSync))]
internal struct WaterFlowView:ISystem {
    public void Update(Entity Entity,in Transform Transform,in WaterFlow Water,WaterFlows Flows,WaterFlowSheets Views,GpuEffectCollector Effects,EngineHost Host,ref State State){
        if(Host.Roster is not{ } Roster||Host.Renderer is not{ } Renderer){ return; }
        if(!Flows.TryRead(Entity,out var Picture)){
            Views.Sheets.Remove(Entity);
            return;
        }
        if(!Views.Sheets.TryGetValue(Entity,out var View)||View.Sheet.Columns!=Picture.Columns||View.Sheet.Rows!=Picture.Rows){ View=(new(Picture),new()); }
        if(View.Sheet.Update(Picture,State.InterpolationAlpha,State.FixedTickRate,out var Resized)){
            if(Resized&&!Roster.SetGeneratedMesh(Entity,in Transform,View.Sheet.Mesh(),Host,ref State)){ return; }
            Roster.SetGeneratedVertices(Entity,View.Sheet.Vertices,Renderer,View.Sheet.Extras);
        }
        Views.Sheets[Entity]=View;
        View.Spray.Update(Entity,View.Sheet.Falls,Picture.CellSize,Effects,Host,ref State);
    }
}
