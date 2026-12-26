using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Effects;

/// <summary>形の表面の 1 か所。</summary>
public struct SurfaceSpot {
    public Vector3 Position;
    /// <summary>表面から外への向き。形が見つからないときは 0。</summary>
    public Vector3 Normal;
}

/// <summary>
/// 粒を出すための、形の表面。効果を付けた物の <c>StaticMesh</c> か <c>PrimitiveMesh</c> を使う。その物になければ、親をたどる。
/// 広い面ほど多く選ばれるので、面の分け方が違っても、粒は同じ濃さで出る。骨で動く形は、骨で動かす前の形になる。
/// </summary>
public readonly struct MeshSurface(EffectTable Table):IEffectSource {
    /// <summary>選ぶ場所の数。どれも、同じ広さの面を受け持つ。</summary>
    private const int Slots=1024;
    private const uint SlotWords=9u;
    /// <summary>見出し。形の中心の場所と、横、上、前の軸。</summary>
    private const uint HeaderWords=12u;
    private readonly EffectTable Table=Table;
    private static readonly ConditionalWeakTable<Vector3[],float[]>Kept=[];

    public static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last){
        if(Scene.Surroundings is not { } Around||!Around.TryMesh(Near.Entity,Near.Frame.Anchor,out var Mesh)){ return []; }
        var Corners=Kept.GetValue(Mesh.Positions,_=>Spread(Mesh.Positions,Mesh.Indices));
        if(Corners.Length==0){ return []; }
        if(Last.Length>0){
            var Before=new EffectTable(Last);
            if(Before.Vector(0u)==Mesh.Place&&Before.Vector(3u)==Mesh.Right&&Before.Vector(6u)==Mesh.Up&&Before.Vector(9u)==Mesh.Forward&&MemoryMarshal.Cast<uint,float>(Last.AsSpan((int)HeaderWords)).SequenceEqual(Corners)){ return Last; }
        }
        var Words=new uint[HeaderWords+Corners.Length];
        var Writer=new EffectWriter(Words);
        Writer.Write(Mesh.Place);
        Writer.Write(Mesh.Right);
        Writer.Write(Mesh.Up);
        Writer.Write(Mesh.Forward);
        foreach(var Value in Corners){ Writer.Write(Value); }
        return Words;
    }
    /// <summary>表面を同じ広さに分け、それぞれの真ん中がある三角形の 3 つの角を並べる。</summary>
    internal static float[]Spread(Vector3[]Positions,int[]Indices){
        var Total=0f;
        for(var Index=0;Index+2<Indices.Length;Index+=3){ Total+=AreaOf(Positions,Indices,Index); }
        if(!(Total>0f)||!float.IsFinite(Total)){ return []; }
        var Result=new float[Slots*(int)SlotWords];
        var At=0;
        var Passed=AreaOf(Positions,Indices,0);
        for(var Slot=0;Slot<Slots;Slot++){
            while(At+5<Indices.Length&&Passed<(Slot+0.5f)/Slots*Total){
                At+=3;
                Passed+=AreaOf(Positions,Indices,At);
            }
            for(var Corner=0;Corner<3;Corner++){ Positions[Indices[At+Corner]].CopyTo(Result,Slot*(int)SlotWords+Corner*3); }
        }
        return Result;
    }
    private static float AreaOf(Vector3[]Positions,int[]Indices,int At)=>
        Vector3.Cross(Positions[Indices[At+1]]-Positions[Indices[At]],Positions[Indices[At+2]]-Positions[Indices[At]]).Length()*0.5f;

    /// <summary>表面の 1 か所を、広さに比例して選ぶ。</summary>
    public readonly SurfaceSpot Pick(ref EffectRandom Random){
        var Result=default(SurfaceSpot);
        var Slot=Math.Min((uint)(Random.Unit()*Slots),Slots-1u);
        var Second=Random.Unit();
        var Third=Random.Unit();
        if(this.Table.IsEmpty()){ return Result; }
        // 四角の半分に折り返して、三角形の中にかたよりなく置く。
        if(Second+Third>1f){
            Second=1f-Second;
            Third=1f-Third;
        }
        var At=HeaderWords+Slot*SlotWords;
        var A=this.Turn(this.Table.Vector(At));
        var B=this.Turn(this.Table.Vector(At+3u))-A;
        var C=this.Turn(this.Table.Vector(At+6u))-A;
        Result.Position=this.Table.Vector(0u)+A+B*Second+C*Third;
        var Across=Vector3.Cross(B,C);
        Result.Normal=Across*(1f/MathF.Max(Across.Length(),1e-20f));
        return Result;
    }
    private readonly Vector3 Turn(Vector3 Local)=>this.Table.Vector(3u)*Local.X+this.Table.Vector(6u)*Local.Y+this.Table.Vector(9u)*Local.Z;
}
