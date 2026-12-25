using System.Numerics;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Effects;

/// <summary>この刻みの、水の広がり 1 つ。+R と +F に並んだますごとに、水面の高さ、深さ、速さを持つ。</summary>
/// <param name="Corner">先頭のますの真ん中の場所。高さは、どれもここから測る。</param>
/// <param name="CellSize">ますの大きさ（m）。</param>
/// <param name="Surface">水面の高さ（m）。+R の並びが先に進む。</param>
/// <param name="Depth">水の深さ（m）。0 なら水がない。</param>
public sealed class EffectWater(Logical.Vector3 Corner,float CellSize,int Columns,int Rows,float[]Surface,float[]Depth,float[]SpeedR,float[]SpeedF) {
    public Logical.Vector3 Corner { get; }=Corner;
    public float CellSize { get; }=CellSize;
    public int Columns { get; }=Columns;
    public int Rows { get; }=Rows;
    public float[]Surface { get; }=Surface;
    public float[]Depth { get; }=Depth;
    public float[]SpeedR { get; }=SpeedR;
    public float[]SpeedF { get; }=SpeedF;
    internal bool IsValid=>this.CellSize>0f&&this.Columns>1&&this.Rows>1&&new[]{ this.Surface,this.Depth,this.SpeedR,this.SpeedF }.All(Item=>Item.Length>=this.Columns*this.Rows);
}

/// <summary>ある場所の水。</summary>
public struct WaterPoint {
    /// <summary>粒の場所と同じ測り方での、水面の高さ（m）。</summary>
    public float Height;
    /// <summary>水の深さ（m）。0 なら水がない。</summary>
    public float Depth;
    /// <summary>流れの速さ（m/s）。</summary>
    public Vector3 Velocity;
}

/// <summary>水が落ちて、下の水や地面を打つ所。</summary>
public struct WaterFall {
    /// <summary>打つ場所。</summary>
    public Vector3 Position;
    /// <summary>打つときの水の速さ（m/s）。</summary>
    public Vector3 Velocity;
    /// <summary>落ちた高さ（m）。0 なら、近くに落ちる水がない。</summary>
    public float Drop;
}

