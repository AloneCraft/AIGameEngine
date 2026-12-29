using System.Globalization;
using System.Numerics;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Lighting;
using CSharpGameEngine.Runtime.Windows;
namespace MaterialProgramProbe;
/// <summary>
/// MATERIAL_PROBE が lens で始まるとき、決まった明るさの絵に、レンズの光・レンズの汚れ・色の表・色のずれ・色の補正・露出の割合のどれかを掛ける。
/// lens-ambient では、カメラの側だけが白い景色の画像で、粗い灰色の箱（左）と、灰色の鏡の箱（右）を照らす。
/// lens-near・lens-soft では、点の灯りの弱まり方を変えて壁を照らす。
/// lens-motion・lens-still では、速さの違う 2 つの赤い箱を動かす。違いは、動きのぶれの有無だけ。
/// lens-vertex-motion・lens-vertex-still では、同じ箱を止めたまま、頂点だけを同じ速さで動かす。
/// lens-coat では、粗い金属の箱（左）と、同じ金属に膜を付けた箱（右）を、上の光る板だけで照らす。膜のくっきりした反射には、板が映らない。
/// 期待する明るさは tests/lens_effects_smoke.py が計算し、その明るさで一面を塗った絵（lens-flat_赤_緑_青）と比べる。
/// </summary>
/// <summary>4 刻みごとに向きを変えて、左右へ往復する物。1 コマが 1 刻みでも 2 刻みでも、どのコマも同じ速さ（m/秒）で動いた所になる。</summary>
public struct Swinging {
    public float Speed;
    public long Center;
    public int Steps;
    /// <summary>まん中からのずれ（m）。</summary>
    internal readonly float Offset(int TickRate){
        // 出した次の刻みから動くので、2 刻みのコマの終わりは奇数回目になる。向きを変える刻みが、コマの終わりに重なるようにする。
        var Turn=(this.Steps+1)%8;
        return this.Speed*(Math.Min(Turn,8-Turn)-2)/TickRate;
    }
}
/// <summary><see cref="Swinging"/> の動きを、Entity の場所ではなく <see cref="MovingMesh"/> の頂点へ書く。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsBefore(typeof(MovingMeshBuild))]
internal struct SwingVertices:ISystem {
    internal static readonly Vector3[]Corners=[.. Enumerable.Range(0,8).Select(static Corner=>new Vector3((Corner&1)*2-1,(Corner>>1&1)*2-1,(Corner>>2)*2-1))];
    /// <summary>箱の 6 つの面。どちらから見ても描けるよう、裏返した三角形も並べる。</summary>
    internal static readonly uint[]Triangles=[.. new uint[][]{ [0,1,2,3],[4,5,6,7],[0,1,4,5],[2,3,6,7],[0,2,4,6],[1,3,5,7] }
        .SelectMany(static Face=>new uint[]{ Face[0],Face[1],Face[2],Face[1],Face[3],Face[2],Face[2],Face[1],Face[0],Face[2],Face[3],Face[1] })];
    public void Update(in Swinging Swinging,ref MovingMesh Mesh,ref State State){
        if(Mesh.Shape is not{ }Shape){ return; }
        for(var Corner=0;Corner<Corners.Length;Corner++){
            Shape.Earlier[Corner]=Shape.Vertices[Corner].Position;
            Shape.Vertices[Corner]=new(Corners[Corner]+new Vector3(Swinging.Offset(State.FixedTickRate),0f,0f),Vector3.UnitZ,new(1f,0f,0f,1f),Vector2.Zero);
        }
        Shape.Changed();
    }
}
internal struct LensProbe:ISystem {
    private const string NoGlow="1,0,0,0|1,0,0,0|1,0,0,0|1,0,0,0|1,0,0,0|1,0,0,0";
    private bool Placed;
    public void Spawn(ref Transform Transform,ref PostProcessVolume Volume){}
    public void Spawn(ref Transform Transform,ref GlobalDistanceField Field){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref SurfaceMaterial Surface,ref SurfaceMaterialRuntime Shown){}
    public void Spawn(ref Transform Transform,ref PointLight Light,ref PointLightRuntime Runtime){}
    public void Spawn(ref Transform Transform,ref PrimitiveMesh Mesh,ref PrimitiveMaterial Material,ref Swinging Swinging){}
    public void Spawn(ref Transform Transform,ref MovingMesh Mesh,ref PrimitiveMaterial Material,ref Swinging Swinging){}
    public void Update(ref Swinging Swinging,ref Transform Transform,ref State State){
        Swinging.Steps++;
        if(ProbeLook.Mode.StartsWith("lens-vertex",StringComparison.Ordinal)){ return; }
        var Offset=(long)(Swinging.Offset(State.FixedTickRate)*1000000f);
        Transform.Position=new(LogicalScalar.FromInt64(Swinging.Center)+LogicalScalar.FromRatio(Offset,1000000),LogicalScalar.FromInt64(4),LogicalScalar.Zero);
    }
    public void Update(in Camera Camera,ref State State){
        if(this.Placed||!ProbeLook.Mode.StartsWith("lens-",StringComparison.Ordinal)){ return; }
        this.Placed=true;
        var Parts=ProbeLook.Mode.Split('_');
        // 露出の倍率をちょうど 1 にして、書いた明るさがそのまま絵の明るさになるようにする。
        var Volume=new PostProcessVolume{ MinEv100=-MathF.Log2(1.2f),ExposureCompensation=0f,BloomIntensity=0f,GlobalIlluminationMethod=GlobalIlluminationMethod.None,ReflectionMethod=ReflectionMethod.None };
        var Flat="0";
        if(Parts.Length==4){ Flat=string.Join(',',Parts[1..]); }
        Volume.Materials="Assets/Spot.json?Base="+Flat;
        switch(Parts[0]){
            case "lens-flare":
                Volume.Materials="Assets/Spot.json?Level=10";
                (Volume.BloomMethod,Volume.BloomIntensity,Volume.BloomLayers,Volume.LensFlareIntensity)=(BloomMethod.Layers,0.675f,NoGlow,1f);
                break;
            case "lens-dirt":
                (Volume.BloomMethod,Volume.BloomIntensity)=(BloomMethod.Layers,0.5f);
                (Volume.BloomDirtMask,Volume.BloomDirtIntensity,Volume.BloomDirtTintR,Volume.BloomDirtTintG,Volume.BloomDirtTintB)=("Assets/HalfDirt.png",4f,1f,0.5f,0f);
                break;
            case "lens-kernel":
            case "lens-kernel-spot":
                // 形の画像には、中心の点のほかに、右へ離れた四角がある。光る正方形は、その分だけ右にも写る。
                if(Parts[0]=="lens-kernel-spot"){ Volume.Materials="Assets/Spot.json?Level=10"; }
                (Volume.BloomMethod,Volume.BloomIntensity,Volume.BloomKernel)=(BloomMethod.Convolution,0.5f,"Assets/ShiftKernel.png");
                break;
            case "lens-tint":
                // 一面が同じ明るさなので、ぼかしても明るさは変わらない。にじみの割合だけが、色の掛からないまま足される。濃さは 6 枚の合計を 6 で割るので、1 枚目を 6 にする。
                (Volume.BloomMethod,Volume.BloomIntensity,Volume.BloomLayers)=(BloomMethod.Layers,0.5f,"1,6,6,6|1,0,0,0|1,0,0,0|1,0,0,0|1,0,0,0|1,0,0,0");
                (Volume.TintR,Volume.TintG,Volume.TintB)=(1f,0.5f,0f);
                break;
            case "lens-fringe":
                (Volume.Materials,Volume.ChromaticAberration)=("Assets/Spot.json?Level=10",5f);
                break;
            case "lens-grade":
                // 全体・暗い所・中間・明るい所に、違う値を書く。
                Volume.ColorGrading="0.6,0.8,1.1;1.2,1.1,0.9;1,1.1,0.9;1.2,1,0.8;0.02,0,0.01|;;;1,1,2|;;;1,2,1|;;;2,1,1";
                break;
            case "lens-ramp":
                Volume.Materials="Assets/Spot.json?Ramp=1";
                break;
            case "lens-table":
                Volume.Materials="Assets/Spot.json?Ramp=1";
                Volume.ColorTable="Assets/InvertTable.png";
                break;
            case "lens-ambient":
            case "lens-ambient-exposed":
                // 日の光と空の光が見えなくなるほど、景色の光を強くし、その分だけ露出を下げる。
                (Volume.Materials,Volume.GlobalIlluminationMethod,Volume.ReflectionMethod)=("",GlobalIlluminationMethod.Lumen,ReflectionMethod.Lumen);
                (Volume.AmbientImage,Volume.AmbientImageIntensity,Volume.MinEv100)=("Assets/HalfDirt.png",1e4f,MathF.Log2(1e4f/1.2f));
                // 値を露出の後の明るさとみなす設定では、露出がいくつでも、強さ 1 がそのまま画面に出る。日の光は、下げた露出が消す。
                if(Parts[0]=="lens-ambient-exposed"){ (Volume.AmbientImageIntensity,Volume.AmbientImageAfterExposure)=(1f,true); }
                State.World.CreateDeferred(new Transform(),new GlobalDistanceField());
                Box(-2,0f,1f,ref State);
                Box(2,1f,0f,ref State);
                break;
            case "lens-near":
            case "lens-soft":
                // カメラの前の壁を、2 m 離れた点の灯りで照らす。範囲は 5 m。灯りが弱まる形だけを変える。
                // カメラは高さ 5 m から 0.05 回転だけ下を向くので、画面のまん中は、10 m 先の壁の高さ 1.75 m に当たる。
                (Volume.Materials,Volume.MinEv100)=("",MathF.Log2(1e4f/1.2f));
                Box(0,0f,1f,ref State,20);
                var Place=new Transform();
                Place.Position=new(LogicalScalar.Zero,LogicalScalar.FromRatio(7,4),LogicalScalar.FromInt64(-3));
                var Light=new PointLight{ Flux=new(1e4f*16f*MathF.PI*MathF.PI),Range=new(5f) };
                if(Parts[0]=="lens-soft"){ Light.Falloff=new(8f); }
                State.World.CreateDeferred(Place,Light,new PointLightRuntime());
                break;
            case "lens-coat":
                (Volume.Materials,Volume.GlobalIlluminationMethod,Volume.ReflectionMethod,Volume.MinEv100)=("",GlobalIlluminationMethod.Lumen,ReflectionMethod.Lumen,MathF.Log2(1e4f/1.2f));
                State.World.CreateDeferred(new Transform(),new GlobalDistanceField());
                Metal(-2,0f,ref State);
                Metal(2,1f,ref State);
                var Above=new Transform();
                Above.Position=new(LogicalScalar.Zero,LogicalScalar.FromInt64(14),LogicalScalar.FromInt64(-7));
                Above.Scale=new(LogicalScalar.FromInt64(16),LogicalScalar.One,LogicalScalar.FromInt64(8));
                State.World.CreateDeferred(Above,new PrimitiveMesh{ Type=PrimitiveType.Box },new PrimitiveMaterial{ ColorR=0f,ColorG=0f,ColorB=0f,EmissiveR=4e4f,EmissiveG=4e4f,EmissiveB=4e4f });
                break;
            case "lens-motion":
            case "lens-still":
                Volume.Materials="";
                if(Parts[0]=="lens-motion"){ Volume.MotionBlurAmount=0.5f; }
                Swing(-3,30f,ref State);
                Swing(3,9f,ref State);
                break;
            case "lens-vertex-motion":
            case "lens-vertex-still":
                Volume.Materials="";
                if(Parts[0]=="lens-vertex-motion"){ Volume.MotionBlurAmount=0.5f; }
                SwingShape(-3,30f,ref State);
                SwingShape(3,9f,ref State);
                break;
            case "lens-unmeasured":
            case "lens-measured":
                (Volume.ExposureMethod,Volume.MinEv100,Volume.MaxEv100,Volume.AutoExposureMiddleGrey)=(ExposureMethod.AutoHistogram,-10f,20f,0.18f);
                if(Parts[0]=="lens-unmeasured"){ (Volume.AutoExposureLowPercent,Volume.AutoExposureHighPercent)=(100f,100f); }
                break;
        }
        State.World.CreateDeferred(new Transform(),Volume);
        if(Parts[0]=="lens-table"){
            // 効きの半分の、表の無い範囲を重ねる。表の重みは 0.5 になる。
            Volume.ColorTable="";
            (Volume.Priority,Volume.BlendWeight)=(1f,0.5f);
            State.World.CreateDeferred(new Transform(),Volume);
        }
    }
    private static void Swing(long Center,float Speed,ref State State){
        var Place=new Transform();
        Place.Scale=new(LogicalScalar.FromInt64(2),LogicalScalar.FromInt64(2),LogicalScalar.FromInt64(2));
        State.World.CreateDeferred(Place,new PrimitiveMesh{ Type=PrimitiveType.Box },new PrimitiveMaterial{ ColorR=0f,ColorG=0f,ColorB=0f,EmissiveR=1f },new Swinging{ Speed=Speed,Center=Center });
    }
    private static void SwingShape(long Center,float Speed,ref State State){
        var Place=new Transform();
        Place.Position=new(LogicalScalar.FromInt64(Center),LogicalScalar.FromInt64(4),LogicalScalar.Zero);
        var Shape=new MovingShape(false){ HasEarlier=true };
        Shape.Resize(SwingVertices.Corners.Length,SwingVertices.Triangles);
        State.World.CreateDeferred(Place,new MovingMesh{ Shape=Shape },new PrimitiveMaterial{ ColorR=0f,ColorG=0f,ColorB=0f,EmissiveR=1f },new Swinging{ Speed=Speed,Center=Center });
    }
    private static void Metal(long Right,float Coat,ref State State){
        var Place=new Transform();
        Place.Position=new(LogicalScalar.FromInt64(Right),LogicalScalar.FromInt64(6),LogicalScalar.Zero);
        Place.Scale=new(LogicalScalar.FromInt64(2),LogicalScalar.FromInt64(2),LogicalScalar.FromInt64(2));
        State.World.CreateDeferred(Place,new PrimitiveMesh{ Type=PrimitiveType.Box },
            new SurfaceMaterial{ ColorR=0.7f,ColorG=0.7f,ColorB=0.7f,Metallic=1f,Roughness=0.9f,ClearCoat=Coat },new SurfaceMaterialRuntime());
    }
    private static void Box(long Right,float Metallic,float Roughness,ref State State,long Size=2){
        var Place=new Transform();
        Place.Position=new(LogicalScalar.FromInt64(Right),LogicalScalar.FromInt64(6),LogicalScalar.Zero);
        Place.Scale=new(LogicalScalar.FromInt64(Size),LogicalScalar.FromInt64(Size),LogicalScalar.FromInt64(2));
        State.World.CreateDeferred(Place,new PrimitiveMesh{ Type=PrimitiveType.Box },new PrimitiveMaterial{ ColorR=0.5f,ColorG=0.5f,ColorB=0.5f,Metallic=Metallic,Roughness=Roughness });
    }
}
