using System.Numerics;

namespace AIGameEngine.Effects;

/// <summary>
/// 箱の中の空気の流れを計算し、煙と炎を運ぶ効果。<see cref="SmokeSource"/> を箱の中に置くと、そこから煙と熱が出る。
/// 煙は、物理の当たりのある物をよけ、<see cref="WindSource"/> の風に流され、太陽の側が明るくなる。火の粉は流れに乗り、通った所に煙を残す。
/// 箱の中心は物の場所で、いつも世界の軸にそろう。底は床として空気を通さず、ほかの面からは外へ抜ける。
/// </summary>
[Effect(Capacity=2048)]
public struct Smoke() {
    /// <summary>箱の大きさ（m）。</summary>
    public Vector3 Size=new(3f,5f,3f);
    /// <summary>いちばん長い辺の目の数。計算の重さは、この 3 乗で増える。</summary>
    public int Resolution=112;
    /// <summary>熱い空気が浮き上がる強さと、煙が沈む強さ（m/s²）。</summary>
    public float Buoyancy=9f;
    public float SmokeWeight=0.4f;
    /// <summary>細かい渦を戻す強さ。</summary>
    public float Swirl=1.2f;
    /// <summary>煙が消える速さと、冷める速さ（1 秒あたり）。</summary>
    public float Fading=0.35f;
    public float Cooling=1.3f;
    /// <summary>煙の反射率と濃さ（1 m あたり）。</summary>
    public Vector3 Color=new(0.35f,0.34f,0.33f);
    public float Thickness=7f;
    /// <summary>いちばん熱い所の明るさ（nit）。0 なら光らない。</summary>
    public float FireBrightness=30000f;
    /// <summary>1 秒に出る火の粉の数と、その寿命（秒）、明るさ（nit）。</summary>
    public float Embers=60f;
    public float EmberLife=2f;
    public float EmberBrightness=4000f;
    /// <summary>火の粉が、通った所に 1 秒に残す煙の量。</summary>
    public float EmberSmoke=6f;
    /// <summary>物、風、煙の出口を集める広さ（m）。</summary>
    public float Reach=4f;
    public uint Seed;

    /// <summary>粒が足す煙の、いちばん細かい量。整数で足すと、足す順番で答えが変わらない。</summary>
    private const float DensityQuantum=1f/4096f;
    /// <summary>湧き出しを求めた後に、圧力をならす回数。</summary>
    private const int Rounds=40;

    public struct Ember {
        public Vector3 Position;
        public Vector3 Velocity;
        public float Age;
        public float Life;
    }
    /// <summary>箱の目 1 つ。</summary>
    [EffectVolume(Size=nameof(Size),Resolution=nameof(Resolution),Cells=520_000,Boxes=2)]
    public struct Air {
        /// <summary>空気の速さ（m/s）。</summary>
        public Vector3 Flow;
        /// <summary>物に埋まっている割合（0～1）。</summary>
        public float Wall;
        public float Density;
        public float Heat;
        public float Pressure;
        /// <summary>空気が湧き出す速さ（1 秒あたり）。圧力で 0 に近づける。</summary>
        public float Spread;
        /// <summary>火の粉が残した煙。<see cref="DensityQuantum"/> の何倍かで数える。</summary>
        public int Added;
    }

    [EffectBirth(PerSecond=nameof(Embers))]
    public static void Spark(ref Ember Ember,in Smoke Smoke,in SmokeSources Sources,ref EffectRandom Random){
        if(Sources.Pick(ref Random,ref Ember.Position,ref Ember.Velocity)){ Ember.Life=Smoke.EmberLife*Random.Range(0.5f,1f); }
    }
    /// <summary>火の粉を、空気の流れに乗せる。</summary>
    public static void Ride(ref Ember Ember,in EffectVolume<Air>Around,in EffectFrame Frame){
        Motion.Drag(ref Ember.Velocity,Around.At(Ember.Position).Flow,6f,Frame.Step);
        Motion.Move(ref Ember.Position,Ember.Velocity,Frame.Step);
        if(!Around.Contains(Ember.Position)){ Ember.Life=0f; }
    }
    /// <summary>火の粉のある目に、煙を足す。</summary>
    public static void Trail(in Ember Ember,ref EffectVolume<Air>Around,in Smoke Smoke,in EffectFrame Frame){
        var Here=Around.CellAt(Ember.Position);
        var Left=default(Air);
        Left.Added=(int)(Smoke.EmberSmoke*(1f-Ember.Age/Ember.Life)*Frame.Step/DensityQuantum);
        Around.Add(Here.R,Here.U,Here.F,Left);
    }

