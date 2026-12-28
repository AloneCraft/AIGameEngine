using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using EcsWorld=CSharpGameEngine.Entities.World;

namespace CSharpGameEngine.Runtime.Windows;

public sealed partial class EngineHost{
    private readonly List<PhysicsRayHit>OcclusionHits=[];

    /// <summary>耳と音源の間の 3 本の光線のうち、遮られた割合。耳か音源の場所が分からなければ false。</summary>
    internal bool TryOcclusion(Entity Source,EcsWorld World,in AudioOcclusion Occlusion,out float Amount){
        Amount=0f;
        if(!this.HasAudioListener
            ||RuntimeWorldTransform.TryResolveWorld(Source,World,out FixedAffineTransform Pose,out var Frame)!=FixedTransformResolveStatus.Success
            ||Frame!=this.AudioListenerFrame){return false;}
        var Ear=Position(this.AudioListenerFrameLocalPose);
        var Sound=Position(Pose);
        var Side=Logical.Vector3.Cross(Logical.Vector3.UnitU,Sound-Ear).TryNormalize(out var Across)?Across:Logical.Vector3.UnitR;
        var Width=float.IsFinite(Occlusion.Width)&&Occlusion.Width>0f?Occlusion.Width:0f;
        var Offset=Side*LogicalScalar.FromSingle(Width);
        var Blocked=0;
        if(this.Blocks(Source,World,Ear,Sound,Occlusion.Layers)){Blocked++;}
        if(this.Blocks(Source,World,Ear,Sound+Offset,Occlusion.Layers)){Blocked++;}
        if(this.Blocks(Source,World,Ear,Sound-Offset,Occlusion.Layers)){Blocked++;}
        Amount=Blocked/3f;
        return true;
    }
    private static Logical.Vector3 Position(in FixedAffineTransform Pose)=>new(Pose.M41,Pose.M42,Pose.M43);
    private bool Blocks(Entity Source,EcsWorld World,Logical.Vector3 From,Logical.Vector3 To,PhysicsLayerMask Layers){
        var Line=To-From;
        if(!Line.TryNormalize(out var Direction)||!LogicalScalar.TrySquareRoot(Line.LengthSquared,out var Length)){return false;}
        this.OcclusionHits.Clear();
        this.PhysicsWorld.Raycast(new PhysicsRay(From,Direction,Length),Layers,this.OcclusionHits);
        foreach(var Hit in this.OcclusionHits){
            if(OwnedBy(Hit.Entity,Source,World)||OwnedBy(Hit.Entity,this.AudioListenerEntity,World)){continue;}
            if(World.TryGetComponent(Hit.Entity,out Collider Shape)&&Shape.IsTrigger){continue;}
            return true;
        }
        return false;
    }
    /// <summary><paramref name="Body"/> が <paramref name="Owner"/> 自身か、その親か。</summary>
    private static bool OwnedBy(Entity Body,Entity Owner,EcsWorld World){
        // 親が輪になっていても、終わるようにする。
        for(var Depth=0;Depth<32;Depth++){
            if(Body.Equals(Owner)){return true;}
            if(!World.TryGetComponent(Owner,out Parent Above)){return false;}
            Owner=Above.Value;
        }
        return false;
    }
}
