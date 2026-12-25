using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 頂点を CPU から渡し直せるメッシュ。GPU がまだ読んでいる頂点を書き換えないよう、フレームの数だけ置き場を持ち、順に使う。
/// 値が変わらなければ、全部の置き場へ写し終えた後は何も写さない。
/// </summary>
internal sealed unsafe class StageDynamicMeshes(GraphicsDevice Device,uint FrameCount):IDisposable {
    private sealed class Entry {
        public required StageDynamicVertex[]Vertices;
        /// <summary>材質の計算だけが読む値。無ければ空。同じ置き場の、頂点の後ろへ並べる。</summary>
        public required StageVertexExtra[]Extras;
        public ID3D12Resource*Upload;
        public byte*Mapped;
        /// <summary>まだ新しい値を写していない置き場の数。</summary>
        public uint Pending;
        /// <summary>このフレームで読む、追加の値の場所。無ければ 0。</summary>
        public ulong ExtrasAddress;
        public ulong VertexBytes=>(ulong)this.Vertices.Length*(ulong)sizeof(StageDynamicVertex);
        public ulong Bytes=>this.VertexBytes+(ulong)this.Extras.Length*(ulong)sizeof(StageVertexExtra);
    }
    private readonly Dictionary<int,Entry>Meshes=[];
    internal bool IsDynamic(int MeshIndex)=>this.Meshes.ContainsKey(MeshIndex);
    internal ulong ExtrasOf(int MeshIndex){
        if(this.Meshes.TryGetValue(MeshIndex,out var Mesh)){ return Mesh.ExtrasAddress; }
        return 0;
    }
    /// <summary>頂点を替える。数はメッシュの頂点の数と同じ。追加の値は、渡すなら毎回渡す。</summary>
    internal (Vector3 Minimum,Vector3 Maximum)Set(int MeshIndex,ReadOnlySpan<StageDynamicVertex>Vertices,ReadOnlySpan<StageVertexExtra>Extras){
        if(!this.Meshes.TryGetValue(MeshIndex,out var Mesh)){
            Mesh=new(){ Vertices=new StageDynamicVertex[Vertices.Length],Extras=new StageVertexExtra[Extras.Length] };
            D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE_UPLOAD);
            var Desc=D3D12_RESOURCE_DESC.Buffer(Mesh.Bytes*FrameCount);
            ID3D12Resource*Buffer;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_GENERIC_READ,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),
                "ID3D12Device::CreateCommittedResource","creating the vertices of a dynamic mesh");
            D3D12_RANGE NoRead=new();
            byte*Mapped;
            D3D12Diagnostics.EnsureSuccess(Buffer->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping the vertices of a dynamic mesh");
            Mesh.Upload=Buffer;
            Mesh.Mapped=Mapped;
            this.Meshes.Add(MeshIndex,Mesh);
        }
        if(Mesh.Extras.Length!=Extras.Length){ throw new ArgumentException($"Mesh {MeshIndex} has {Mesh.Extras.Length} extra values, but {Extras.Length} were given.",nameof(Extras)); }
        Vertices.CopyTo(Mesh.Vertices);
        Extras.CopyTo(Mesh.Extras);
        if(Mesh.Extras.Length>0){ Mesh.Extras[0].VertexCount=(uint)Mesh.Extras.Length; }
        Mesh.Pending=FrameCount;
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        foreach(ref readonly var Vertex in Vertices){
            Minimum=Vector3.Min(Minimum,Vertex.Position);
            Maximum=Vector3.Max(Maximum,Vertex.Position);
        }
        return(Minimum,Maximum);
    }
    /// <summary>このフレームの置き場へ写し、メッシュごとに頂点の場所を知らせる。</summary>
    internal void Record(uint FrameIndex,Action<int,ulong>Use){
        foreach(var (MeshIndex,Mesh) in this.Meshes){
            var Offset=Mesh.Bytes*FrameIndex;
            if(Mesh.Pending>0){
                Mesh.Pending--;
                Mesh.Vertices.CopyTo(new Span<StageDynamicVertex>(Mesh.Mapped+Offset,Mesh.Vertices.Length));
                Mesh.Extras.CopyTo(new Span<StageVertexExtra>(Mesh.Mapped+Offset+Mesh.VertexBytes,Mesh.Extras.Length));
            }
            if(Mesh.Extras.Length>0){ Mesh.ExtrasAddress=Mesh.Upload->GetGPUVirtualAddress()+Offset+Mesh.VertexBytes; }
            Use(MeshIndex,Mesh.Upload->GetGPUVirtualAddress()+Offset);
        }
    }
    /// <summary>形を差し替えたメッシュ。古い置き場は、使い終わってから解放するために返す。</summary>
    internal ID3D12Resource*Remove(int MeshIndex)=>this.Meshes.Remove(MeshIndex,out var Mesh)?Mesh.Upload:null;
    public void Dispose(){
        foreach(var Mesh in this.Meshes.Values){ _=Mesh.Upload->Release(); }
        this.Meshes.Clear();
    }
}
