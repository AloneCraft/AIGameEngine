using System.Numerics;
namespace AIGameEngine.Engine.Core.Geometry;
/// <summary>メッシュ所有者のローカル座標系にある、有限の影響範囲を持つ発生源。</summary>
public readonly record struct MetaballSource(Vector3 Center,float Radius,float Strength);
public static class MetaballMesher{
    private static readonly ProceduralMeshData Empty=new(){Positions=[],Normals=[],Indices=[]};
    // 同じ格子面を隣接セルでも同じ対角線で割り、セル境界で頂点を共有する。
    private static ReadOnlySpan<byte>Tetrahedra=>[0,1,3,7,0,3,2,7,0,2,6,7,0,6,4,7,0,4,5,7,0,5,1,7];
    /// <summary>発生源のスカラー場が Threshold 以上になる領域の境界を、外向き法線付きで生成する。</summary>
    public static ProceduralMeshData Build(ReadOnlySpan<MetaballSource>Sources,float Threshold,int Resolution){
        if(Sources.IsEmpty||!float.IsFinite(Threshold)||Threshold<=0){return Empty;}
        var Emitters=new List<MetaballSource>(Sources.Length);
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        foreach(var Source in Sources){
            if(!float.IsFinite(Source.Radius)||Source.Radius<=0||!float.IsFinite(Source.Strength)||Source.Strength<=0||
                !IsFinite(Source.Center)){continue;}
            var Radius=new Vector3(Source.Radius);
            Minimum=Vector3.Min(Minimum,Source.Center-Radius);
            Maximum=Vector3.Max(Maximum,Source.Center+Radius);
            Emitters.Add(Source);
        }
        var Size=Maximum-Minimum;
        var Extent=Math.Max(Size.X,Math.Max(Size.Y,Size.Z));
        if(!float.IsFinite(Extent)||Extent<=0){return Empty;}
        Resolution=Math.Clamp(Resolution,8,80);
        var Step=Extent/(Resolution-2);
        if(!float.IsFinite(Step)||Step<=0){return Empty;}
        Minimum-=new Vector3(Step*.5f);
        int XCount=(int)MathF.Ceiling(Size.X/Step)+2;
        int YCount=(int)MathF.Ceiling(Size.Y/Step)+2;
        int ZCount=(int)MathF.Ceiling(Size.Z/Step)+2;
        int ZStride=XCount*YCount;
        var Field=new float[ZStride*ZCount];
        foreach(var Source in Emitters){
            Vector3 Low=(Source.Center-new Vector3(Source.Radius)-Minimum)/Step;
            Vector3 High=(Source.Center+new Vector3(Source.Radius)-Minimum)/Step;
            for(int Z=Math.Max(0,(int)MathF.Floor(Low.Z));Z<=Math.Min(ZCount-1,(int)MathF.Ceiling(High.Z));Z++){
                for(int Y=Math.Max(0,(int)MathF.Floor(Low.Y));Y<=Math.Min(YCount-1,(int)MathF.Ceiling(High.Y));Y++){
                    for(int X=Math.Max(0,(int)MathF.Floor(Low.X));X<=Math.Min(XCount-1,(int)MathF.Ceiling(High.X));X++){
                        var Delta=(Minimum+new Vector3(X,Y,Z)*Step-Source.Center)/Source.Radius;
                        float Weight=1-Delta.LengthSquared();
                        if(Weight>0){Field[X+Y*XCount+Z*ZStride]+=Source.Strength*Weight*Weight*Weight;}
                    }
                }
            }
        }
        List<Vector3>Positions=[],Normals=[];
        List<uint>Indices=[];
        Dictionary<(int,int),uint>Vertices=[];
        Span<int>Corners=stackalloc int[8];
        Span<int>Inside=stackalloc int[4],Outside=stackalloc int[4];
        // 等値の格子点を一方へ寄せて、辺上の交点を格子点に重ねない。
        var Iso=MathF.BitIncrement(Threshold);
        if(!float.IsFinite(Iso)){return Empty;}
        for(int Z=0;Z<ZCount-1;Z++){
            for(int Y=0;Y<YCount-1;Y++){
                for(int X=0;X<XCount-1;X++){
                    int Start=X+Y*XCount+Z*ZStride;
                    int Mask=0;
                    for(int I=0;I<8;I++){
                        int Sample=Start+(I&1)+((I>>1)&1)*XCount+(I>>2)*ZStride;
                        Corners[I]=Sample;
                        if(Field[Sample]>=Iso){Mask|=1<<I;}
                    }
                    if(Mask is 0 or 255){continue;}
                    var Sets=Tetrahedra;
                    for(int T=0;T<Sets.Length;T+=4){
                        int Ni=0,No=0;
                        for(int J=0;J<4;J++){
                            int Sample=Corners[Sets[T+J]];
                            if(Field[Sample]>=Iso){Inside[Ni++]=Sample;}else{Outside[No++]=Sample;}
                        }
                        if(Ni==1){
                            Triangle(Vertex(Inside[0],Outside[0]),Vertex(Inside[0],Outside[1]),Vertex(Inside[0],Outside[2]));
                        }else if(Ni==3){
                            Triangle(Vertex(Inside[0],Outside[0]),Vertex(Inside[1],Outside[0]),Vertex(Inside[2],Outside[0]));
                        }else if(Ni==2){
                            uint A=Vertex(Inside[0],Outside[0]),B=Vertex(Inside[0],Outside[1]);
                            uint C=Vertex(Inside[1],Outside[0]),D=Vertex(Inside[1],Outside[1]);
                            Triangle(A,B,D);
                            Triangle(A,D,C);
                        }
                    }
                }
            }
        }
        if(Indices.Count==0){
            return Empty;
        }else{
            return new(){Positions=[..Positions],Normals=[..Normals],Indices=[..Indices]};
        }
        Vector3 Position(int Index)=>Minimum+new Vector3(Index%XCount,(Index%ZStride)/XCount,Index/ZStride)*Step;
        uint Vertex(int InsideSample,int OutsideSample){
            (int,int)Edge;
            if(InsideSample<OutsideSample){
                Edge=(InsideSample,OutsideSample);
            }else{
                Edge=(OutsideSample,InsideSample);
            }
            if(Vertices.TryGetValue(Edge,out var Existing)){return Existing;}
            var Fraction=(Field[InsideSample]-Iso)/(Field[InsideSample]-Field[OutsideSample]);
            var A=Position(InsideSample);
            var B=Position(OutsideSample);
            var Point=Vector3.Lerp(A,B,Math.Clamp(Fraction,.0001f,.9999f));
            var Normal=Vector3.Zero;
            foreach(var Emitter in Emitters){
                var Delta=(Point-Emitter.Center)/Emitter.Radius;
                float Weight=1-Delta.LengthSquared();
                if(Weight>0){Normal+=Delta*(Emitter.Strength*Weight*Weight/Emitter.Radius);}
            }
            var Index=(uint)Positions.Count;
            Positions.Add(Point);
            Vector3 選んだ値;
            if(IsFinite(Normal)&&Normal.LengthSquared()>1e-20f){
                選んだ値=Vector3.Normalize(Normal);
            }else{
                選んだ値=Vector3.Normalize(B-A);
            }
            Normals.Add(選んだ値);
            Vertices.Add(Edge,Index);
            return Index;
        }
        void Triangle(uint A,uint B,uint C){
            var Cross=Vector3.Cross(Positions[(int)B]-Positions[(int)A],Positions[(int)C]-Positions[(int)A]);
            var Normal=Normals[(int)A]+Normals[(int)B]+Normals[(int)C];
            if(Vector3.Dot(Cross,Normal)<0){(B,C)=(C,B);}
            Indices.Add(A);
            Indices.Add(B);
            Indices.Add(C);
        }
    }
    private static bool IsFinite(Vector3 Value)=>float.IsFinite(Value.X)&&float.IsFinite(Value.Y)&&float.IsFinite(Value.Z);
}