    /// <summary>空気と煙を流れに運ばせ、出口、物、風の力を足す。</summary>
    public static void Carry(ref Air Cell,in EffectVolume<Air>Before,in EffectCell Here,in Smoke Smoke,in EffectFrame Frame,in SmokeSources Sources,in SceneSurface Scene,in Wind Wind){
        var Step=Frame.Step;
        // 半歩戻って流れを調べ直すと、渦がつぶれにくい。
        var Own=Before.At(Here.Past).Flow;
        var Middle=Here.Past-Own*(Step*0.5f);
        var Back=Here.Past-Before.At(Middle).Flow*Step;
        var Flow=Before.At(Back).Flow;
        var Density=0f;
        var Heat=0f;
        if(Before.Contains(Back)){
            Density=Before.At(Back).Density*MathF.Exp(-Smoke.Fading*Step);
            Heat=Before.At(Back).Heat*MathF.Exp(-Smoke.Cooling*Step);
        }
        Density+=Cell.Added*DensityQuantum;
        Sources.Pour(Here.Place,0.6f+0.8f*Noise(Here,(uint)(Frame.Time*12f)),Step,ref Flow,ref Density,ref Heat);
        // 物の中には煙が入らず、空気は物と一緒に動く。
        var Solid=Scene.At(Here.Place);
        var Wall=Math.Clamp(0.5f-Solid.Distance/Here.Meters.Y,0f,1f);
        Flow=Vector3.Lerp(Flow,Solid.Velocity,Wall);
        Density*=1f-Wall;
        Heat*=1f-Wall;
        Flow.Y+=(Heat*Smoke.Buoyancy-Density*Smoke.SmokeWeight)*Step;
        var Blowing=Wind.At(Here.Place);
        Blowing.Y=0f;
        var Share=1f-MathF.Exp(-Step*0.7f*Math.Clamp(Blowing.Length(),0f,1f));
        Flow.X+=(Blowing.X-Flow.X)*Share;
        Flow.Z+=(Blowing.Z-Flow.Z)*Share;
        Cell.Flow=Flow;
        Cell.Wall=Wall;
        Cell.Density=MathF.Min(Density,8f);
        Cell.Heat=MathF.Min(Heat,8f);
    }
    /// <summary>格子で計算すると弱まる、細かい渦を戻す。</summary>
    public static void Curl(ref Air Cell,in EffectVolume<Air>Before,in EffectCell Here,in Smoke Smoke,in EffectFrame Frame){
        if(Cell.Wall<0.5f){
            var Slope=new Vector3(
                CurlAt(Before,Here,1,0,0).Length()-CurlAt(Before,Here,-1,0,0).Length(),
                CurlAt(Before,Here,0,1,0).Length()-CurlAt(Before,Here,0,-1,0).Length(),
                CurlAt(Before,Here,0,0,1).Length()-CurlAt(Before,Here,0,0,-1).Length());
            var Steep=Slope.Length();
            if(Steep>1e-4f){
                var Push=Vector3.Cross(Slope*(1f/Steep),CurlAt(Before,Here,0,0,0))*(Smoke.Swirl*Here.Meters.Y);
                Cell.Flow+=Vector3.Clamp(Push,new Vector3(-20f),new Vector3(20f))*Frame.Step;
            }
        }
    }
    /// <summary>空気が湧き出す速さを求める。圧力は前の刻みから始めると、少ない回数で落ち着く。</summary>
    public static void Measure(ref Air Cell,in EffectVolume<Air>Around,in EffectCell Here){
        var Below=Around[Here.R,Here.U-1,Here.F].Flow.Y;
        // 床は空気を通さない。ほかの面は、外と同じ流れが続く。
        if(Here.U==0){ Below=-Cell.Flow.Y; }
        Cell.Spread=(Around[Here.R+1,Here.U,Here.F].Flow.X-Around[Here.R-1,Here.U,Here.F].Flow.X)/(Here.Meters.X*2f)
            +(Around[Here.R,Here.U+1,Here.F].Flow.Y-Below)/(Here.Meters.Y*2f)
            +(Around[Here.R,Here.U,Here.F+1].Flow.Z-Around[Here.R,Here.U,Here.F-1].Flow.Z)/(Here.Meters.Z*2f);
        Cell.Pressure*=0.8f;
    }
    /// <summary>湧き出しを打ち消す圧力に近づける。</summary>
    [EffectRepeat(Rounds,Checkerboard=true)]
    public static void Relax(ref Air Cell,in EffectVolume<Air>Around,in EffectCell Here){
        var Sharp=Vector3.One/(Here.Meters*Here.Meters);
        var Sum=(PressureAt(Around,Here,1,0,0,Cell.Pressure)+PressureAt(Around,Here,-1,0,0,Cell.Pressure))*Sharp.X
            +(PressureAt(Around,Here,0,1,0,Cell.Pressure)+PressureAt(Around,Here,0,-1,0,Cell.Pressure))*Sharp.Y
            +(PressureAt(Around,Here,0,0,1,Cell.Pressure)+PressureAt(Around,Here,0,0,-1,Cell.Pressure))*Sharp.Z;
        var Next=(Sum-Cell.Spread)/(2f*(Sharp.X+Sharp.Y+Sharp.Z));
        // 行き過ぎるほど動かすと、早く落ち着く。
        Cell.Pressure+=(Next-Cell.Pressure)*1.7f;
    }
    /// <summary>圧力の高い所から低い所へ押して、湧き出しをなくす。</summary>
    public static void Settle(ref Air Cell,in EffectVolume<Air>Around,in EffectCell Here){
        var Push=new Vector3(
            (PressureAt(Around,Here,1,0,0,Cell.Pressure)-PressureAt(Around,Here,-1,0,0,Cell.Pressure))/(Here.Meters.X*2f),
            (PressureAt(Around,Here,0,1,0,Cell.Pressure)-PressureAt(Around,Here,0,-1,0,Cell.Pressure))/(Here.Meters.Y*2f),
            (PressureAt(Around,Here,0,0,1,Cell.Pressure)-PressureAt(Around,Here,0,0,-1,Cell.Pressure))/(Here.Meters.Z*2f));
        Cell.Flow=Vector3.Clamp(Cell.Flow-Push,new Vector3(-30f),new Vector3(30f));
    }

