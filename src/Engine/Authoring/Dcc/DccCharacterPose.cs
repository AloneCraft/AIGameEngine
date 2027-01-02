using System.Numerics;
using System.Text.Json.Nodes;
using AIGameEngine.Import.Gltf;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary><see cref="DccPoseFrame"/>（腰、足、腕の目標）を、骨 17 本の向きに直す。見本の絵と、書き出す動きが同じ物を使う。</summary>
public sealed class DccCharacterPoser{
    /// <summary>姿勢の値を決めたときの、脚の付け根の高さ（m）。</summary>
    private const float ReferenceHip=0.92f;
    private readonly DccCharacterSkeleton Skeleton;
    private readonly Matrix4x4[] Rest;
    private readonly Quaternion[] RestTurn;
    private readonly Quaternion[] Turn;
    private readonly Vector3[] Place;
    private readonly float Scale;

    public Vector3[] Translations{get;}
    public Quaternion[] Rotations{get;}

    /// <summary>歩く・走るの 1 歩が進む距離を、この体の大きさに直す倍率。</summary>
    public float StrideScale=>this.Scale;

    public static bool Fits(DccCharacterSkeleton? Skeleton)=>Skeleton!=null&&DccAutoRig.FitHumanoid(Vector3.Zero,Vector3.One).All(Bone=>Skeleton.IndexOf(Bone.Name)>=0);

    public DccCharacterPoser(DccCharacterSkeleton Skeleton){
        if(!Fits(Skeleton)){throw new InvalidDataException(T("このモデルの骨の名前には対応していません。「自動リグ」で骨を付けたモデルを選んでください。","This model’s bone names are not supported. Choose a model rigged with Auto Rig.","No se admiten los nombres de huesos de este modelo. Elige un modelo con huesos creados por el rig automático.","不支持此模型的骨骼名称。请选择用“自动绑定”添加了骨骼的模型。","이 모델의 뼈 이름은 지원하지 않습니다. '자동 리그'로 뼈를 붙인 모델을 선택하세요."));}
        this.Skeleton=Skeleton;
        this.Rest=Skeleton.RestModel();
        this.RestTurn=new Quaternion[this.Rest.Length];
        for(var Joint=0;Joint<this.Rest.Length;Joint++){
            var Parent=Skeleton.Parents[Joint];
            this.RestTurn[Joint]=Parent<0?Skeleton.Rotations[Joint]:this.RestTurn[Parent]*Skeleton.Rotations[Joint];
        }
        this.Turn=new Quaternion[this.Rest.Length];
        this.Place=new Vector3[this.Rest.Length];
        this.Translations=(Vector3[])Skeleton.Translations.Clone();
        this.Rotations=(Quaternion[])Skeleton.Rotations.Clone();
        this.Scale=this.At("LeftUpperLeg").Y/ReferenceHip;
    }

    private Vector3 At(string Name)=>this.Rest[this.Skeleton.IndexOf(Name)].Translation;

    private static Quaternion Pitch(float Degrees)=>Quaternion.CreateFromAxisAngle(Vector3.UnitX,Degrees*MathF.PI/180f);

