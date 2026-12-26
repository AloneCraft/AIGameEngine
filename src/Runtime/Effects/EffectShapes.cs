using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>粒 1 つに置く形を、描く側へ渡す頂点の列にする。</summary>
internal static class EffectShapes {
    private const string CubeName="Cube";
    private const string SphereName="Sphere";
    private static readonly EffectShape Cube=Flat(CubeName,CubeCorners(),[..Enumerable.Range(0,36)])!;
    private static readonly EffectShape Sphere=Round();

    /// <summary>名前の形。モデルの場所なら読む。読めなければ null。</summary>
    internal static EffectShape?Of(string Name,IEffectSurroundings?Around){
        if(Name==CubeName){ return Cube; }
        if(Name==SphereName){ return Sphere; }
        if(Around is null||!Around.TryShape(Name,out var Positions,out var Indices)){ return null; }
        return Flat(Name,Positions,Indices);
    }
    /// <summary>面ごとの向きを付け、囲む箱の一番長い辺を 1、中心を原点にする。</summary>
    internal static EffectShape?Flat(string Name,Vector3[]Positions,int[]Indices){
        if(Indices.Length<3){ return null; }
        var Low=Positions[Indices[0]];
        var High=Low;
        foreach(var Index in Indices){ (Low,High)=(Vector3.Min(Low,Positions[Index]),Vector3.Max(High,Positions[Index])); }
        var Extent=High-Low;
        var Longest=MathF.Max(Extent.X,MathF.Max(Extent.Y,Extent.Z));
        if(!(Longest>0f)||!float.IsFinite(Longest)){ return null; }
        var Middle=(Low+High)*0.5f;
        var Points=new List<float>(Indices.Length*EffectShape.PointFloats);
        for(var Index=0;Index+2<Indices.Length;Index+=3){
            var (A,B,C)=((Positions[Indices[Index]]-Middle)/Longest,(Positions[Indices[Index+1]]-Middle)/Longest,(Positions[Indices[Index+2]]-Middle)/Longest);
            var Across=Vector3.Cross(B-A,C-A);
            if(!(Across.Length()>0f)){ continue; }
            var Normal=Vector3.Normalize(Across);
            Add(Points,A,Normal);
            Add(Points,B,Normal);
            Add(Points,C,Normal);
        }
        return new(Name,[..Points]);
    }
    private static void Add(List<float>Points,Vector3 Place,Vector3 Normal)=>Points.AddRange([Place.X,Place.Y,Place.Z,Normal.X,Normal.Y,Normal.Z]);

    private static Vector3[]CubeCorners(){
        var Result=new List<Vector3>();
        foreach(var Side in new[]{ 0.5f,-0.5f }){
            for(var Axis=0;Axis<3;Axis++){
                // 3 つの軸を順に回しても、右手か左手かは変わらない。裏の面では、角の順を逆にする。
                Vector3 Corner(float First,float Second){
                    var Point=Vector3.Zero;
                    Point[Axis]=Side;
                    Point[(Axis+1)%3]=First*Side;
                    Point[(Axis+2)%3]=Second;
                    return Point;
                }
                Result.AddRange([Corner(-1f,-0.5f),Corner(1f,-0.5f),Corner(1f,0.5f),Corner(-1f,-0.5f),Corner(1f,0.5f),Corner(-1f,0.5f)]);
            }
        }
        return [..Result];
    }
    /// <summary>正 20 面体の面を 4 つに分けた球。向きは、球の中心からの向き。</summary>
    private static EffectShape Round(){
        var Golden=(1f+MathF.Sqrt(5f))*0.5f;
        List<Vector3>Corners=[];
        for(var Axis=0;Axis<3;Axis++){
            foreach(var First in new[]{ -1f,1f }){
                foreach(var Second in new[]{ -Golden,Golden }){
                    var Point=Vector3.Zero;
                    Point[(Axis+1)%3]=First;
                    Point[(Axis+2)%3]=Second;
                    Corners.Add(Vector3.Normalize(Point));
                }
            }
        }
        var Edge=2f/MathF.Sqrt(1f+Golden*Golden)*1.01f;
        List<float>Points=[];
        void Face(Vector3 A,Vector3 B,Vector3 C){
            foreach(var Point in new[]{ A,B,C }){ Add(Points,Point*0.5f,Point); }
        }
        for(var First=0;First<Corners.Count;First++){
            for(var Second=First+1;Second<Corners.Count;Second++){
                for(var Third=Second+1;Third<Corners.Count;Third++){
                    var (A,B,C)=(Corners[First],Corners[Second],Corners[Third]);
                    if(Vector3.Distance(A,B)>Edge||Vector3.Distance(B,C)>Edge||Vector3.Distance(C,A)>Edge){ continue; }
                    if(Vector3.Dot(Vector3.Cross(B-A,C-A),A)<0f){ (B,C)=(C,B); }
                    var (AB,BC,CA)=(Vector3.Normalize(A+B),Vector3.Normalize(B+C),Vector3.Normalize(C+A));
                    Face(A,AB,CA);
                    Face(AB,B,BC);
                    Face(CA,BC,C);
                    Face(AB,BC,CA);
                }
            }
        }
        return new(SphereName,[..Points]);
    }
}
