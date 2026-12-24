using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>
/// 箱の中で押し合う水。<see cref="LiquidSource"/> を箱の中に置くと、そこから水が注がれる。初めから入れておくこともできる。
/// 水は、物理の当たりのある物を器にしてたまり、あふれ、はねる。見た目だけで、ゲームの状態には影響しない。
/// 粒が持つ速さを格子に足し、格子で「水の体積は変わらない」ようにしてから、粒へ戻す（APIC）。
/// 箱の中心は物の場所で、いつも世界の軸にそろう。箱の外へ出た水は消える。
/// </summary>
[Effect(Capacity=131_072)]
public struct Liquid() {
    /// <summary>箱の大きさ（m）。器のまわりに、目 2 つ分ほどの余りを付ける。</summary>
    public Vector3 Size=new(2f,1.5f,2f);
    /// <summary>いちばん長い辺の目の数。計算の重さは、この 3 乗で増える。</summary>
    public int Resolution=48;
    /// <summary>粒 1 つが受け持つ水を、立方体にしたときの辺の長さ（m）。目の大きさの半分ほどが合う。</summary>
    public float DropSize=0.02f;
    /// <summary>1 秒に注ぐ粒の数。</summary>
    public float Pouring=6000f;
    /// <summary>初めから入れておく粒の数。<see cref="FillAt"/> から上へ、すき間なく積む。</summary>
    public int Filling;
    /// <summary>初めの水の、底の真ん中（箱の中心からの差、m）と、横幅（R と F、m）。</summary>
    public Vector3 FillAt;
    public Vector2 FillSize=new(1f,1f);
    /// <summary>下へ引く強さ（m/s²）。</summary>
    public float Gravity=9.81f;
    /// <summary>水の濁りの色（反射率）と、濁りの濃さ（1 m あたり）。</summary>
    public Vector3 Color=new(0.02f,0.12f,0.16f);
    public float Murk=1.2f;
    /// <summary>物と水の出口を集める広さ（m）。</summary>
    public float Reach=3f;
    public uint Seed;

    /// <summary>重さ 1 と、速さ 1 m/s を、整数でいくつと数えるか。整数で足すと、足す順番で答えが変わらない。</summary>
    private const float Grain=4096f;
    /// <summary>圧力をならす回数。</summary>
    private const int Rounds=40;
    /// <summary>詰まりすぎた所を、1 刻みにどれだけ広げるか。</summary>
    private const float Spring=0.2f;
    private const float Hurry=1.8f;
    private const float Loosen=0.3f;
    private const float Water=1f;
    private const float Closed=-1f;
    public struct Drop {
        public Vector3 Position;
        public Vector3 Velocity;
        /// <summary>速さの R、U、F それぞれの、場所による変わり方（1/s）。渦を失わずに格子へ渡す。</summary>
        public Vector3 SlopeR;
        public Vector3 SlopeU;
        public Vector3 SlopeF;
        public float Age;
        public float Life;
    }
    /// <summary>箱の目 1 つ。速さの R、U、F は、目の番号の小さい側の面で持つ。</summary>
    [EffectVolume(Size=nameof(Size),Resolution=nameof(Resolution),Cells=262_144)]
    public struct Pool {
        public Vector3 Flow;
        /// <summary>いちばん近い物の速さと、そこまでの距離（m）。物の中では負。</summary>
        public Vector3 Drift;
        public float Gap;
        /// <summary>水の量と、水が入れる広さ。どちらも、物から離れた、すき間のない水の中で 1。</summary>
        public float Fill;
        public float Room;
        /// <summary>目の種類。空なら 0、水なら <see cref="Water"/>、水が入れないなら <see cref="Closed"/>。</summary>
        public float Kind;
        public float Pressure;
        /// <summary>水が湧き出す速さ（1 秒あたり）。圧力で 0 に近づける。</summary>
        public float Spread;
        /// <summary>面ごとの、粒が足した重さと、重さ × 速さ。</summary>
        public int WeightR;
        public int WeightU;
        public int WeightF;
        public int PushR;
        public int PushU;
        public int PushF;
        /// <summary>中にある粒の数。</summary>
        public int Drops;
    }

