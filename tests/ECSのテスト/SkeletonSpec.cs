using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Runtime.Animation;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>骨格の姿勢を作り替える計算（写し替え、根の移動、向ける・届かせる）。</summary>
public sealed class SkeletonSpec {
    /// <summary>根（床）→腰→胸→手 と、上へ伸びる骨格。</summary>
    private static Skeleton Body(float Size,params string[]Names){
        var Offsets=new[]{Vector3.Zero,new(0,1f*Size,0),new(0,0.5f*Size,0),new(0,0.5f*Size,0)};
        return Skeleton.FromModel(new("体",[..Names],[-1,0,1,2],[..Offsets.Select(static Offset=>new ModelLocalTransform(Offset,Quaternion.Identity,Vector3.One))],[..new byte[4]],Matrix4x4.Identity),
            new("皮",0,[0,1,2,3],[..Enumerable.Repeat(Matrix4x4.Identity,4)],Matrix4x4.Identity));
    }
    private static Vector3[]Place(Skeleton Skeleton,ReadOnlySpan<JointPose>Pose){
        var Model=new Matrix4x4[Skeleton.JointCount];
        Skeleton.ComputeModel(Pose,Model);
        return [..Model.Select(static Joint=>Joint.Translation)];
    }
    private static void Near(Vector3 Expected,Vector3 Actual,float Tolerance=1e-3f)=>Assert.True(Vector3.Distance(Expected,Actual)<Tolerance,$"{Actual} is not {Expected}");

    [Fact]public void Retarget(){
        var Source=Body(1,"root","hips","chest","hand");
        var Target=Body(2,"root","koshi","chest","hand");
        var Retarget=new SkeletonRetarget(Source,Target,"koshi=hips");
        Assert.Equal(4,Retarget.MappedCount);
        var From=Source.Rest.ToArray();
        var To=new JointPose[4];
        {
            // 静止した姿勢は、静止した姿勢のまま。
            Retarget.Apply(From,To);
            for(var Joint=0;Joint<4;Joint++){ Near(Place(Target,Target.Rest)[Joint],Place(Target,To)[Joint]); }
        }
        {
            // 胸を右へ 90 度倒し、腰を 0.2 沈める。角度は同じ、沈みは体の大きさの比だけ伸びる。
            From[2].Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitZ,-MathF.PI/2);
            From[1].Translation-=new Vector3(0,0.2f,0);
            Retarget.Apply(From,To);
            var Result=Place(Target,To);
            Near(new(0,1.6f,0),Result[1]);
            Near(new(0,2.6f,0),Result[2]);
            Near(new(1,2.6f,0),Result[3]);
        }
        Assert.Throws<InvalidDataException>(()=>new SkeletonRetarget(Source,Body(1,"a","b","c","d"),""));
        Assert.Throws<InvalidDataException>(()=>new SkeletonRetarget(Source,Target,"koshi"));
    }

    [Fact]public void RootMotionAdvance(){
        var Skeleton=Body(1,"root","hips","chest","hand");
        // 2 秒で 3 m 進みながら 90 度向きを変える動き。
        ModelKeys<T>Keys<T>(T First,T Last)where T:struct=>new([0f,2f],[First,Last],ModelInterpolation.Linear,[],[]);
        var Clip=AnimationClip.Bind(new("曲がる",0,2,30,0,[new("root",0,Keys(Vector3.Zero,new Vector3(0,0,3)),Keys(Quaternion.Identity,Quaternion.CreateFromAxisAngle(Vector3.UnitY,MathF.PI/2)),null)],[],[],[],null),Skeleton);
        var Scratch=new JointPose[4];
        {
            // どう刻んでも、着く場所は同じ。継ぎ目をまたいでも途切れない。
            foreach(var Steps in new[]{4,37,400}){
                var Total=default(RootPlace);
                var Time=0f;
                for(var Step=0;Step<Steps;Step++){
                    Total=Total.Then(RootMotion.Advance(Clip,Skeleton,Time,4f/Steps,true,Scratch));
                    Time=(Time+4f/Steps)%2f;
                }
                // 1 周目は +F へ 3 m、2 周目は向きが 90 度変わった +R へ 3 m。
                Near(new(3,0,3),Total.Position,0.02f);
                Assert.Equal(MathF.PI,Total.Yaw,0.02f);
            }
        }
        {
            // 繰り返さない動きは、終わりで止まる。
            Near(new(0,0,3),RootMotion.Advance(Clip,Skeleton,0,9,false,Scratch).Position);
        }
        {
            // 根を抜いた姿勢は、どの時刻でも足元の基準点にいる。
            foreach(var Time in new[]{0f,0.7f,1.9f}){
                Clip.Sample(Skeleton,Time,false,Scratch);
                RootMotion.Pin(Skeleton,Scratch);
                var Left=RootMotion.Of(Skeleton,Scratch);
                Near(Vector3.Zero,Left.Position);
                Assert.Equal(0,Left.Yaw,1e-3f);
            }
        }
    }

    [Fact]public void RigSolverReachesAndAims(){
        var Skeleton=Body(1,"root","hips","chest","hand");
        var Model=new Matrix4x4[4];
        {
            // 届く所の印には、手が届く。骨の長さは変わらない。
            var Pose=Skeleton.Rest.ToArray();
            var Goal=new Vector3(0.5f,1.4f,0.3f);
            RigSolver.Chain(Skeleton,Pose,Model,3,2,Goal,1);
            var Result=Place(Skeleton,Pose);
            Near(Goal,Result[3],0.02f);
            Assert.Equal(0.5f,Vector3.Distance(Result[2],Result[3]),1e-3f);
            Assert.Equal(0.5f,Vector3.Distance(Result[1],Result[2]),1e-3f);
        }
        {
            // 向ける角度には限りがある。
            foreach(var (Maximum,Expected) in new[]{(3f,MathF.PI/2),(0.5f,0.5f)}){
                var Pose=Skeleton.Rest.ToArray();
                RigSolver.Aim(Skeleton,Pose,Model,2,1,new(5,1.5f,0),Vector3.UnitZ,Maximum,1);
                Skeleton.ComputeModel(Pose,Model);
                var Forward=Vector3.TransformNormal(Vector3.UnitZ,Model[2]);
                Assert.Equal(Expected,MathF.Acos(Math.Clamp(Forward.Z,-1,1)),0.05f);
            }
        }
    }
}
