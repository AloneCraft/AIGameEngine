using System.Numerics;
using AIGameEngine.Entities;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 形の差分（モーフ）を混ぜる強さ。表情や体形の変化に使う。モデルのファイルに入っている差分を名前で選ぶ。
/// <see cref="SkeletalMesh"/> の直接の子に、差分 1 つにつき 1 つ置く。骨の動きは、差分を混ぜた後の形に効く。
/// </summary>
/// <name ja="モーフの強さ" en="Morph weight" es="Peso de morph" zh="变形目标权重" ko="모프 가중치"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,8)]
public struct MorphWeight(){
    /// <name ja="名前" en="Name" es="Nombre" zh="名称" ko="이름"/>
    public string Name="";
    /// <summary>0 で元の形、1 で差分どおり。負や 1 より大きい値も使える。</summary>
    /// <summary xml:lang="en">0 is the original shape, 1 matches the morph target. Negative values and values above 1 can also be used.</summary>
    /// <summary xml:lang="es">0 es la forma original, 1 coincide con el morph. También se admiten valores negativos o mayores que 1.</summary>
    /// <summary xml:lang="zh">0 为原始形状，1 与变形目标一致。也可使用负值或大于 1 的值。</summary>
    /// <summary xml:lang="ko">0이면 원래 형태, 1이면 모프 그대로. 음수나 1보다 큰 값도 쓸 수 있습니다.</summary>
    /// <name ja="強さ" en="Weight" es="Peso" zh="权重" ko="가중치"/>
    public float Weight=0f;
}
/// <summary>差分を混ぜた頂点を作る。1 つのメッシュに 1 つ。</summary>
internal sealed class MorphedMesh{
    private readonly StageMeshCreateInfo Mesh;
    private readonly StageDynamicVertex[]Vertices;
    private readonly float[]Applied;
    private readonly float[]Wanted;
    internal MorphedMesh(in StageMeshCreateInfo Mesh){
        this.Mesh=Mesh;
        this.Applied=new float[Mesh.Morphs!.Count];
        this.Wanted=new float[this.Applied.Length];
        this.Vertices=new StageDynamicVertex[Mesh.Positions.Count];
        this.Rebuild();
    }
    internal void Begin()=>Array.Clear(this.Wanted);
    internal void Add(string Name,float Weight){
        for(var Index=0;Index<this.Wanted.Length;Index++){
            if(string.Equals(this.Mesh.Morphs![Index].Name,Name,StringComparison.Ordinal)){this.Wanted[Index]+=Weight;}
        }
    }
    /// <summary>強さが変わったときだけ、頂点を作り直す。</summary>
    internal bool TryUpdate(out ReadOnlySpan<StageDynamicVertex>Result){
        Result=this.Vertices;
        if(this.Wanted.AsSpan().SequenceEqual(this.Applied)){return false;}
        this.Wanted.CopyTo(this.Applied,0);
        this.Rebuild();
        return true;
    }
    private void Rebuild(){
        for(var Index=0;Index<this.Vertices.Length;Index++){
            this.Vertices[Index]=new(this.Mesh.Positions[Index],this.Mesh.Normals[Index],this.Mesh.Tangents[Index],this.Mesh.Uvs[Index]);
        }
        for(var Morph=0;Morph<this.Applied.Length;Morph++){
            var Weight=this.Applied[Morph];
            if(Weight==0f){continue;}
            var Target=this.Mesh.Morphs![Morph];
            for(var Index=0;Index<Target.Vertices.Length;Index++){
                ref var Vertex=ref this.Vertices[Target.Vertices[Index]];
                Vertex.Position+=Target.Positions[Index]*Weight;
                if(Target.Normals.Length>0){Vertex.Normal+=Target.Normals[Index]*Weight;}
            }
        }
        foreach(ref var Vertex in this.Vertices.AsSpan()){
            var Length=Vertex.Normal.Length();
            if(Length>1e-6f){Vertex.Normal/=Length;}
        }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SkeletalMeshSetup))]
[RunsAfter(typeof(AnimationPlayerUpdate))]
[RunsAfter(typeof(RigGoalApply))]
[RunsAfter(typeof(SkeletalMeshBind))]
public struct MorphBegin:ISystem{
    public void Update(Entity Entity,ref SkeletalMeshRuntime Runtime,EngineHost Host){
        if(Host.Renderer is not {} Renderer||!Host.TryGetSkinnedMeshes(Entity,out var Meshes)){return;}
        if(Runtime.Morphs is null){
            List<(int,MorphedMesh)>Made=[];
            foreach(var Mesh in Meshes){
                var Source=Renderer.MeshSource(Mesh);
                if(Source.Morphs is {Count:>0}){
                    var Morphed=new MorphedMesh(in Source);
                    // 使い回すメッシュには、前の持ち主の形が残っている。
                    Morphed.TryUpdate(out var Vertices);
                    Renderer.SetMeshVertices(Mesh,Vertices);
                    Made.Add((Mesh,Morphed));
                }
            }
            Runtime.Morphs=[.. Made];
        }
        foreach(var (_,Morphed) in Runtime.Morphs){Morphed.Begin();}
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(MorphBegin))]
public struct MorphCollect:ISystem{
    public void Update(in MorphWeight Morph,in Parent<SkeletalMeshRuntime> Owner){
        if(Owner.Value.Morphs is not {} Meshes||!float.IsFinite(Morph.Weight)){return;}
        foreach(var (_,Morphed) in Meshes){Morphed.Add(Morph.Name??string.Empty,Morph.Weight);}
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(MorphCollect))]
public struct MorphApply:ISystem{
    public void Update(ref SkeletalMeshRuntime Runtime,EngineHost Host){
        if(Runtime.Morphs is not {Length:>0} Meshes||Host.Renderer is not {} Renderer){return;}
        foreach(var (Mesh,Morphed) in Meshes){
            if(Morphed.TryUpdate(out var Vertices)){Renderer.SetMeshVertices(Mesh,Vertices,KeepsOrder:true);}
        }
    }
}
