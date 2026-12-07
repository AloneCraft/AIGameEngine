using Target=AIGameEngine.Runtime.Windows.ParticleSimulation;
using AIGameEngine.Runtime.Windows;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
/// <summary>
/// 共有したパーティクルの計算が、書き換え前の実行側システムの計算とビット単位で一致することを確かめる。
/// <see cref="Before"/> は書き換え前の <c>ParticleBurstEmit</c>・<c>ParticleMotion</c>・<c>LifetimeExpire</c> の式をそのまま写したもの。
/// </summary>
public sealed class ParticleSimulation{
    private static readonly uint[]Seeds=[0u,1u,2u,12345u,0x9E3779B9u,uint.MaxValue];
    private static readonly LogicalScalar[]Values=[LogicalScalar.Zero,LogicalScalar.One,LogicalScalar.FromSingle(0.25f),
        LogicalScalar.FromSingle(2.5f),LogicalScalar.FromSingle(-1.75f),LogicalScalar.FromRatio(1,3)];
    [Fact,Trait("Category","Unit")]public void TickStep(){
        {
            //固定ティックの時間は 1/ティック数
            Assert.Equal(Before.Step(60),Target.TickStep(60));
            Assert.Equal(Before.Step(50),Target.TickStep(50));
        }
    }
    [Fact,Trait("Category","Unit")]public void ClampCount(){
        {
            //個数は 0～MaxCount に収める
            Assert.Equal(0,Target.ClampCount(-5));
            Assert.Equal(8,Target.ClampCount(8));
            Assert.Equal(Target.MaxCount,Target.ClampCount(1000));
            Assert.Equal(256,Target.MaxCount);
        }
    }
    [Fact,Trait("Category","Unit")]public void Duration(){
        {
            //負の寿命は 0 にする
            foreach(var Value in Values){Assert.Equal(Before.Duration(Value),Target.Duration(Value));}
        }
    }
    [Fact,Trait("Category","Unit")]public void Launch(){
        {
            //シード・速さ・ばらつき・広がりの組み合わせで、64 粒子の初速度が書き換え前と一致する
            foreach(var Seed in Seeds){
                foreach(var Speed in Values){
                    foreach(var Spread in new[]{LogicalScalar.Zero,LogicalScalar.One,LogicalScalar.FromSingle(3.5f)}){
                        var Jitter=LogicalScalar.FromSingle(0.25f);
                        var Old=new Before.Random(Seed);
                        var New=new ParticleRandom(Seed);
                        for(var Index=0;Index<64;Index++){
                            var Expected=Before.Velocity(ref Old,Speed,Jitter,Spread);
                            Assert.Equal(Expected,Target.Launch(ref New,Speed,Jitter,Spread));
                        }
                    }
                }
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void Move(){
        {
            //1ティックの移動と重力が書き換え前と一致する
            var Step=Target.TickStep(60);
            foreach(var Gravity in Values){
                var Position=new Logical.Vector3(Values[2],Values[4],Values[5]);
                var Velocity=new Logical.Vector3(Values[3],Values[1],Values[4]);
                var OldPosition=Position;
                var OldVelocity=Velocity;
                for(var Tick=0;Tick<30;Tick++){
                    Before.Move(ref OldPosition,ref OldVelocity,Gravity,Step);
                    Target.Move(ref Position,ref Velocity,Gravity,Step);
                    Assert.Equal(OldPosition,Position);
                    Assert.Equal(OldVelocity,Velocity);
                }
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void Scale(){
        {
            //経過割合による大きさが、寿命 0 や範囲外の残り時間を含めて書き換え前と一致する
            foreach(var Start in Values){
                foreach(var End in Values){
                    foreach(var Remaining in Values){
                        foreach(var Duration in Values){
                            Assert.Equal(Before.Scale(Start,End,Remaining,Duration),Target.Scale(Start,End,Remaining,Duration));
                        }
                    }
                }
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void CountDown(){
        {
            //残り時間の減算と破棄の判定が書き換え前と一致する
            foreach(var Seconds in Values.Append(LogicalScalar.MinValue).Append(Target.TickStep(60))){
                var Old=Seconds;
                var New=Seconds;
                var OldAlive=Before.CountDown(ref Old,Target.TickStep(60));
                Assert.Equal(OldAlive,Target.CountDown(ref New,Target.TickStep(60)));
                Assert.Equal(Old,New);
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void Simulate(){
        var Settings=new ParticleBurstSettings(12,LogicalScalar.FromSingle(0.5f),LogicalScalar.FromSingle(3f),LogicalScalar.FromSingle(0.25f),
            LogicalScalar.One,LogicalScalar.FromSingle(9.8f),LogicalScalar.One,LogicalScalar.Zero,7u);
        var Frames=Target.Simulate(Settings,60,600).ToArray();
        {
            //放出したティックでは全粒子が原点にあり、開始時の大きさ
            Assert.Equal(0,Frames[0].Tick);
            Assert.Equal(12,Frames[0].Particles.Length);
            Assert.All(Frames[0].Particles,Particle=>{
                Assert.Equal(Logical.Vector3.Zero,Particle.Position);
                Assert.Equal(LogicalScalar.One,Particle.Scale);
            });
        }
        {
            //各粒子を、書き換え前の式を実行時の順序（移動・拡縮のあと寿命を減らす）で進めた結果と一致する
            var Random=new Before.Random(Settings.Seed);
            var Step=Before.Step(60);
            for(var Index=0;Index<12;Index++){
                var Velocity=Before.Velocity(ref Random,Settings.Speed,Settings.SpeedJitter,Settings.Spread);
                var Position=Logical.Vector3.Zero;
                var Remaining=Before.Duration(Settings.Lifetime);
                for(var Tick=1;;Tick++){
                    Before.Move(ref Position,ref Velocity,Settings.Gravity,Step);
                    var Scale=Before.Scale(Settings.StartScale,Settings.EndScale,Remaining,Before.Duration(Settings.Lifetime));
                    var Alive=Before.CountDown(ref Remaining,Step);
                    var Shown=Frames[Tick].Particles.Where(Particle=>Particle.Index==Index).ToArray();
                    if(!Alive){
                        Assert.Empty(Shown);
                        break;
                    }
                    Assert.Equal(Position,Shown.Single().Position);
                    Assert.Equal(Scale,Shown.Single().Scale);
                }
            }
        }
        {
            //全粒子が消えたティックで終わる。1/60 秒は固定小数点で切り捨てられるため、寿命 0.5 秒は 31 ティック目に消える
            var Remaining=Before.Duration(Settings.Lifetime);
            var Last=1;
            while(Before.CountDown(ref Remaining,Before.Step(60))){Last++;}
            Assert.Equal(31,Last);
            Assert.Equal(Last,Frames[^1].Tick);
            Assert.Empty(Frames[^1].Particles);
            Assert.Equal(12,Frames[^2].Particles.Length);
        }
        {
            //個数は上限に収め、ティック数の上限で打ち切る
            var Many=Target.Simulate(Settings with{Count=1000,Lifetime=LogicalScalar.FromInt64(100)},60,3).ToArray();
            Assert.Equal(4,Many.Length);
            Assert.Equal(Target.MaxCount,Many[0].Particles.Length);
        }
    }
    /// <summary>書き換え前の実行側の式。比較のため元の書き方のまま残す。</summary>
    private static class Before{
        internal static LogicalScalar Step(int TickRate)=>LogicalScalar.One/LogicalScalar.FromInt64(TickRate);
        internal static LogicalScalar Duration(LogicalScalar Lifetime){
            if(Lifetime>LogicalScalar.Zero){
                return Lifetime;
            }else{
                return LogicalScalar.Zero;
            }
        }
        internal static Logical.Vector3 Velocity(ref Random Random,LogicalScalar BurstSpeed,LogicalScalar SpeedJitter,LogicalScalar Spread){
            var Direction=Random.Direction(Spread);
            var Speed=BurstSpeed*(LogicalScalar.One+SpeedJitter*Random.Signed());
            return Direction*Speed;
        }
        internal static void Move(ref Logical.Vector3 Position,ref Logical.Vector3 Velocity,LogicalScalar Gravity,LogicalScalar Step){
            Position+=Velocity*Step;
            Velocity=new Logical.Vector3(Velocity.R,Velocity.U-Gravity*Step,Velocity.F);
        }
        internal static LogicalScalar Scale(LogicalScalar StartScale,LogicalScalar EndScale,LogicalScalar Seconds,LogicalScalar Duration){
            LogicalScalar Age;
            if(Duration>LogicalScalar.Zero){
                Age=LogicalScalar.One-Seconds/Duration;
            }else{
                Age=LogicalScalar.One;
            }
            if(Age<LogicalScalar.Zero){
                Age=LogicalScalar.Zero;
            }else if(Age>LogicalScalar.One){
                Age=LogicalScalar.One;
            }
            return StartScale+(EndScale-StartScale)*Age;
        }
        internal static bool CountDown(ref LogicalScalar Seconds,LogicalScalar Step){
            if(LogicalScalar.TrySubtract(Seconds,Step,out var Left)&&Left>LogicalScalar.Zero){
                Seconds=Left;
                return true;
            }
            Seconds=LogicalScalar.Zero;
            return false;
        }
        internal struct Random(uint Seed){
            private uint State=最初の状態(Seed);
            private static uint 最初の状態(uint 種){
                if(種==0u){
                    return 0x9E3779B9u;
                }else{
                    return 種;
                }
            }
            private uint Next(){
                var Value=this.State;
                Value^=Value<<13;
                Value^=Value>>17;
                Value^=Value<<5;
                return this.State=Value;
            }
            internal LogicalScalar Signed()=>LogicalScalar.FromInt64((long)(this.Next()>>16)-32768L)/LogicalScalar.FromInt64(32768L);
            internal Logical.Vector3 Direction(LogicalScalar Spread){
                LogicalScalar R;
                LogicalScalar F;
                do{
                    R=this.Signed();
                    F=this.Signed();
                }while(R*R+F*F>LogicalScalar.One);
                var Lean=new Logical.Vector3(R*Spread,LogicalScalar.One,F*Spread);
                if(Lean.TryNormalize(out var Unit)){
                    return Unit;
                }else{
                    return Logical.Vector3.UnitU;
                }
            }
        }
    }
}
