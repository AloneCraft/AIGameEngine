using System.Collections.Immutable;
using System.Numerics;
using CSharpGameEngine.Content.Models;
using CSharpGameEngine.Runtime.Animation;
/// <summary>高さ 1m の所から後ろ（-Z）へ水平に伸びる、長さ 20cm の骨 2 本の列で、揺れものの計算を確かめる。</summary>
public class SpringBoneSolverSpec {
    private static readonly string[]Names=["root","a","b","c"];
    private static readonly Vector3 Rest=new(0f,1f,-0.4f);
    private sealed class Chain {
        private readonly Skeleton Skeleton;
        internal readonly SpringBoneSolver Solver;
        internal readonly JointPose[]Pose;
        internal readonly Matrix4x4[]Model=new Matrix4x4[4];
        private readonly Matrix4x4[]Palette=new Matrix4x4[4];
        internal Chain(float Stiffness=1f,float Gravity=0f,float Drag=0.4f,int Center=-1,int LastTail=3,params ModelSpringCollider[]Colliders){
            static ModelLocalTransform Joint(float Y,float Z)=>new(new(0f,Y,Z),Quaternion.Identity,Vector3.One);
            this.Skeleton=Skeleton.FromModel(
                new("Body",[..Names],[-1,0,1,2],[Joint(0f,0f),Joint(1f,0f),Joint(0f,-0.2f),Joint(0f,-0.2f)],[0,0,0,0],Matrix4x4.Identity),
                new("Body",0,[0,1,2,3],[Matrix4x4.Identity,Matrix4x4.Identity,Matrix4x4.Identity,Matrix4x4.Identity],Matrix4x4.Identity));
            ImmutableArray<int>Against=[..Enumerable.Range(0,Colliders.Length)];
            ModelSpringJoint Spring(int Node,int Tail)=>new(Node,Tail,Stiffness,Gravity,-Vector3.UnitY,Drag,0.02f,Center,Against);
            ModelSpringJoint[]Joints=[Spring(1,2),Spring(2,LastTail)];
            if(LastTail<0){ Joints=[Spring(3,-1)]; }
            this.Solver=new(this.Skeleton,new([..Joints],[..Colliders]),Names);
            this.Pose=[..this.Skeleton.Rest];
        }
        internal void Advance(float Seconds,Matrix4x4?Moved=null,Matrix4x4?ToModel=null,Vector3?Down=null){
            var Move=Moved??Matrix4x4.Identity;
            var Into=ToModel??Matrix4x4.Identity;
            this.Solver.Advance(this.Pose,in Move,in Into,Down??-Vector3.UnitY,Seconds,1f,this.Model,this.Palette);
        }
        internal void Run(float Seconds,float Rate=60f,Matrix4x4?ToModel=null,Vector3?Down=null){
            var Frames=(int)MathF.Round(Seconds*Rate);
            for(var Frame=0;Frame<Frames;Frame++){ this.Advance(1f/Rate,null,ToModel,Down); }
        }
        internal Vector3 At(int Joint)=>this.Model[Joint].Translation;
    }
    private static void Near(Vector3 Expected,Vector3 Actual,float Within)=>Assert.True(Vector3.Distance(Expected,Actual)<=Within,$"{Expected} != {Actual}");
    private static void KeepsLengths(Chain Chain){
        Assert.InRange(Vector3.Distance(Chain.At(1),Chain.At(2)),0.1999f,0.2001f);
        Assert.InRange(Vector3.Distance(Chain.At(2),Chain.At(3)),0.1999f,0.2001f);
    }

