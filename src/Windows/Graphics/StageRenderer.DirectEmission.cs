using System.Numerics;
using CSharpGameEngine.Lighting;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using TerraFX.Interop.DirectX;
using static CSharpGameEngine.Rendering.Pipeline.StageGpuLayouts;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 光る面を、直接光（面の光）と間接光のどちらか一方だけで数えるための部分。どちらで数えるかは
/// <see cref="StageLightSubmissions.PlanLocal"/> が決める。Lumen は光線ごとに除き、プローブ式はここで撮影から除く。
/// </summary>
public sealed unsafe partial class StageRenderer {
    /// <summary>プローブの撮影だけが使う物体の表。直接光で数えた物の発光を弱めてある。要るときだけ作る。</summary>
    private ID3D12Resource*ProbeInstanceBuffer;
    private byte*ProbeInstanceMapped;
    private bool ProbeInstancesWritten;
    private Func<int,Vector3,bool>?LumenShowsEmission;
    private Func<int,Vector3,bool>?ProbesShowEmission;
    private bool UsesProbes=>this.EnvironmentSettings.GlobalIllumination is not null&&this.GlobalIllumination!.IsSupported&&!this.LumenWanted;
    /// <summary>描画物の発光が、間接光でも数えられるか。間接光が動いていなければ null。</summary>
    private Func<int,Vector3,bool>?EmissionInIndirectLight{
        get {
            if(this.LumenWanted){ return this.LumenShowsEmission??=this.IsInLumenScene; }
            if(this.UsesProbes){ return this.ProbesShowEmission??=this.IsInProbeVolume; }
            return null;
        }
    }
    private bool IsInLumenScene(int ObjectIndex,Vector3 Position)=>
        (uint)ObjectIndex<(uint)this.ObjectCount&&this.ObjectInScene[ObjectIndex]
        &&this.GlobalDistanceField?.TryGetMeshRecord(this.ObjectMeshIndices[ObjectIndex],out _)==true
        &&Vector3.Distance(Position,this.CurrentCameraPosition)<=this.EnvironmentSettings.Lumen!.Value.SceneViewDistanceMeters;
    private bool IsInProbeVolume(int ObjectIndex,Vector3 Position){
        var Settings=this.EnvironmentSettings.GlobalIllumination!.Value;
        var Away=Vector3.Abs(Position-Settings.Center);
        return Away.X<=Settings.HalfExtent.X&&Away.Y<=Settings.HalfExtent.Y&&Away.Z<=Settings.HalfExtent.Z;
    }
    /// <summary>このフレームのプローブの撮影が使う物体の表。発光を除く物が無ければ null（主な描画の表をそのまま使う）。</summary>
    private StageInstanceData*ProbeInstancesForThisFrame(){
        this.ProbeInstancesWritten=this.UsesProbes&&this.Lights.DirectEmission.Count>0;
        if(!this.ProbeInstancesWritten){ return null; }
        if(this.ProbeInstanceBuffer==null){
            this.CreateUploadBuffer(checked(InstanceDataSize*(uint)this.ObjectCapacity*FrameCount),out this.ProbeInstanceBuffer,out this.ProbeInstanceMapped,"creating the probe instance table");
        }
        return (StageInstanceData*)(this.ProbeInstanceMapped+this.InstanceTableOffset(this.FrameIndex));
    }
    /// <summary>プローブの撮影に残す発光の割合。距離は、プローブの範囲の一番近い点から測る。</summary>
    private float ProbeEmissionShare(int ObjectIndex){
        if(!this.Lights.DirectEmission.TryGetValue(ObjectIndex,out var Direct)){ return 1f; }
        var Settings=this.EnvironmentSettings.GlobalIllumination!.Value;
        var Centre=Vector3.Transform(this.MeshBoundsCentres[this.ObjectMeshIndices[ObjectIndex]],this.ObjectTransforms[ObjectIndex]);
        var Nearest=Vector3.Clamp(Centre,Settings.Center-Settings.HalfExtent,Settings.Center+Settings.HalfExtent);
        return Direct.IndirectShare(Vector3.Distance(Centre,Nearest));
    }
    /// <summary>プローブの撮影へ、発光を弱めた物体の表と、代わりに照らす光る面の一覧を束縛する。除く物が無ければ何もせず false。</summary>
    private bool BindProbeEmission(){
        if(!this.ProbeInstancesWritten){ return false; }
        var Offset=this.ForwardPlusTileFrameSize-2u*ForwardPlusTileRecordStride;
        var Record=(uint*)(this.ForwardPlusTileFrameSlot(this.FrameIndex)+Offset);
        var Count=0u;
        for(var Light=0;Light<this.Lights.SelectedLocals.Count&&Count<MaxLightsPerForwardPlusTile;Light++){
            var Selected=this.Lights.SelectedLocals[Light];
            if(Selected.ShadowKind==PhysicalLightKind.Emissive&&this.Lights.DirectEmission.ContainsKey(Selected.ObjectIndex)){ Record[++Count]=(uint)Light; }
        }
        Record[0]=Count;
        this.CommandList->SetGraphicsRootShaderResourceView(4,this.GetForwardPlusTileListAddress(this.FrameIndex)+Offset);
        this.CommandList->SetGraphicsRootShaderResourceView(InstanceTableRootParameter,this.ProbeInstanceBuffer->GetGPUVirtualAddress()+this.InstanceTableOffset(this.FrameIndex));
        return true;
    }
    private void RetireProbeInstances(){
        if(this.ProbeInstanceBuffer==null){ return; }
        this.ProbeInstanceBuffer->Unmap(0,null);
        this.ProbeInstanceMapped=null;
        this.Retire(this.ProbeInstanceBuffer);
        this.ProbeInstanceBuffer=null;
    }
    private void ReleaseProbeInstances(){
        if(this.ProbeInstanceBuffer==null){ return; }
        this.ProbeInstanceBuffer->Unmap(0,null);
        this.ProbeInstanceMapped=null;
        _=this.ProbeInstanceBuffer->Release();
        this.ProbeInstanceBuffer=null;
    }
}
