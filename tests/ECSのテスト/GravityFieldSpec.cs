using System.Globalization;
using System.Numerics;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>一つの座標枠の中で、重力の源が決まりどおりに選ばれ、数式どおりの強さになること。</summary>
public sealed class GravityFieldSpec{
    private static readonly Logical.Vector3 Down=GravityQuery.At(default);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);

    [Fact,Trait("Category","Unit")]public void Begin(){
        var Room=new GravitySource{Shape=GravityShape.Direction,Acceleration=3,Area=GravityArea.Sphere,AreaRadius=2};
        var Inside=new Logical.Vector3(1,0,0);
        var Outside=new Logical.Vector3(3,0,0);
        {
            //作っただけの物は、標準の重力を答える
            Assert.Equal(Down,new GravityField().At(new(5,-7,9)));
        }
        {
            //自動では、源の外が標準の重力になる
            var Field=Make(GravityMethod.Automatic,(Room,default));
            Assert.Equal(new Logical.Vector3(0,-3,0),Field.At(Inside));
            Assert.Equal(Down,Field.At(Outside));
        }
        {
            //標準の重力だけでは、足す源も含めて全部無視する
            var Field=Make(GravityMethod.UniformOnly,(Room,default),(Room with{Mode=GravityMode.Add},default));
            Assert.Equal(Down,Field.At(Inside));
            Assert.Equal(Down,Field.At(Outside));
        }
        {
            //源だけでは、源の外が無重力になる
            var Field=Make(GravityMethod.SourcesOnly,(Room,default));
            Assert.Equal(new Logical.Vector3(0,-3,0),Field.At(Inside));
            Assert.Equal(Logical.Vector3.Zero,Field.At(Outside));
        }
        {
            //作り直すと、前のティックの源と方法は残らない
            var Field=Make(GravityMethod.SourcesOnly,(Room,default));
            Field.Begin(GravityMethod.Automatic);
            Assert.Equal(Down,Field.At(Inside));
        }
    }
    [Fact,Trait("Category","Unit")]public void Add(){
        {
            //使えない値は、理由を返して加えない
            foreach(var Wrong in new[]{
                new GravitySource{SurfaceRadius=0},new GravitySource{SurfaceRadius=-1},new GravitySource{BlendDistance=-1},
                new GravitySource{Area=GravityArea.Sphere,AreaRadius=0},new GravitySource{Area=GravityArea.Box,AreaHalfExtents=new(1,0,1)},
                new GravitySource{Shape=(GravityShape)9},new GravitySource{Area=(GravityArea)9},new GravitySource{Mode=(GravityMode)9}}){
                var Field=new GravityField();
                Assert.Equal(PhysicsFaultType.InvalidShape,Field.Add(1,Wrong,default,LogicalQuaternion.Identity));
                Assert.Equal(Down,Field.At(new(1,1,1)));
            }
            Assert.Equal(PhysicsFaultType.InvalidQuaternion,new GravityField().Add(1,new(),default,default));
        }
        {
            //切ってある源は効かない
            Assert.Equal(Down,Make(GravityMethod.Automatic,(new GravitySource{Enabled=false},default)).At(new(1,1,1)));
        }
        {
            //加える順番で答えが変わらない
            var Sources=new GravitySource[]{
                new(){Priority=2,Shape=GravityShape.Direction,Acceleration=3,Area=GravityArea.Sphere,AreaRadius=4,BlendDistance=3},
                new(){Priority=1,Acceleration=LogicalScalar.FromRatio(7,3)},new(){Priority=1,Acceleration=-1},
                new(){Mode=GravityMode.Add,Acceleration=LogicalScalar.FromRatio(1,7)},new(){Priority=-5,Acceleration=50}};
            var Position=new Logical.Vector3(2,1,1);
            var Forward=new GravityField();
            var Backward=new GravityField();
            for(var Index=0;Index<Sources.Length;Index++){
                Assert.Null(Forward.Add((ulong)Index+1,Sources[Index],new(Index,0,-Index),LogicalQuaternion.Identity));
                var Other=Sources.Length-1-Index;
                Assert.Null(Backward.Add((ulong)Other+1,Sources[Other],new(Other,0,-Other),LogicalQuaternion.Identity));
            }
            Assert.Equal(Forward.At(Position),Backward.At(Position));
        }
    }
    [Fact,Trait("Category","Unit")]public void At(){
        {
            //一方向の源は、どこでも源の Entity の下へ、同じ強さで引く
            var Room=new GravitySource{Shape=GravityShape.Direction,Acceleration=GravityQuery.RestingStrength};
            Assert.Equal(Down,Make(GravityMethod.SourcesOnly,(Room,default)).At(new(100,-3,8)));
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitF,LogicalMath.Pi/2,out var Side));
            var Field=new GravityField();
            Assert.Null(Field.Add(1,Room with{Acceleration=4},new(1,2,3),Side));
            Near(new(4,0,0),Field.At(new(-50,7,0)));
        }
        {
            //中心へ引く源は、表面で決めた強さ、外では距離の 2 乗に反比例、内側では中心に近いほど弱い
            var Planet=new GravitySource{Acceleration=10,SurfaceRadius=100};
            var Center=new Logical.Vector3(7,0,-3);
            var Field=Make(GravityMethod.Automatic,(Planet,Center));
            foreach(var (Distance,Strength) in new[]{(100,LogicalScalar.FromInt64(10)),(200,LogicalScalar.FromRatio(10,4)),(1000,LogicalScalar.FromRatio(1,10)),(50,LogicalScalar.FromInt64(5)),(1,LogicalScalar.FromRatio(1,10))}){
                foreach(var Axis in new[]{Logical.Vector3.UnitR,Logical.Vector3.UnitU,Logical.Vector3.UnitF,-Logical.Vector3.UnitU}){
                    Near(-Axis*Strength,Field.At(Center+Axis*Distance));
                }
            }
            //斜めでも、向きと強さが合う（3:4:0 の 5 倍）
            Near(new(-LogicalScalar.FromRatio(3,2),-2,0),Field.At(Center+new Logical.Vector3(120,160,0)));
            //中心ではちょうど 0
            Assert.Equal(Logical.Vector3.Zero,Field.At(Center));
            //負なら押し返す
            Near(new(0,10,0),Make(GravityMethod.Automatic,(Planet with{Acceleration=-10},Center)).At(Center+new Logical.Vector3(0,100,0)));
        }
        {
            //太陽ほど遠く大きい源でも、あふれずに、192 ビットより細かい計算と同じになる
            var Sun=new GravitySource{Acceleration=274,SurfaceRadius=695_700_000};
            var Offset=new Logical.Vector3(120_000_000_000,-45_000_000_000,77_000_000_000);
            var Pull=Make(GravityMethod.Automatic,(Sun,Offset)).At(default);
            var Exact=ExactPull(120_000_000_000,-45_000_000_000,77_000_000_000,274,695_700_000);
            var Actual=new[]{Pull.R,Pull.U,Pull.F}.Select(Raw).ToArray();
            for(var Axis=0;Axis<3;Axis++){
                //1e-17 m/s² より小さいずれ
                Assert.True(BigInteger.Abs(Actual[Axis]-Exact[Axis])<(BigInteger.One<<Fraction)/BigInteger.Pow(10,17),$"軸 {Axis}: {Actual[Axis]} と {Exact[Axis]}");
            }
            Assert.True(BigInteger.Abs(Exact[0])>(BigInteger.One<<Fraction)/1000);
        }
        {
            //球の範囲は、端を含む
            var Zone=new GravitySource{Shape=GravityShape.Direction,Acceleration=0,Area=GravityArea.Sphere,AreaRadius=5};
            var Field=Make(GravityMethod.Automatic,(Zone,new(10,0,0)));
            Assert.Equal(Logical.Vector3.Zero,Field.At(new(15,0,0)));
            Assert.Equal(Logical.Vector3.Zero,Field.At(new(13,4,0)));
            Assert.Equal(Down,Field.At(new(15+LogicalNumeric.PrecisionStep,0,0)));
            Assert.Equal(Down,Field.At(new(14,4,0)));
            //範囲の外なら、表せないほど遠くても止まらない
            Assert.Equal(Down,Make(GravityMethod.Automatic,(Zone,new(LogicalScalar.MaxValue,0,0))).At(new(LogicalScalar.MinValue,0,0)));
        }
        {
            //箱の範囲は、源の向きに合わせて回る
            Assert.True(LogicalQuaternion.TryCreateAxisAngle(Logical.Vector3.UnitU,LogicalMath.Pi/2,out var Turned));
            var Zone=new GravitySource{Shape=GravityShape.Direction,Acceleration=0,Area=GravityArea.Box,AreaHalfExtents=new(6,1,2)};
            var Field=Make(GravityMethod.Automatic,(Zone,default));
            Assert.Equal(Logical.Vector3.Zero,Field.At(new(5,1,-2)));
            Assert.Equal(Down,Field.At(new(1,0,5)));
            Assert.Equal(Down,Field.At(new(1,2,1)));
            var Rotated=new GravityField();
            Assert.Null(Rotated.Add(1,Zone,default,Turned));
            Assert.Equal(Logical.Vector3.Zero,Rotated.At(new(1,0,5)));
            Assert.Equal(Down,Rotated.At(new(5,0,1)));
        }
        {
            //範囲の中では、優先順位が一番高い源だけが効く。範囲の外にある源は競争に加わらない
            GravitySource Zone(int Priority,int Strength,int Radius)=>new(){Shape=GravityShape.Direction,Priority=Priority,Acceleration=Strength,Area=GravityArea.Sphere,AreaRadius=Radius};
            var Field=Make(GravityMethod.Automatic,(Zone(0,1,30),default),(Zone(5,2,20),default),(Zone(9,3,10),default));
            Assert.Equal(new Logical.Vector3(0,-3,0),Field.At(new(9,0,0)));
            Assert.Equal(new Logical.Vector3(0,-2,0),Field.At(new(19,0,0)));
            Assert.Equal(new Logical.Vector3(0,-1,0),Field.At(new(29,0,0)));
            Assert.Equal(Down,Field.At(new(31,0,0)));
            //負の優先順位でも、標準の重力よりは強い
            Assert.Equal(new Logical.Vector3(0,-1,0),Make(GravityMethod.Automatic,(Zone(-7,1,30),default)).At(default));
        }
        {
            //同じ優先順位なら足し合わせ、標準の重力は足さない
            GravitySource Pull(int Strength)=>new(){Shape=GravityShape.Direction,Acceleration=Strength};
            Assert.Equal(new Logical.Vector3(0,-5,0),Make(GravityMethod.Automatic,(Pull(2),default),(Pull(3),default)).At(default));
        }
        {
            //足す源は、優先順位に関係なく、選ばれた重力へ最後に足される
            var Magnet=new GravitySource{Shape=GravityShape.Direction,Mode=GravityMode.Add,Acceleration=2,Priority=-9,Area=GravityArea.Sphere,AreaRadius=5};
            var Room=new GravitySource{Shape=GravityShape.Direction,Acceleration=1,Priority=9};
            Assert.Equal(Down+new Logical.Vector3(0,-2,0),Make(GravityMethod.Automatic,(Magnet,default)).At(default));
            Assert.Equal(Down,Make(GravityMethod.Automatic,(Magnet,default)).At(new(6,0,0)));
            Assert.Equal(new Logical.Vector3(0,-3,0),Make(GravityMethod.Automatic,(Magnet,default),(Room,default)).At(default));
            Assert.Equal(new Logical.Vector3(0,-2,0),Make(GravityMethod.SourcesOnly,(Magnet,default)).At(default));
        }
        {
            //端の幅の中では、次に高い優先順位の重力と、深さに比例して混ざる
            var Inner=new GravitySource{Shape=GravityShape.Direction,Priority=2,Acceleration=4,Area=GravityArea.Sphere,AreaRadius=10,BlendDistance=4};
            var Middle=new GravitySource{Shape=GravityShape.Direction,Priority=1,Acceleration=2,Area=GravityArea.Box,AreaHalfExtents=new(20,20,20),BlendDistance=4};
            var Field=Make(GravityMethod.SourcesOnly,(Inner,default),(Middle,default));
            Assert.Equal(new Logical.Vector3(0,-4,0),Field.At(new(6,0,0)));
            Assert.Equal(new Logical.Vector3(0,-3,0),Field.At(new(8,0,0)));
            Assert.Equal(new Logical.Vector3(0,-2,0),Field.At(new(10,0,0)));
            Assert.Equal(new Logical.Vector3(0,-1,0),Field.At(new(0,0,-18)));
            Assert.Equal(Logical.Vector3.Zero,Field.At(new(20,0,0)));
            Assert.Equal(Down*Half+new Logical.Vector3(0,-1,0),Make(GravityMethod.Automatic,(Middle,default)).At(new(18,0,0)));
        }
        {
            //足す源も、端で少しずつ弱くなる
            var Magnet=new GravitySource{Shape=GravityShape.Direction,Mode=GravityMode.Add,Acceleration=8,Area=GravityArea.Sphere,AreaRadius=10,BlendDistance=4};
            Assert.Equal(new Logical.Vector3(0,-4,0),Make(GravityMethod.SourcesOnly,(Magnet,default)).At(new(8,0,0)));
        }
        {
            //源と物の両方を同じだけ動かしても、答えは最後の桁まで同じ
            var Planet=new GravitySource{Acceleration=LogicalScalar.FromRatio(29,3),SurfaceRadius=40};
            var Local=new Logical.Vector3(LogicalScalar.FromRatio(170,3),LogicalScalar.FromRatio(-10,7),11);
            var Far=new Logical.Vector3(4_000_000_000_000_000,-3_000_000_000_000_000,1_000_000_000_000_000);
            Assert.Equal(Make(GravityMethod.Automatic,(Planet,default)).At(Local),Make(GravityMethod.Automatic,(Planet,Far)).At(Far+Local));
        }
        {
            //距離を表せないときは、おかしな値を返さずに知らせる
            var Field=Make(GravityMethod.Automatic,(new GravitySource(),new(LogicalScalar.MaxValue,0,0)));
            Assert.Throws<OverflowException>(()=>Field.At(new(LogicalScalar.MinValue,0,0)));
        }
    }
    [Fact,Trait("Category","Unit")]public void AtForBody(){
        //標準の重力のままにした物は、どの方法でも源に従わない
        var Room=new GravitySource{Shape=GravityShape.Direction,Acceleration=3};
        foreach(var Method in Enum.GetValues<GravityMethod>()){
            foreach(var Sources in new (GravitySource,Logical.Vector3)[][]{[],[(Room,default)],[(Room with{Mode=GravityMode.Add},default)]}){
                var Field=Make(Method,Sources);
                Assert.Equal(Down,GravityQuery.At(Field,new(1,2,3),GravityResponse.Uniform));
                Assert.Equal(Field.At(new(1,2,3)),GravityQuery.At(Field,new(1,2,3),GravityResponse.Local));
            }
        }
        Assert.Equal(new Logical.Vector3(0,-3,0),GravityQuery.At(Make(GravityMethod.Automatic,(Room,default)),default,GravityResponse.Local));
    }

    private static GravityField Make(GravityMethod Method,params (GravitySource Source,Logical.Vector3 Position)[] Sources){
        var Field=new GravityField();
        Field.Begin(Method);
        for(var Index=0;Index<Sources.Length;Index++){
            Assert.Null(Field.Add((ulong)Index+1,Sources[Index].Source,Sources[Index].Position,LogicalQuaternion.Identity));
        }
        return Field;
    }
    /// <summary>回転の丸めより十分に小さいずれだけを許す。</summary>
    private static void Near(Logical.Vector3 Expected,Logical.Vector3 Actual){
        var Difference=Actual-Expected;
        var Limit=LogicalScalar.ParseInvariant("0.000000000000001");
        Assert.True(Abs(Difference.R)<Limit&&Abs(Difference.U)<Limit&&Abs(Difference.F)<Limit,$"{Actual} は {Expected} と違う");
    }

    private static LogicalScalar Abs(LogicalScalar Value)=>Value<LogicalScalar.Zero?-Value:Value;

    /// <summary>小数点以下 192 ビットの整数で、中心からの距離の 3 乗まで直接計算した重力。エンジンの計算を使わない。</summary>
    private const int Fraction=192;
    private static BigInteger[] ExactPull(BigInteger R,BigInteger U,BigInteger F,BigInteger Surface,BigInteger Radius){
        var Squared=R*R+U*U+F*F;
        var Distance=Root(Squared<<2*Fraction);
        var Strength=Surface*Radius*Radius;
        return new[]{R,U,F}.Select(Axis=>(Axis*Strength<<2*Fraction)/(Squared*Distance)).ToArray();
        static BigInteger Root(BigInteger Value){
            var Guess=BigInteger.One<<(int)(Value.GetBitLength()/2+1);
            while(true){
                var Next=(Guess+Value/Guess)/2;
                if(Next>=Guess){return Guess;}
                Guess=Next;
            }
        }
    }
    private static BigInteger Raw(LogicalScalar Value){
        //十進数で正確に書き出した値から作る
        var Text=Value.ToStringInvariant();
        var Point=Text.IndexOf('.');
        var Digits=0;
        if(Point>=0){Digits=Text.Length-Point-1;}
        return (BigInteger.Parse(Text.Replace(".",""),CultureInfo.InvariantCulture)<<Fraction)/BigInteger.Pow(10,Digits);
    }
}
