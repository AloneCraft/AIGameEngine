using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.ShaderArtifacts;
using TerraFX.Interop.DirectX;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 材質の計算（<see cref="StageMaterialProgram"/>）の描画。材質ごとの値は 1 本の並び（t30）に置き、特別な表面の表がその場所を指す。
/// 値だけが違う材質は、同じ PSO を使う。PSO は、計算と描き方の組を初めて使うときに作る。
/// </summary>
public sealed unsafe partial class StageRenderer {
    private readonly List<StageMaterialProgram>Programs=[];
    private readonly Dictionary<StageMaterialProgram,int>ProgramNumbers=[];
    /// <summary>材質ごとの計算の番号（1 から。0 は計算なし）。</summary>
    private int[]MaterialPrograms=[];
    /// <summary>材質ごとの、値の並びの中の場所。</summary>
    private (int First,int Count)[]MaterialProgramRows=[];
    /// <summary>値の並び。先頭は、全部の材質で共通の行。</summary>
    private Vector4[]ProgramRows=new Vector4[64];
    private int ProgramRowCount=MaterialProgramDocument.SharedRows;
    /// <summary>使わなくなった場所。行の数ごとに分けて、同じ数の材質で使い直す。</summary>
    private readonly Dictionary<int,Stack<int>>FreeProgramRows=[];
    private ID3D12Resource*ProgramRowsBuffer;
    private byte*ProgramRowsMapped;
    private int ProgramRowsCapacity;
    private (float Seconds,float DeltaSeconds)MaterialTime;
    /// <summary>形ごとの、頂点の追加の値（無い形は 0）。</summary>
    private readonly List<nint>VertexExtraBuffers=[];
    /// <summary>追加の値が無い形を描くときに、代わりに結び付ける 1 件だけの置き場。</summary>
    private ID3D12Resource*NoVertexExtras;
    private static D3D12_ROOT_PARAMETER ProgramTable(uint Register){
        var Parameter=PixelTable(Register);
        Parameter.ShaderVisibility=D3D12_SHADER_VISIBILITY.D3D12_SHADER_VISIBILITY_ALL;
        return Parameter;
    }
    private int ProgramOf(int ObjectIndex)=>this.MaterialPrograms[this.ObjectMaterialIndices[ObjectIndex]];
    /// <summary>材質の計算が頂点を動かす物体か。動きは描画器には分からないので、影は毎フレーム描き直す。</summary>
    private bool MovesVertices(int ObjectIndex)=>this.SurfaceOf(ObjectIndex)?.Program?.Program.Document.HasOffset==true;
    public void SetMaterialTime(float Seconds,float DeltaSeconds){
        this.ThrowIfDisposed();
        this.MaterialTime=(Seconds,DeltaSeconds);
    }
    /// <summary>計算の番号と値の場所を決めて値を書き、場所を返す。</summary>
    private uint SetUpProgram(int MaterialIndex,StageMaterialProgramInputs?Inputs){
        if(Inputs is null){
            this.ReleaseProgramRows(MaterialIndex);
            this.MaterialPrograms[MaterialIndex]=0;
            return 0;
        }
        var Document=Inputs.Program.Document;
        if(Inputs.Values.Length!=Document.Values.Count||Inputs.Textures.Length!=Document.Textures.Count){
            throw new ArgumentException($"The material program needs {Document.Values.Count} values and {Document.Textures.Count} textures, but got {Inputs.Values.Length} and {Inputs.Textures.Length}.",nameof(Inputs));
        }
        this.MaterialPrograms[MaterialIndex]=this.NumberOf(Inputs.Program);
        if(this.MaterialProgramRows[MaterialIndex].Count!=Document.RowCount){
            this.ReleaseProgramRows(MaterialIndex);
            this.MaterialProgramRows[MaterialIndex]=(this.TakeProgramRows(Document.RowCount),Document.RowCount);
        }
        var First=this.MaterialProgramRows[MaterialIndex].First;
        this.WriteInputs(Inputs,this.ProgramRows.AsSpan(First,Document.RowCount));
        return (uint)First;
    }
    private int NumberOf(StageMaterialProgram Program){
        if(!this.ProgramNumbers.TryGetValue(Program,out var Number)){
            this.Programs.Add(Program);
            Number=this.Programs.Count;
            this.ProgramNumbers.Add(Program,Number);
        }
        return Number;
    }
    /// <summary>材質の値と、画像の番号を並べる。画像がまだ描画器に無ければ、ここで作る。</summary>
    private void WriteInputs(StageMaterialProgramInputs Inputs,Span<Vector4>Rows){
        Inputs.Values.CopyTo(Rows);
        for(var Index=0;Index<Inputs.Textures.Length;Index++){
            var Srgb=Inputs.Program.Document.Textures[Index].Srgb;
            var Texture=this.GetOrCreateMaterialTexture(Inputs.Textures[Index]??RenderMaterialDefaults.White,Srgb?RenderTextureColorSpace.Srgb:RenderTextureColorSpace.Linear);
            Rows[Inputs.Values.Length+Index/4][Index%4]=this.GetOrAddMaterialTextureView((nint)Texture,Srgb);
        }
    }
    private int TakeProgramRows(int Count){
        if(Count==0){ return 0; }
        if(this.FreeProgramRows.TryGetValue(Count,out var Free)&&Free.TryPop(out var Reused)){ return Reused; }
        var First=this.ProgramRowCount;
        this.ProgramRowCount+=Count;
        if(this.ProgramRowCount>this.ProgramRows.Length){ Array.Resize(ref this.ProgramRows,Math.Max(this.ProgramRowCount,this.ProgramRows.Length*2)); }
        return First;
    }
    private void ReleaseProgramRows(int MaterialIndex){
        var (First,Count)=this.MaterialProgramRows[MaterialIndex];
        this.MaterialProgramRows[MaterialIndex]=default;
        if(Count==0){ return; }
        if(!this.FreeProgramRows.TryGetValue(Count,out var Free)){ this.FreeProgramRows.Add(Count,Free=new()); }
        Free.Push(First);
    }
    private ID3D12PipelineState*ProgramPipeline(in StagePipelineDesc Desc,int Program){
        if(StagePipelines.MaterialProgram(Desc,Program) is not{ }Variant){ return this.ResolvePipelineState(Desc); }
        return this.ProgramPipeline(Variant);
    }
    /// <summary>材質の計算の PSO。初めて使うときに作る。</summary>
    private ID3D12PipelineState*ProgramPipeline(in StagePipelineDesc Variant){
        if(!this.PipelineStates.TryGetValue(Variant,out var Pipeline)){
            Pipeline=(nint)this.CreatePipelineState(Variant);
            this.PipelineStates.Add(Variant,Pipeline);
        }
        return (ID3D12PipelineState*)Pipeline;
    }
    private ulong ProgramRowsOffset=>(ulong)this.FrameIndex*(ulong)this.ProgramRowsCapacity*(ulong)sizeof(Vector4);
    private ulong ProgramRowsAddress=>this.ProgramRowsBuffer->GetGPUVirtualAddress()+this.ProgramRowsOffset;
    private void CreateProgramTables(){
        this.NoVertexExtras=this.StaticBuffers!.Create<StageVertexExtra>([new(){ Color=Vector4.One,VertexCount=1 }],"creating the empty vertex extras");
        this.VolumeBoxes=[.. Enumerable.Range(0,(int)FrameCount).Select(_=>new UploadPages(this.Device!))];
        this.CreateProgramRowsBuffer();
    }
    private void CreateProgramRowsBuffer(){
        this.ProgramRowsCapacity=this.ProgramRows.Length;
        this.CreateUploadBuffer(checked((uint)(sizeof(Vector4)*this.ProgramRowsCapacity*FrameCount)),out this.ProgramRowsBuffer,out this.ProgramRowsMapped,"creating the material program rows");
    }
    /// <summary>このフレームで全部の材質が読む値を書く。描画の原点は、仮想シャドウと同じ区画から求める。</summary>
    private void WriteProgramRows(){
        this.VolumeBoxes[this.FrameIndex].Reset();
        if(this.ProgramRowsCapacity<this.ProgramRows.Length){
            this.ProgramRowsBuffer->Unmap(0,null);
            this.Retire(this.ProgramRowsBuffer);
            this.CreateProgramRowsBuffer();
        }
        var ViewProjection=this.CurrentViewProjection;
        var Forward=new Vector3(ViewProjection.M14,ViewProjection.M24,ViewProjection.M34);
        // 平行に写すカメラでは、奥行きで w が変わらない。影の段は画面の行列を持たないので、写し方の印（1 なら平行）もここで渡す。
        var Parallel=0f;
        if(Forward.LengthSquared()<1e-12f){
            Parallel=1f;
            if(Matrix4x4.Invert(ViewProjection,out var Inverse)){ Forward=new(Inverse.M31,Inverse.M32,Inverse.M33); }
        }
        if(Forward.LengthSquared()>0f){ Forward=Vector3.Normalize(Forward); } else { Forward=Vector3.UnitZ; }
        this.ProgramRows[0]=new(this.MaterialTime.Seconds,this.MaterialTime.DeltaSeconds,1f/Math.Max(this.Width,1),1f/Math.Max(this.Height,1));
        this.ProgramRows[1]=new(WorldOrigin(this.ShadowAnchor),0f);
        this.ProgramRows[2]=new(this.CurrentCameraPosition,0f);
        this.ProgramRows[3]=new(Forward,Parallel);
        this.ProgramRows.AsSpan(0,this.ProgramRowCount).CopyTo(new Span<Vector4>(this.ProgramRowsMapped+this.ProgramRowsOffset,this.ProgramRowsCapacity));
    }
    /// <summary>材質に見せる、描画の原点の世界の座標[m]。単精度で模様が崩れないよう、65,536 m ごとに同じ値へ戻す。</summary>
    internal static Vector3 WorldOrigin(VirtualShadowAnchor Anchor){
        static float Wrap(long Cell)=>((Cell+32&63)-32)*(float)VirtualShadowAnchor.CellSizeMeters;
        return new Vector3(Wrap(Anchor.CellX),Wrap(Anchor.CellY),Wrap(Anchor.CellZ))+Anchor.DrawingOriginOffset;
    }
    private void ReleaseProgramTables(){
        if(this.ProgramRowsBuffer!=null){
            this.ProgramRowsBuffer->Unmap(0,null);
            _=this.ProgramRowsBuffer->Release();
            this.ProgramRowsBuffer=null;
            this.ProgramRowsMapped=null;
        }
        foreach(var Buffer in this.VertexExtraBuffers){
            if(Buffer!=0){ _=((ID3D12Resource*)Buffer)->Release(); }
        }
        this.VertexExtraBuffers.Clear();
        foreach(var Pages in this.VolumeBoxes){ Pages.Release(); }
        this.VolumeBoxes=[];
        this.ReleaseCanvasResources();
        if(this.NoVertexExtras!=null){ _=this.NoVertexExtras->Release();this.NoVertexExtras=null; }
    }
    private void SetVertexExtras(int MeshIndex,in StageMeshCreateInfo Mesh){
        while(this.VertexExtraBuffers.Count<=MeshIndex){ this.VertexExtraBuffers.Add(0); }
        if(Mesh.HasPieces){ _=this.PieceMeshes.Add(MeshIndex); } else { _=this.PieceMeshes.Remove(MeshIndex); }
        if(this.VertexExtraBuffers[MeshIndex]!=0){ this.Retire((ID3D12Resource*)this.VertexExtraBuffers[MeshIndex]);this.VertexExtraBuffers[MeshIndex]=0; }
        _=this.MorePieceMeshes.Remove(MeshIndex);
        if(Mesh.Extras is not{ Count:>0 }Extras){ return; }
        var VertexCount=Mesh.Positions.Count;
        if(Mesh.HasPieces&&Extras.Count==VertexCount*2){ _=this.MorePieceMeshes.Add(MeshIndex); } else if(Extras.Count!=VertexCount){ throw new ArgumentException($"{VertexCount} vertices need the same number of extras, not {Extras.Count}.",nameof(Mesh)); }
        StageVertexExtra[]Values=[.. Extras];
        Values[0].VertexCount=(uint)VertexCount;
        this.VertexExtraBuffers[MeshIndex]=(nint)this.StaticBuffers!.Create<StageVertexExtra>(Values,"creating the vertex extras");
    }
    /// <summary>計算で描く物体に、頂点の追加の値を結び付け、描画の印を返す。</summary>
    private StageDrawFlags BindVertexExtras(int ObjectIndex,uint RootParameter){
        if(this.ProgramOf(ObjectIndex)==0){ return StageDrawFlags.None; }
        var MeshIndex=this.ObjectMeshIndices[ObjectIndex];
        var Flags=StageDrawFlags.VertexExtras;
        if(this.PieceMeshes.Contains(MeshIndex)){ Flags|=StageDrawFlags.VertexPieces; }
        if(this.MorePieceMeshes.Contains(MeshIndex)){ Flags|=StageDrawFlags.MorePieceValues; }
        var Address=this.DynamicMeshes!.ExtrasAddress(MeshIndex);
        if(Address==0){
            Address=this.Instancing!.PiecesAddress(MeshIndex,this.FrameIndex);
            if(Address!=0){ Flags=StageDrawFlags.VertexExtras|StageDrawFlags.InstancePieces; }
        }
        if(Address==0){
            if(MeshIndex>=this.VertexExtraBuffers.Count||this.VertexExtraBuffers[MeshIndex]==0){ return StageDrawFlags.None; }
            Address=((ID3D12Resource*)this.VertexExtraBuffers[MeshIndex])->GetGPUVirtualAddress();
        }
        this.CommandList->SetGraphicsRootShaderResourceView(RootParameter,Address);
        return Flags;
    }
    /// <summary>頂点の追加の値に、1 個ごとの値も入っているメッシュ。</summary>
    private readonly HashSet<int>PieceMeshes=[];
    /// <summary>そのうち、値の 2～4 組目も入っているメッシュ。</summary>
    private readonly HashSet<int>MorePieceMeshes=[];
    /// <summary>体積の材質が読む、形の外接箱。フレームの枠ごとに置く。</summary>
    private UploadPages[]VolumeBoxes=[];
    private bool FillsVolume(int ObjectIndex)=>this.SurfaceOf(ObjectIndex)?.Program?.Program.Document.Blend==MaterialProgramBlend.Volume;
    /// <summary>体積の材質の物体を描く。形は描かず、外接箱の 6 面を頂点シェーダーが作る。</summary>
    private void DrawVolume(int ObjectIndex,uint BoxRootParameter=VertexExtrasRootParameter){
        var MeshIndex=this.ObjectMeshIndices[ObjectIndex];
        var Box=(StageVertexExtra*)this.VolumeBoxes[this.FrameIndex].Take((ulong)sizeof(StageVertexExtra),out var Address);
        *Box=new(){ Color=new(this.MeshBoundsMinimums[MeshIndex],0f),Values=new(this.MeshBoundsMaximums[MeshIndex],0f),VertexCount=1 };
        this.CommandList->SetGraphicsRootShaderResourceView(BoxRootParameter,Address);
        this.SetDrawConstants(ObjectIndex);
        this.CommandList->DrawInstanced(36,1,0,0);
    }
}
