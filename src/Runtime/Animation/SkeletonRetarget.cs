using System.Numerics;
namespace CSharpGameEngine.Runtime.Animation;
/// <summary>
/// 別の骨格の姿勢を、この骨格の姿勢へ写す（リターゲット）。関節ごとに「静止した姿勢からどれだけ回ったか」をモデルの向きで比べて移すので、
/// 骨の長さや太さが違っても、元の体の形は変わらない。腰の移動は、2 つの体の腰の高さの比で伸び縮みさせる。
/// 2 つの骨格の静止した姿勢（腕を開いた角度など）は、そろえておく。
/// </summary>
public sealed class SkeletonRetarget {
    private readonly Skeleton Source;
    private readonly Skeleton Target;
    /// <summary>この骨格の関節ごとの、元の骨格の関節。無ければ -1。</summary>
    private readonly int[]Map;
    private readonly Quaternion[]SourceRestInverse;
    private readonly Quaternion[]TargetRest;
    private readonly Matrix4x4[]SourceModel;
    private readonly Matrix4x4[]TargetModel;
    private readonly Vector3[]SourceRestPosition;
    private readonly float[]Ratio;
    /// <param name="Joints">名前が違う関節の組。<c>この骨格の名前=元の名前</c> を <c>;</c> で区切る。書かない関節は同じ名前どうしを組にする。</param>
    public SkeletonRetarget(Skeleton Source,Skeleton Target,string?Joints){
        ArgumentNullException.ThrowIfNull(Source);ArgumentNullException.ThrowIfNull(Target);
        this.Source=Source;
        this.Target=Target;
        var Named=ParsePairs(Joints);
        this.Map=new int[Target.JointCount];
        this.SourceModel=new Matrix4x4[Source.JointCount];
        this.TargetModel=new Matrix4x4[Target.JointCount];
        this.TargetRest=new Quaternion[Target.JointCount];
        this.SourceRestInverse=new Quaternion[Target.JointCount];
        this.SourceRestPosition=new Vector3[Target.JointCount];
        this.Ratio=new float[Target.JointCount];
        Source.ComputeModel(Source.Rest,this.SourceModel);
        Target.ComputeModel(Target.Rest,this.TargetModel);
        for(var Joint=0;Joint<this.Map.Length;Joint++){
            var Name=Target.JointNames[Joint];
            var From=Source.IndexOf(Named.GetValueOrDefault(Name,Name));
            this.Map[Joint]=From;
            this.TargetRest[Joint]=Rotation(this.TargetModel[Joint]);
            if(From<0){ continue; }
            this.SourceRestInverse[Joint]=Quaternion.Inverse(Rotation(this.SourceModel[From]));
            this.SourceRestPosition[Joint]=this.SourceModel[From].Translation;
            var Height=this.SourceModel[From].Translation.Y-Source.RootTransform.Translation.Y;
            this.Ratio[Joint]=MathF.Abs(Height)<1e-3f?1f:(this.TargetModel[Joint].Translation.Y-Target.RootTransform.Translation.Y)/Height;
            this.MappedCount++;
        }
        if(this.MappedCount==0){ throw new InvalidDataException("The two skeletons have no joint in common."); }
    }
    public int MappedCount { get; }
    internal static Dictionary<string,string>ParsePairs(string?Text){
        var Result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Pair in (Text??string.Empty).Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            var Separator=Pair.IndexOf('=');
            if(Separator<=0||Separator==Pair.Length-1){ throw new InvalidDataException($"A joint pair must be 'name=source name', but was '{Pair}'."); }
            Result[Pair[..Separator].Trim()]=Pair[(Separator+1)..].Trim();
        }
        return Result;
    }
    public void Apply(ReadOnlySpan<JointPose>From,Span<JointPose>To){
        this.Source.ComputeModel(From,this.SourceModel);
        this.Target.Rest.CopyTo(To);
        foreach(var Joint in this.Target.ParentsFirstOrder){
            var ParentIndex=this.Target.ParentOf(Joint);
            var Parent=ParentIndex<0?this.Target.RootTransform:this.TargetModel[ParentIndex];
            var Mapped=this.Map[Joint];
            if(Mapped>=0){
                var Turn=Quaternion.Concatenate(this.SourceRestInverse[Joint],Rotation(this.SourceModel[Mapped]));
                var Model=Quaternion.Concatenate(this.TargetRest[Joint],Turn);
                To[Joint].Rotation=Quaternion.Normalize(Quaternion.Concatenate(Model,Quaternion.Inverse(Rotation(Parent))));
                // 骨の長さは体ごとの物なので、移動は「体全体が動いた分」（根と、その直接の子の腰）だけを移す。
                if(ParentIndex<0||this.Target.ParentOf(ParentIndex)<0){
                    var Moved=(this.SourceModel[Mapped].Translation-this.SourceRestPosition[Joint])*this.Ratio[Joint];
                    var RestPlace=Vector3.Transform(this.Target.Rest[Joint].Translation,Parent);
                    if(ParentIndex>=0){ Moved-=this.ParentMoved(ParentIndex)*this.Ratio[Joint]; }
                    if(Matrix4x4.Invert(Parent,out var Inverse)){ To[Joint].Translation=Vector3.Transform(RestPlace+Moved,Inverse); }
                }
            }
            this.TargetModel[Joint]=To[Joint].ToMatrix()*Parent;
        }
    }
    private Vector3 ParentMoved(int Joint)=>this.Map[Joint]<0?Vector3.Zero:this.SourceModel[this.Map[Joint]].Translation-this.SourceRestPosition[Joint];
    private static Quaternion Rotation(in Matrix4x4 Matrix)=>TwoBoneIk.ToQuaternion(TwoBoneIk.RotationOf(Matrix));
}
