using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// <see cref="SceneSurface"/> が読む語を集める。近くを 1 辺 <see cref="Side"/> 個のますに分け、ますごとに、近い形の一覧を作る。
/// 粒は自分のますの一覧だけを調べるので、形が多い場面でも計算が増えにくい。
/// </summary>
internal static class SceneShapes {
    internal const uint Triangle=0u;
    internal const uint Box=1u;
    internal const uint Capsule=2u;
    /// <summary>ますの数（1 辺）。</summary>
    internal const uint Side=8u;
    /// <summary>地面の高さを調べる間隔の数（1 辺）。</summary>
    internal const uint GroundSteps=32u;
    /// <summary>これより低い高さは「地面がない」。</summary>
    internal const float NoGround=-1e8f;
    internal const float Nothing=1e8f;
    // 語の並び。見出し、ますごとの一覧の始まり、地面の高さ、形、一覧の順。
    internal const uint CornerWord=0u;
    internal const uint PerCellWord=3u;
    internal const uint MarginWord=4u;
    internal const uint HasGroundWord=5u;
    internal const uint PerStepWord=6u;
    /// <summary>地面を調べたときの、地形の版。</summary>
    private const uint GroundVersionWord=7u;
    internal const uint ListsWord=8u;
    internal const uint GroundWord=ListsWord+Side*Side*Side+1u;
    private const uint PiecesWord=GroundWord+(GroundSteps+1u)*(GroundSteps+1u);
    /// <summary>形 1 つの語。種類、中心か 1 番目の角、向き、大きさ、速さ。</summary>
    private const int PieceWords=14;
    /// <summary>集める形の上限。超えたら、置いた物に近い物を残す。</summary>
    internal const uint MaximumPieces=1024u;
    private const float LeastReach=0.5f;
    private const float MostReach=200f;

    internal static float SignOf(float Value){
        if(Value<0f){ return -1f; }
        return 1f;
    }
    /// <summary>四元数で回す。</summary>
    internal static Vector3 Turn(Vector3 Value,Vector3 Axis,float W)=>Value+Vector3.Cross(Axis,Vector3.Cross(Axis,Value)+Value*W)*2f;
    internal static Vector3 ClosestOnTriangle(Vector3 Point,Vector3 A,Vector3 B,Vector3 C){
        var Normal=Vector3.Cross(B-A,C-A);
        if(Vector3.Dot(Vector3.Cross(B-A,Point-A),Normal)>=0f&&Vector3.Dot(Vector3.Cross(C-B,Point-B),Normal)>=0f&&Vector3.Dot(Vector3.Cross(A-C,Point-C),Normal)>=0f){
            return Point-Normal*(Vector3.Dot(Point-A,Normal)/MathF.Max(Vector3.Dot(Normal,Normal),1e-30f));
        }
        var Best=ClosestOnEdge(Point,A,B);
        var Second=ClosestOnEdge(Point,B,C);
        var Third=ClosestOnEdge(Point,C,A);
        if(Vector3.DistanceSquared(Point,Second)<Vector3.DistanceSquared(Point,Best)){ Best=Second; }
        if(Vector3.DistanceSquared(Point,Third)<Vector3.DistanceSquared(Point,Best)){ Best=Third; }
        return Best;
    }
    private static Vector3 ClosestOnEdge(Vector3 Point,Vector3 A,Vector3 B){
        var Along=B-A;
        return A+Along*Math.Clamp(Vector3.Dot(Point-A,Along)/MathF.Max(Vector3.Dot(Along,Along),1e-30f),0f,1f);
    }

