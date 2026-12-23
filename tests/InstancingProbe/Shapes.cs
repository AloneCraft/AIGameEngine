using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;
namespace InstancingProbe;
/// <summary>試験に使う形。1 辺 1m の箱と、上下 2 つの骨で曲がる柱。</summary>
internal static class Shapes {
    internal static readonly Vector4[]Colors=[new(0.8f,0.15f,0.1f,1f),new(0.1f,0.6f,0.2f,1f),new(0.1f,0.25f,0.8f,1f),new(0.8f,0.7f,0.1f,1f)];
    internal static StageMaterialCreateInfo Material()=>new(){
        BaseColorFactor=Vector4.One,
        RoughnessFactor=0.6f,
        MetallicFactor=0f,
        BaseColorTexture=Palette,
    };
    private static readonly RenderTextureResource Palette=CreatePalette();
    private static RenderTextureResource CreatePalette(){
        const int Cell=16;
        var Width=Cell*Colors.Length;
        var Pixels=new byte[Width*Cell*4];
        for(var Index=0;Index<Width*Cell;Index++){
            var Color=Colors[Index%Width/Cell];
            for(var Channel=0;Channel<4;Channel++){ Pixels[Index*4+Channel]=(byte)MathF.Round(Color[Channel]*255f); }
        }
        return RenderArtifactCodec.CreateProceduralTexture(Width,Cell,Pixels);
    }
    internal static StageMeshCreateInfo Box(){
        var Mesh=PrimitiveRoster.Build([PrimitiveType.Box],0,0).Meshes[0];
        return Mesh with { DistanceField=null,Uvs=[.. Mesh.Positions.Select(static _=>new Vector2(0.5f/4f,0.5f))] };
    }
    internal static StageMeshCreateInfo Doll(){
        var Box=Shapes.Box();
        List<Vector3>Positions=[];
        List<Vector3>Normals=[];
        List<Vector4>Tangents=[];
        List<Vector2>Uvs=[];
        List<uint>Indices=[];
        List<ushort>Joints=[];
        List<float>Weights=[];
        for(var Part=0;Part<2;Part++){
            foreach(var Index in Box.Indices){ Indices.Add(Index+(uint)Positions.Count); }
            for(var Index=0;Index<Box.Positions.Count;Index++){
                var Position=Box.Positions[Index]*new Vector3(0.8f,1f,0.5f)+new Vector3(0f,Part+0.5f,0f);
                Positions.Add(Position);
                // 継ぎ目（高さ 1m）は、2 つの骨に半分ずつ付ける。
                var Upper=Position.Y>1.5f?1f:Position.Y>0.5f?0.5f:0f;
                Joints.AddRange([0,1,0,0,0,0,0,0]);
                Weights.AddRange([1f-Upper,Upper,0f,0f,0f,0f,0f,0f]);
            }
            Normals.AddRange(Box.Normals);
            Tangents.AddRange(Box.Tangents);
            Uvs.AddRange(Box.Uvs);
        }
        return new StageMeshCreateInfo {
            Positions=Positions,Normals=Normals,Tangents=Tangents,Uvs=Uvs,Indices=Indices,
            Skin=new StageSkinCreateInfo { JointCount=2,JointIndices=Joints,Weights=Weights },
        };
    }
    internal static Matrix4x4[]Poses()=>[
        Matrix4x4.Identity,Matrix4x4.Identity,
        Matrix4x4.Identity,Bend(new Vector3(0f,0f,1f),0.8f),
        Matrix4x4.CreateRotationY(0.5f),Bend(new Vector3(1f,0f,0f),-0.7f),
    ];
    private static Matrix4x4 Bend(Vector3 Axis,float Radians)=>
        Matrix4x4.CreateTranslation(0f,-1f,0f)*Matrix4x4.CreateFromAxisAngle(Axis,Radians)*Matrix4x4.CreateTranslation(0f,1f,0f);
}
