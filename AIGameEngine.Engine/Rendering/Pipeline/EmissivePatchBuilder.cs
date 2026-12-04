using System.Numerics;
namespace AIGameEngine.Engine.Rendering.Pipeline;
/// <summary>発光三角形をオブジェクトあたり最大16個の決定論的な長方形パッチに変換する。クラスタリング前に三角形を法線、位置、面積、元のインデックスの順に並べるため、同じインポート済みメッシュからは常に同じ結果になる。</summary>
public static class EmissivePatchBuilder{
    private const float MinimumAreaSquareMeters=1e-8f;
    public static IReadOnlyList<EmissivePatch>Build(EmissivePatchBuildInput Input){
        ArgumentNullException.ThrowIfNull(Input);
        Validate(Input);
        Vector3 EmissiveNits=Input.EmissiveNits*Input.EmissiveTextureLuminanceScale;
        if(EmissiveNits.X<=0f&&EmissiveNits.Y<=0f&&EmissiveNits.Z<=0f){
            return[];
        }
        List<EmissiveTriangle>Triangles=[];
        for(var Index=0;Index<Input.Indices.Count;Index+=3){
            Vector3 A=Vector3.Transform(Input.Positions[(int)Input.Indices[Index]],Input.ObjectWorld);
            Vector3 B=Vector3.Transform(Input.Positions[(int)Input.Indices[Index+1]],Input.ObjectWorld);
            Vector3 C=Vector3.Transform(Input.Positions[(int)Input.Indices[Index+2]],Input.ObjectWorld);
            Vector3 Cross=Vector3.Cross(B-A,C-A);
            float DoubleArea=Cross.Length();
            if(DoubleArea<=MinimumAreaSquareMeters*2f){
                continue;
            }
            Triangles.Add(new EmissiveTriangle(
                Index/3,A,B,C,Vector3.Normalize(Cross),DoubleArea*0.5f));
        }
        if(Triangles.Count==0){
            return[];
        }
        Triangles.Sort(EmissiveTriangleComparer.Instance);
        int PatchCount=Math.Min(Input.MaxPatches,Triangles.Count);
        float PeakNits=MathF.Max(EmissiveNits.X,MathF.Max(EmissiveNits.Y,EmissiveNits.Z));
        Vector3 LinearRgb=EmissiveNits/PeakNits;
        List<EmissivePatch>Patches=new(PatchCount);
        for(var PatchIndex=0;PatchIndex<PatchCount;PatchIndex++){
            int Start=(PatchIndex*Triangles.Count)/PatchCount;
            int End=((PatchIndex+1)*Triangles.Count)/PatchCount;
            Patches.Add(BuildPatch(Triangles,Start,End,LinearRgb,PeakNits));
        }
        return Patches;
    }
    private static EmissivePatch BuildPatch(
        IReadOnlyList<EmissiveTriangle>Triangles,
        int Start,
        int End,
        Vector3 LinearRgb,
        float LuminanceNits){
        float TotalArea=0f;
        Vector3 NormalSum=Vector3.Zero;
        Vector3 CenterSum=Vector3.Zero;
        for(var Index=Start;Index<End;Index++){
            EmissiveTriangle Triangle=Triangles[Index];
            TotalArea+=Triangle.Area;
            NormalSum+=Triangle.Forward*Triangle.Area;
            CenterSum+=((Triangle.A+Triangle.B+Triangle.C)/3f)*Triangle.Area;
        }
        Vector3 Forward;
        if(NormalSum.LengthSquared()>MinimumAreaSquareMeters){
            Forward=Vector3.Normalize(NormalSum);
        }else{
            Forward=Triangles[Start].Forward;
        }
        Vector3 Center=CenterSum/TotalArea;
        Vector3 Reference;
        if(MathF.Abs(Vector3.Dot(Forward,Vector3.UnitY))>0.99f){
            Reference=Vector3.UnitX;
        }else{
            Reference=Vector3.UnitY;
        }
        Vector3 Right=Vector3.Normalize(Vector3.Cross(Reference,Forward));
        Vector3 Up=Vector3.Normalize(Vector3.Cross(Forward,Right));
        float MinimumRight=float.PositiveInfinity;
        float MaximumRight=float.NegativeInfinity;
        float MinimumUp=float.PositiveInfinity;
        float MaximumUp=float.NegativeInfinity;
        for(var Index=Start;Index<End;Index++){
            EmissiveTriangle Triangle=Triangles[Index];
            ExpandBounds(Triangle.A);ExpandBounds(Triangle.B);ExpandBounds(Triangle.C);
        }
        float CenterRight=(MinimumRight+MaximumRight)*0.5f;
        float CenterUp=(MinimumUp+MaximumUp)*0.5f;
        Center+=(Right*CenterRight)+(Up*CenterUp);
        return new EmissivePatch(
            Center,Forward,Right,Up,LinearRgb,LuminanceNits,
            MathF.Max(MaximumRight-MinimumRight,0.001f),
            MathF.Max(MaximumUp-MinimumUp,0.001f),
            End-Start);
        void ExpandBounds(Vector3 Position){
            Vector3 Relative=Position-Center;
            float RightCoordinate=Vector3.Dot(Relative,Right);
            float UpCoordinate=Vector3.Dot(Relative,Up);
            MinimumRight=MathF.Min(MinimumRight,RightCoordinate);
            MaximumRight=MathF.Max(MaximumRight,RightCoordinate);
            MinimumUp=MathF.Min(MinimumUp,UpCoordinate);
            MaximumUp=MathF.Max(MaximumUp,UpCoordinate);
        }
    }
    private static void Validate(EmissivePatchBuildInput Input){
        if(Input.MaxPatches<1||Input.MaxPatches>16){
            throw new ArgumentOutOfRangeException(nameof(Input.MaxPatches),
                "An object may produce between one and sixteen emissive patches.");
        }
        if(Input.Indices.Count%3!=0){
            throw new ArgumentException("Emissive patch geometry must be a triangle list.",nameof(Input));
        }
        if(!float.IsFinite(Input.EmissiveTextureLuminanceScale)
            ||Input.EmissiveTextureLuminanceScale<0f){
            throw new ArgumentOutOfRangeException(nameof(Input.EmissiveTextureLuminanceScale));
        }
        if(!IsFiniteNonNegative(Input.EmissiveNits)){
            throw new ArgumentOutOfRangeException(nameof(Input.EmissiveNits));
        }
        for(var Index=0;Index<Input.Indices.Count;Index++){
            if(Input.Indices[Index]>=Input.Positions.Count){
                throw new ArgumentOutOfRangeException(nameof(Input.Indices));
            }
        }
    }
    private static bool IsFiniteNonNegative(Vector3 Value)=>
        float.IsFinite(Value.X)&&float.IsFinite(Value.Y)&&float.IsFinite(Value.Z)
        &&Value.X>=0f&&Value.Y>=0f&&Value.Z>=0f;
    private readonly record struct EmissiveTriangle(
        int OriginalIndex,
        Vector3 A,
        Vector3 B,
        Vector3 C,
        Vector3 Forward,
        float Area){
        public Vector3 Centroid=>(this.A+this.B+this.C)/3f;
    }
    private sealed class EmissiveTriangleComparer:IComparer<EmissiveTriangle>{
        public static readonly EmissiveTriangleComparer Instance=new();
        public int Compare(EmissiveTriangle Left,EmissiveTriangle Right){
            int Result=CompareVector(Left.Forward,Right.Forward);
            if(Result!=0)return Result;
            Result=CompareVector(Left.Centroid,Right.Centroid);
            if(Result!=0)return Result;
            Result=Left.Area.CompareTo(Right.Area);
            if(Result!=0){
                return Result;
            }else{
                return Left.OriginalIndex.CompareTo(Right.OriginalIndex);
            }
        }
        private static int CompareVector(Vector3 Left,Vector3 Right){
            int Result=Left.X.CompareTo(Right.X);
            if(Result!=0)return Result;
            Result=Left.Y.CompareTo(Right.Y);
            if(Result!=0){
                return Result;
            }else{
                return Left.Z.CompareTo(Right.Z);
            }
        }
    }
}
