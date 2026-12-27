using System.Numerics;
using System.Text.Json;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace SpringBoneProbe;
/// <summary>確認で作る物の部品の組を教える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Kinds:ISystem {
    public void Spawn(ref Transform Transform,ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Runtime,ref SpringBones Springs,ref SpringBonesRuntime State){}
}
[SystemPhase(SystemPhase.FrameInput)]
internal struct PlainKinds:ISystem {
    public void Spawn(ref Transform Transform,ref SkeletalMesh Mesh,ref SkeletalMeshRuntime Runtime){}
}
/// <summary>
/// ゲームのビルドが焼いた、髪の骨を持つ VRM を、生成した実行順序のまま動かす。窓も描画も使わない。
/// 部品を付けた人物の髪は垂れ、人物を動かすと遅れて付いて来て、止めると戻る。部品の無い人物の髪は動かない。
/// </summary>
internal static class Probe {
    /// <summary>静止した形の、髪の先の位置。</summary>
    private static readonly Vector3 Rest=new(0f,1.7f,-0.5f);
    private static int Main(string[] Arguments){
        Dictionary<string,object>Values=[];
        foreach(var (Key,Model) in (ReadOnlySpan<(string,string)>)[("modern","Assets/Hair.vrm"),("legacy","Assets/HairLegacy.vrm")]){
            var Host=new EngineHost();
            var State=Host.CreateState();
            var Ticks=Host.FixedTicks;
            GeneratedSystemSet Systems=default!;
            State.Enabled=true;
            State.ExecutionMode=EngineExecutionMode.Runtime;
            var Owner=Host.World.Create(new Transform(),new SkeletalMesh { AssetPath=Model },new SkeletalMeshRuntime(),new SpringBones(),new SpringBonesRuntime());
            var Plain=Host.World.Create(new Transform(),new SkeletalMesh { AssetPath=Model },new SkeletalMeshRuntime());
            void Frames(int Count){
                for(var Index=0;Index<Count;Index++){ GeneratedGameLoop.RunFrame(ref State,ref Systems,ref Ticks,1000L,1000L*State.FixedTickRate,Host); }
            }
            Vector3 Joint(Entity Entity,string Name){
                if(!Host.World.TryGetComponent(Entity,out SkeletalMeshRuntime Runtime)||Runtime.Skeleton is not { } Skeleton||Runtime.Model is not { } Matrices){ throw new InvalidOperationException("モデルを読めていない: "+Runtime.Error); }
                return Matrices[Skeleton.IndexOf(Name)].Translation;
            }
            float LengthError(){
                var (First,Second,End)=(Joint(Owner,"hair1"),Joint(Owner,"hair2"),Joint(Owner,"hairEnd"));
                return MathF.Max(MathF.Abs(Vector3.Distance(First,Second)-0.2f),MathF.Abs(Vector3.Distance(Second,End)-0.2f));
            }
            Frames(State.FixedTickRate*3);
            var Settled=Joint(Owner,"hairEnd");
            Values[Key+"Fell"]=Rest.Y-Settled.Y;
            // 重力は左前の下向き（-0.3, -1, 0.2）なので、垂れた先は左と前へ寄る。
            Values[Key+"Left"]=-Settled.X;
            Values[Key+"Forward"]=Settled.Z-Rest.Z;
            var Longest=LengthError();
            // 右へ 1 フレームに 3cm ずつ動かす。髪は元の場所に残ろうとして、人物から見て左へ遅れる。
            for(var Frame=1;Frame<=10;Frame++){
                if(!Host.World.TrySetComponent(Owner,new Transform { Position=AnimationMath.ToLogical(new Vector3(0.03f*Frame,0f,0f)) })){ throw new InvalidOperationException("動かせない"); }
                Frames(1);
                Longest=MathF.Max(Longest,LengthError());
            }
            Values[Key+"Lag"]=Settled.X-Joint(Owner,"hairEnd").X;
            Frames(State.FixedTickRate*4);
            Values[Key+"Returned"]=Vector3.Distance(Settled,Joint(Owner,"hairEnd"));
            Values[Key+"LengthError"]=Longest;
            Values[Key+"Unchanged"]=Vector3.Distance(Rest,Joint(Plain,"hairEnd"));
            Values[Key+"Errors"]=Host.World.TryGetComponent(Owner,out SpringBonesRuntime Springs)&&Springs.Error is null?0:1;
            GeneratedGameLoop.Shutdown(ref State,ref Systems,Host);
            Host.Dispose();
        }
        var Json=JsonSerializer.Serialize(Values);
        Console.WriteLine(Json);
        if(Arguments.Length>0){ File.WriteAllText(Arguments[^1],$"{{\"measures\":{Json}}}"); }
        return 0;
    }
}