    internal static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last){
        var Reach=LeastReach;
        if(Near.Reach>Reach){ Reach=MathF.Min(Near.Reach,MostReach); }
        var Cell=2f*Reach/Side;
        // 範囲を、ますの大きさごとに動かす。置いた物が少し動いただけなら、同じ語のままで済む。
        var Corner=new Vector3(MathF.Round(Near.Frame.Origin.X/Cell),MathF.Round(Near.Frame.Origin.Y/Cell),MathF.Round(Near.Frame.Origin.Z/Cell))*Cell-new Vector3(Reach);
        var Middle=Corner+new Vector3(Reach);
        // ますの半分より速く動く粒は、薄い形を通り抜けることがある。
        var Margin=Cell*0.5f;
        List<EffectPiece>Pieces=[];
        if(Scene.Surroundings is not { } Around){ return []; }
        if(TryPlace(Corner-new Vector3(Margin),in Near,out var From)&&TryPlace(Middle*2f-Corner+new Vector3(Margin),in Near,out var To)){ Around.Collect(Near.Entity,Near.Frame.Anchor,From,To,Pieces); }
        var Heights=Array.Empty<float>();
        if(Around.GroundVersion!=0){ Heights=Sample(Around,in Near,Corner,2f*Reach/GroundSteps,Last); }
        if(Pieces.Count==0&&Heights.Length==0){ return []; }
        if(Pieces.Count>MaximumPieces){
            var Origin=Near.Frame.Origin;
            Pieces=[..Pieces.OrderBy(Item=>Item.DistanceTo(Origin)).Take((int)MaximumPieces)];
        }

        var Lists=new List<uint>[Side*Side*Side];
        for(var Index=0;Index<Pieces.Count;Index++){
            var (Low,High)=Pieces[Index].Bounds();
            var First=Vector3.Clamp((Low-Corner-new Vector3(Margin))/Cell,Vector3.Zero,new(Side-1f));
            var End=Vector3.Clamp((High-Corner+new Vector3(Margin))/Cell,Vector3.Zero,new(Side-1f));
            for(var Z=(int)First.Z;Z<=(int)End.Z;Z++){
                for(var Y=(int)First.Y;Y<=(int)End.Y;Y++){
                    for(var X=(int)First.X;X<=(int)End.X;X++){ (Lists[X+(int)Side*(Y+(int)Side*Z)]??=[]).Add(PiecesWord+(uint)(Index*PieceWords)); }
                }
            }
        }
        var At=PiecesWord+(uint)(Pieces.Count*PieceWords);
        var Words=new uint[At+Lists.Sum(static List=>List?.Count??0)];
        var Header=new EffectWriter(Words);
        Header.Write(Corner);
        Header.Write(1f/Cell);
        Header.Write(Margin);
        Header.Write(Heights.Length>0);
        Header.Write(1f/(2f*Reach/GroundSteps));
        Header.Write(Around.GroundVersion);
        for(var Index=0;Index<Lists.Length;Index++){
            Words[ListsWord+(uint)Index]=At;
            if(Lists[Index] is not { } List){ continue; }
            List.CopyTo(Words,(int)At);
            At+=(uint)List.Count;
        }
        Words[ListsWord+(uint)Lists.Length]=At;
        for(var Index=0;Index<Heights.Length;Index++){ Words[GroundWord+(uint)Index]=BitConverter.SingleToUInt32Bits(Heights[Index]); }
        for(var Index=0;Index<Pieces.Count;Index++){ Pieces[Index].Write(Words.AsSpan((int)PiecesWord+Index*PieceWords,PieceWords)); }
        if(Words.AsSpan().SequenceEqual(Last)){ return Last; }
        return Words;
    }

    private static bool TryPlace(Vector3 Offset,in EffectNear Near,out Logical.Vector3 Place){
        Place=default;
        if(!LogicalScalar.TryFromSingle(Offset.X,out var R)||!LogicalScalar.TryFromSingle(Offset.Y,out var U)||!LogicalScalar.TryFromSingle(Offset.Z,out var F)){ return false; }
        Place=Near.Frame.Anchor+new Logical.Vector3(R,U,F);
        return true;
    }
    /// <summary>地面の高さを、同じ間隔で調べる。どこにも地面がなければ空。</summary>
    private static float[]Sample(IEffectSurroundings Around,in EffectNear Near,Vector3 Corner,float Step,uint[]Last){
        if(Last.Length>0&&Last[HasGroundWord]!=0u&&Last[GroundVersionWord]==(uint)Around.GroundVersion&&new EffectTable(Last).Vector(CornerWord)==Corner&&new EffectTable(Last).Number(PerStepWord)==1f/Step){
            return MemoryMarshal.Cast<uint,float>(Last.AsSpan((int)GroundWord,(int)((GroundSteps+1u)*(GroundSteps+1u)))).ToArray();
        }
        var Across=(int)GroundSteps+1;
        var Heights=new float[Across*Across];
        var Found=false;
        for(var Index=0;Index<Heights.Length;Index++){
            Heights[Index]=NoGround;
            if(!TryPlace(Corner+new Vector3(Index%Across*Step,0f,Index/Across*Step),in Near,out var Place)||!Around.TryGround(Place,out var Height)
                ||!(Height-Near.Frame.Anchor.U).TryToSingle(out var Level)){ continue; }
            Heights[Index]=Level;
            Found=true;
        }
        if(Found){ return Heights; }
        return [];
    }
}