    [Fact]public void GravityHangsTheChainWithoutStretchingIt(){
        var Chain=new Chain(Stiffness:0f,Gravity:1f,Drag:0.5f);
        Assert.Equal(2,Chain.Solver.Count);
        Chain.Run(5f);
        Near(new(0f,0.8f,0f),Chain.At(2),0.01f);
        Near(new(0f,0.6f,0f),Chain.At(3),0.01f);
        KeepsLengths(Chain);
        //受け取った姿勢は変えない
        Assert.All(Chain.Pose,static Joint=>Assert.Equal(Quaternion.Identity,Joint.Rotation));
    }
    [Fact]public void MovingTheModelSwaysTheChainAndItSettlesBack(){
        var Chain=new Chain();
        Chain.Advance(1f/60f);
        Near(Rest,Chain.At(3),1e-4f);
        for(var Frame=0;Frame<10;Frame++){ Chain.Advance(1f/60f,Matrix4x4.CreateTranslation(-0.03f,0f,0f)); }
        Assert.True(Chain.At(3).X<-0.02f,$"{Chain.At(3)}");
        KeepsLengths(Chain);
        Chain.Run(4f);
        Near(Rest,Chain.At(3),0.005f);
    }
    [Fact]public void CollidersPushTheTailsOut(){
        // 押し出した後で骨の長さを戻す手順（参照実装と同じ）なので、押し続ける力があると 0.2mm ほど食い込む。1mm 未満を確かめる。
        {
            //球
            var Center=new Vector3(0f,0.78f,-0.03f);
            var Chain=new Chain(Stiffness:0f,Gravity:1f,Drag:0.5f,Colliders:new ModelSpringCollider(0,Center,Center,0.1f));
            for(var Frame=0;Frame<300;Frame++){
                Chain.Advance(1f/60f);
                Assert.True(Vector3.Distance(Center,Chain.At(2))>=0.119f,$"{Frame}: {Chain.At(2)}");
                Assert.True(Vector3.Distance(Center,Chain.At(3))>=0.119f,$"{Frame}: {Chain.At(3)}");
            }
            Assert.True(Vector3.Distance(Chain.At(2),new(0f,0.8f,0f))>0.05f,$"{Chain.At(2)}");
        }
        {
            //カプセル。軸のどこに近づいても押し出す
            var Start=new Vector3(-0.3f,0.8f,-0.05f);
            var End=new Vector3(0.3f,0.8f,-0.05f);
            var Chain=new Chain(Stiffness:0f,Gravity:1f,Drag:0.5f,Colliders:new ModelSpringCollider(0,Start,End,0.05f));
            for(var Frame=0;Frame<300;Frame++){
                Chain.Advance(1f/60f);
                var Point=Chain.At(2);
                var Along=End-Start;
                var Closest=Start+Along*Math.Clamp(Vector3.Dot(Point-Start,Along)/Along.LengthSquared(),0f,1f);
                Assert.True(Vector3.Distance(Closest,Point)>=0.069f,$"{Frame}: {Point}");
            }
        }
    }
    [Fact]public void MotionSharedWithTheCenterBoneDoesNotSway(){
        var Chain=new Chain(Center:0);
        Chain.Advance(1f/60f);
        for(var Frame=0;Frame<10;Frame++){ Chain.Advance(1f/60f,Matrix4x4.CreateTranslation(-0.03f,0f,0f)); }
        Near(Rest,Chain.At(3),1e-4f);
    }
    [Fact]public void TheFrameRateDoesNotChangeTheMotion(){
        Vector3 After(float Rate){
            var Chain=new Chain(Gravity:0.5f,Drag:0.3f);
            Chain.Run(0.5f,Rate);
            return Chain.At(3);
        }
        var Sixty=After(60f);
        Assert.True(Vector3.Distance(Rest,Sixty)>0.05f,$"{Sixty}");
        Near(Sixty,After(30f),0.001f);
        Near(Sixty,After(120f),0.001f);
        Near(Sixty,After(144f),0.02f);
    }
    [Fact]public void GravityFollowsTheWorldWhenTheModelIsTurnedAndTheLocalDown(){
        {
            //モデルが横倒し。世界の下は、モデルの +X
            var Chain=new Chain(Stiffness:0f,Gravity:1f,Drag:0.5f);
            Chain.Run(5f,60f,Matrix4x4.CreateRotationZ(MathF.PI/2f));
            Near(new(0.4f,1f,0f),Chain.At(3),0.01f);
        }
        {
            //重力が横を向く場所
            var Chain=new Chain(Stiffness:0f,Gravity:1f,Drag:0.5f);
            Chain.Run(5f,60f,null,Vector3.UnitX);
            Near(new(0.4f,1f,0f),Chain.At(3),0.01f);
        }
    }
    [Fact]public void TheLastBoneSwingsAPointSevenCentimetresAhead(){
        var Chain=new Chain(Stiffness:0f,Gravity:1f,Drag:0.5f,LastTail:-1);
        Assert.Equal(1,Chain.Solver.Count);
        Chain.Run(5f);
        var Tip=Vector3.Transform(new Vector3(0f,0f,-0.07f),Chain.Model[3]);
        Near(Chain.At(3)-new Vector3(0f,0.07f,0f),Tip,0.005f);
    }
    [Fact]public void ResetStartsAgainFromTheRestShape(){
        var Chain=new Chain();
        for(var Frame=0;Frame<10;Frame++){ Chain.Advance(1f/60f,Matrix4x4.CreateTranslation(-0.03f,0f,0f)); }
        Chain.Solver.Reset();
        Chain.Advance(0f);
        Near(Rest,Chain.At(3),1e-4f);
    }
}
