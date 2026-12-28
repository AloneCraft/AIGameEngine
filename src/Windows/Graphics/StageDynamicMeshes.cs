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
        public ID3D12Resource*Upload;
        public byte*Mapped;
        /// <summary>まだ新しい値を写していない置き場の数。</summary>
        public uint Pending;
        /// <summary>頂点の追加の値。渡されなければ空で、作ったときの値を使う。</summary>
        public StageVertexExtra[]Extras=[];
        public ID3D12Resource*ExtraUpload;
        public byte*ExtraMapped;
        public ulong ExtraAddress;
    }
    private readonly Dictionary<int,Entry>Meshes=[];
    internal bool IsDynamic(int MeshIndex)=>this.Meshes.ContainsKey(MeshIndex);
    /// <summary>このフレームで読む、頂点の追加の値の場所。渡されていなければ 0。</summary>
    internal ulong ExtrasAddress(int MeshIndex){
        if(this.Meshes.TryGetValue(MeshIndex,out var Mesh)){ return Mesh.ExtraAddress; }
        return 0;
    }
    /// <summary>頂点を替える。数はメッシュの頂点の数と同じ。<paramref name="Extras"/> は、空なら前のまま。数は毎回同じにする。</summary>
    internal (Vector3 Minimum,Vector3 Maximum)Set(int MeshIndex,ReadOnlySpan<StageDynamicVertex>Vertices,ReadOnlySpan<StageVertexExtra>Extras){
        if(!this.Meshes.TryGetValue(MeshIndex,out var Mesh)){
            Mesh=new(){ Vertices=new StageDynamicVertex[Vertices.Length] };
            Mesh.Upload=this.CreateRing((ulong)Vertices.Length*(ulong)sizeof(StageDynamicVertex),out Mesh.Mapped);
            this.Meshes.Add(MeshIndex,Mesh);
        }
        if(!Extras.IsEmpty&&Mesh.ExtraUpload!=null&&Mesh.Extras.Length!=Extras.Length){ throw new ArgumentException($"Mesh {MeshIndex} has {Mesh.Extras.Length} extra values, but {Extras.Length} were given.",nameof(Extras)); }
        Vertices.CopyTo(Mesh.Vertices);
        if(!Extras.IsEmpty){
            if(Mesh.ExtraUpload==null){
                Mesh.Extras=new StageVertexExtra[Extras.Length];
                Mesh.ExtraUpload=this.CreateRing((ulong)Extras.Length*(ulong)sizeof(StageVertexExtra),out Mesh.ExtraMapped);
            }
            Extras.CopyTo(Mesh.Extras);
            Mesh.Extras[0].VertexCount=(uint)Vertices.Length;
        }
        Mesh.Pending=FrameCount;
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        foreach(ref readonly var Vertex in Vertices){
            Minimum=Vector3.Min(Minimum,Vertex.Position);
            Maximum=Vector3.Max(Maximum,Vertex.Position);
        }
        return(Minimum,Maximum);
    }
    /// <summary>フレームの数だけ並べた置き場。</summary>
    private ID3D12Resource*CreateRing(ulong Bytes,out byte*Mapped){
        D3D12_HEAP_PROPERTIES Heap=new(D3D12_HEAP_TYPE_UPLOAD);
        var Desc=D3D12_RESOURCE_DESC.Buffer(Bytes*FrameCount);
        ID3D12Resource*Buffer;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,D3D12_RESOURCE_STATE_GENERIC_READ,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),
            "ID3D12Device::CreateCommittedResource","creating the vertices of a dynamic mesh");
        D3D12_RANGE NoRead=new();
        byte*Start;
        D3D12Diagnostics.EnsureSuccess(Buffer->Map(0,&NoRead,(void**)&Start),"ID3D12Resource::Map","mapping the vertices of a dynamic mesh");
        Mapped=Start;
        return Buffer;
    }
    /// <summary>このフレームの置き場へ写し、メッシュごとに頂点の場所を知らせる。</summary>
    internal void Record(uint FrameIndex,Action<int,ulong>Use){
        foreach(var (MeshIndex,Mesh) in this.Meshes){
            var Bytes=(ulong)Mesh.Vertices.Length*(ulong)sizeof(StageDynamicVertex);
            var Offset=Bytes*FrameIndex;
            var ExtraOffset=(ulong)Mesh.Extras.Length*(ulong)sizeof(StageVertexExtra)*FrameIndex;
            if(Mesh.Pending>0){
                Mesh.Pending--;
                Mesh.Vertices.CopyTo(new Span<StageDynamicVertex>(Mesh.Mapped+Offset,Mesh.Vertices.Length));
                if(Mesh.ExtraUpload!=null){ Mesh.Extras.CopyTo(new Span<StageVertexExtra>(Mesh.ExtraMapped+ExtraOffset,Mesh.Extras.Length)); }
            }
            if(Mesh.ExtraUpload!=null){ Mesh.ExtraAddress=Mesh.ExtraUpload->GetGPUVirtualAddress()+ExtraOffset; }
            Use(MeshIndex,Mesh.Upload->GetGPUVirtualAddress()+Offset);
        }
    }
    /// <summary>形を差し替えたメッシュ。古い置き場は、使い終わってから解放するために <paramref name="Retire"/> へ渡す。</summary>
    internal void Remove(int MeshIndex,Action<nint>Retire){
        if(!this.Meshes.Remove(MeshIndex,out var Mesh)){ return; }
        Retire((nint)Mesh.Upload);
        if(Mesh.ExtraUpload!=null){ Retire((nint)Mesh.ExtraUpload); }
    }
    public void Dispose(){
        this.Release();
        this.Meshes.Clear();
    }
    private void Release(){
        foreach(var Mesh in this.Meshes.Values){
            _=Mesh.Upload->Release();
            if(Mesh.ExtraUpload!=null){ _=Mesh.ExtraUpload->Release(); }
        }
    }
}
