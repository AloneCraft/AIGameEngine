using System.Numerics;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace RagdollProbe;
/// <summary>確認で作る物の部品の組を教える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Kinds:ISystem {
    public void Spawn(ref Transform Transform,ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Runtime,ref Ragdoll Ragdoll,ref RagdollRuntime Bones){}
}
/// <summary>
/// ラグドールが動きを追いかける強さを確かめる。動きは止まった姿勢なので、正しい答えは「持ち主から見て、作った時と同じ置き方」になる。
/// 引数が無ければ全部を行い、合わない数を終了コードにする。組の名前とファイルを渡すと、数だけをそのファイルに書く。
/// </summary>
internal static class Probe {
    private static readonly (string Group,string Name,Action Body)[]Cases=[
        ("follow","強さ 0 は力が抜けて落ちる",Limp),
        ("follow","強さ 1 は姿勢を保つ",Holds),
        ("follow","強いほど、ずれが小さい",Ordered),
        ("follow","持ち主が動いて回ると付いて行く",Moves),
        ("push","強さ 1 でも、同じティックの力積は消えない",Pushed),
        ("push","押された後、元の姿勢へ戻る",Returns),
        ("root","根元の骨は、持ち主が動いて回ると付いて行く",RootMoves),
        ("root","強さ 0 でも、残りの骨は根元からぶら下がる",Hangs),
    ];
    private static int Main(string[]Arguments){
        var Passed=0;
        var Failed=0;
        foreach(var (Group,Name,Body) in Cases){
            if(Arguments.Length>0&&Arguments[0]!=Group){ continue; }
            try{
                Body();
                Passed++;
                Console.WriteLine($"ok   {Group}：{Name}");
            }catch(Exception Failure){
                Failed++;
                Console.WriteLine($"FAIL {Group}：{Name}：{Failure.Message}");
            }
        }
        if(Arguments.Length<2){ return Failed; }
        File.WriteAllText(Arguments[1],"{\"measures\":{\"passed\":"+Passed+",\"failed\":"+Failed+"}}");
        return 0;
    }
    private static void Limp(){
        using var Session=new Session("",0);
        Session.Frames(60);
        var Fallen=Session.Start[0].Position.U-Session.Bones()[0].Position.U;
        Assert(Fallen>LogicalScalar.FromInt64(4),$"{Fallen}m しか落ちていない");
    }
    private static void Holds(){
        using var Session=new Session("",1);
        for(var Index=0;Index<180;Index++){
            Session.Frames(1);
            var Error=Session.Error(Session.Start);
            Assert(Error<LogicalScalar.FromRatio(2,100),$"{Index+1} ティック後に {Error}m ずれた");
        }
    }
    private static void Ordered(){
        var Previous=LogicalScalar.FromInt64(1000);
        foreach(var Percent in (ReadOnlySpan<int>)[5,20,50,100]){
            using var Session=new Session("",LogicalScalar.FromRatio(Percent,100));
            Session.Frames(180);
            var Error=Session.Error(Session.Start);
            Assert(Error<Previous&&Error<LogicalScalar.FromRatio(3,10),$"強さ {Percent} % のずれが {Error}m、その前は {Previous}m");
            Previous=Error;
        }
    }
    /// <summary>+U の軸まわりに 90 度回して、横へ 3m 動かす。</summary>
    private static Transform Moved(){
        Assert(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,LogicalScalar.FromSingle(MathF.PI/2f),out var Turn),"回せない");
        return new Transform { Position=new(3,1,0),Rotation=Turn };
    }
    private static Transform[]MovedStart(Session Session){
        var Place=Moved();
        return[..Session.Start.Select(Bone=>{
            Assert(Place.Rotation.TryRotate(Bone.Position,out var Turned)&&LogicalQuaternion.TryMultiply(Place.Rotation,Bone.Rotation,out _),"回せない");
            Assert(LogicalQuaternion.TryMultiply(Place.Rotation,Bone.Rotation,out var Rotation),"回せない");
            return new Transform { Position=Place.Position+Turned,Rotation=Rotation };
        })];
    }
    private static void Moves(){
        using var Session=new Session("",1);
        Session.Place(Moved());
        Session.Frames(60);
        var Error=Session.Error(MovedStart(Session));
        Assert(Error<LogicalScalar.FromRatio(2,100),$"動いた先から {Error}m ずれた");
        var Turn=Session.TurnError(MovedStart(Session));
        Assert(Turn<LogicalScalar.FromRatio(3,100),$"動いた先の向きから {Turn} ラジアンずれた");
    }
    private static void Pushed(){
        using var Session=new Session("",1);
        Session.Push(new(100,0,0));
        Session.Frames(1);
        var Moved=Session.Bones()[^1].Position.R-Session.Start[^1].Position.R;
        Assert(Moved>LogicalScalar.FromRatio(1,100),$"押しても {Moved}m しか動かない");
    }
    private static void Returns(){
        using var Session=new Session("",LogicalScalar.FromRatio(1,2));
        Session.Push(new(100,0,0));
        Session.Frames(1);
        Assert(Session.Error(Session.Start)>LogicalScalar.FromRatio(1,100),"押しても動かない");
        Session.Frames(120);
        var Error=Session.Error(Session.Start);
        Assert(Error<LogicalScalar.FromRatio(5,100),$"戻らず、{Error}m ずれたまま");
    }
    private static void RootMoves(){
        using var Session=new Session("spine",0);
        Session.Place(Moved());
        Session.Frames(5);
        var Error=Session.Error(MovedStart(Session),1);
        Assert(Error<LogicalScalar.FromRatio(1,1000),$"根元の骨が {Error}m ずれた");
        var Turn=Session.TurnError(MovedStart(Session),1);
        Assert(Turn<LogicalScalar.FromRatio(1,1000),$"根元の骨の向きが {Turn} ラジアンずれた");
    }
    private static void Hangs(){
        using var Session=new Session("spine",0);
        Session.Push(new(50,0,0));
        for(var Index=0;Index<240;Index++){
            Session.Frames(1);
            Assert(Session.Error(Session.Start,1)<LogicalScalar.FromRatio(1,1000),"根元の骨が動いた");
            var Reach=Session.Distance();
            Assert(Reach<LogicalScalar.FromRatio(12,10),$"先の骨が根元から {Reach}m 離れた");
        }
        Assert(Session.Error(Session.Start)>LogicalScalar.FromRatio(1,10),"残りの骨が押されていない");
    }
    private static void Assert(bool Condition,string Message){ if(!Condition){ throw new InvalidOperationException(Message); } }
    private sealed class Session:IDisposable {
        private static readonly Skeleton Skeleton=Skeleton.FromModel(
            new("Body",["root","spine","chest","head"],[-1,0,1,2],[Joint(0f,0f),Joint(1f,0f),Joint(0.4f,0.1f),Joint(0.4f,-0.05f)],[0,0,0,0],Matrix4x4.Identity),
            new("Body",0,[0,1,2,3],[Matrix4x4.Identity,Matrix4x4.Identity,Matrix4x4.Identity,Matrix4x4.Identity],Matrix4x4.Identity));
        private readonly EngineHost Host=new();
        private readonly Entity Owner;
        private State State;
        private GeneratedSystemSet Systems;
        private FixedTickScheduler Ticks;
        /// <summary>作った時の骨の置き方。</summary>
        internal readonly Transform[]Start;
        internal Session(string Root,LogicalScalar Strength){
            this.State=this.Host.CreateState();
            this.Ticks=this.Host.FixedTicks;
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
            // モデルのファイルの代わりに、骨格を直接入れる。
            var Mesh=new SkeletalMeshRuntime { Skeleton=Skeleton,Palette=new Matrix4x4[4],Model=new Matrix4x4[4],RestPose=[..Skeleton.Rest],Goals=[] };
            Mesh.Pose=Mesh.RestPose;
            Skeleton.ComputePalette(Mesh.Pose,Mesh.Model,Mesh.Palette);
            this.Owner=this.Host.World.Create(new Transform(),new SkeletalMesh { AssetPath="none" },Mesh,new Ragdoll { Active=false,Root=Root,Strength=Strength },new RagdollRuntime());
            this.Frames(2);
            Assert(this.Host.World.TrySetComponent(this.Owner,new Ragdoll { Active=true,Root=Root,Strength=Strength }),"動かせない");
            Assert(this.Host.World.TryGetComponent(this.Owner,out RagdollRuntime Runtime)&&Runtime.Bones is null,"もう骨がある");
            var Bones=new RagdollBones(Skeleton,Root,new Ragdoll().Thickness);
            this.Start=[..Enumerable.Range(0,Bones.Items.Count).Select(Index=>{
                var Place=Bones.BodyPlace(Index,Mesh.Model);
                Assert(Matrix4x4.Decompose(Place,out _,out var Turn,out var Position),"置き方を分けられない");
                return new Transform { Position=AnimationMath.ToLogical(Position),Rotation=AnimationMath.ToLogical(Turn) };
            })];
            this.Frames(1);
            Assert(this.Start.Length>1&&this.Host.Physics.World(ReferenceFrameId.Root).BodyCount==this.Start.Length,"骨の数が違う");
        }
        internal void Place(Transform Transform)=>Assert(this.Host.World.TrySetComponent(this.Owner,Transform),"動かせない");
        /// <summary>1 ティックの長さのフレームを進める。</summary>
        internal void Frames(int Count){
            for(var Index=0;Index<Count;Index++){ GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Ticks,1000L,1000L*this.State.FixedTickRate,this.Host); }
        }
        internal Transform[]Bones(){
            Assert(this.Host.World.TryGetComponent(this.Owner,out RagdollRuntime Runtime)&&Runtime.Bones is not null,"骨がない");
            return[..Runtime.Bones!.Bodies.Select(Body=>{ Assert(this.Host.World.TryGetComponent(Body,out Transform Place),"骨の剛体がない");return Place; })];
        }
        /// <summary>先の骨を、次のティックで押す。</summary>
        internal void Push(Logical.Vector3 Impulse){
            Assert(this.Host.World.TryGetComponent(this.Owner,out RagdollRuntime Runtime)&&Runtime.Bones is not null,"骨がない");
            this.Host.Physics.Commands(ReferenceFrameId.Root).Impulse(this.State.FixedTick,1,0,Runtime.Bones!.Bodies[^1],Impulse);
        }
        /// <summary>初めの <paramref name="Count"/> 本の、いちばん大きなずれ（m）。</summary>
        internal LogicalScalar Error(Transform[]Expected,int Count=int.MaxValue)=>
            this.Bones().Zip(Expected).Take(Count).Max(static Pair=>Length(Pair.First.Position-Pair.Second.Position));
        internal LogicalScalar TurnError(Transform[]Expected,int Count=int.MaxValue)=>this.Bones().Zip(Expected).Take(Count).Max(static Pair=>{
            Assert(LogicalQuaternion.TryMultiply(Pair.First.Rotation,Pair.Second.Rotation.Conjugate(),out var Turn),"向きを比べられない");
            return Length(new(Turn.R,Turn.U,Turn.F))*LogicalScalar.FromInt64(2);
        });
        /// <summary>根元の骨から先の骨までの距離（m）。</summary>
        internal LogicalScalar Distance(){ var Bones=this.Bones();return Length(Bones[^1].Position-Bones[0].Position); }
        private static LogicalScalar Length(Logical.Vector3 Value){
            Assert(Space<LogicalScalar>.TryLength<ProfileScalarMath>(new(Value.R,Value.U,Value.F),out var Result),"長さを測れない");
            return Result;
        }
        private static ModelLocalTransform Joint(float Up,float Right)=>new(new(Right,Up,0f),Quaternion.Identity,Vector3.One);
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