    [EffectBirth(Count=nameof(Filling))]
    public static void Fill(ref Drop Drop,in Liquid Liquid,in EffectFrame Frame,uint Number,ref EffectRandom Random){
        var Across=Math.Max((uint)(Liquid.FillSize.X/Liquid.DropSize+0.5f),1u);
        var Along=Math.Max((uint)(Liquid.FillSize.Y/Liquid.DropSize+0.5f),1u);
        var Spot=new Vector3(Number%Across,Number/(Across*Along),Number/Across%Along)+new Vector3(0.5f)+Random.InBox()*0.25f;
        Drop.Position=Frame.Origin+Liquid.FillAt+Spot*Liquid.DropSize-new Vector3(Liquid.FillSize.X*0.5f,0f,Liquid.FillSize.Y*0.5f);
        Drop.Life=1e6f;
    }
    [EffectBirth(PerSecond=nameof(Pouring))]
    public static void Pour(ref Drop Drop,in EffectFrame Frame,in LiquidSources Sources,ref EffectRandom Random){
        if(Sources.Pick(ref Random,ref Drop.Position,ref Drop.Velocity)){
            // 1 刻みに出る粒を、進む向きにならす。
            Drop.Position+=Drop.Velocity*(Random.Unit()*Frame.Step);
            Drop.Life=1e6f;
        }
    }

    /// <summary>粒の速さを、周りの面に分けて足す。</summary>
    public static void Give(in Drop Drop,ref EffectVolume<Pool>Around){
        var Here=Around.CellAt(Drop.Position);
        Around.Add(Here.R,Here.U,Here.F,new(){ Drops=1 });
        for(var Axis=0;Axis<3;Axis++){
            var Off=OffsetOf(Here,Drop.Position,Axis);
            var Low=new Vector3(MathF.Floor(Off.X),MathF.Floor(Off.Y),MathF.Floor(Off.Z));
            Off-=Low;
            var Speed=Along(Drop.Velocity,Axis);
            var Slope=Drop.SlopeR;
            if(Axis==1){ Slope=Drop.SlopeU; }
            if(Axis==2){ Slope=Drop.SlopeF; }
            var Left=(int)Grain;
            for(var Corner=0;Corner<8;Corner++){
                var I=Corner&1;
                var J=Corner>>1&1;
                var K=Corner>>2;
                var Weight=(int)(Share(Off.X,I)*Share(Off.Y,J)*Share(Off.Z,K)*Grain);
                // 切り捨てた分は最後の面に足す。1 つの粒が足す重さは、いつもちょうど Grain になる。
                if(Corner==7){ Weight=Left; }
                Left-=Weight;
                var Away=(new Vector3(I,J,K)-Off)*Here.Meters;
                var Push=(int)MathF.Round((Speed+Vector3.Dot(Slope,Away))*Weight);
                var Given=default(Pool);
                if(Axis==0){
                    Given.WeightR=Weight;
                    Given.PushR=Push;
                }
                if(Axis==1){
                    Given.WeightU=Weight;
                    Given.PushU=Push;
                }
                if(Axis==2){
                    Given.WeightF=Weight;
                    Given.PushF=Push;
                }
                Around.Add(Here.R+(int)Low.X+I,Here.U+(int)Low.Y+J,Here.F+(int)Low.Z+K,Given);
            }
        }
    }

