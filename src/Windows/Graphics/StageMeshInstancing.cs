using System.Numerics;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 同じメッシュを大勢まとめて描く（<see cref="StageInstancingCreateInfo"/>）。置き方が変わったフレームの最初に、MeshInstancing.hlsl が全員分の頂点を
/// 1 つの頂点バッファへ書き出し、その後の各パスが 1 つのメッシュとして描く。このため、深度と HDR の符号化も影も、普通のメッシュと同じシェーダーで決まる。
/// 置き方は、フレームの枠ごとに分けた置き場へ書くので、GPU が読んでいる途中の値を上書きしない。
/// ルートシグネチャ：0 = ルート定数4つ b0、1～4 = ルートSRV t0～t3、5 = ルートUAV u0。
/// </summary>
internal sealed unsafe class StageMeshInstancing(GraphicsDevice Device,StageStaticBuffers StaticBuffers,string StageArtifactPath,uint FrameCount):IDisposable {
    internal const string ArtifactFileName="MeshInstancing.cgeshaderartifact";
    private const D3D12_RESOURCE_STATES VertexState=D3D12_RESOURCE_STATE_VERTEX_AND_CONSTANT_BUFFER;
    private readonly string ArtifactPath=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(StageArtifactPath))??string.Empty,ArtifactFileName);
    private readonly Dictionary<int,InstancedMesh>Meshes=[];
    private ID3D12RootSignature*RootSignature;
    private ID3D12PipelineState*PipelineState;
    private sealed class InstancedMesh {
        public required uint VertexCount;
        public required uint IndexCount;
        public required uint VertexStride;
        public required ulong RestAddress;
        public required int JointCount;
        public required int PoseCount;
        /// <summary>原点から、どの姿勢の頂点までも届く長さ。</summary>
        public required float Radius;
        public required StageMeshInstance[]Instances;
        public int Count;
        /// <summary>置き方が変わり、まだ頂点を書き出していない。</summary>
        public bool Pending;
        /// <summary>最後に記録したフレームで、頂点を書き出した。</summary>
        public bool Written;
        public ID3D12Resource*Influences;
        public ID3D12Resource*Poses;
        public ID3D12Resource*Upload;
        public byte*Mapped;
        public ID3D12Resource*Output;
        public required StageVertexExtra[]VertexExtras;
        /// <summary>1 つずつの色と値。渡さないメッシュでは空。</summary>
        public required StageMeshPiece[]Pieces;
        /// <summary>頂点の追加の値の後ろに、1 つずつの値と置き方を並べた物。材質の計算が読むときに初めて作り、フレームの枠の数だけ置く。</summary>
        public ID3D12Resource*PieceUpload;
        public byte*PieceMapped;
        /// <summary>置き方を変えた回数と、フレームの枠ごとの、写してある回。</summary>
        public int Version=1;
        public int[]PieceVersions=[];
    }
    /// <summary>1 つにつき並べる件数。シェーダーの <c>ProgramTransform</c> と同じ。</summary>
    private const int PieceRows=3;
    /// <summary>
    /// <paramref name="FrameIndex"/> の枠で読む、頂点の追加の値の場所。後ろに、1 つずつの値、置き方、値の 2～4 組目が 1 件ずつ並ぶ。まとめて描くメッシュでなければ 0。
    /// 使うのは材質の計算だけなので、呼ばれたときに作って写す。
    /// </summary>
    internal ulong PiecesAddress(int MeshIndex,uint FrameIndex){
        if(!this.Meshes.TryGetValue(MeshIndex,out var Mesh)){ return 0; }
        var Capacity=Mesh.VertexExtras.Length+Mesh.Instances.Length*PieceRows;
        var Size=(ulong)Capacity*(ulong)sizeof(StageVertexExtra);
        if(Mesh.PieceUpload==null){
            Mesh.PieceUpload=this.CreateBuffer(D3D12_HEAP_TYPE_UPLOAD,Size*FrameCount,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_GENERIC_READ,"creating the mesh piece upload ring");
            D3D12_RANGE NoRead=new();
            byte*Mapped;
            D3D12Diagnostics.EnsureSuccess(Mesh.PieceUpload->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping the mesh piece upload ring");
            Mesh.PieceMapped=Mapped;
            Mesh.PieceVersions=new int[FrameCount];
            for(var Frame=0u;Frame<FrameCount;Frame++){ Mesh.VertexExtras.CopyTo(new Span<StageVertexExtra>(Mapped+Size*Frame,Mesh.VertexExtras.Length)); }
        }
        if(Mesh.PieceVersions[FrameIndex]!=Mesh.Version){
            Mesh.PieceVersions[FrameIndex]=Mesh.Version;
            var Rows=new Span<StageVertexExtra>(Mesh.PieceMapped+Size*FrameIndex,Capacity)[Mesh.VertexExtras.Length..];
            for(var Index=0;Index<Mesh.Count;Index++){
                var Row=Rows.Slice(Index*PieceRows,PieceRows);
                Row[0]=new(){ Color=Vector4.One,Random=0.5f };
                Row[1]=PackPlacement(Mesh.Instances[Index]);
                if(Mesh.Pieces.Length==0){ continue; }
                ref readonly var Piece=ref Mesh.Pieces[Index];
                Row[0]=new(){ Color=Piece.Color,Values=Piece.Values,Random=Piece.Random,VertexCount=1 };
                Row[2]=StageVertexExtra.More(Piece.SecondValues,Piece.ThirdValues,Piece.FourthValues);
            }
        }
        return Mesh.PieceUpload->GetGPUVirtualAddress()+Size*FrameIndex;
    }
    /// <summary>置き方の行列（行ベクトル）の 4 行を、3 列ずつ 1 件に詰める。シェーダーの <c>ProgramPlacement</c> と同じ並び。</summary>
    internal static StageVertexExtra PackPlacement(in StageMeshInstance Instance){
        var X=Vector3.Transform(Vector3.UnitX,Instance.Rotation)*Instance.Scale.X;
        var Y=Vector3.Transform(Vector3.UnitY,Instance.Rotation)*Instance.Scale.Y;
        var Z=Vector3.Transform(Vector3.UnitZ,Instance.Rotation)*Instance.Scale.Z;
        return new(){ Color=new(X,Y.X),Uv1=new(Y.Y,Y.Z),Uv2=new(Z.X,Z.Y),Uv3=new(Z.Z,0f),Values=new(Instance.Position,0f) };
    }
    internal bool IsInstanced(int MeshIndex)=>this.Meshes.ContainsKey(MeshIndex);
    /// <summary>頂点がこのフレームで動いたか（影のページを描き直すため）。</summary>
    internal bool IsMoving(int MeshIndex)=>this.Meshes.TryGetValue(MeshIndex,out var Mesh)&&(Mesh.Pending||Mesh.Written);
    /// <summary>全員分の索引。k 人目の索引は、元の索引に「k×頂点の数」を足したもの。</summary>
    internal static uint[]RepeatIndices(IReadOnlyList<uint>Indices,int VertexCount,int Instances){
        var Result=new uint[checked(Indices.Count*Instances)];
        for(var Instance=0;Instance<Instances;Instance++){
            var Base=(uint)(Instance*VertexCount);
            var First=Instance*Indices.Count;
            for(var Index=0;Index<Indices.Count;Index++){
                Result[First+Index]=Indices[Index]+Base;
            }
        }
        return Result;
    }
    /// <summary>元の頂点が <paramref name="RestVertices"/> にあるメッシュを登録し、描くときの頂点バッファのビューを返す。最初は 0 人。</summary>
    internal D3D12_VERTEX_BUFFER_VIEW AddMesh(int MeshIndex,in StageMeshCreateInfo Info,ID3D12Resource*RestVertices,uint VertexStride){
        var Instancing=Info.Instancing!;
        var VertexCount=(uint)Info.Positions.Count;
        var JointCount=Info.Skin?.JointCount??0;
        Validate(Info);
        var OutputBytes=(ulong)VertexCount*VertexStride*(ulong)Instancing.MaximumInstances;
        var PieceCount=0;
        if(Instancing.HasPieces){ PieceCount=Instancing.MaximumInstances; }
        var Mesh=new InstancedMesh {
            VertexCount=VertexCount,
            IndexCount=(uint)Info.Indices.Count,
            VertexStride=VertexStride,
            RestAddress=RestVertices->GetGPUVirtualAddress(),
            JointCount=JointCount,
            PoseCount=JointCount==0?1:Instancing.Poses.Count/JointCount,
            Radius=Reach(Info),
            Instances=new StageMeshInstance[Instancing.MaximumInstances],
            VertexExtras=new StageVertexExtra[VertexCount],
            Pieces=new StageMeshPiece[PieceCount],
        };
        this.Meshes.Add(MeshIndex,Mesh);
        if(Info.Skin is{ }Skin){
            Mesh.Influences=StaticBuffers.Create<uint>(StageSkinning.PackInfluences(Skin.JointIndices,Skin.Weights,VertexCount,JointCount),"creating an instanced skin influence buffer");
            Mesh.Poses=StaticBuffers.Create<Matrix4x4>([.. Instancing.Poses],"creating an instanced pose table");
        }
        Mesh.Upload=this.CreateBuffer(D3D12_HEAP_TYPE_UPLOAD,(ulong)(Instancing.MaximumInstances*sizeof(StageMeshInstance))*FrameCount,D3D12_RESOURCE_FLAG_NONE,D3D12_RESOURCE_STATE_GENERIC_READ,"creating the mesh instance upload ring");
        D3D12_RANGE NoRead=new();
        byte*Mapped;
        D3D12Diagnostics.EnsureSuccess(Mesh.Upload->Map(0,&NoRead,(void**)&Mapped),"ID3D12Resource::Map","mapping the mesh instance upload ring");
        Mesh.Mapped=Mapped;
        for(var Index=0;Index<(int)VertexCount;Index++){
            var Uv=Info.Uvs[Index];
            if(Info.Extras is{ Count:>0 }Given){ Mesh.VertexExtras[Index]=Given[Index]; } else { Mesh.VertexExtras[Index]=new(){ Color=Vector4.One,Uv1=Uv,Uv2=Uv,Uv3=Uv }; }
        }
        Mesh.VertexExtras[0].VertexCount=VertexCount;
        Mesh.Output=this.CreateBuffer(D3D12_HEAP_TYPE_DEFAULT,OutputBytes,D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,VertexState,"creating an instanced vertex buffer");
        return new D3D12_VERTEX_BUFFER_VIEW { BufferLocation=Mesh.Output->GetGPUVirtualAddress(),StrideInBytes=VertexStride,SizeInBytes=(uint)OutputBytes };
    }
    internal static void Validate(in StageMeshCreateInfo Info){
        var Instancing=Info.Instancing!;
        if(Instancing.MaximumInstances is <1 or >StageInstancingCreateInfo.InstanceLimit){
            throw new ArgumentException($"An instanced mesh holds 1 to {StageInstancingCreateInfo.InstanceLimit} instances, not {Instancing.MaximumInstances}.");
        }
        if((ulong)Info.Positions.Count*48u*(ulong)Instancing.MaximumInstances>int.MaxValue||(ulong)Info.Indices.Count*4u*(ulong)Instancing.MaximumInstances>int.MaxValue){
            throw new ArgumentException("An instanced mesh needs less than 2 GiB of vertices and of indices for all its instances.");
        }
        if(Info.VirtualGeometry is not null){
            throw new ArgumentException("An instanced mesh cannot have virtual geometry.");
        }
        if(Info.Skin is{ }Skin){
            if(Skin.JointCount<=0||Skin.JointIndices.Count!=Info.Positions.Count*StageSkinning.InfluencesPerVertex||Skin.Weights.Count!=Skin.JointIndices.Count){
                throw new ArgumentException($"A skinned instanced mesh needs {StageSkinning.InfluencesPerVertex} influences per vertex and at least one joint.");
            }
            if(Instancing.Poses.Count==0||Instancing.Poses.Count%Skin.JointCount!=0){
                throw new ArgumentException($"The pose table has {Instancing.Poses.Count} matrices, which is not one or more poses of {Skin.JointCount} joints.");
            }
        } else if(Instancing.Poses.Count!=0){
            throw new ArgumentException("A pose table needs a skinned mesh.");
        }
    }
    private static float Reach(in StageMeshCreateInfo Info){
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        foreach(var Position in Info.Positions){
            Minimum=Vector3.Min(Minimum,Position);
            Maximum=Vector3.Max(Maximum,Position);
        }
        var Result=0f;
        IReadOnlyList<Matrix4x4>Poses=Info.Skin is null?[Matrix4x4.Identity]:Info.Instancing!.Poses;
        foreach(var Pose in Poses){
            for(var Corner=0;Corner<8;Corner++){
                var Point=new Vector3((Corner&1)==0?Minimum.X:Maximum.X,(Corner&2)==0?Minimum.Y:Maximum.Y,(Corner&4)==0?Minimum.Z:Maximum.Z);
                Result=MathF.Max(Result,Vector3.Transform(Point,Pose).Length());
            }
        }
        return Result;
    }
    /// <summary>次に記録するフレームからの置き方。描く索引の数と、全員を包む箱を返す。</summary>
    internal (uint IndexCount,Vector3 Minimum,Vector3 Maximum)SetInstances(int MeshIndex,ReadOnlySpan<StageMeshInstance>Instances,ReadOnlySpan<StageMeshPiece>Pieces){
        if(!this.Meshes.TryGetValue(MeshIndex,out var Mesh)){
            throw new ArgumentOutOfRangeException(nameof(MeshIndex),$"Mesh {MeshIndex} is not instanced.");
        }
        if(Instances.Length>Mesh.Instances.Length){
            throw new ArgumentException($"Mesh {MeshIndex} holds {Mesh.Instances.Length} instances, not {Instances.Length}.",nameof(Instances));
        }
        if(Mesh.Pieces.Length==0&&Pieces.Length!=0||Mesh.Pieces.Length!=0&&Pieces.Length!=Instances.Length){
            throw new ArgumentException($"Mesh {MeshIndex} was given {Pieces.Length} pieces for {Instances.Length} instances.",nameof(Pieces));
        }
        var Minimum=new Vector3(float.PositiveInfinity);
        var Maximum=new Vector3(float.NegativeInfinity);
        var Largest=0f;
        foreach(ref readonly var Instance in Instances){
            if(Mesh.JointCount>0&&(Instance.Pose>=Mesh.PoseCount||Instance.NextPose>=Mesh.PoseCount)){
                throw new ArgumentException($"An instance of mesh {MeshIndex} names pose {Math.Max(Instance.Pose,Instance.NextPose)} of {Mesh.PoseCount}.",nameof(Instances));
            }
            Minimum=Vector3.Min(Minimum,Instance.Position);
            Maximum=Vector3.Max(Maximum,Instance.Position);
            var Scale=Vector3.Abs(Instance.Scale);
            Largest=MathF.Max(Largest,MathF.Max(Scale.X,MathF.Max(Scale.Y,Scale.Z)));
        }
        Instances.CopyTo(Mesh.Instances);
        Pieces.CopyTo(Mesh.Pieces);
        Mesh.Version++;
        Mesh.Count=Instances.Length;
        Mesh.Pending=true;
        if(Instances.IsEmpty){ return (0u,Vector3.Zero,Vector3.Zero); }
        var Margin=new Vector3(Mesh.Radius*Largest);
        return (Mesh.IndexCount*(uint)Instances.Length,Minimum-Margin,Maximum+Margin);
    }
    /// <summary>置き方が変わったメッシュの頂点を書き出す。命令を積んだら true（compute の束縛に変わっているので、呼び出し側が戻す）。</summary>
    internal bool Record(ID3D12GraphicsCommandList*CommandList,uint FrameIndex){
        List<InstancedMesh>Changed=[];
        foreach(var Mesh in this.Meshes.Values){
            Mesh.Written=Mesh.Pending;
            Mesh.Pending=false;
            if(Mesh.Written&&Mesh.Count>0){ Changed.Add(Mesh); }
        }
        if(Changed.Count==0){ return false; }
        this.EnsurePipeline();
        CommandList->SetComputeRootSignature(this.RootSignature);
        CommandList->SetPipelineState(this.PipelineState);
        var Constants=stackalloc uint[4];
        Constants[3]=0;
        foreach(var Mesh in Changed){
            var Offset=(ulong)FrameIndex*(ulong)(Mesh.Instances.Length*sizeof(StageMeshInstance));
            Mesh.Instances.AsSpan(0,Mesh.Count).CopyTo(new Span<StageMeshInstance>(Mesh.Mapped+Offset,Mesh.Count));
            var ToWrite=D3D12_RESOURCE_BARRIER.InitTransition(Mesh.Output,VertexState,D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
            CommandList->ResourceBarrier(1,&ToWrite);
            Constants[0]=Mesh.VertexCount;
            Constants[1]=(uint)Mesh.Count;
            Constants[2]=(uint)Mesh.JointCount;
            CommandList->SetComputeRoot32BitConstants(0,4,Constants,0);
            CommandList->SetComputeRootShaderResourceView(1,Mesh.RestAddress);
            // 骨の無いメッシュは t1 と t2 を読まない。空のままにはできないので、元の頂点を渡す。
            CommandList->SetComputeRootShaderResourceView(2,Mesh.Influences==null?Mesh.RestAddress:Mesh.Influences->GetGPUVirtualAddress());
            CommandList->SetComputeRootShaderResourceView(3,Mesh.Poses==null?Mesh.RestAddress:Mesh.Poses->GetGPUVirtualAddress());
            CommandList->SetComputeRootShaderResourceView(4,Mesh.Upload->GetGPUVirtualAddress()+Offset);
            CommandList->SetComputeRootUnorderedAccessView(5,Mesh.Output->GetGPUVirtualAddress());
            CommandList->Dispatch((Mesh.VertexCount+63u)/64u,(uint)Mesh.Count,1);
            var ToRead=D3D12_RESOURCE_BARRIER.InitTransition(Mesh.Output,D3D12_RESOURCE_STATE_UNORDERED_ACCESS,VertexState);
            CommandList->ResourceBarrier(1,&ToRead);
        }
        return true;
    }
    private ID3D12Resource*CreateBuffer(D3D12_HEAP_TYPE Type,ulong Bytes,D3D12_RESOURCE_FLAGS Flags,D3D12_RESOURCE_STATES State,string Context){
        D3D12_HEAP_PROPERTIES Heap=new(Type);
        var Desc=D3D12_RESOURCE_DESC.Buffer(Bytes,Flags);
        ID3D12Resource*Buffer;
        D3D12Diagnostics.EnsureSuccess(Device.Device->CreateCommittedResource(&Heap,D3D12_HEAP_FLAG_NONE,&Desc,State,null,__uuidof<ID3D12Resource>(),(void**)&Buffer),
            "ID3D12Device::CreateCommittedResource",Context);
        return Buffer;
    }
    private void EnsurePipeline(){
        if(this.PipelineState!=null){ return; }
        if(!ShaderArtifactRuntime.TryLoad(this.ArtifactPath,ShaderArtifactTargetKind.Compute,out var Package,out var Error)||Package is null){
            throw new InvalidDataException($"Instanced meshes require '{this.ArtifactPath}': {Error}");
        }
        this.RootSignature=this.CreateRootSignature();
        fixed(byte*Code=Package.GetBytecode("CSMain")){
            D3D12_COMPUTE_PIPELINE_STATE_DESC Desc=new(){
                pRootSignature=this.RootSignature,
                CS=new D3D12_SHADER_BYTECODE { pShaderBytecode=Code,BytecodeLength=(nuint)Package.GetBytecode("CSMain").Length },
            };
            ID3D12PipelineState*Pipeline;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateComputePipelineState(&Desc,__uuidof<ID3D12PipelineState>(),(void**)&Pipeline),
                "ID3D12Device::CreateComputePipelineState","creating the mesh instancing pipeline");
            this.PipelineState=Pipeline;
        }
    }
    private ID3D12RootSignature*CreateRootSignature(){
        const uint SourceCount=4;
        var Parameters=stackalloc D3D12_ROOT_PARAMETER[(int)SourceCount+2];
        Parameters[0]=new D3D12_ROOT_PARAMETER { ParameterType=D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        Parameters[0].Constants=new D3D12_ROOT_CONSTANTS { ShaderRegister=0,Num32BitValues=4 };
        for(var Register=0u;Register<SourceCount;Register++){
            Parameters[1+Register]=new D3D12_ROOT_PARAMETER { ParameterType=D3D12_ROOT_PARAMETER_TYPE_SRV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
            Parameters[1+Register].Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=Register };
        }
        Parameters[1+SourceCount]=new D3D12_ROOT_PARAMETER { ParameterType=D3D12_ROOT_PARAMETER_TYPE_UAV,ShaderVisibility=D3D12_SHADER_VISIBILITY_ALL };
        Parameters[1+SourceCount].Descriptor=new D3D12_ROOT_DESCRIPTOR { ShaderRegister=0 };
        D3D12_ROOT_SIGNATURE_DESC Desc=new(){ NumParameters=SourceCount+2,pParameters=Parameters };
        ID3DBlob*Signature=null;
        ID3DBlob*Error=null;
        try {
            D3D12Diagnostics.EnsureSuccess(D3D12SerializeRootSignature(&Desc,D3D_ROOT_SIGNATURE_VERSION.D3D_ROOT_SIGNATURE_VERSION_1,&Signature,&Error),
                "D3D12SerializeRootSignature","serializing the mesh instancing root signature");
            ID3D12RootSignature*Result;
            D3D12Diagnostics.EnsureSuccess(Device.Device->CreateRootSignature(0,Signature->GetBufferPointer(),Signature->GetBufferSize(),__uuidof<ID3D12RootSignature>(),(void**)&Result),
                "ID3D12Device::CreateRootSignature","creating the mesh instancing root signature");
            return Result;
        } finally {
            if(Signature!=null){ _=Signature->Release(); }
            if(Error!=null){ _=Error->Release(); }
        }
    }
    public void Dispose(){
        foreach(var Mesh in this.Meshes.Values){
            if(Mesh.Influences!=null){ _=Mesh.Influences->Release(); }
            if(Mesh.Poses!=null){ _=Mesh.Poses->Release(); }
            if(Mesh.Upload!=null){ _=Mesh.Upload->Release(); }
            if(Mesh.Output!=null){ _=Mesh.Output->Release(); }
            if(Mesh.PieceUpload!=null){ _=Mesh.PieceUpload->Release(); }
        }
        this.Meshes.Clear();
        if(this.PipelineState!=null){ _=this.PipelineState->Release();this.PipelineState=null; }
        if(this.RootSignature!=null){ _=this.RootSignature->Release();this.RootSignature=null; }
    }
}
