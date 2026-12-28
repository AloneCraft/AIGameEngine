using AIGameEngine.Import;

namespace AIGameEngine.Import.Cli;

/// <summary>
/// <see cref="ImportedMesh"/> を平坦で JSON に適した形式にした共通ブリッジ契約 (ADR-0010)。
/// FBX / glTF 双方の別プロセスブリッジが同一のペイロード定義を共有する。
/// </summary>
public sealed class MeshBridgeDocument {
    public bool Success { get; init;}

    public float[]Positions { get; init;}=[];

    public float[]Normals { get; init;}=[];

    public float[]Uvs { get; init;}=[];

    public uint[]Indices { get; init;}=[];

    public float[]BaseColorFactor { get; init;}=[1f,1f,1f,1f];

    public static MeshBridgeDocument ForMesh(ImportedMesh Mesh)=>new(){
        Success=true,
        Positions=Flatten3(Mesh.Positions),
        Normals=Flatten3(Mesh.Normals),
        Uvs=Flatten2(Mesh.Uvs),
        Indices=[.. Mesh.Indices],
        BaseColorFactor=[Mesh.BaseColorFactor.X,Mesh.BaseColorFactor.Y,Mesh.BaseColorFactor.Z,Mesh.BaseColorFactor.W],
    };

    public static MeshBridgeDocument ForFailure()=>new(){ Success=false };

    private static float[]Flatten3(IReadOnlyList<System.Numerics.Vector3>Values){
        var Flat=new float[Values.Count*3];
        for(var Index=0;Index<Values.Count;Index++){
            var Value=Values[Index];
            Flat[Index*3]=Value.X;
            Flat[Index*3+1]=Value.Y;
            Flat[Index*3+2]=Value.Z;
        }
        return Flat;
    }

    private static float[]Flatten2(IReadOnlyList<System.Numerics.Vector2>Values){
        var Flat=new float[Values.Count*2];
        for(var Index=0;Index<Values.Count;Index++){
            var Value=Values[Index];
            Flat[Index*2]=Value.X;
            Flat[Index*2+1]=Value.Y;
        }
        return Flat;
    }
}