    /// <summary>粒が足した合計から面の速さを出し、物までの距離を調べる。</summary>
    public static void Blend(ref Pool Cell,in EffectCell Here,in Liquid Liquid,in EffectFrame Frame,in SceneSurface Scene){
        var Flow=new Vector3(Average(Cell.PushR,Cell.WeightR),Average(Cell.PushU,Cell.WeightU),Average(Cell.PushF,Cell.WeightF));
        if(Cell.WeightU>0){ Flow.Y-=Liquid.Gravity*Frame.Step; }
        Cell.Flow=Flow;
        var Near=Scene.At(Here.Place);
        Cell.Gap=MathF.Min(Near.Distance,1e3f);
        Cell.Drift=Near.Velocity;
        // 半分より多く物に埋まった目は、粒が入っている間だけ水として扱う。空の目として扱うと、水がそこへ吸い込まれる。
        Cell.Kind=0f;
        if(Cell.Drops>0){ Cell.Kind=Water; }
        if(Cell.Gap<0f&&(Cell.Drops==0||Cell.Gap<Here.Meters.Y*-0.5f)){ Cell.Kind=Closed; }
    }
    /// <summary>水の量と、水が湧き出す速さを求める。詰まりすぎた所は、広がるようにずらす。</summary>
    public static void Measure(ref Pool Cell,in EffectVolume<Pool>Around,in EffectCell Here,in Liquid Liquid,in EffectFrame Frame){
        var Rest=Here.Meters.X*Here.Meters.Y*Here.Meters.Z/(Liquid.DropSize*Liquid.DropSize*Liquid.DropSize);
        var Sum=Cell.WeightR+Cell.WeightU+Cell.WeightF
            +Around[Here.R+1,Here.U,Here.F].WeightR+Around[Here.R,Here.U+1,Here.F].WeightU+Around[Here.R,Here.U,Here.F+1].WeightF;
        Cell.Fill=Sum/(6f*Grain*Rest);
        Cell.Room=(RoomOf(Cell.Gap+Around[Here.R-1,Here.U,Here.F].Gap,Here.Meters.X)+RoomOf(Cell.Gap+Around[Here.R+1,Here.U,Here.F].Gap,Here.Meters.X)
            +RoomOf(Cell.Gap+Around[Here.R,Here.U-1,Here.F].Gap,Here.Meters.Y)+RoomOf(Cell.Gap+Around[Here.R,Here.U+1,Here.F].Gap,Here.Meters.Y)
            +RoomOf(Cell.Gap+Around[Here.R,Here.U,Here.F-1].Gap,Here.Meters.Z)+RoomOf(Cell.Gap+Around[Here.R,Here.U,Here.F+1].Gap,Here.Meters.Z))/6f;
        Cell.Spread=0f;
        if(Cell.Kind!=Water){
            Cell.Pressure=0f;
        }else{
            // 少しずつ忘れる。物に囲まれて出口のない目に、圧力がたまり続けないようにする。
            Cell.Pressure*=0.9f;
            var Low=new Vector3(Around[Here.R-1,Here.U,Here.F].Kind,Around[Here.R,Here.U-1,Here.F].Kind,Around[Here.R,Here.U,Here.F-1].Kind);
            var High=new Vector3(Around[Here.R+1,Here.U,Here.F].Kind,Around[Here.R,Here.U+1,Here.F].Kind,Around[Here.R,Here.U,Here.F+1].Kind);
            // 物でふさがれた面では、物と同じ速さで出入りする。
            var In=Cell.Flow;
            if(Low.X==Closed){ In.X=Cell.Drift.X; }
            if(Low.Y==Closed){ In.Y=Cell.Drift.Y; }
            if(Low.Z==Closed){ In.Z=Cell.Drift.Z; }
            var Out=Cell.Drift;
            if(High.X!=Closed){ Out.X=Around[Here.R+1,Here.U,Here.F].Flow.X; }
            if(High.Y!=Closed){ Out.Y=Around[Here.R,Here.U+1,Here.F].Flow.Y; }
            if(High.Z!=Closed){ Out.Z=Around[Here.R,Here.U,Here.F+1].Flow.Z; }
            var Growth=(Out-In)/Here.Meters;
            Cell.Spread=Growth.X+Growth.Y+Growth.Z;
            // 水面の目は、水が少なくて当たり前なので、縮めない。
            var IsDeep=Low.X!=0f&&Low.Y!=0f&&Low.Z!=0f&&High.X!=0f&&High.Y!=0f&&High.Z!=0f;
            var Extra=Cell.Fill/MathF.Max(Cell.Room,0.1f)-1f;
            if(Extra>0f||IsDeep){ Cell.Spread-=Math.Clamp(Extra,-0.5f,1f)*Spring/Frame.Step; }
        }
    }
    /// <summary>湧き出しを打ち消す圧力に近づける。空の目の圧力は 0 で、物へは押し込めない。前の刻みの圧力から始めると、少ない回数で落ち着く。</summary>
    [EffectRepeat(Rounds,Checkerboard=true)]
    public static void Relax(ref Pool Cell,in EffectVolume<Pool>Around,in EffectCell Here){
        if(Cell.Kind==Water){
            var Sharp=Vector3.One/(Here.Meters*Here.Meters);
            var Sum=0f;
            var Total=0f;
            for(var Side=0;Side<6;Side++){
                var Way=(Side&1)*2-1;
                var Steep=Sharp.X;
                var R=Here.R;
                var U=Here.U;
                var F=Here.F;
                if(Side<2){
                    R+=Way;
                }else if(Side<4){
                    U+=Way;
                    Steep=Sharp.Y;
                }else{
                    F+=Way;
                    Steep=Sharp.Z;
                }
                if(Around[R,U,F].Kind!=Closed){
                    Total+=Steep;
                    Sum+=PressureAt(Around,Here,R,U,F)*Steep;
                }
            }
            // 行き過ぎるほど動かすと、早く落ち着く。
            if(Total>0f){ Cell.Pressure+=((Sum-Cell.Spread)/Total-Cell.Pressure)*Hurry; }
        }
    }
    /// <summary>圧力の高い所から低い所へ押して、水の体積を保つ。物の近くでは、物に向かう速さを、面までのすき間に合わせて落とす。</summary>
    public static void Settle(ref Pool Cell,in EffectVolume<Pool>Around,in EffectCell Here){
        var Flow=Vector3.Zero;
        for(var Axis=0;Axis<3;Axis++){
            var R=0;
            var U=0;
            var F=0;
            if(Axis==0){ R=1; }
            if(Axis==1){ U=1; }
            if(Axis==2){ F=1; }
            var Speed=Pushed(Around,Here,Here.R,Here.U,Here.F,Axis);
            var Own=Around[Here.R,Here.U,Here.F].Gap;
            var Low=Around[Here.R-R,Here.U-U,Here.F-F].Gap;
            var IsBehind=Around[Here.R,Here.U,Here.F].Kind==Closed;
            if(IsBehind||Around[Here.R-R,Here.U-U,Here.F-F].Kind==Closed){
                var Meters=Along(Here.Meters,Axis);
                var Drift=Along(Around[Here.R,Here.U,Here.F].Drift,Axis);
                var Gap=(Own+Low)*0.5f/Meters;
                var Held=Drift;
                if(Gap>0f){
                    var Next=0f;
                    if(IsBehind){
                        Next=Pushed(Around,Here,Here.R-R,Here.U-U,Here.F-F,Axis);
                    }else{
                        Next=Pushed(Around,Here,Here.R+R,Here.U+U,Here.F+F,Axis);
                    }
                    Held+=(Next-Drift)*(Gap/(1f+Gap));
                }
                // 物の面に沿う速さは、隣の水の面から写す。物の中の面の速さをそのまま使うと、重力の分がたまり、壁ぎわの水が下がり続ける。
                var Sum=0f;
                var Count=0;
                for(var Side=0;Side<4;Side++){
                    var Way=(Side&1)*2-1;
                    var AtR=Here.R;
                    var AtU=Here.U;
                    var AtF=Here.F;
                    var IsFirst=Side<2;
                    if(Axis==0&&IsFirst||Axis==2&&!IsFirst){ AtU+=Way; }
                    if(Axis==1&&IsFirst||Axis==0&&!IsFirst){ AtF+=Way; }
                    if(Axis==2&&IsFirst||Axis==1&&!IsFirst){ AtR+=Way; }
                    if(Around[AtR,AtU,AtF].Kind==Closed||Around[AtR-R,AtU-U,AtF-F].Kind==Closed){ continue; }
                    if(Around[AtR,AtU,AtF].Kind!=Water&&Around[AtR-R,AtU-U,AtF-F].Kind!=Water){ continue; }
                    Sum+=Pushed(Around,Here,AtR,AtU,AtF,Axis);
                    Count++;
                }
                Speed=Held;
                if(Count>0){
                    var Facing=(Own-Low)/Meters;
                    Speed=Sum/Count;
                    Speed+=(Held-Speed)*Math.Clamp(Facing*Facing,0f,1f);
                }
            }
            if(Axis==0){ Flow.X=Speed; }
            if(Axis==1){ Flow.Y=Speed; }
            if(Axis==2){ Flow.Z=Speed; }
        }
        Cell.Flow=Flow;
    }