    private static Quaternion Between(Vector3 From,Vector3 To){
        (From,To)=(Vector3.Normalize(From),Vector3.Normalize(To));
        var Along=Vector3.Dot(From,To);
        if(Along<-0.9999f){return Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI);}
        return Quaternion.Normalize(new(Vector3.Cross(From,To),1f+Along));
    }

    public void Solve(DccPoseFrame Frame){
        ArgumentNullException.ThrowIfNull(Frame);
        // 姿勢の値は -Z が前。骨は +Z が前。
        var Hips=new Vector3(0f,Math.Min(0f,Frame.HipPosition.Y-0.955f),-Frame.HipPosition.Z)*this.Scale;
        var (Left,Right)=(this.Foot("Left",Frame.LeftFoot,-0.16f),this.Foot("Right",Frame.RightFoot,0.16f));
        // 地面に付いている足が届く高さまで、腰を下げる。
        if(Frame.LeftPlanted){Hips.Y=Math.Min(Hips.Y,this.Lowered("Left",Left,Hips.Z));}
        if(Frame.RightPlanted){Hips.Y=Math.Min(Hips.Y,this.Lowered("Right",Right,Hips.Z));}
        var Lean=Frame.TorsoPitchDegrees;
        var Twist=(Frame.LeftArmDegrees-Frame.RightArmDegrees)*0.1f*MathF.PI/180f;
        for(var Joint=0;Joint<this.Turn.Length;Joint++){
            var Name=this.Skeleton.Names[Joint];
            var Parent=this.Skeleton.Parents[Joint];
            var Here=Parent<0?this.Rest[Joint].Translation+Hips:this.Place[Parent]+Vector3.Transform(this.Rest[Joint].Translation-this.Rest[Parent].Translation,this.Turn[Parent]);
            this.Place[Joint]=Here;
            this.Turn[Joint]=Name switch{
                "Hips"=>Pitch(Lean*0.3f),
                "Spine"=>Quaternion.CreateFromAxisAngle(Vector3.UnitY,Twist*0.5f)*Pitch(Lean*0.7f),
                "Chest"=>Quaternion.CreateFromAxisAngle(Vector3.UnitY,Twist)*Pitch(Lean),
                "Neck"=>Pitch(Lean*0.5f),
                "Head"=>Pitch(Lean*0.15f),
                "LeftUpperArm" or "RightUpperArm" or "LeftLowerArm" or "RightLowerArm"=>this.Arm(Name,Frame),
                "LeftUpperLeg"=>this.Thigh("Left",Here,Left),
                "RightUpperLeg"=>this.Thigh("Right",Here,Right),
                "LeftLowerLeg"=>Between(this.At("LeftFoot")-this.At("LeftLowerLeg"),Left-Here),
                "RightLowerLeg"=>Between(this.At("RightFoot")-this.At("RightLowerLeg"),Right-Here),
                "LeftFoot"=>Pitch(Math.Clamp(Frame.LeftFoot.Y/0.2f,0f,1f)*30f),
                "RightFoot"=>Pitch(Math.Clamp(Frame.RightFoot.Y/0.2f,0f,1f)*30f),
                _=>Parent<0?Quaternion.Identity:this.Turn[Parent]
            };
            var Whole=this.Turn[Joint]*this.RestTurn[Joint];
            this.Rotations[Joint]=Quaternion.Normalize(Parent<0?Whole:Quaternion.Inverse(this.Turn[Parent]*this.RestTurn[Parent])*Whole);
            if(Parent<0){this.Translations[Joint]=this.Skeleton.Translations[Joint]+Hips;}
        }
    }

    private Vector3 Foot(string Side,Vector3 Goal,float Usual)=>this.At(Side+"Foot")+new Vector3(Goal.X-Usual,Goal.Y,-Goal.Z)*this.Scale;

    private (float Upper,float Lower) Leg(string Side)=>(Vector3.Distance(this.At(Side+"UpperLeg"),this.At(Side+"LowerLeg")),Vector3.Distance(this.At(Side+"LowerLeg"),this.At(Side+"Foot")));

    private float Lowered(string Side,Vector3 Goal,float Forward){
        var (Upper,Lower)=this.Leg(Side);
        var Root=this.At(Side+"UpperLeg");
        var Flat=new Vector2(Goal.X-Root.X,Goal.Z-Root.Z-Forward).LengthSquared();
        var Reach=(Upper+Lower)*0.995f;
        return Goal.Y+MathF.Sqrt(Math.Max(0.04f*Reach*Reach,Reach*Reach-Flat))-Root.Y;
    }

    /// <summary>付け根から足首まで、膝を前に曲げて届かせる。</summary>
    private Quaternion Thigh(string Side,Vector3 Root,Vector3 Goal){
        var (Upper,Lower)=this.Leg(Side);
        var Line=Goal-Root;
        var Length=Math.Clamp(Line.Length(),MathF.Abs(Upper-Lower)+1e-4f,(Upper+Lower)*0.9999f);
        Line=Vector3.Normalize(Line);
        var Share=Math.Clamp((Upper*Upper+Length*Length-Lower*Lower)/(2f*Upper*Length),-1f,1f);
        var Forward=Vector3.Normalize(Vector3.UnitZ-Line*Line.Z);
        return Between(this.At(Side+"LowerLeg")-this.At(Side+"UpperLeg"),Line*Share+Forward*MathF.Sqrt(1f-Share*Share));
    }

    private Quaternion Arm(string Name,DccPoseFrame Frame){
        var Left=Name.StartsWith("Left",StringComparison.Ordinal);
        var Out=Left?-1f:1f;
        var (Swing,Bend)=Left?(Frame.LeftArmDegrees,Frame.LeftElbowDegrees):(Frame.RightArmDegrees,Frame.RightElbowDegrees);
        if(Name.EndsWith("UpperArm",StringComparison.Ordinal)){
            return Between(this.At(Left?"LeftLowerArm":"RightLowerArm")-this.At(Name),Vector3.Transform(Vector3.Normalize(new Vector3(Out*0.2f,-1f,0f)),Pitch(-Swing)));
        }
        return Between(this.At(Left?"LeftHand":"RightHand")-this.At(Name),Vector3.Transform(Vector3.Normalize(new Vector3(Out*0.06f,-1f,0f)),Pitch(-Swing-Bend)));
    }
}

