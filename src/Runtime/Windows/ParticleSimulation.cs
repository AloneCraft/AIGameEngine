using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>
/// <c>ParticleBurst</c>の放出と移動の計算（ADR-0078/M0105）。ECSに依存しないため、実行時のシステムとStudioのプレビューが同じ計算を使う。
/// 固定小数点の論理座標で計算するので、同じ入力からは同じ結果になる。
/// </summary>
public static class ParticleSimulation {
    /// <summary>1回のバーストで放出する粒子数の上限。</summary>
    public const int MaxCount=256;

    /// <summary>固定ティック1回分の時間（秒）。</summary>
    public static LogicalScalar TickStep(int TickRate)=>LogicalScalar.One/LogicalScalar.FromInt64(TickRate);

    /// <summary>放出する粒子数。0～<see cref="MaxCount"/>に収める。</summary>
    public static int ClampCount(int Count)=>Math.Clamp(Count,0,MaxCount);

    /// <summary>粒子の寿命（秒）。負の値は0にする。</summary>
    public static LogicalScalar Duration(LogicalScalar Lifetime){
        if(Lifetime>LogicalScalar.Zero){
            return Lifetime;
        }
        return LogicalScalar.Zero;
    }

    /// <summary>次の粒子の初速度。方向を決めてから速さを決めるため、乱数の消費順を変えないこと。</summary>
    public static Logical.Vector3 Launch(ref ParticleRandom Random,LogicalScalar Speed,LogicalScalar SpeedJitter,LogicalScalar Spread){
        var Direction=Random.Direction(Spread);
        var Scaled=Speed*(LogicalScalar.One+SpeedJitter*Random.Signed());
        return Direction*Scaled;
    }

    /// <summary>1ティック分、速度で移動してから重力で速度を下向きに変える。</summary>
    public static void Move(ref Logical.Vector3 Position,ref Logical.Vector3 Velocity,LogicalScalar Gravity,LogicalScalar Step){
        Position+=Velocity*Step;
        Velocity+=GravityQuery.Toward(Position,Gravity)*Step;
    }

    /// <summary>残り時間から求めた経過割合で、開始時から終了時の大きさへ直線的に変えた値。</summary>
    public static LogicalScalar Scale(LogicalScalar StartScale,LogicalScalar EndScale,LogicalScalar Remaining,LogicalScalar Duration){
        var Age=LogicalScalar.One;
        if(Duration>LogicalScalar.Zero){
            Age=LogicalScalar.One-Remaining/Duration;
        }
        if(Age<LogicalScalar.Zero){
            Age=LogicalScalar.Zero;
        }else if(Age>LogicalScalar.One){
            Age=LogicalScalar.One;
        }
        return StartScale+(EndScale-StartScale)*Age;
    }

    /// <summary>
    /// 残り時間を1ティック分減らす。0以下になった場合は0にして false を返し、呼び出し側がEntityを破棄する。
    /// <c>LifetimeExpire</c>がすべての<c>Lifetime</c>に使う。
    /// </summary>
    public static bool CountDown(ref LogicalScalar Seconds,LogicalScalar Step){
        if(LogicalScalar.TrySubtract(Seconds,Step,out var Left)&&Left>LogicalScalar.Zero){
            Seconds=Left;
            return true;
        }
        Seconds=LogicalScalar.Zero;
        return false;
    }

