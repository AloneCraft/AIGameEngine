using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Windows;
namespace AnimationProbe;
/// <summary>試験で作る部品の組み合わせを宣言する。</summary>
internal struct ProbeEntities:ISystem {
    public void Spawn(ref Transform Transform,ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Skin,ref AnimationPlayer Player,ref AnimationPlayerRuntime Playing){}
    public void Spawn(ref Transform Transform,ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Skin,ref AnimationPlayer Player,ref AnimationPlayerRuntime Playing,ref AnimationLayers Layers,ref AnimationLayersRuntime Slots){}
    public void Spawn(ref Transform Transform,ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Skin,ref AnimationLayers Layers,ref AnimationLayersRuntime Slots){}
}
/// <summary>届いた合図を、届いたティックといっしょに残す。</summary>
internal static class Heard {
    internal static readonly List<(int Tick,Entity Source,string Name,string Payload)>All=[];
    internal static int Tick;
}
[SystemPhase(SystemPhase.PostPhysics)]
internal struct Listen:ISystem {
    public void Update(in AnimationNotified Event)=>Heard.All.Add((Heard.Tick,Event.Source,Event.Name,Event.Payload));
}
/// <summary>窓も素材も使わず、生成したシステムを動かす。</summary>
internal sealed class Session:IDisposable {
    internal readonly EngineHost Host=new();
    private State State;
    private GeneratedSystemSet Systems;
    internal Session(){
        this.State=this.Host.CreateState();
        this.State.Enabled=true;
        this.State.ExecutionMode=EngineExecutionMode.Runtime;
        Heard.All.Clear();
        Heard.Tick=0;
    }
    internal ref World World=>ref this.Host.World;
    internal float TickSeconds=>1f/this.State.FixedTickRate;
    /// <summary>1 ティック進め、画面を <paramref name="Frames"/> 回更新する。</summary>
    internal void Step(int Frames=1){
        Heard.Tick++;
        GeneratedGameLoop.RunBakeTick(ref this.State,ref this.Systems,this.Host);
        for(var Frame=0;Frame<Frames;Frame++){ GeneratedGameLoop.RunPresentationFrame(ref this.State,ref this.Systems,this.Host); }
    }
    internal SkeletalMeshRuntime SkeletalMeshRuntimeOf(Entity Entity)=>this.World.TryGetComponent(Entity,out SkeletalMeshRuntime Value)?Value:throw new InvalidOperationException("SkeletalMeshRuntime がない");
    internal void Set(Entity Entity,SkeletalMeshRuntime Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal AnimationPlayer AnimationPlayerOf(Entity Entity)=>this.World.TryGetComponent(Entity,out AnimationPlayer Value)?Value:throw new InvalidOperationException("AnimationPlayer がない");
    internal void Set(Entity Entity,AnimationPlayer Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal AnimationPlayerRuntime AnimationPlayerRuntimeOf(Entity Entity)=>this.World.TryGetComponent(Entity,out AnimationPlayerRuntime Value)?Value:throw new InvalidOperationException("AnimationPlayerRuntime がない");
    internal void Set(Entity Entity,AnimationPlayerRuntime Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal AnimationLayers AnimationLayersOf(Entity Entity)=>this.World.TryGetComponent(Entity,out AnimationLayers Value)?Value:throw new InvalidOperationException("AnimationLayers がない");
    internal void Set(Entity Entity,AnimationLayers Value)=>Require(this.World.TrySetComponent(Entity,Value));
    internal AnimationLayersRuntime AnimationLayersRuntimeOf(Entity Entity)=>this.World.TryGetComponent(Entity,out AnimationLayersRuntime Value)?Value:throw new InvalidOperationException("AnimationLayersRuntime がない");
    internal void Set(Entity Entity,AnimationLayersRuntime Value)=>Require(this.World.TrySetComponent(Entity,Value));
    private static void Require(bool Condition){
        if(!Condition){ throw new InvalidOperationException("部品を書けない"); }
    }
    public void Dispose(){
        GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
        this.Host.Dispose();
    }
}
/// <summary>測定を一つ行い、<c>{"measures":{名前:値}}</c> をファイルに書く。合否は進行役（tools/EngineHarness）が決める。</summary>
internal static class Probe {
    private static readonly JsonArray Failures=[];
    private static int Checked;
    private static void Check(bool Condition,string Message){
        Checked++;
        if(!Condition){ Failures.Add((JsonNode)Message); }
    }
    /// <summary>根→腰→胸→手。</summary>
    private static readonly Skeleton Body=Skeleton.FromModel(new("体",["root","hips","chest","hand"],[-1,0,1,2],
            [..Enumerable.Repeat(new ModelLocalTransform(new(0,0.5f,0),Quaternion.Identity,Vector3.One),4)],[..new byte[4]],Matrix4x4.Identity),
        new("皮",0,[0,1,2,3],[..Enumerable.Repeat(Matrix4x4.Identity,4)],Matrix4x4.Identity));
    private static Quaternion Turn(float Degrees)=>Quaternion.CreateFromAxisAngle(Vector3.UnitZ,Degrees*MathF.PI/180);
    private static float Degrees(Quaternion Rotation)=>MathF.Round(2*MathF.Atan2(Rotation.Z,Rotation.W)*180/MathF.PI,2);
    /// <summary>1 秒の動き。全部の関節が、Z 軸のまわりに <paramref name="First"/> 度から <paramref name="Last"/> 度へ回る。</summary>
    private static AnimationClip Clip(float First,float Last,params ModelAnimationEvent[]Events){
        var Keys=new ModelKeys<Quaternion>([0f,1f],[Turn(First),Turn(Last)],ModelInterpolation.Linear,[],[]);
        return AnimationClip.Bind(new("動き",0,1,30,0,[..Body.JointNames.Select(Name=>new ModelTransformTrack(Name,0,null,Keys,null))],[],[],[..Events],null),Body);
    }
    private static Transform Place()=>new(){Rotation=LogicalQuaternion.Identity,Scale=Logical.Vector3.One};
    private static SkeletalMeshRuntime Skin(){
        var Rest=Body.Rest.ToArray();
        return new(){Skeleton=Body,Model=new Matrix4x4[Body.JointCount],Palette=new Matrix4x4[Body.JointCount],RestPose=Rest,Pose=Rest,Goals=[]};
    }
    private static AnimationPlayerRuntime Playing(AnimationClip Clip)=>
        new(){Current="base",Clip=Clip,SourceSkeleton=Body,Fade=new(Body.Rest),Target=new JointPose[Body.JointCount],Pose=new JointPose[Body.JointCount]};
    private static Entity Actor(Session Session,AnimationClip Base,AnimationPlayer Player){
        Player.Clip="base";
        return Session.World.Create(Place(),new SkeletalMesh{AssetPath=""},Skin(),Player,Playing(Base));
    }
    private static float Angle(Session Session,Entity Entity,int Joint)=>Degrees(Session.SkeletalMeshRuntimeOf(Entity).Pose![Joint].Rotation);
    private static int Count(Entity Source,string Name)=>Heard.All.Count(Item=>Item.Source==Source&&Item.Name==Name);

    private static JsonObject Notify(){
        using var Session=new Session();
        var Walk=Clip(0,0,new ModelAnimationEvent(0.5f,"file","左"));
        var Looping=Actor(Session,Walk,new AnimationPlayer{Notifies="step@0.25",BlendSeconds=0});
        var Once=Actor(Session,Walk,new AnimationPlayer{Loop=false,BlendSeconds=0});
        var Stopped=Actor(Session,Walk,new AnimationPlayer{Playing=false});
        var Quiet=Actor(Session,Clip(0,0),new AnimationPlayer{BlendSeconds=0});
        var Rate=(int)MathF.Round(1/Session.TickSeconds);
        // 画面の更新は 1 ティックに 5 回。合図の数は、画面の更新の回数で変わらない。
        for(var Tick=0;Tick<Rate*10;Tick++){ Session.Step(5); }
        Check(Count(Looping,"step")==10,$"繰り返しの足の合図が {Count(Looping,"step")} 回");
        Check(Count(Looping,"file")==10,$"ファイルの合図が {Count(Looping,"file")} 回");
        Check(Heard.All.Where(Item=>Item.Source==Looping&&Item.Name=="file").All(Item=>Item.Payload=="左"),"付け足しの文字が届かない");
        Check(Count(Once,"file")==1,$"繰り返さない動きの合図が {Count(Once,"file")} 回");
        Check(Count(Stopped,"file")==0,"止めた動きが合図を出した");
        Check(Count(Quiet,"file")+Count(Quiet,"step")==0,"合図の無い動きが合図を出した");
        var Ticks=Heard.All.Where(Item=>Item.Source==Looping&&Item.Name=="step").Select(static Item=>Item.Tick).ToArray();
        Check(Ticks.Length==10&&Ticks.Zip(Ticks.Skip(1)).All(Pair=>Math.Abs(Pair.Second-Pair.First-Rate)<=1),"合図の間隔が 1 秒でない: "+string.Join(",",Ticks));
        return Result();
    }

    private static JsonObject Layers(){
        using var Session=new Session();
        var Base=Clip(10,10);
        var Add=Clip(0,30);
        var Wave=Clip(90,90);
        AnimationLayers Settings()=>new(){Clip="wave",Joints="chest",Loop=true,Additive="add",AdditiveJoints="hips",AdditiveSpeed=0,AdditiveTime=0.5f,BlendSeconds=0};
        AnimationLayersRuntime Slots()=>new(){Override=new(){Name="wave",Clip=Wave},Added=new(){Name="add",Clip=Add}};
        var Animated=Session.World.Create(Place(),new SkeletalMesh{AssetPath=""},Skin(),new AnimationPlayer{Clip="base",BlendSeconds=0},Playing(Base),Settings(),Slots());
        var Still=Session.World.Create(Place(),new SkeletalMesh{AssetPath=""},Skin(),Settings(),Slots());
        for(var Tick=0;Tick<10;Tick++){ Session.Step(3); }
        float[]Angles(Entity Entity)=>[..Enumerable.Range(0,4).Select(Joint=>Angle(Session,Entity,Joint))];
        void Same(Entity Entity,float[]Expected,string Name){
            var Actual=Angles(Entity);
            Check(Actual.Zip(Expected).All(static Pair=>MathF.Abs(Pair.First-Pair.Second)<0.1f),$"{Name}: {string.Join(",",Actual)}（{string.Join(",",Expected)} のはず）");
        }
        // 上書きは胸から先、足し込みは腰から先。上書きの後に足すので、胸と手は 90+15 度。
        Same(Animated,[10,25,105,105],"動きの上に重ねる");
        Same(Still,[0,15,105,105],"静止した姿勢の上に重ねる");
        var Mesh2=Session.SkeletalMeshRuntimeOf(Animated);
        Check(MathF.Abs(Degrees(Quaternion.CreateFromRotationMatrix(Mesh2.Model![1]))-35)<0.1f,"描画の行列に重ねた姿勢が入っていない");
        Check(Session.SkeletalMeshRuntimeOf(Still).RestPose!.All(static Joint=>Joint.Rotation==Quaternion.Identity),"静止した姿勢を書き換えた");
        // 元の動きが書き直さなくなっても、足し込みは積み重ならない。
        var Player=Session.AnimationPlayerOf(Animated);
        Player.Clip="";
        Session.Set(Animated,Player);
        for(var Tick=0;Tick<10;Tick++){ Session.Step(3); }
        Same(Animated,[10,25,105,105],"元の動きを止めた後");
        foreach(var Entity in new[]{Animated,Still}){
            var Cleared=Session.AnimationLayersOf(Entity);
            Cleared.Clip="";
            Cleared.Additive="";
            Session.Set(Entity,Cleared);
        }
        for(var Tick=0;Tick<3;Tick++){ Session.Step(); }
        Same(Animated,[10,10,10,10],"重ねるのをやめた後");
        Same(Still,[0,0,0,0],"静止した姿勢で重ねるのをやめた後");
        return Result();
    }

    private static JsonObject LayerNotify(){
        using var Session=new Session();
        var Entity=Session.World.Create(Place(),new SkeletalMesh{AssetPath=""},Skin(),new AnimationLayers{Clip="attack",Notifies="hit@0.5;end@1",BlendSeconds=0},
            new AnimationLayersRuntime{Override=new(){Name="attack",Clip=Clip(90,90)}});
        var Rate=(int)MathF.Round(1/Session.TickSeconds);
        for(var Tick=0;Tick<Rate/2+2;Tick++){ Session.Step(); }
        Check(Count(Entity,"hit")==1&&Count(Entity,"end")==0,$"半分の所で hit {Count(Entity,"hit")} 回、end {Count(Entity,"end")} 回");
        Check(MathF.Abs(Angle(Session,Entity,3)-90)<0.1f,"攻撃の動きが重ならない");
        for(var Tick=0;Tick<Rate*3;Tick++){ Session.Step(); }
        Check(Count(Entity,"hit")==1&&Count(Entity,"end")==1,$"終わった後で hit {Count(Entity,"hit")} 回、end {Count(Entity,"end")} 回");
        Check(MathF.Abs(Angle(Session,Entity,3))<0.1f,"一回だけの動きが終わっても戻らない");
        // 時刻を 0 に戻すと、もう一度流れて合図を出す。
        var Again=Session.AnimationLayersOf(Entity);
        Again.Time=0;
        Session.Set(Entity,Again);
        for(var Tick=0;Tick<Rate*2;Tick++){ Session.Step(); }
        Check(Count(Entity,"hit")==2,$"やり直した後で hit {Count(Entity,"hit")} 回");
        return Result();
    }

    private static JsonObject Result()=>new(){["failures"]=Failures,["checked"]=Checked};
    private static readonly Dictionary<string,Func<JsonObject>>Probes=new(){
        ["notify"]=Notify,
        ["layers"]=Layers,
        ["layer-notify"]=LayerNotify
    };
    private static int Main(string[]Arguments){
        if(Arguments is not [var Name,var Output]||!Probes.TryGetValue(Name,out var Run)){
            Console.Error.WriteLine("使い方: AnimationProbe 測定名 出力ファイル\n測定名: "+string.Join("、",Probes.Keys));
            return 2;
        }
        var Text=new JsonObject{["measures"]=Run()}.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        File.WriteAllText(Output,Text+"\n");
        Console.WriteLine(Text);
        return 0;
    }
}