/// <summary>待機・歩き・走り・攻撃を、骨の動きとして GLB に書く。</summary>
public static class DccMotionBaker{
    private const int KeysPerSecond=30;
    /// <summary>足が地面に付いたときと、攻撃が当たるときの合図の名前。</summary>
    public const string FootstepNotify="Footstep",HitNotify="AttackHit";

    public static byte[] Bake(DccCharacterSkeleton Skeleton,DccLocomotionGraph Graph){
        ArgumentNullException.ThrowIfNull(Graph);
        var Poser=new DccCharacterPoser(Skeleton);
        var File=new DccGlbFile();
        var Body=new JsonArray();
        var Rest=Skeleton.RestModel();
        // 骨の向きは、休みの姿勢では体と同じ。ほかの向きの骨組みは「自動リグ」では作られない。
        for(var Joint=0;Joint<Rest.Length;Joint++){
            if(MathF.Abs(Skeleton.Rotations[Joint].W)<0.9999f||Skeleton.Scales[Joint]!=Vector3.One){throw new InvalidDataException(T("このモデルの骨組みには対応していません。「自動リグ」で骨を付けたモデルを選んでください。","This model’s skeleton is not supported. Choose a model rigged with Auto Rig.","No se admite el esqueleto de este modelo. Elige un modelo con huesos creados por el rig automático.","不支持此模型的骨架。请选择用“自动绑定”添加了骨骼的模型。","이 모델의 뼈대는 지원하지 않습니다. '자동 리그'로 뼈를 붙인 모델을 선택하세요."));}
        }
        DccRigBone[] Bones=[..Skeleton.Names.Select((Name,Joint)=>new DccRigBone(Name,Skeleton.Parents[Joint],Rest[Joint].Translation,Rest[Joint].Translation))];
        var Top=File.Add("nodes",new JsonObject{["name"]=Graph.Name,["children"]=Body});
        var Joints=DccRigBuilder.AddSkin(File,Bones,Body);
        AddMarker(File,Body);
        foreach(var Kind in Enum.GetValues<DccMotionStateKind>()){AddClip(File,Poser,Skeleton,Graph,Kind,Joints);}
        File.Array("scenes").Add((JsonNode)new JsonObject{["nodes"]=new JsonArray(Top)});
        File.Root["scene"]=0;
        return File.ToBytes();
    }