    /// <summary>
    /// 原点で放出したバーストを、実行時と同じ順序で進めた各ティック後の粒子。
    /// ティック0で放出し（生成は遅延するためそのティックでは動かない）、以降の各ティックで移動・拡縮してから寿命を減らす。
    /// 寿命が尽きたティックの粒子は描画されないため結果に含めない。全粒子が消えたら終わる。
    /// </summary>
    public static IEnumerable<ParticleFrame> Simulate(ParticleBurstSettings Settings,int TickRate,int MaxTicks){
        var Step=TickStep(TickRate);
        var Count=ClampCount(Settings.Count);
        var Life=Duration(Settings.Lifetime);
        var Random=new ParticleRandom(Settings.Seed);
        var Positions=new Logical.Vector3[Count];
        var Velocities=new Logical.Vector3[Count];
        var Remaining=new LogicalScalar[Count];
        var Alive=new bool[Count];
        var Scales=new LogicalScalar[Count];
        for(var Index=0;Index<Count;Index++){
            Velocities[Index]=Launch(ref Random,Settings.Speed,Settings.SpeedJitter,Settings.Spread);
            Remaining[Index]=Life;
            Alive[Index]=true;
            Scales[Index]=Settings.StartScale;
        }
        yield return Frame(0);
        for(var Tick=1;Tick<=MaxTicks;Tick++){
            var Any=false;
            for(var Index=0;Index<Count;Index++){
                if(!Alive[Index]){continue;}
                Move(ref Positions[Index],ref Velocities[Index],Settings.Gravity,Step);
                Scales[Index]=Scale(Settings.StartScale,Settings.EndScale,Remaining[Index],Life);
                Alive[Index]=CountDown(ref Remaining[Index],Step);
                Any|=Alive[Index];
            }
            yield return Frame(Tick);
            if(!Any){yield break;}
        }

        ParticleFrame Frame(int Tick){
            var Particles=new List<ParticleState>(Count);
            for(var Index=0;Index<Count;Index++){
                if(Alive[Index]){Particles.Add(new(Index,Positions[Index],Scales[Index]));}
            }
            return new(Tick,Particles.ToArray());
        }
    }
}

/// <summary><see cref="ParticleSimulation.Simulate"/>に渡す<c>ParticleBurst</c>の値。</summary>
public readonly record struct ParticleBurstSettings(int Count,LogicalScalar Lifetime,LogicalScalar Speed,LogicalScalar SpeedJitter,
    LogicalScalar Spread,LogicalScalar Gravity,LogicalScalar StartScale,LogicalScalar EndScale,uint Seed);

/// <summary>1ティック後の、描画される粒子の一覧。</summary>
public readonly record struct ParticleFrame(int Tick,ParticleState[] Particles);

/// <summary>放出順の番号、放出点からの位置、大きさ。</summary>
public readonly record struct ParticleState(int Index,Logical.Vector3 Position,LogicalScalar Scale);

/// <summary>小さな決定的ジェネレーター（xorshift32）。すべてのマシンで同じバーストを再現するため、システムの乱数生成器は使わない。</summary>
public struct ParticleRandom(uint Seed) {
    /// <summary>乱数の続き。保存に入るよう公開する。</summary>
    public uint State=InitialState(Seed);
    /// <summary>xorshift は状態0から抜け出せないため、シード0には固定の値を使う。</summary>
    private static uint InitialState(uint Seed){
        if(Seed==0u){
            return 0x9E3779B9u;
        }
        return Seed;
    }
    private uint Next(){
        var Value=this.State;
        Value^=Value<<13;
        Value^=Value>>17;
        Value^=Value<<5;
        return this.State=Value;
    }
    /// <summary>[-1, 1)の範囲の数値。小数部16ビットで、固定小数点上では正確。</summary>
    public LogicalScalar Signed()=>LogicalScalar.FromInt64((long)(this.Next()>>16)-32768L)/LogicalScalar.FromInt64(32768L);
    /// <summary>上方向1単位あたり最大<paramref name="Spread"/>だけ横に傾き、横方向の傾きが作る円盤内に均等分布する単位方向。</summary>
    public Logical.Vector3 Direction(LogicalScalar Spread){
        LogicalScalar R;
        LogicalScalar F;
        do {
            R=this.Signed();
            F=this.Signed();
        } while(R*R+F*F>LogicalScalar.One);
        var Lean=new Logical.Vector3(R*Spread,LogicalScalar.One,F*Spread);
        if(Lean.TryNormalize(out var Unit)){
            return Unit;
        }
        return Logical.Vector3.UnitU;
    }
}