    /// <summary>周りの面から速さを受け取って動き、物に当たれば表面に沿う。</summary>
    public static void Take(ref Drop Drop,in EffectVolume<Pool>Around,in Liquid Liquid,in EffectFrame Frame,in SceneSurface Scene){
        var Here=Around.CellAt(Drop.Position);
        var Speed=Vector3.Zero;
        for(var Axis=0;Axis<3;Axis++){
            var Off=OffsetOf(Here,Drop.Position,Axis);
            var Low=new Vector3(MathF.Floor(Off.X),MathF.Floor(Off.Y),MathF.Floor(Off.Z));
            Off-=Low;
            var Sum=0f;
            var Slope=Vector3.Zero;
            for(var Corner=0;Corner<8;Corner++){
                var I=Corner&1;
                var J=Corner>>1&1;
                var K=Corner>>2;
                var Flow=Along(Around[Here.R+(int)Low.X+I,Here.U+(int)Low.Y+J,Here.F+(int)Low.Z+K].Flow,Axis);
                var X=Share(Off.X,I);
                var Y=Share(Off.Y,J);
                var Z=Share(Off.Z,K);
                Sum+=Flow*X*Y*Z;
                Slope+=new Vector3((I*2-1)*Y*Z,(J*2-1)*X*Z,(K*2-1)*X*Y)*Flow;
            }
            Slope/=Here.Meters;
            if(Axis==0){
                Speed.X=Sum;
                Drop.SlopeR=Slope;
            }
            if(Axis==1){
                Speed.Y=Sum;
                Drop.SlopeU=Slope;
            }
            if(Axis==2){
                Speed.Z=Sum;
                Drop.SlopeF=Slope;
            }
        }
        Drop.Velocity=Vector3.Clamp(Speed,new Vector3(-30f),new Vector3(30f));
        var Start=Drop.Position;
        Motion.Move(ref Drop.Position,Drop.Velocity,Frame.Step);
        Drop.Position+=Apart(Around,Here,Start);
        var Free=Drop.Position;
        Motion.Collide(ref Drop.Position,ref Drop.Velocity,Scene,Liquid.DropSize*0.25f,0f,0f);
        // 床と壁の継ぎ目では、壁から押し出した先が床の中になることがある。そのときは動かさない。
        if(Vector3.DistanceSquared(Free,Drop.Position)>0f&&Scene.At(Drop.Position).Distance<0f){ Drop.Position=Start; }
        if(!Around.Contains(Drop.Position)){ Drop.Life=0f; }
    }