    /// <summary>形の無いファイルを読めない道具のために、腰に目に見えないほど小さい三角形を 1 枚置く。</summary>
    private static void AddMarker(DccGlbFile File,JsonArray Siblings){
        var Mesh=File.Add("meshes",new JsonObject{["name"]="motion",["primitives"]=new JsonArray(new JsonObject{
            ["attributes"]=new JsonObject{
                ["POSITION"]=File.AddVectors(new Vector3[]{Vector3.Zero,new(0.0001f,0f,0f),new(0f,0.0001f,0f)}),["NORMAL"]=File.AddVectors(new Vector3[]{Vector3.UnitZ,Vector3.UnitZ,Vector3.UnitZ}),
                ["TEXCOORD_0"]=File.AddVectors(new Vector2[]{Vector2.Zero,Vector2.UnitX,Vector2.UnitY}),
                ["JOINTS_0"]=File.AddJoints(new ushort[12]),["WEIGHTS_0"]=File.AddVectors(new Vector4[]{Vector4.UnitX,Vector4.UnitX,Vector4.UnitX})
            },["indices"]=File.AddIndices([0,1,2])
        })});
        Siblings.Add((JsonNode)File.Add("nodes",new JsonObject{["name"]="motion",["mesh"]=Mesh,["skin"]=0}));
    }

    private static void AddClip(DccGlbFile File,DccCharacterPoser Poser,DccCharacterSkeleton Skeleton,DccLocomotionGraph Graph,DccMotionStateKind Kind,int[] Joints){
        var Seconds=DccLocomotionPreviewSession.CycleSeconds(Kind);
        var Count=(int)MathF.Ceiling(Seconds*KeysPerSecond)+1;
        var Times=new float[Count];
        var Hips=new Vector3[Count];
        var Turns=new Quaternion[Joints.Length][];
        for(var Joint=0;Joint<Joints.Length;Joint++){Turns[Joint]=new Quaternion[Count];}
        var Root=Skeleton.IndexOf("Hips");
        for(var Key=0;Key<Count;Key++){
            Times[Key]=Key==Count-1?Seconds:Key*Seconds/(Count-1);
            Poser.Solve(DccLocomotionPreviewSession.EvaluatePose(Kind,Times[Key],Graph.FootGroundingEnabled));
            Hips[Key]=GltfAxisConversion.ConvertVector(Poser.Translations[Root]);
            for(var Joint=0;Joint<Joints.Length;Joint++){
                var Turn=GltfAxisConversion.ConvertRotation(Poser.Rotations[Joint]);
                // 隣の時刻と同じ側の符号にそろえる。遠回りして回らない。
                if(Key>0&&Quaternion.Dot(Turn,Turns[Joint][Key-1])<0f){Turn=-Turn;}
                Turns[Joint][Key]=Turn;
            }
        }
        var Input=File.AddTimes(Times);
        var (Samplers,Channels)=(new JsonArray(),new JsonArray());
        void Track(int Output,int Node,string Path){
            Samplers.Add((JsonNode)new JsonObject{["input"]=Input,["output"]=Output,["interpolation"]="LINEAR"});
            Channels.Add((JsonNode)new JsonObject{["sampler"]=Samplers.Count-1,["target"]=new JsonObject{["node"]=Node,["path"]=Path}});
        }
        Track(File.AddVectors(Hips,Vertices:false),Joints[Root],"translation");
        for(var Joint=0;Joint<Joints.Length;Joint++){Track(File.AddRotations(Turns[Joint]),Joints[Joint],"rotation");}
        var Events=new JsonArray([..DccLocomotionPreviewSession.EventsOf(Kind).Select(static Event=>(JsonNode)new JsonObject{["time"]=Event.Seconds,["name"]=Event.Name,["payload"]=Event.Payload})]);
        File.Add("animations",new JsonObject{["name"]=Kind.ToString(),["samplers"]=Samplers,["channels"]=Channels,["extras"]=new JsonObject{["events"]=Events}});
    }
}