    /// <summary>太陽へ向かってたどり、途中の煙がさえぎる分を求める。</summary>
    [EffectDraw(Color=nameof(Color),Fire=nameof(FireBrightness))]
    public static EffectFog Shown(in Air Cell,in EffectVolume<Air>Around,in EffectCell Here,in Smoke Smoke,in SunLight Sun){
        var Stride=Here.CountU*Here.Meters.Y*0.04f;
        var Toward=Sun.Toward()*Stride/Here.Meters;
        var Spot=new Vector3(Here.R,Here.U,Here.F);
        var Optical=0f;
        for(var Step=1;Step<=16;Step++){
            var Length=1f+Step*0.1f;
            Spot+=Toward*Length;
            if(Spot.X<0f||Spot.Y<0f||Spot.Z<0f||Spot.X>Here.CountR-1f||Spot.Y>Here.CountU-1f||Spot.Z>Here.CountF-1f){ break; }
            Optical+=Around[(int)(Spot.X+0.5f),(int)(Spot.Y+0.5f),(int)(Spot.Z+0.5f)].Density*Stride*Length;
        }
        return new(Cell.Density*Smoke.Thickness,Cell.Heat,MathF.Exp(-Optical*Smoke.Thickness*0.6f));
    }
    [EffectDraw]
    public static EffectSprite Glow(in Ember Ember,in Smoke Smoke)=>new(Ember.Position,0.015f,new Vector3(1f,0.35f,0.08f)*(Smoke.EmberBrightness*(1f-Ember.Age/Ember.Life))){ Stretch=Ember.Velocity*0.02f };

    private static Vector3 CurlAt(in EffectVolume<Air>Around,in EffectCell Here,int R,int U,int F){
        var X=Here.R+R;
        var Y=Here.U+U;
        var Z=Here.F+F;
        var AlongX=(Around[X+1,Y,Z].Flow-Around[X-1,Y,Z].Flow)*(0.5f/Here.Meters.X);
        var AlongY=(Around[X,Y+1,Z].Flow-Around[X,Y-1,Z].Flow)*(0.5f/Here.Meters.Y);
        var AlongZ=(Around[X,Y,Z+1].Flow-Around[X,Y,Z-1].Flow)*(0.5f/Here.Meters.Z);
        return new(AlongY.Z-AlongZ.Y,AlongZ.X-AlongX.Z,AlongX.Y-AlongY.X);
    }
    /// <summary>隣の目の圧力。床の下は自分と同じ、ほかの箱の外は 0。</summary>
    private static float PressureAt(in EffectVolume<Air>Around,in EffectCell Here,int R,int U,int F,float Own){
        var X=Here.R+R;
        var Y=Here.U+U;
        var Z=Here.F+F;
        if(Y<0){ return Own; }
        if(X<0||Z<0||X>=Here.CountR||Y>=Here.CountU||Z>=Here.CountF){ return 0f; }
        return Around[X,Y,Z].Pressure;
    }
    /// <summary>2 目ごとに決まる、0 以上 1 未満の乱れ。</summary>
    private static float Noise(in EffectCell Here,uint Tick){
        var Mixed=(uint)(Here.R/2)*73856093u^(uint)(Here.U/2)*19349663u^(uint)(Here.F/2)*83492791u^Tick*2654435769u;
        Mixed=Mixed*747796405u+2891336453u;
        Mixed=((Mixed>>(int)((Mixed>>28)+4u))^Mixed)*277803737u;
        return ((Mixed>>22)^Mixed)*2.3283064e-10f;
    }
}