/// <summary>
/// 粒が読む、近くの水。水面にぶつけたり、流れに乗せたり、滝の下からしぶきを出したりするために使う。
/// しぶきの場所は、となりのますとの段差と流れから、CPU が刻みごとに見つける。
/// </summary>
public readonly struct WaterField(EffectTable Table):IEffectSource {
    /// <summary>写すますの数（1 辺）。広いときは、間を飛ばす。</summary>
    private const int MaximumSide=64;
    /// <summary>滝の下の場所の数。落ちる水の量に比例して選ぶので、同じ場所が何度も入る。</summary>
    private const int Falls=64;
    private const float LeastDepth=0.01f;
    private const uint HeaderWords=7u;
    private const uint FallWords=7u;
    private const uint CellsWord=HeaderWords+(uint)Falls*FallWords;
    private const uint CellWords=4u;
    private readonly EffectTable Table=Table;

    public static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last){
        EffectWater?Chosen=null;
        var Corner=Vector3.Zero;
        var Least=MathF.Max(Near.Reach,0f);
        foreach(var Water in Scene.Waters){
            if(!Water.IsValid||!(Water.Corner-Near.Frame.Anchor).TryToSingle(out var Place)){ continue; }
            var End=Place+new Vector3((Water.Columns-1)*Water.CellSize,0f,(Water.Rows-1)*Water.CellSize);
            var Close=Vector3.Clamp(Near.Frame.Origin,Place,End) with{ Y=Near.Frame.Origin.Y };
            var Away=Vector3.Distance(Close,Near.Frame.Origin);
            if(Away<=Least&&(Chosen is null||Away<Least)){ (Chosen,Corner,Least)=(Water,Place,Away); }
        }
        if(Chosen is null){ return []; }
        var Reach=MathF.Max(Near.Reach,Chosen.CellSize);
        var (FirstColumn,Columns)=Range(Near.Frame.Origin.X-Corner.X,Reach,Chosen.CellSize,Chosen.Columns);
        var (FirstRow,Rows)=Range(Near.Frame.Origin.Z-Corner.Z,Reach,Chosen.CellSize,Chosen.Rows);
        var Skip=(Math.Max(Columns,Rows)+MaximumSide-1)/MaximumSide;
        var Across=Math.Max((Columns+Skip-1)/Skip,2);
        var Along=Math.Max((Rows+Skip-1)/Skip,2);
        var Words=new uint[CellsWord+(uint)(Across*Along)*CellWords];
        var Writer=new EffectWriter(Words);
        Writer.Write(Across);
        Writer.Write(Along);
        Writer.Write(Corner+new Vector3(FirstColumn*Chosen.CellSize,0f,FirstRow*Chosen.CellSize));
        Writer.Write(Skip*Chosen.CellSize);
        var Spots=FindFalls(Chosen,Corner,FirstColumn,Columns,FirstRow,Rows);
        Writer.Write(Spots.Length);
        foreach(var Spot in Spots){
            Writer.Write(Spot.Position);
            Writer.Write(Spot.Velocity);
            Writer.Write(Spot.Drop);
        }
        var Cells=new EffectWriter(Words.AsSpan((int)CellsWord));
        for(var Row=0;Row<Along;Row++){
            for(var Column=0;Column<Across;Column++){
                var At=Math.Min(FirstRow+Row*Skip,Chosen.Rows-1)*Chosen.Columns+Math.Min(FirstColumn+Column*Skip,Chosen.Columns-1);
                Cells.Write(Chosen.Surface[At]);
                Cells.Write(MathF.Max(Chosen.Depth[At],0f));
                Cells.Write(Chosen.SpeedR[At]);
                Cells.Write(Chosen.SpeedF[At]);
            }
        }
        if(Words.AsSpan().SequenceEqual(Last)){ return Last; }
        return Words;
    }
    private static (int First,int Count)Range(float Middle,float Reach,float Cell,int Cells){
        var First=(int)Math.Clamp(MathF.Floor((Middle-Reach)/Cell),0f,Cells-2f);
        var Last=(int)Math.Clamp(MathF.Ceiling((Middle+Reach)/Cell),First+1f,Cells-1f);
        return (First,Last-First+1);
    }
    private static WaterFall[]FindFalls(EffectWater Water,Vector3 Corner,int FirstColumn,int Columns,int FirstRow,int Rows){
        List<(WaterFall Fall,float Amount)>Found=[];
        var Total=0f;
        for(var Row=FirstRow;Row<FirstRow+Rows;Row++){
            for(var Column=FirstColumn;Column<FirstColumn+Columns;Column++){
                var From=Row*Water.Columns+Column;
                if(!(Water.Depth[From]>LeastDepth)){ continue; }
                foreach(var (AcrossR,AcrossF) in new[]{ (1,0),(-1,0),(0,1),(0,-1) }){
                    var (C,R)=(Column+AcrossR,Row+AcrossF);
                    if(C<0||R<0||C>=Water.Columns||R>=Water.Rows){ continue; }
                    var To=R*Water.Columns+C;
                    // 上の水の底より下に、下の水面がある所だけが滝になる。ゆるい坂は入れない。
                    var Drop=Water.Surface[From]-Water.Depth[From]-Water.Surface[To];
                    var Outward=Water.SpeedR[From]*AcrossR+Water.SpeedF[From]*AcrossF;
                    if(!(Drop>Water.CellSize*0.5f)||!(Outward>0f)){ continue; }
                    var Amount=Water.Depth[From]*Outward*Drop;
                    Total+=Amount;
                    Found.Add((new(){
                        Position=Corner+new Vector3(C*Water.CellSize,Water.Surface[To],R*Water.CellSize),
                        Velocity=new(Water.SpeedR[From],-MathF.Sqrt(-2f*GravityQuery.Visual.Y*Drop),Water.SpeedF[From]),Drop=Drop
                    },Amount));
                }
            }
        }
        if(!(Total>0f)||!float.IsFinite(Total)){ return []; }
        var Result=new WaterFall[Falls];
        var (At,Passed)=(0,Found[0].Amount);
        for(var Index=0;Index<Falls;Index++){
            while(At+1<Found.Count&&Passed<(Index+0.5f)/Falls*Total){ Passed+=Found[++At].Amount; }
            Result[Index]=Found[At].Fall;
        }
        return Result;
    }

    /// <summary>粒の真上か真下の水。範囲の外では、深さが 0 になる。</summary>
    public readonly WaterPoint At(Vector3 Position){
        var Result=default(WaterPoint);
        if(this.Table.IsEmpty()){ return Result; }
        var Columns=this.Table.Word(0u);
        var Rows=this.Table.Word(1u);
        var Corner=this.Table.Vector(2u);
        var PerCell=1f/this.Table.Number(5u);
        var X=(Position.X-Corner.X)*PerCell;
        var Z=(Position.Z-Corner.Z)*PerCell;
        if(!(X>=0f&&Z>=0f&&X<=Columns-1u&&Z<=Rows-1u)){ return Result; }
        var Column=Math.Min((uint)X,Columns-2u);
        var Row=Math.Min((uint)Z,Rows-2u);
        var Right=X-Column;
        var Front=Z-Row;
        var At=CellsWord+(Row*Columns+Column)*CellWords;
        this.Add(At,(1f-Right)*(1f-Front),ref Result);
        this.Add(At+CellWords,Right*(1f-Front),ref Result);
        this.Add(At+Columns*CellWords,(1f-Right)*Front,ref Result);
        this.Add(At+Columns*CellWords+CellWords,Right*Front,ref Result);
        Result.Height+=Corner.Y;
        return Result;
    }
    private readonly void Add(uint At,float Weight,ref WaterPoint Result){
        Result.Height+=this.Table.Number(At)*Weight;
        Result.Depth+=this.Table.Number(At+1u)*Weight;
        Result.Velocity+=new Vector3(this.Table.Number(At+2u),0f,this.Table.Number(At+3u))*Weight;
    }
    /// <summary>水が落ちている所を、落ちる量に比例して 1 つ選ぶ。</summary>
    public readonly WaterFall Fall(ref EffectRandom Random){
        var Result=default(WaterFall);
        if(this.Table.IsEmpty()){ return Result; }
        var Count=this.Table.Word(6u);
        var Pick=Random.Unit();
        if(Count==0u){ return Result; }
        var At=HeaderWords+Math.Min((uint)(Pick*Count),Count-1u)*FallWords;
        Result.Position=this.Table.Vector(At);
        Result.Velocity=this.Table.Vector(At+3u);
        Result.Drop=this.Table.Number(At+6u);
        return Result;
    }
}