    /// <summary>詰まりすぎた目から、すいた目への向きと長さ。器の角のように水が止まる所では、速さだけだと、入った粒が出られずにたまる。</summary>
    private static Vector3 Apart(in EffectVolume<Pool>Around,in EffectCell Here,Vector3 Position){
        var Off=(Position-Here.Place)/Here.Meters;
        var Low=new Vector3(MathF.Floor(Off.X),MathF.Floor(Off.Y),MathF.Floor(Off.Z));
        Off-=Low;
        var Steep=Vector3.Zero;
        for(var Corner=0;Corner<8;Corner++){
            var I=Corner&1;
            var J=Corner>>1&1;
            var K=Corner>>2;
            var R=Here.R+(int)Low.X+I;
            var U=Here.U+(int)Low.Y+J;
            var F=Here.F+(int)Low.Z+K;
            var Extra=Math.Clamp(Around[R,U,F].Fill/MathF.Max(Around[R,U,F].Room,0.1f)-1f,0f,1f);
            var X=Share(Off.X,I);
            var Y=Share(Off.Y,J);
            var Z=Share(Off.Z,K);
            Steep+=new Vector3((I*2-1)*Y*Z,(J*2-1)*X*Z,(K*2-1)*X*Y)*Extra;
        }
        return Steep*Here.Meters*-Loosen;
    }

