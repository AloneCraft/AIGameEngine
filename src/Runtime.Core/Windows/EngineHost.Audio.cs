using AIGameEngine.Rendering.Server;
using System.Numerics;
using AIGameEngine.Audio;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Input;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.View;
using AIGameEngine.Runtime.Physics;
using AIGameEngine.Runtime.Simulation;
using AIGameEngine.World;
using RenderCamera=AIGameEngine.Rendering.View.RenderCamera;
using EcsWorld=AIGameEngine.Entities.World;

namespace AIGameEngine.Runtime.Windows;

public sealed partial class EngineHost {
    internal void BeginAudioFrame(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.AudioOutputStorage?.ReapOneShots();
        this.SoundStorage?.BeginSources();
        this.AudioSourcesStorage.Clear();
        this.AudioListenerFrameLocalPose=default;
        this.AudioListenerFrame=default;
        this.AudioListenerEntity=default;
        this.HasAudioListener=false;
    }

    internal void SetAudioListener(Entity Entity,in FixedAffineTransform FrameLocalPose,ReferenceFrameId Frame){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.HasAudioListener&&!this.AudioListenerEntity.Equals(Entity)){
            throw new InvalidOperationException("Runtime requires exactly one active AudioListener.");
        }
        if(!this.FrameSnapshot.Contains(Frame)){
            throw new InvalidOperationException($"The audio listener reference frame is not active: {Frame}.");
        }
        this.AudioListenerEntity=Entity;
        this.AudioListenerFrameLocalPose=FrameLocalPose;
        this.AudioListenerFrame=Frame;
        this.HasAudioListener=true;
    }

    /// <summary>
    /// リスナーから見たワールド位置の距離とパン（ADR-0077）。Entityの姿勢を解決できない場合、またはこのフレームにAudioListenerが
    /// 提出されなかった場合はfalse。その場合、呼び出し側は空間化せず音を再生する。
    /// </summary>
    internal bool TrySpatialize(Entity Source,out AudioSpatialMix Mix){
        Mix=default;
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.HasAudioListener){ return false; }
        if(RuntimeWorldTransform.TryResolveWorld(Source,this.World,out FixedAffineTransform Pose,out var Frame)!=FixedTransformResolveStatus.Success){ return false; }
        if(RuntimeWorldTransform.TryToCameraRelativeMatrix(Pose,Frame,this.AudioListenerFrameLocalPose,this.AudioListenerFrame,this.FrameSnapshot,out Matrix4x4 Relative)!=FixedTransformStatus.Success){ return false; }
        return AudioSpatializer.TryCalculate(Relative.Translation,AudioSpatialParameters.Default,out Mix);
    }

    /// <summary>耳の場所を、<paramref name="Place"/> から見た値で返す。耳が無ければ false。</summary>
    internal bool TryListenerFrom(in FixedAffineTransform Place,ReferenceFrameId Frame,out Vector3 Ear){
        Ear=default;
        if(!this.HasAudioListener||RuntimeWorldTransform.TryToCameraRelativeMatrix(Place,Frame,this.AudioListenerFrameLocalPose,this.AudioListenerFrame,this.FrameSnapshot,out Matrix4x4 Relative)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(Relative,out var Inverse)){ return false; }
        Ear=Inverse.Translation;
        return true;
    }

    internal bool TrySubmitAudioSource(Entity Entity,in FixedAffineTransform FrameLocalPose,
        ReferenceFrameId Frame,float Volume,float MinimumDistance,float MaximumDistance,bool Loop,out AudioSpatialMix Mix){
        Mix=default;
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.HasAudioListener||!float.IsFinite(Volume)||Volume is <0f or >4f){ return false; }
        AudioSpatialParameters SpatialParameters;
        try { SpatialParameters=new AudioSpatialParameters(MinimumDistance,MaximumDistance); }
        catch(ArgumentOutOfRangeException){ return false; }
        FixedTransformStatus Status=RuntimeWorldTransform.TryToCameraRelativeMatrix(
            FrameLocalPose,Frame,this.AudioListenerFrameLocalPose,this.AudioListenerFrame,
            this.FrameSnapshot,out Matrix4x4 Relative);
        if(Status!=FixedTransformStatus.Success){ return false; }
        if(!AudioSpatializer.TryCalculate(Relative.Translation,SpatialParameters,out Mix)){
            return false;
        }
        this.AudioSourcesStorage.Add(new AudioSourceSnapshot(
            Entity,Relative.Translation,Volume,Mix,Loop));
        return true;
    }
}
