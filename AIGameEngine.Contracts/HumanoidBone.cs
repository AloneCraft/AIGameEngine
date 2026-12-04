namespace AIGameEngine.Contracts;
/// <summary>VRM 1.0の55種類のヒューマンボーン役割。値は安定したエンジン識別子。</summary>
public enum HumanoidBone:byte{
    Hips,Spine,Chest,UpperChest,Neck,Head,LeftEye,RightEye,Jaw,
    LeftUpperLeg,LeftLowerLeg,LeftFoot,LeftToes,RightUpperLeg,RightLowerLeg,RightFoot,RightToes,
    LeftShoulder,LeftUpperArm,LeftLowerArm,LeftHand,RightShoulder,RightUpperArm,RightLowerArm,RightHand,
    LeftThumbMetacarpal,LeftThumbProximal,LeftThumbDistal,
    LeftIndexProximal,LeftIndexIntermediate,LeftIndexDistal,
    LeftMiddleProximal,LeftMiddleIntermediate,LeftMiddleDistal,
    LeftRingProximal,LeftRingIntermediate,LeftRingDistal,
    LeftLittleProximal,LeftLittleIntermediate,LeftLittleDistal,
    RightThumbMetacarpal,RightThumbProximal,RightThumbDistal,
    RightIndexProximal,RightIndexIntermediate,RightIndexDistal,
    RightMiddleProximal,RightMiddleIntermediate,RightMiddleDistal,
    RightRingProximal,RightRingIntermediate,RightRingDistal,
    RightLittleProximal,RightLittleIntermediate,RightLittleDistal
}
public static class HumanoidBones{
    public const string UnityGltfExtras="aigeUnityHumanoid";
    public static IReadOnlyList<HumanoidBone>Required{get;}=Array.AsReadOnly(new[]{
        HumanoidBone.Hips,HumanoidBone.Spine,HumanoidBone.Head,
        HumanoidBone.LeftUpperLeg,HumanoidBone.LeftLowerLeg,HumanoidBone.LeftFoot,
        HumanoidBone.RightUpperLeg,HumanoidBone.RightLowerLeg,HumanoidBone.RightFoot,
        HumanoidBone.LeftUpperArm,HumanoidBone.LeftLowerArm,HumanoidBone.LeftHand,
        HumanoidBone.RightUpperArm,HumanoidBone.RightLowerArm,HumanoidBone.RightHand
    });
    /// <summary>UE5 Manny/Quinn の関節名から VRM の人型役割を解決する。</summary>
    public static Dictionary<HumanoidBone,int>?FindUnrealMannequin(IReadOnlyList<string>Names){
        var Result=new Dictionary<HumanoidBone,int>();
        var Ambiguous=new HashSet<HumanoidBone>();
        for(int Joint=0;Joint<Names.Count;Joint++){
            if(!UnrealRoles.TryGetValue(Names[Joint],out var Role)){continue;}
            if(Result.ContainsKey(Role)){Ambiguous.Add(Role);}else{Result.Add(Role,Joint);}
        }
        foreach(var Role in Ambiguous){Result.Remove(Role);}
        if(Required.All(Result.ContainsKey)){
            return Result;
        }else{
            return null;
        }
    }
    private static readonly Dictionary<string,HumanoidBone>UnrealRoles=CreateUnrealRoles();
    private static Dictionary<string,HumanoidBone>CreateUnrealRoles(){
        var Roles=new Dictionary<string,HumanoidBone>(StringComparer.OrdinalIgnoreCase){
            ["pelvis"]=HumanoidBone.Hips,["spine_01"]=HumanoidBone.Spine,["spine_03"]=HumanoidBone.Chest,
            ["spine_05"]=HumanoidBone.UpperChest,["neck_02"]=HumanoidBone.Neck,["head"]=HumanoidBone.Head
        };
        (string Name,string Role)[]Sided=[
            ("thigh","UpperLeg"),("calf","LowerLeg"),("foot","Foot"),("ball","Toes"),
            ("clavicle","Shoulder"),("upperarm","UpperArm"),("lowerarm","LowerArm"),("hand","Hand"),
            ("thumb_01","ThumbMetacarpal"),("thumb_02","ThumbProximal"),("thumb_03","ThumbDistal"),
            ("index_01","IndexProximal"),("index_02","IndexIntermediate"),("index_03","IndexDistal"),
            ("middle_01","MiddleProximal"),("middle_02","MiddleIntermediate"),("middle_03","MiddleDistal"),
            ("ring_01","RingProximal"),("ring_02","RingIntermediate"),("ring_03","RingDistal"),
            ("pinky_01","LittleProximal"),("pinky_02","LittleIntermediate"),("pinky_03","LittleDistal")
        ];
        foreach(var(Name,Role)in Sided){
            Roles.Add(Name+"_l",(HumanoidBone)Enum.Parse(typeof(HumanoidBone),"Left"+Role));
            Roles.Add(Name+"_r",(HumanoidBone)Enum.Parse(typeof(HumanoidBone),"Right"+Role));
        }
        return Roles;
    }
}
