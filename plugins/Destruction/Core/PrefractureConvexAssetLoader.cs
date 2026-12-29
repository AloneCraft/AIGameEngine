using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Runtime.Physics;

namespace CSharpGameEngine.Destruction;

internal sealed class PrefractureConvexAssetLoader:IConvexAssetLoader {
    internal static readonly PrefractureConvexAssetLoader Instance=new();

    [ModuleInitializer]
    [SuppressMessage("Usage","CA2255:The 'ModuleInitializer' attribute should not be used in libraries",Justification="Destruction プラグインの .cgefracture 凸形状ローダーを Physics へ登録するため。")]
    internal static void Register(){
        ConvexCollisionCooker.RegisterLoader(Instance);
    }

    public bool CanLoad(string FullPath)=>FullPath.EndsWith(".cgefracture",StringComparison.OrdinalIgnoreCase);

    public (Logical.Vector3[]Vertices,int[]Indices)[]Load(string FullPath){
        if(!PrefractureAssetCache.TryGet(FullPath,out var Fracture,out var Error)){
            throw new InvalidDataException(Error);
        }
        var Result=new (Logical.Vector3[]Vertices,int[]Indices)[Fracture.Fragments.Count];
        for(var Index=0;Index<Fracture.Fragments.Count;Index++){
            var Fragment=Fracture.Fragments[Index];
            var Mesh=Fracture.Meshes[Fragment.Index];
            var Vertices=new Logical.Vector3[Mesh.Vertices.Count];
            for(var Vertex=0;Vertex<Vertices.Length;Vertex++){
                Vertices[Vertex]=Mesh.Vertices[Vertex]+Fragment.LocalCenter;
            }
            Result[Index]=(Vertices,[.. Mesh.Indices]);
        }
        return Result;
    }
}