    /// <summary>描く水の量。粒の数の細かいむらをならす。物の中は周りの水で埋めて、器との間にすき間を見せない。</summary>
    [EffectDraw(Color=nameof(Color),Murk=nameof(Murk))]
    public static EffectLiquid Shown(in Pool Cell,in EffectVolume<Pool>Around,in EffectCell Here){
        var Fill=Cell.Fill*2f+Around[Here.R-1,Here.U,Here.F].Fill+Around[Here.R+1,Here.U,Here.F].Fill
            +Around[Here.R,Here.U-1,Here.F].Fill+Around[Here.R,Here.U+1,Here.F].Fill+Around[Here.R,Here.U,Here.F-1].Fill+Around[Here.R,Here.U,Here.F+1].Fill;
        var Room=Cell.Room*2f+Around[Here.R-1,Here.U,Here.F].Room+Around[Here.R+1,Here.U,Here.F].Room
            +Around[Here.R,Here.U-1,Here.F].Room+Around[Here.R,Here.U+1,Here.F].Room+Around[Here.R,Here.U,Here.F-1].Room+Around[Here.R,Here.U,Here.F+1].Room;
        if(Room<0.1f){ return new(0f); }
        return new(Fill/Room);
    }

    private static float Average(int Push,int Weight){
        if(Weight==0){ return 0f; }
        return Push/(float)Weight;
    }
    private static float Along(Vector3 Value,int Axis){
        if(Axis==0){ return Value.X; }
        if(Axis==1){ return Value.Y; }
        return Value.Z;
    }
    private static float Share(float Part,int Far){
        if(Far==0){ return 1f-Part; }
        return Part;
    }
    /// <summary>粒の場所を、速さを持つ面の並びの番号で表した、目の番号からの差。</summary>
    private static Vector3 OffsetOf(in EffectCell Here,Vector3 Position,int Axis){
        var Off=(Position-Here.Place)/Here.Meters;
        if(Axis==0){ Off.X+=0.5f; }
        if(Axis==1){ Off.Y+=0.5f; }
        if(Axis==2){ Off.Z+=0.5f; }
        return Off;
    }
    /// <summary>面のまわりで、水が入れる割合。粒が面へ重さを分けるときの広がり方と合わせる。</summary>
    /// <param name="Gaps">面の両側の目から物までの距離の合計。</param>
    private static float RoomOf(float Gaps,float Meters){
        var Gap=Gaps*0.5f/Meters;
        var Near=Math.Clamp(1f-MathF.Abs(Gap),0f,1f);
        if(Gap<0f){ return Near*Near*0.5f; }
        return 1f-Near*Near*0.5f;
    }
    /// <summary>目の圧力。箱の外は 0。</summary>
    private static float PressureAt(in EffectVolume<Pool>Around,in EffectCell Here,int R,int U,int F){
        if(R<0||U<0||F<0||R>=Here.CountR||U>=Here.CountU||F>=Here.CountF){ return 0f; }
        return Around[R,U,F].Pressure;
    }
    /// <summary>目の、番号の小さい側の面の速さを、圧力で押した後の値。</summary>
    private static float Pushed(in EffectVolume<Pool>Around,in EffectCell Here,int R,int U,int F,int Axis){
        var LowR=R;
        var LowU=U;
        var LowF=F;
        if(Axis==0){ LowR--; }
        if(Axis==1){ LowU--; }
        if(Axis==2){ LowF--; }
        var Speed=Along(Around[R,U,F].Flow,Axis);
        if(Around[R,U,F].Kind!=Closed&&Around[LowR,LowU,LowF].Kind!=Closed){ Speed-=(PressureAt(Around,Here,R,U,F)-PressureAt(Around,Here,LowR,LowU,LowF))/Along(Here.Meters,Axis); }
        return Speed;
    }
}
