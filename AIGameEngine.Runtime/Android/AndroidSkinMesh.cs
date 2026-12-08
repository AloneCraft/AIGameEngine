using System.Numerics;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Portable;
namespace AIGameEngine.Runtime.Android;
/// <summary>
/// 1つの描画インスタンスのスキン。ゲームスレッドは姿勢を確定し、描画スレッドが必要な姿勢だけを変形する。
/// <paramref name="BindTangents"/> があれば、法線の画像に使う接線（xyz）も同じ重みで変形する（w の従法線の符号はそのまま）。
/// </summary>
internal sealed class AndroidSkinMesh(AndroidIndexedMesh BindMesh,StageSkinCreateInfo Skin,IReadOnlyList<Vector4>?BindTangents=null){
    private Pose?Previous;
    internal Pose Capture(ReadOnlySpan<Matrix4x4>Palette,uint Revision){
        if(this.Previous is{}Old&&Old.Matches(Palette)){return Old;}
        return this.Previous=new Pose(this,Palette.ToArray(),Revision);
    }
    private Vector4[]?DeformTangents(Matrix4x4[]Palette){
        if(BindTangents is null){return null;}
        var Output=new Vector4[BindTangents.Count];
        for(int Vertex=0,Influence=0;Vertex<Output.Length;Vertex++,Influence+=8){
            var Bind=BindTangents[Vertex];
            var Tangent=new Vector3(Bind.X,Bind.Y,Bind.Z);
            var Skinned=Vector3.Zero;
            for(int I=Influence;I<Influence+8;I++){
                float Weight=Skin.Weights[I];
                if(Weight<=0){continue;}
                Skinned+=Vector3.TransformNormal(Tangent,Palette[Skin.JointIndices[I]])*Weight;
            }
            if(Skinned.LengthSquared()>1e-20f){Tangent=Vector3.Normalize(Skinned);}
            Output[Vertex]=new(Tangent,Bind.W);
        }
        return Output;
    }
    private AndroidIndexedMesh Deform(Matrix4x4[]Palette){
        var Input=BindMesh.Vertices;
        var Output=new float[Input.Length];
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        for(int Offset=0,Influence=0;Offset<Input.Length;Offset+=6,Influence+=8){
            var Point=new Vector3(Input[Offset],Input[Offset+1],Input[Offset+2]);
            var Normal=new Vector3(Input[Offset+3],Input[Offset+4],Input[Offset+5]);
            var SkinnedPoint=Vector3.Zero;
            var SkinnedNormal=Vector3.Zero;
            float Total=0;
            for(int I=Influence;I<Influence+8;I++){
                float Weight=Skin.Weights[I];
                if(Weight<=0){continue;}
                ref readonly var Joint=ref Palette[Skin.JointIndices[I]];
                SkinnedPoint+=Vector3.Transform(Point,Joint)*Weight;
                SkinnedNormal+=Vector3.TransformNormal(Normal,Joint)*Weight;
                Total+=Weight;
            }
            if(Total>0){
                Point=SkinnedPoint/Total;
                if(SkinnedNormal.LengthSquared()>1e-20f){Normal=Vector3.Normalize(SkinnedNormal);}
            }
            Output[Offset]=Point.X;Output[Offset+1]=Point.Y;Output[Offset+2]=Point.Z;
            Output[Offset+3]=Normal.X;Output[Offset+4]=Normal.Y;Output[Offset+5]=Normal.Z;
            Minimum=Vector3.Min(Minimum,Point);
            Maximum=Vector3.Max(Maximum,Point);
        }
        DirectionalShadowProjection.MeshBounds Bounds;
        if(Input.Length==0){
            Bounds=default;
        }else{
            Bounds=new DirectionalShadowProjection.MeshBounds((Minimum+Maximum)*.5f,(Maximum-Minimum)*.5f);
        }
        return new(Output,BindMesh.Indices16,BindMesh.Indices32,Bounds);
    }
    internal sealed class Pose(AndroidSkinMesh Source,Matrix4x4[]Palette,uint Revision){
        private readonly Lazy<AndroidIndexedMesh>Deformed=new(()=>Source.Deform(Palette));
        private readonly Lazy<Vector4[]?>DeformedTangents=new(()=>Source.DeformTangents(Palette));
        internal AndroidSkinMesh MeshIdentity=>Source;
        internal uint MeshRevision=>Revision;
        internal AndroidIndexedMesh Geometry=>this.Deformed.Value;
        /// <summary>変形後の接線。変形前の接線を渡さなかったスキンは null。</summary>
        internal Vector4[]?Tangents=>this.DeformedTangents.Value;
        internal bool Matches(ReadOnlySpan<Matrix4x4>Other)=>Other.SequenceEqual(Palette);
    }
}
