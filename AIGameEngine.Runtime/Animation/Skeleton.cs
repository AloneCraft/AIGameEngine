using System.Numerics;
using AIGameEngine.Engine.Content.Models;
using AIGameEngine.Contracts;
namespace AIGameEngine.Runtime.Animation;
/// <summary>ジョイントのローカル変換。ブレンドでは平行移動とスケールをlerpし、回転を短い方の弧に沿ってnlerpする。</summary>
public struct JointPose{
    public Vector3 Translation;
    public Quaternion Rotation;
    public Vector3 Scale;
    public readonly Matrix4x4 ToMatrix()=>Matrix4x4.CreateScale(this.Scale)*Matrix4x4.CreateFromQuaternion(this.Rotation)*Matrix4x4.CreateTranslation(this.Translation);
    public static JointPose Blend(in JointPose From,in JointPose To,float Weight)=>new(){
        Translation=Vector3.Lerp(From.Translation,To.Translation,Weight),
        Rotation=Quaternion.Lerp(From.Rotation,To.Rotation,Weight),
        Scale=Vector3.Lerp(From.Scale,To.Scale,Weight),
    };
    public static void Blend(ReadOnlySpan<JointPose>From,ReadOnlySpan<JointPose>To,float Weight,Span<JointPose>Result){
        for(var Joint=0;Joint<Result.Length;Joint++){
            Result[Joint]=Blend(From[Joint],To[Joint],Weight);
        }
    }
}
/// <summary>
/// インポートしたスキンのジョイント階層（ADR-0066）。エンジン空間で表す。<see cref="ComputePalette"/>はローカルのジョイント姿勢をスキニング行列
///（行ベクトル規約で<c>InverseBind[j] * Model[j]</c>）へ変換する。
/// </summary>
public sealed class Skeleton{
    private readonly Dictionary<string,int>IndexByName;
    private readonly int[]Parents;
    private readonly int[]EvaluationOrder;
    private readonly JointPose[]RestPose;
    private readonly Matrix4x4[]InverseBind;
    private readonly int[]ExtraPaletteJoints;
    private readonly Matrix4x4 Root;
    private Skeleton(string[]Names,int[]Parents,JointPose[]Rest,Matrix4x4[]InverseBind,int[]ExtraPaletteJoints,Matrix4x4 Root,ModelAvatarData?Avatar){
        this.JointNames=Names;
        this.Parents=Parents;
        this.RestPose=Rest;
        this.InverseBind=InverseBind;
        this.ExtraPaletteJoints=ExtraPaletteJoints;
        this.Root=Root;
        this.HasExplicitHumanoid=Avatar is not null;
        if(Avatar is null){
            this.Humanoid=HumanoidBones.FindUnrealMannequin(Names);
        }else{
            this.Humanoid=Avatar.Bones.ToDictionary(Bone=>Bone.Bone,Bone=>Bone.JointIndex);
        }
        this.IndexByName=[];
        for(var Joint=0;Joint<Names.Length;Joint++){
            this.IndexByName.TryAdd(Names[Joint],Joint);
        }
        this.EvaluationOrder=ParentsFirst(Parents);
    }
    public IReadOnlyList<string>JointNames{get;}
    public int JointCount=>this.JointNames.Count;
    public int PaletteCount=>this.InverseBind.Length;
    internal IReadOnlyDictionary<HumanoidBone,int>?Humanoid{get;}
    internal bool HasExplicitHumanoid{get;}
    public ReadOnlySpan<JointPose>Rest=>this.RestPose;
    public int ParentOf(int Joint)=>this.Parents[Joint];
    /// <summary>ルートジョイントが配置される変換（スキンのスケルトン変換）。</summary>
    public Matrix4x4 RootTransform=>this.Root;
    /// <summary>すべての親がその子より前に来る順序で並べたジョイント。</summary>
    public ReadOnlySpan<int>ParentsFirstOrder=>this.EvaluationOrder;
    public int IndexOf(string Name){
        if(this.IndexByName.TryGetValue(Name,out var Index)){
            return Index;
        }else{
            return-1;
        }
    }
    public static Skeleton FromModel(ModelSkeletonData Data,ModelSkinData Skin)=>FromModel(Data,Skin,null);
    internal static Skeleton FromModel(ModelSkeletonData Data,ModelSkinData Skin,ModelAvatarData?Avatar){
        ArgumentNullException.ThrowIfNull(Data);ArgumentNullException.ThrowIfNull(Skin);
        if(Data.Rest.Length!=Data.JointNames.Length||Data.ParentIndices.Length!=Data.JointNames.Length){throw new InvalidDataException("Skeleton joint names, parents and rest transforms differ in length.");}
        if(Skin.JointMap.Length!=Skin.InverseBindMatrices.Length){throw new InvalidDataException("Skin joint map and inverse bind matrices differ in length.");}
        var Rest=Data.Rest.Select(static Value=>new JointPose{Translation=Value.Translation,Rotation=Value.Rotation,Scale=Value.Scale}).ToArray();
        var JointCount=Data.JointNames.Length;
        var(Indices,Count)=Skin.PaletteLayout(JointCount);
        var Inverse=Enumerable.Repeat(Matrix4x4.Identity,Count).ToArray();
        var Extra=new int[Count-JointCount];
        for(int Slot=0;Slot<Indices.Length;Slot++){
            int Index=Indices[Slot];
            Inverse[Index]=Skin.InverseBindMatrices[Slot];
            if(Index>=JointCount){Extra[Index-JointCount]=Skin.JointMap[Slot];}
        }
        return new([..Data.JointNames],[..Data.ParentIndices],Rest,Inverse,Extra,Data.RootTransform,Avatar);
    }
    internal static Skeleton?MotionSource(ModelAssetBundle Bundle){
        ModelAvatarData?Avatar;
        if(Bundle.Model.Avatars.Length==1){
            Avatar=Bundle.Model.Avatars[0];
        }else{
            Avatar=null;
        }
        if(Avatar is not null){
            var Data=Bundle.Skeletons[Avatar.SkeletonIndex];
            return FromModel(Data,new("",Avatar.SkeletonIndex,[],[],Matrix4x4.Identity),Avatar);
        }
        var Nodes=Bundle.Model.Nodes;
        var Names=Nodes.Select(Node=>Node.Name).ToArray();
        if(HumanoidBones.FindUnrealMannequin(Names)is null){return null;}
        var Rest=Nodes.Select(Node=>new JointPose{
            Translation=Node.Local.Translation,Rotation=Node.Local.Rotation,Scale=Node.Local.Scale
        }).ToArray();
        return new(Names,[..Nodes.Select(Node=>Node.ParentIndex)],Rest,[],[],Matrix4x4.Identity,null);
    }
    /// <summary><paramref name="Local"/>の各ジョイントのモデル行列を書き込む（逆バインドを含まないスキニングパレット）。</summary>
    public void ComputeModel(ReadOnlySpan<JointPose>Local,Span<Matrix4x4>Model){
        if(Local.Length<this.JointCount||Model.Length<this.JointCount){
            throw new ArgumentException($"The skeleton has {this.JointCount} joints.");
        }
        foreach(var Joint in this.EvaluationOrder){
            var Parent=this.Parents[Joint];
            Matrix4x4 前の値=Local[Joint].ToMatrix();
            Matrix4x4 選んだ値;
            if(Parent<0){
                選んだ値=this.Root;
            }else{
                選んだ値=Model[Parent];
            }
            Model[Joint]=前の値*選んだ値;
        }
    }
    /// <summary><paramref name="Local"/>の各ジョイントのモデル行列とスキニング行列を書き込む。</summary>
    public void ComputePalette(ReadOnlySpan<JointPose>Local,Span<Matrix4x4>Model,Span<Matrix4x4>Palette){
        if(Local.Length<this.JointCount||Model.Length<this.JointCount||Palette.Length<this.PaletteCount){
            throw new ArgumentException($"The skeleton has {this.JointCount} joints and {this.PaletteCount} skinning matrices.");
        }
        foreach(var Joint in this.EvaluationOrder){
            var Parent=this.Parents[Joint];
            Matrix4x4 前の値2=Local[Joint].ToMatrix();
            Matrix4x4 選んだ値2;
            if(Parent<0){
                選んだ値2=this.Root;
            }else{
                選んだ値2=Model[Parent];
            }
            Model[Joint]=前の値2*選んだ値2;
            Palette[Joint]=this.InverseBind[Joint]*Model[Joint];
        }
        int JointCount=this.JointCount;
        for(int Index=0;Index<this.ExtraPaletteJoints.Length;Index++){
            int Slot=JointCount+Index;
            Palette[Slot]=this.InverseBind[Slot]*Model[this.ExtraPaletteJoints[Index]];
        }
    }
    /// <summary>各親がその子より前に来る順序で並べたジョイントインデックス。循環がある場合は例外をスローする。</summary>
    private static int[]ParentsFirst(int[]Parents){
        var Order=new List<int>(Parents.Length);
        var State=new byte[Parents.Length];
        void Visit(int Joint){
            if(State[Joint]==2){
                return;
            }
            if(State[Joint]==1){
                throw new InvalidDataException("The skin's joint hierarchy has a cycle.");
            }
            State[Joint]=1;
            if(Parents[Joint]>=0){
                Visit(Parents[Joint]);
            }
            State[Joint]=2;
            Order.Add(Joint);
        }
        for(var Joint=0;Joint<Parents.Length;Joint++){
            Visit(Joint);
        }
        return[.. Order];
    }
}
