using System.Numerics;
namespace AIGameEngine.TemplateCharacter;

/// <summary>骨の重みを決めるための、骨に沿った棒。</summary>
internal readonly record struct BoneSpan(int Bone,Vector3 A,Vector3 B,float Radius);

/// <summary>点を動かす骨と、その重み。近い棒の骨ほど重くし、点ごとに重い順で4本まで使う。</summary>
internal static class Skin{
    private const int Slots=4;

    public static void Attach(ref Vertex Vertex,BoneSpan[] Bones,float Softness){
        Span<float> Distances=stackalloc float[Bones.Length];
        var Nearest=float.MaxValue;
        for(var Index=0;Index<Bones.Length;Index++){
            var Bone=Bones[Index];
            Distances[Index]=Shapes.ConeDistance(Vertex.Position,Bone.A,Bone.B,Bone.Radius,Bone.Radius);
            Nearest=MathF.Min(Nearest,Distances[Index]);
        }
        Span<float> Weight=stackalloc float[Slots];
        Span<int> Joint=stackalloc int[Slots];
        for(var Index=0;Index<Bones.Length;Index++){
            Keep(Weight,Joint,Bones[Index].Bone,MathF.Exp((Nearest-Distances[Index])/Softness));
        }
        var Total=Weight[0]+Weight[1]+Weight[2]+Weight[3];
        Vertex.Weights=new Vector4(Weight[0],Weight[1],Weight[2],Weight[3])/Total;
        (Vertex.Joint0,Vertex.Joint1,Vertex.Joint2,Vertex.Joint3)=(Joint[0],Joint[1],Joint[2],Joint[3]);
    }

    /// <summary>同じ骨がもうあれば重いほうを残し、無ければ一番軽い骨と入れ替える。</summary>
    private static void Keep(Span<float> Weight,Span<int> Joint,int Bone,float Value){
        var Lowest=0;
        for(var Slot=0;Slot<Slots;Slot++){
            if(Weight[Slot]>0&&Joint[Slot]==Bone){
                Weight[Slot]=MathF.Max(Weight[Slot],Value);
                return;
            }
            if(Weight[Slot]<Weight[Lowest]){
                Lowest=Slot;
            }
        }
        if(Value>Weight[Lowest]){
            Weight[Lowest]=Value;
            Joint[Lowest]=Bone;
        }
    }
}
