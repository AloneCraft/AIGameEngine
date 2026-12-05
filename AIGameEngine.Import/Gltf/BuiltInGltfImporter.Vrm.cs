using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using AIGameEngine.Contracts;
using AIGameEngine.Cooking.Interchange;
using SharpGLTF.Schema2;
namespace AIGameEngine.Import.Gltf;
public sealed partial class BuiltInGltfImporter{
    private static readonly Dictionary<string,HumanoidBone>VrmBoneRoles=Enum.GetValues<HumanoidBone>()
        .ToDictionary(Bone=>JsonNamingPolicy.CamelCase.ConvertName(Bone.ToString()),StringComparer.Ordinal);
    private static JsonElement ReadVrmExtension(string?Json){
        if(Json is null){throw new InvalidDataException("IMP161: VRM 1.0 requires a glTF JSON chunk.");}
        using var Document=JsonDocument.Parse(Json);
        if(!Document.RootElement.TryGetProperty("extensions",out var Extensions)||Extensions.ValueKind!=JsonValueKind.Object||
            !Extensions.TryGetProperty("VRMC_vrm",out var Extension)||Extension.ValueKind!=JsonValueKind.Object||
            !Extension.TryGetProperty("specVersion",out var Version)||Version.ValueKind!=JsonValueKind.String||Version.GetString()!="1.0"){
            throw new InvalidDataException("IMP161: The .vrm file must declare VRMC_vrm specVersion 1.0.");
        }
        return Extension.Clone();
    }
    private static JsonElement ReadUnityHumanoid(string?Json){
        if(Json is null){return default;}
        using var Document=JsonDocument.Parse(Json);
        if(!Document.RootElement.TryGetProperty("extras",out var Extras)||Extras.ValueKind!=JsonValueKind.Object||
            !Extras.TryGetProperty(HumanoidBones.UnityGltfExtras,out var Humanoid)){return default;}
        if(Humanoid.ValueKind!=JsonValueKind.Object||!Humanoid.TryGetProperty("version",out var Version)||
            Version.ValueKind!=JsonValueKind.Number||!Version.TryGetInt32(out var Number)||Number!=1){
            throw new InvalidDataException("IMP161: The Unity humanoid mapping must use version 1.");
        }
        return Humanoid.Clone();
    }
    private static InterchangeAvatar ReadHumanoidAvatar(JsonElement Source,ModelRoot Model,IReadOnlyDictionary<Node,int>NodeMap,
        ref ImmutableArray<InterchangeSkeleton>Skeletons,ref ImmutableArray<InterchangeSkin>Skins,string MappingSource){
        if(Source.ValueKind!=JsonValueKind.Object||!Source.TryGetProperty("humanoid",out var Humanoid)||Humanoid.ValueKind!=JsonValueKind.Object||
            !Humanoid.TryGetProperty("humanBones",out var Bones)||Bones.ValueKind!=JsonValueKind.Object){
            throw new InvalidDataException($"IMP161: {MappingSource} has no humanoid.humanBones mapping.");
        }
        var ByRole=new SortedDictionary<HumanoidBone,Node>();
        var Assigned=new HashSet<Node>();
        foreach(var Entry in Bones.EnumerateObject()){
            if(!VrmBoneRoles.TryGetValue(Entry.Name,out var Role)){continue;}
            if(Entry.Value.ValueKind!=JsonValueKind.Object||!Entry.Value.TryGetProperty("node",out var NodeValue)||
                NodeValue.ValueKind!=JsonValueKind.Number||!NodeValue.TryGetInt32(out var NodeIndex)||(uint)NodeIndex>=(uint)Model.LogicalNodes.Count){
                throw new InvalidDataException($"IMP161: {MappingSource} bone '{Entry.Name}' refers to an invalid glTF node.");
            }
            var Node=Model.LogicalNodes[NodeIndex];
            if(!ByRole.TryAdd(Role,Node)||!Assigned.Add(Node)){
                throw new InvalidDataException($"IMP161: {MappingSource} bone '{Entry.Name}' duplicates a role or glTF node.");
            }
        }
        var Missing=HumanoidBones.Required.Where(Role=>!ByRole.ContainsKey(Role)).ToArray();
        if(Missing.Length!=0){throw new InvalidDataException($"IMP161: {MappingSource} mapping is missing {string.Join(", ",Missing)}.");}
        var Hips=ByRole[HumanoidBone.Hips];
        var LeftFoot=ByRole[HumanoidBone.LeftFoot];
        var RightFoot=ByRole[HumanoidBone.RightFoot];
        var HipsHeight=MathF.Max(0,Hips.WorldMatrix.M42-MathF.Min(LeftFoot.WorldMatrix.M42,RightFoot.WorldMatrix.M42));
        for(int Index=0;Index<Skeletons.Length;Index++){
            var Skeleton=Skeletons[Index];
            var JointByNode=Skeleton.JointNodes.Select((NodeIndex,JointIndex)=>(NodeIndex,JointIndex))
                .ToDictionary(Pair=>Pair.NodeIndex,Pair=>Pair.JointIndex);
            if(ByRole.Values.Any(Node=>!JointByNode.ContainsKey(NodeMap[Node]))){continue;}
            return CreateAvatar(Index,Skeleton,JointByNode);
        }
        if(TryShareAvatarSkeleton(NodeMap,ByRole,Hips,Skeletons,Skins)is{}Shared){
            Skeletons=[Shared.Skeleton];
            Skins=Shared.Skins;
            var JointByNode=Shared.Skeleton.JointNodes.Select((Node,Joint)=>(Node,Joint))
                .ToDictionary(Pair=>Pair.Node,Pair=>Pair.Joint);
            return CreateAvatar(0,Shared.Skeleton,JointByNode);
        }
        throw new InvalidDataException($"IMP161: {MappingSource} bones are not covered by skins from the same glTF rig.");
        InterchangeAvatar CreateAvatar(int Index,InterchangeSkeleton Skeleton,IReadOnlyDictionary<int,int>JointByNode){
            var Root=Hips;
            while(Root.VisualParent is{}Parent&&JointByNode.ContainsKey(NodeMap[Parent])){Root=Parent;}
            return new(Index,NodeMap[Root],[..ByRole.Select(Pair=>new InterchangeHumanBone(Pair.Key,JointByNode[NodeMap[Pair.Value]]))],
                ReferencePoseKind.Unknown,[..Enumerable.Repeat(Quaternion.Identity,Skeleton.JointNodes.Length)],HipsHeight,MappingSource,[]);
        }
    }
    private static(InterchangeSkeleton Skeleton,ImmutableArray<InterchangeSkin>Skins)?TryShareAvatarSkeleton(
        IReadOnlyDictionary<Node,int>NodeMap,IReadOnlyDictionary<HumanoidBone,Node>Roles,Node Hips,
        ImmutableArray<InterchangeSkeleton>Skeletons,ImmutableArray<InterchangeSkin>Skins){
        if(Skins.Length<2){return null;}
        var Included=Skeletons.SelectMany(Skeleton=>Skeleton.JointNodes).ToHashSet();
        bool IsInRig(Node Node,Node Root){
            for(Node?Current=Node;Current is not null;Current=Current.VisualParent){
                if(Current==Root){return true;}
            }
            return false;
        }
        if(Roles.Values.Any(Bone=>!Included.Contains(NodeMap[Bone])||!IsInRig(Bone,Hips))){return null;}
        var Root=Hips;
        while(Root.VisualParent is{}Parent&&Included.Contains(NodeMap[Parent])){Root=Parent;}
        var ByIndex=NodeMap.ToDictionary(Pair=>Pair.Value,Pair=>Pair.Key);
        if(Included.Any(Index=>!IsInRig(ByIndex[Index],Root))||
            Skins.Any(Skin=>!Skin.JointMap.Any(Joint=>IsInRig(ByIndex[Skeletons[Skin.SkeletonIndex].JointNodes[Joint]],Hips)))){
            return null;
        }
        // 衣装だけが参照するスキンでは、中間の親が個別のスキンのジョイント集合に入らない場合がある。
        var Boundary=Root.VisualParent;
        var RigNodes=new HashSet<int>(Included);
        foreach(var Index in Included){
            for(var Parent=ByIndex[Index].VisualParent;Parent is not null&&Parent!=Boundary;Parent=Parent.VisualParent){
                RigNodes.Add(NodeMap[Parent]);
            }
        }
        var Ordered=RigNodes.Order().ToImmutableArray();
        var JointMap=Ordered.Select((Node,Joint)=>(Node,Joint)).ToDictionary(Pair=>Pair.Node,Pair=>Pair.Joint);
        var Deform=Skins.SelectMany(Skin=>Skin.JointMap.Select(Joint=>Skeletons[Skin.SkeletonIndex].JointNodes[Joint])).ToHashSet();
        var Flags=Ordered.Select(Index=>{InterchangeJointFlags 選んだ値;
        if(Deform.Contains(Index)){
            選んだ値=InterchangeJointFlags.Deform;
        }else{
            選んだ値=InterchangeJointFlags.Helper;
        }
        InterchangeJointFlags 選んだ値2;
        if(ByIndex[Index].VisualChildren.Any(Child=>RigNodes.Contains(NodeMap[Child]))){
            選んだ値2=InterchangeJointFlags.None;
        }else{
            選んだ値2=InterchangeJointFlags.Leaf;
        }
        return 選んだ値|
            選んだ値2;});
        var 境界の番号=-1;
        if(Boundary is not null){
            境界の番号=NodeMap[Boundary];
        }
        var Shared=new InterchangeSkeleton(Root.Name??"Humanoid",Ordered,[..Flags],境界の番号);
        return(Shared,[..Skins.Select(Skin=>Skin with{SkeletonIndex=0,JointMap=
            [..Skin.JointMap.Select(Joint=>JointMap[Skeletons[Skin.SkeletonIndex].JointNodes[Joint]])]})]);
    }
}
