using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Contracts;
namespace AIGameEngine.Authoring;
public sealed record VrmAvatarMetadata(string Name,string Author);
internal sealed partial class AssetGltf{
    private const string VrmExtension="VRMC_vrm";
    private static readonly string[]RoleNames=Enum.GetValues<HumanoidBone>()
        .Select(Role=>JsonNamingPolicy.CamelCase.ConvertName(Role.ToString())).ToArray();
    internal void WriteVrm(string Output,VrmAvatarMetadata?Metadata){
        if(Model["extensions"]?[VrmExtension]is JsonObject Existing){
            if((string?)Existing["specVersion"]!="1.0"||!ArrayOf(Model,"extensionsUsed").Any(Entry=>(string?)Entry==VrmExtension)){
                throw new InvalidDataException("VRM 1.0 の拡張情報を確認できません。");
            }
            this.WriteGlb(Output,Model);
            return;
        }
        if(Metadata is null||string.IsNullOrWhiteSpace(Metadata.Name)||string.IsNullOrWhiteSpace(Metadata.Author)){
            throw new InvalidOperationException("VRM のモデル名と作者名を入力してください。");
        }
        var Export=Model.DeepClone().AsObject();
        var Bones=this.FindAvatarBones()??throw new InvalidDataException("VRM に必要な人型ボーンをすべて対応付けられません。");
        OrientAvatar(Export,Bones);
        var Mapping=new JsonObject();
        foreach(var(Role,Index)in Bones.OrderBy(Pair=>Pair.Key)){Mapping[RoleNames[(int)Role]]=new JsonObject{["node"]=Index};}
        var Extensions=(Export["extensions"]??=new JsonObject()).AsObject();
        Extensions[VrmExtension]=new JsonObject{
            ["specVersion"]="1.0",
            ["meta"]=new JsonObject{["name"]=Metadata.Name.Trim(),["authors"]=new JsonArray(Metadata.Author.Trim()),
                ["licenseUrl"]="https://vrm.dev/licenses/1.0/"},
            ["humanoid"]=new JsonObject{["humanBones"]=Mapping}
        };
        var Used=(Export["extensionsUsed"]??=new JsonArray()).AsArray();
        if(!Used.Any(Entry=>(string?)Entry==VrmExtension)){Used.Add(VrmExtension);}
        Export.Remove("animations");
        if(Export["extras"]is JsonObject Extras&&Extras.Remove(HumanoidBones.UnityGltfExtras)&&Extras.Count==0){Export.Remove("extras");}
        this.WriteGlb(Output,Export);
    }
    private Dictionary<HumanoidBone,int>?FindAvatarBones(){
        var Nodes=ArrayOf(Model,"nodes");
        var Skins=ArrayOf(Model,"skins");
        var Scenes=ArrayOf(Model,"scenes");
        var ActiveScene=(int?)Model["scene"]??0;
        if((uint)ActiveScene>=(uint)Scenes.Count||Scenes[ActiveScene]is not JsonObject Scene){return null;}
        var ActiveNodes=Descendants(ArrayOf(Scene,"nodes").Select(Node=>(int)Node!));
        var ActiveSkins=ActiveNodes.Select(Index=>Nodes[Index]).OfType<JsonObject>()
            .Where(Node=>Node["mesh"]is not null)
            .Select(Node=>(int?)Node["skin"]).OfType<int>()
            .Where(Skin=>(uint)Skin<(uint)Skins.Count).Distinct();
        Dictionary<HumanoidBone,int>?Result=null;
        var Explicit=this.ReadUnityAvatarBones();
        List<HashSet<int>>SplitSkinJoints=[];
        foreach(var SkinIndex in ActiveSkins.Order()){
            if(Skins[SkinIndex]is not JsonObject Skin){continue;}
            var Joints=ArrayOf(Skin,"joints").Select(Joint=>(int)Joint!).Where(ActiveNodes.Contains).ToHashSet();
            if(Explicit is not null){
                if(Explicit.Values.All(Joints.Contains)){return Explicit;}
                SplitSkinJoints.Add(Joints);
                continue;
            }
            if(Joints.Count<HumanoidBones.Required.Count){continue;}
            Dictionary<HumanoidBone,int>Mapped=[];
            HashSet<HumanoidBone>Ambiguous=[];
            var Names=new string[Nodes.Count];
            foreach(var Joint in Joints){
                var Name=(string?)Nodes[Joint]?["name"]??"";
                Names[Joint]=Name;
                var Role=Array.IndexOf(RoleNames,Name);
                if(Role>=0&&!Mapped.TryAdd((HumanoidBone)Role,Joint)){Ambiguous.Add((HumanoidBone)Role);}
            }
            foreach(var Role in Ambiguous){Mapped.Remove(Role);}
            Dictionary<HumanoidBone,int>?Candidate;
            if(HumanoidBones.Required.All(Mapped.ContainsKey)){
                Candidate=Mapped;
            }else{
                Candidate=HumanoidBones.FindUnrealMannequin(Names.Select(Name=>Name??"").ToArray());
            }
            if(Candidate is null){continue;}
            if(Result is null){Result=new(Candidate);continue;}
            foreach(var(Role,Index)in Candidate){
                if(!Result.TryAdd(Role,Index)&&Result[Role]!=Index){return null;}
            }
        }
        if(Explicit is not null&&SplitSkinJoints.Count>1){
            var Rig=Descendants([Explicit[HumanoidBone.Hips]]);
            var Covered=SplitSkinJoints.SelectMany(Joints=>Joints).ToHashSet();
            if(SplitSkinJoints.All(Joints=>Joints.Overlaps(Rig))&&
                Explicit.Values.All(Node=>Rig.Contains(Node)&&Covered.Contains(Node))){return Explicit;}
        }
        return Result;
        HashSet<int>Descendants(IEnumerable<int>Starts){
            var Pending=new Stack<int>(Starts);
            HashSet<int>Visited=[];
            while(Pending.TryPop(out var Index)){
                if((uint)Index>=(uint)Nodes.Count||Nodes[Index]is not JsonObject Node||!Visited.Add(Index)){continue;}
                foreach(var Child in ArrayOf(Node,"children")){Pending.Push((int)Child!);}
            }
            return Visited;
        }
    }
    private static void OrientAvatar(JsonObject Document,IReadOnlyDictionary<HumanoidBone,int>Bones){
        var Nodes=ArrayOf(Document,"nodes");
        var Parents=Enumerable.Repeat(-1,Nodes.Count).ToArray();
        for(int Node=0;Node<Nodes.Count;Node++){
            foreach(var Child in ArrayOf(Nodes[Node]!.AsObject(),"children")){
                var Index=(int)Child!;
                if((uint)Index>=(uint)Parents.Length||Parents[Index]!=-1){throw new InvalidDataException("人型ボーンの親子関係が不正です。");}
                Parents[Index]=Node;
            }
        }
        var SceneIndex=(int?)Document["scene"]??0;
        var Scenes=ArrayOf(Document,"scenes");
        if((uint)SceneIndex>=(uint)Scenes.Count){throw new InvalidDataException("アバターを含む glTF シーンが見つかりません。");}
        var Scene=Scenes[SceneIndex]!.AsObject();
        var Roots=ArrayOf(Scene,"nodes");
        var RootIds=Roots.Select(Value=>(int)Value!).ToHashSet();
        var ByNode=Bones.ToDictionary(Pair=>Pair.Value,Pair=>Pair.Key);
        Dictionary<int,Matrix4x4>LocalTransforms=[];
        foreach(var(Role,Index)in Bones){
            var Expected=ParentRole(Role);
            if((Role==HumanoidBone.UpperChest||IsLaterFingerJoint(Role))&&Expected is{}Required&&!Bones.ContainsKey(Required)){
                throw new InvalidDataException($"人型ボーン {Role} には {Required} が必要です。");
            }
            while(Expected is{}Parent&&!Bones.ContainsKey(Parent)){Expected=ParentRole(Parent);}
            var FoundParent=false;
            var Current=Index;
            ReadLocal(Current);
            var Visited=0;
            for(int Above=Parents[Current];Above>=0;Above=Parents[Current]){
                if(++Visited>Nodes.Count){throw new InvalidDataException("人型ボーンの親子関係が循環しています。");}
                Current=Above;
                ReadLocal(Current);
                if(!FoundParent&&ByNode.TryGetValue(Above,out var Actual)){
                    if(Actual!=Expected){throw new InvalidDataException($"人型ボーン {Role} の親が {Actual} です。");}
                    FoundParent=true;
                }
            }
            if(!RootIds.Contains(Current)||Expected is not null&&!FoundParent){
                throw new InvalidDataException($"人型ボーン {Role} の階層が、出力する glTF シーンにありません。");
            }
        }
        Matrix4x4 WorldTransform(int Index){
            var Transform=Matrix4x4.Identity;
            for(;Index>=0;Index=Parents[Index]){Transform*=LocalTransforms[Index];}
            return Transform;
        }
        Vector3 Position(HumanoidBone Role)=>WorldTransform(Bones[Role]).Translation;
        void ReadLocal(int Index){
            if(!LocalTransforms.ContainsKey(Index)){LocalTransforms.Add(Index,Local(Nodes[Index]!.AsObject()));}
        }
        var L=Position(HumanoidBone.LeftUpperArm);
        var R=Position(HumanoidBone.RightUpperArm);
        var Across=L-R;
        Across.Y=0;
        if(!float.IsFinite(Across.LengthSquared())||Across.LengthSquared()<1e-10f){
            throw new InvalidDataException("左右の肩の位置からアバターの向きを決められません。");
        }
        var Axis=Vector3.Normalize(Across);
        if(!(Position(HumanoidBone.Head).Y>Position(HumanoidBone.Hips).Y)){
            throw new InvalidDataException("VRM のモデルは Y 軸を上にしてください。");
        }
        StraightenArm(HumanoidBone.LeftUpperArm,HumanoidBone.LeftLowerArm,HumanoidBone.LeftHand,Axis);
        StraightenArm(HumanoidBone.RightUpperArm,HumanoidBone.RightLowerArm,HumanoidBone.RightHand,-Axis);
        Vector3 Segment(HumanoidBone From,HumanoidBone To)=>Position(To)-Position(From);
        static float Alignment(Vector3 Segment,Vector3 Axis){
            if(Segment.LengthSquared()>1e-10f){
                return Vector3.Dot(Vector3.Normalize(Segment),Axis);
            }else{
                return float.NaN;
            }
        }
        void StraightenArm(HumanoidBone Upper,HumanoidBone Lower,HumanoidBone Hand,Vector3 Outward){
            const float NearHorizontal=.9659258f;
            float UpperAlignment=Alignment(Segment(Upper,Lower),Outward);
            float LowerAlignment=Alignment(Segment(Lower,Hand),Outward);
            if(UpperAlignment>=NearHorizontal&&LowerAlignment>=NearHorizontal){return;}
            if(!(UpperAlignment>0&&LowerAlignment>0)){
                throw new InvalidDataException($"人型ボーン {Upper} の腕の向きを判定できません。外向きの A ポーズか T ポーズで用意してください。");
            }
            RotateBone(Upper,Lower,Outward);
            RotateBone(Lower,Hand,Outward);
            if(!(Alignment(Segment(Upper,Lower),Outward)>=NearHorizontal&&Alignment(Segment(Lower,Hand),Outward)>=NearHorizontal)){
                throw new InvalidDataException($"人型ボーン {Upper} を T ポーズに補正できません。");
            }
        }
        void RotateBone(HumanoidBone Bone,HumanoidBone Tip,Vector3 Outward){
            int Index=Bones[Bone];
            var Old=LocalTransforms[Index];
            if(!Matrix4x4.Invert(WorldTransform(Parents[Index]),out var ParentInverse)||
                !Matrix4x4.Decompose(Old,out _,out var Rotation,out _)){
                throw new InvalidDataException($"人型ボーン {Bone} の姿勢を補正できません。");
            }
            var From=Vector3.Normalize(Vector3.TransformNormal(Segment(Bone,Tip),ParentInverse));
            var To=Vector3.Normalize(Vector3.TransformNormal(Outward,ParentInverse));
            var Delta=new Quaternion(Vector3.Cross(From,To),1+Vector3.Dot(From,To));
            if(!(Delta.LengthSquared()>1e-10f)){
                throw new InvalidDataException($"人型ボーン {Bone} の回転方向が曖昧です。");
            }
            Delta=Quaternion.Normalize(Delta);
            var Node=Nodes[Index]!.AsObject();
            if(Node["matrix"]is not null){
                var Adjusted=Old*Matrix4x4.CreateFromQuaternion(Delta);
                Adjusted.Translation=Old.Translation;
                Node["matrix"]=new JsonArray(
                    Adjusted.M11,Adjusted.M12,Adjusted.M13,Adjusted.M14,Adjusted.M21,Adjusted.M22,Adjusted.M23,Adjusted.M24,
                    Adjusted.M31,Adjusted.M32,Adjusted.M33,Adjusted.M34,Adjusted.M41,Adjusted.M42,Adjusted.M43,Adjusted.M44);
            }else{
                var Adjusted=Quaternion.Normalize(Quaternion.Concatenate(Rotation,Delta));
                Node["rotation"]=new JsonArray(Adjusted.X,Adjusted.Y,Adjusted.Z,Adjusted.W);
            }
            // バインド行列と頂点を維持し、スキンが変換後の腕の姿勢を評価する。
            LocalTransforms[Index]=Local(Node);
        }
        var Active=Scene.DeepClone().AsObject();
        // glTF row-vector calculation: rotating by atan2(z,x) makes the avatar's left face +X.
        float Yaw=MathF.Atan2(Axis.Z,Axis.X);
        // Keep the original scene roots when the direction only differs by floating-point noise.
        if(MathF.Abs(Yaw)>1e-5f){
            var Turn=Quaternion.CreateFromAxisAngle(Vector3.UnitY,Yaw);
            var Root=Nodes.Count;
            Nodes.Add((JsonNode)new JsonObject{["name"]="VRM Orientation",
                ["rotation"]=new JsonArray(Turn.X,Turn.Y,Turn.Z,Turn.W),["children"]=Roots.DeepClone()});
            Active["nodes"]=new JsonArray((JsonNode?)JsonValue.Create(Root));
        }
        Document["scenes"]=new JsonArray(Active);
        Document["scene"]=0;
    }
    private static Matrix4x4 Local(JsonObject Node){
        if(Node["matrix"]is JsonArray Values&&Values.Count==16){
            float At(int Index)=>(float)Values[Index]!;
            var Matrix=new Matrix4x4(At(0),At(1),At(2),At(3),At(4),At(5),At(6),At(7),At(8),At(9),At(10),At(11),At(12),At(13),At(14),At(15));
            if(!Matrix4x4.Decompose(Matrix,out var S,out _,out _)||!PositiveScale(S)){
                throw new InvalidDataException("VRM の人型ボーンには正の拡縮値が必要です。");
            }
            return Matrix;
        }
        static Vector3 Vector(JsonNode?Value,Vector3 Default){
            if(Value is JsonArray Parts&&Parts.Count==3){
                return new((float)Parts[0]!,(float)Parts[1]!,(float)Parts[2]!);
            }else{
                return Default;
            }
        }
        var Scale=Vector(Node["scale"],Vector3.One);
        if(!PositiveScale(Scale)){throw new InvalidDataException("VRM の人型ボーンには正の拡縮値が必要です。");}
        Quaternion Rotation;
        if(Node["rotation"]is JsonArray R&&R.Count==4){
            Rotation=new Quaternion((float)R[0]!,(float)R[1]!,(float)R[2]!,(float)R[3]!);
        }else{
            Rotation=Quaternion.Identity;
        }
        return Matrix4x4.CreateScale(Scale)*Matrix4x4.CreateFromQuaternion(Rotation)*Matrix4x4.CreateTranslation(Vector(Node["translation"],Vector3.Zero));
    }
    private static bool PositiveScale(Vector3 Scale)=>Scale.X>0&&Scale.Y>0&&Scale.Z>0&&float.IsFinite(Scale.LengthSquared());
    private static bool IsLaterFingerJoint(HumanoidBone Role)=>Role>=HumanoidBone.LeftThumbMetacarpal&&
        ((int)Role-(int)HumanoidBone.LeftThumbMetacarpal)%3!=0;
    private static HumanoidBone?ParentRole(HumanoidBone Role){
        HumanoidBone?選んだ値;
        if(Role<HumanoidBone.RightThumbMetacarpal){
            選んだ値=HumanoidBone.LeftHand;
        }else{
            選んだ値=HumanoidBone.RightHand;
        }
        return Role switch{
        HumanoidBone.Hips=>null,
        HumanoidBone.Spine or HumanoidBone.LeftUpperLeg or HumanoidBone.RightUpperLeg=>HumanoidBone.Hips,
        HumanoidBone.Chest=>HumanoidBone.Spine,HumanoidBone.UpperChest=>HumanoidBone.Chest,
        HumanoidBone.Neck or HumanoidBone.LeftShoulder or HumanoidBone.RightShoulder=>HumanoidBone.UpperChest,
        HumanoidBone.Head=>HumanoidBone.Neck,
        HumanoidBone.LeftEye or HumanoidBone.RightEye or HumanoidBone.Jaw=>HumanoidBone.Head,
        HumanoidBone.LeftUpperArm=>HumanoidBone.LeftShoulder,HumanoidBone.RightUpperArm=>HumanoidBone.RightShoulder,
        _ when Role>=HumanoidBone.LeftThumbMetacarpal&&!IsLaterFingerJoint(Role)=>
            選んだ値,
        _=>(HumanoidBone)((int)Role-1)
    };
    }
}
