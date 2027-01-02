using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Effects;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Animation;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 細い毛の束。頭に見立てた球（半径 <see cref="RootRadius"/>、中心は Entity の場所）から生え、動きと重力と風で揺れる。
/// <see cref="Asset"/> を決めると、球の代わりに、素材の毛筋（<see cref="HairStrands"/>）の形で生える。
/// <see cref="JointAttachment"/> を付けた Entity の子に置くと、体の動きに付いて動く。色と質感は <see cref="PrimitiveMaterial"/> か <see cref="SurfaceMaterial"/> で決める。
/// 全部の毛を計算せず、一部の「芯」の毛を動かして、残りはそれにならう。見た目だけで、ゲームの状態には影響しない。
/// </summary>
/// <name ja="髪の毛" en="Hair" es="Pelo" zh="毛发" ko="헤어"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,10)]
public struct Hair(){
    public const int MaximumStrands=HairStrands.MaximumStrands;
    /// <summary>毛筋の素材（.cgehair）の道。決めたときは、長さ・節の数・生える範囲・うねりは素材の形で決まり、下の値は使わない。</summary>
    /// <summary xml:lang="en">Path of the hair strand asset (.cgehair). When set, length, segment count, growth area and waviness come from the asset shape, and the values below are not used.</summary>
    /// <summary xml:lang="es">Ruta del recurso de mechones (.cgehair). Si se indica, la longitud, los segmentos, la zona de crecimiento y la ondulación vienen del recurso y los valores de abajo no se usan.</summary>
    /// <summary xml:lang="zh">发丝资产（.cgehair）的路径。指定后，长度、节数、生长范围和卷曲由资产形状决定，下面的值不使用。</summary>
    /// <summary xml:lang="ko">머리카락 가닥 애셋(.cgehair)의 경로. 지정하면 길이, 마디 수, 자라는 범위, 웨이브는 애셋 형태로 정해지며 아래 값은 쓰지 않습니다.</summary>
    /// <name ja="毛筋の素材" en="Hair asset" es="Recurso de pelo" zh="毛发资产" ko="헤어 애셋"/>
    public string Asset="";
    /// <summary>毛の数。素材の毛のほうが少なければ、素材の数になる。0 なら生えない（あとから素材を付けるとき）。</summary>
    /// <summary xml:lang="en">Number of hairs. If the asset has fewer, its count is used. 0 grows none (when attaching an asset later).</summary>
    /// <summary xml:lang="es">Número de cabellos. Si el recurso tiene menos, se usa su número. Con 0 no crece ninguno (para añadir un recurso después).</summary>
    /// <summary xml:lang="zh">毛发数量。资产中的毛发较少时使用资产的数量。为 0 时不生长（之后再添加资产时）。</summary>
    /// <summary xml:lang="ko">머리카락 수. 애셋의 머리카락이 더 적으면 애셋의 수가 됩니다. 0이면 나지 않습니다(나중에 애셋을 붙일 때).</summary>
    /// <name ja="毛の数" en="Strand count" es="Número de cabellos" zh="发丝数" ko="가닥 수"/>
    public int Strands=3000;
    /// <summary>動きを計算する毛の数。</summary>
    /// <summary xml:lang="en">Number of hairs whose motion is computed.</summary>
    /// <summary xml:lang="es">Número de cabellos cuyo movimiento se calcula.</summary>
    /// <summary xml:lang="zh">计算运动的毛发数量。</summary>
    /// <summary xml:lang="ko">움직임을 계산하는 머리카락 수.</summary>
    /// <name ja="芯の毛の数" en="Guide count" es="Número de guías" zh="引导线数量" ko="가이드 수"/>
    public int Guides=150;
    /// <summary>1 本の節の数。</summary>
    /// <summary xml:lang="en">Number of segments per hair.</summary>
    /// <summary xml:lang="es">Número de segmentos por cabello.</summary>
    /// <summary xml:lang="zh">每根的节数。</summary>
    /// <summary xml:lang="ko">한 가닥의 마디 수.</summary>
    /// <name ja="節の数" en="Segments" es="Segmentos" zh="分段数" ko="마디 수"/>
    public int Segments=10;
    /// <name ja="長さ" en="Length" es="Longitud" zh="长度" ko="길이"/>
    public float Length=0.35f;
    /// <summary>長さのばらつき（割合）。</summary>
    /// <summary xml:lang="en">Variation of length (ratio).</summary>
    /// <summary xml:lang="es">Variación de la longitud (proporción).</summary>
    /// <summary xml:lang="zh">长度的偏差（比例）。</summary>
    /// <summary xml:lang="ko">길이의 편차(비율).</summary>
    /// <name ja="長さのばらつき" en="Length jitter" es="Variación de longitud" zh="长度随机性" ko="길이 편차"/>
    public float LengthJitter=0.2f;
    /// <name ja="頭の半径" en="Head radius" es="Radio de la cabeza" zh="头部半径" ko="머리 반지름"/>
    public float RootRadius=0.14f;
    /// <summary>生える範囲。上（+U）からの角度。</summary>
    /// <summary xml:lang="en">Growth area. Angle from the top (+U).</summary>
    /// <summary xml:lang="es">Zona de crecimiento. Ángulo desde arriba (+U).</summary>
    /// <summary xml:lang="zh">生长范围。从顶部（+U）起的角度。</summary>
    /// <summary xml:lang="ko">자라는 범위. 위(+U)에서부터의 각도.</summary>
    /// <name ja="生える範囲" en="Coverage" es="Cobertura" zh="覆盖范围" ko="덮는 범위"/>
    [Angle(AngleUnit.Radians)]public float Coverage=1.7f;
    /// <name ja="根元の太さ" en="Root width" es="Grosor en la raíz" zh="发根宽度" ko="뿌리 굵기"/>
    public float RootWidth=0.0022f;
    /// <name ja="毛先の太さ" en="Tip width" es="Grosor en la punta" zh="发梢宽度" ko="끝 굵기"/>
    public float TipWidth=0.0006f;
    /// <summary>生えた形へ戻る強さ（0～1）。1 なら揺れない（眉やまつ毛）。</summary>
    /// <summary xml:lang="en">Strength of returning to the grown shape (0 to 1). 1 means no swinging (eyebrows and eyelashes).</summary>
    /// <summary xml:lang="es">Fuerza para volver a la forma original (0 a 1). Con 1 no se balancea (cejas y pestañas).</summary>
    /// <summary xml:lang="zh">恢复生长形状的强度（0～1）。为 1 时不摆动（眉毛和睫毛）。</summary>
    /// <summary xml:lang="ko">자란 형태로 돌아가는 강도(0~1). 1이면 흔들리지 않습니다(눈썹과 속눈썹).</summary>
    /// <name ja="戻る強さ" en="Stiffness" es="Rigidez" zh="刚度" ko="강성"/>
    public float Stiffness=0.25f;
    /// <summary>揺れが止まる強さ（0～1）。</summary>
    /// <summary xml:lang="en">How strongly the swinging dies down (0 to 1).</summary>
    /// <summary xml:lang="es">Intensidad con la que se detiene el balanceo (0 a 1).</summary>
    /// <summary xml:lang="zh">摆动停止的强度（0～1）。</summary>
    /// <summary xml:lang="ko">흔들림이 멈추는 강도(0~1).</summary>
    /// <name ja="減衰" en="Damping" es="Amortiguación" zh="阻尼" ko="감쇠"/>
    public float Damping=0.08f;
    /// <summary>1 本ずつのうねりの大きさ（m）。</summary>
    /// <summary xml:lang="en">Size of the waviness of each hair (m).</summary>
    /// <summary xml:lang="es">Tamaño de la ondulación de cada cabello (m).</summary>
    /// <summary xml:lang="zh">每根毛发卷曲的大小（m）。</summary>
    /// <summary xml:lang="ko">가닥마다의 웨이브 크기(m).</summary>
    /// <name ja="うねり" en="Curl" es="Rizo" zh="卷曲" ko="컬"/>
    public float Curl=0.01f;
    /// <summary>風の速さ（m/s、世界の向き）。場面の <see cref="WindSource"/> の風も、これに足す。</summary>
    /// <summary xml:lang="en">Wind speed (m/s, world direction). The wind of the scene's <see cref="WindSource"/> is added to this.</summary>
    /// <summary xml:lang="es">Velocidad del viento (m/s, dirección en el mundo). Se le suma el viento de <see cref="WindSource"/> de la escena.</summary>
    /// <summary xml:lang="zh">风速（m/s，世界方向）。场景中 <see cref="WindSource"/> 的风也会叠加。</summary>
    /// <summary xml:lang="ko">바람의 속도(m/s, 월드 방향). 씬의 <see cref="WindSource"/> 바람도 여기에 더합니다.</summary>
    /// <name ja="風 R" en="Wind R" es="Viento R" zh="风 R" ko="바람 R"/>
    public float WindR=0f;
    /// <name ja="風 U" en="Wind U" es="Viento U" zh="风 U" ko="바람 U"/>
    public float WindU=0f;
    /// <name ja="風 F" en="Wind F" es="Viento F" zh="风 F" ko="바람 F"/>
    public float WindF=0f;
    /// <summary>重力の倍率。</summary>
    /// <summary xml:lang="en">Gravity multiplier.</summary>
    /// <summary xml:lang="es">Multiplicador de gravedad.</summary>
    /// <summary xml:lang="zh">重力倍率。</summary>
    /// <summary xml:lang="ko">중력 배율.</summary>
    /// <name ja="重力の倍率" en="Gravity scale" es="Escala de gravedad" zh="重力缩放" ko="중력 배율"/>
    public float Gravity=1f;
}
public struct HairRuntime:IRuntimeComponent<Hair>{
    internal HairSimulation?Simulation;
    internal FixedAffineTransform Previous;
    internal bool HasPrevious;
    /// <summary>揺れない毛を、最後に書いたときの見る人の場所。</summary>
    internal Vector3 Eye;
}
/// <summary>毛筋の素材の控え。</summary>
[EngineService]
public sealed class HairAssets{
    private readonly Dictionary<string,HairStrands?>Loaded=new(StringComparer.Ordinal);
    private readonly List<string>DiagnosticList=[];
    /// <summary>素材を読めなかった理由。1 つの素材につき一度だけ記録する。</summary>
    public IReadOnlyList<string>Diagnostics=>this.DiagnosticList;
    internal HairStrands?Load(string Name){
        if(this.Loaded.TryGetValue(Name,out var Known)){return Known;}
        HairStrands?Strands=null;
        try{
            if(ScreenUi.ReadBesideTheGame(Name) is {} Bytes){Strands=HairStrands.Parse(Bytes);}
            else{this.DiagnosticList.Add($"The hair '{Name}' was not found.");}
        }catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            this.DiagnosticList.Add($"The hair '{Name}' could not be read: {Error.Message}");
        }
        this.Loaded.Add(Name,Strands);
        return Strands;
    }
}
/// <summary>毛の動きと形。座標は Entity から見た値。</summary>
internal sealed class HairSimulation{
    private const float Step=1f/120f;
    private const int Relaxations=4;
    private readonly struct Follower(int A,int B,int C,float WeightA,float WeightB,Vector3 Offset,float Scale,float Phase){
        internal readonly int A=A,B=B,C=C;
        internal readonly float WeightA=WeightA,WeightB=WeightB,Scale=Scale,Phase=Phase;
        internal readonly Vector3 Offset=Offset;
    }
    internal readonly Hair Built;
    internal readonly DynamicStrips Strips;
    private readonly int Points;
    private readonly int Guides;
    private readonly Vector3[]Place;
    private readonly Vector3[]Last;
    private readonly Vector3[]Rest;
    private readonly float[]Piece;
    private readonly Follower[]Followers;
    /// <summary>素材の毛が、まざった芯の形からどれだけ離れているか。毛ごと、点ごと。素材を使わないときは空。</summary>
    private readonly Vector3[]Apart=[];
    /// <summary>芯が頭（球）にめり込まないようにするか。素材の毛は、素材の形のままにする。</summary>
    private readonly bool Pushed;
    private readonly Vector3[]Line;
    private float Owed;
    private float Clock;
    internal HairSimulation(in Hair Settings,HairStrands?Asset){
        this.Built=Settings;
        this.Pushed=Asset is null;
        var Strands=Math.Clamp(Settings.Strands,1,Math.Min(Hair.MaximumStrands,Asset?.Count??Hair.MaximumStrands));
        this.Guides=Math.Clamp(Settings.Guides,3,Math.Max(3,Math.Min(Strands,1000)));
        this.Points=Asset?.Points??Math.Clamp(Settings.Segments,2,32)+1;
        this.Place=new Vector3[this.Guides*this.Points];
        this.Rest=new Vector3[this.Place.Length];
        this.Piece=new float[this.Guides];
        this.Line=new Vector3[this.Points];
        this.Strips=new(Strands,this.Points);
        var Random=new Random(12345);
        var Roots=new Vector3[this.Guides];
        for(var Guide=0;Guide<this.Guides;Guide++){
            if(Asset is not null){
                // 並びの始めの毛は全体に散っているので、そのまま芯にする。
                var Line=Asset[Guide%Asset.Count];
                Line.CopyTo(this.Rest.AsSpan(Guide*this.Points));
                Roots[Guide]=Line[0];
                for(var Point=1;Point<this.Points;Point++){this.Piece[Guide]+=Vector3.Distance(Line[Point-1],Line[Point])/(this.Points-1);}
                continue;
            }
            var Root=Roots[Guide]=Scatter(Guide,this.Guides,Settings.Coverage);
            this.Piece[Guide]=MathF.Max(Settings.Length,0.01f)/(this.Points-1);
            // 生え際では頭に垂直、先へ行くほど下へ向く。
            var Position=Root*Settings.RootRadius;
            for(var Point=0;Point<this.Points;Point++){
                this.Rest[Guide*this.Points+Point]=Position;
                var Fall=MathF.Min(1f,Point/(this.Points*0.35f));
                var Direction=Vector3.Normalize(Vector3.Lerp(Root,new Vector3(Root.X*0.25f,-1f,Root.Z*0.25f),Fall));
                Position=PushOut(Position+Direction*this.Piece[Guide],Settings.RootRadius);
            }
        }
        this.Rest.CopyTo(this.Place,0);
        this.Last=[.. this.Rest];
        this.Followers=new Follower[Strands];
        if(Asset is not null){this.Apart=new Vector3[Strands*this.Points];}
        Span<int>Near=stackalloc int[3];
        Span<float>Distance=stackalloc float[3];
        for(var Strand=0;Strand<Strands;Strand++){
            Vector3 Root;
            if(Asset is null){Root=Scatter(Strand,Strands,Settings.Coverage);}else{Root=Asset[Strand][0];}
            // いちばん近い 3 本の芯の間にいるものとして動かす。
            Distance.Fill(float.MaxValue);
            for(var Guide=0;Guide<this.Guides;Guide++){
                var Squared=Vector3.DistanceSquared(Roots[Guide],Root);
                for(var Slot=0;Slot<3;Slot++){
                    if(Squared>=Distance[Slot]){continue;}
                    for(var Move=2;Move>Slot;Move--){Distance[Move]=Distance[Move-1];Near[Move]=Near[Move-1];}
                    Distance[Slot]=Squared;
                    Near[Slot]=Guide;
                    break;
                }
            }
            var A=1f/(Distance[0]+1e-4f);var B=1f/(Distance[1]+1e-4f);var C=1f/(Distance[2]+1e-4f);
            var Sum=A+B+C;
            if(Asset is not null){
                this.Followers[Strand]=new(Near[0],Near[1],Near[2],A/Sum,B/Sum,Vector3.Zero,1f,0f);
                for(var Point=0;Point<this.Points;Point++){this.Apart[Strand*this.Points+Point]=Asset[Strand][Point]-this.Mix(this.Rest,in this.Followers[Strand],Point);}
                continue;
            }
            var Mean=(Roots[Near[0]]*A+Roots[Near[1]]*B+Roots[Near[2]]*C)/Sum;
            this.Followers[Strand]=new(Near[0],Near[1],Near[2],A/Sum,B/Sum,(Root-Mean)*Settings.RootRadius,
                1f+(Random.NextSingle()*2f-1f)*Math.Clamp(Settings.LengthJitter,0f,0.95f),Random.NextSingle()*MathF.Tau);
        }
    }
    /// <summary>芯 3 本をまぜた点。</summary>
    private Vector3 Mix(Vector3[]Guides,in Follower Follower,int Point)=>
        Guides[Follower.A*this.Points+Point]*Follower.WeightA+Guides[Follower.B*this.Points+Point]*Follower.WeightB+Guides[Follower.C*this.Points+Point]*(1f-Follower.WeightA-Follower.WeightB);
    /// <summary>球の上側に、むらなく点を置く。</summary>
    private static Vector3 Scatter(int Index,int Count,float Coverage){
        var Lowest=MathF.Cos(Math.Clamp(Coverage,0.05f,MathF.PI));
        var Height=1f-(Index+0.5f)/Count*(1f-Lowest);
        var Around=Index*2.39996323f;
        var Radius=MathF.Sqrt(MathF.Max(0f,1f-Height*Height));
        return new(MathF.Cos(Around)*Radius,Height,MathF.Sin(Around)*Radius);
    }
    private static Vector3 PushOut(Vector3 Point,float Radius){
        var Length=Point.Length();
        return Length<Radius&&Length>1e-6f?Point*(Radius/Length):Point;
    }
    /// <param name="Moved">前のフレームの座標から今の座標への変換。体が動いても、毛は世界の中で遅れて付いてくる。</param>
    /// <param name="Down">世界の座標を、Entity から見た向きへ直す行列。</param>
    internal void Advance(in Matrix4x4 Moved,in Matrix4x4 Down,float Seconds,in Hair Settings){
        for(var Index=0;Index<this.Place.Length;Index++){
            this.Place[Index]=Vector3.Transform(this.Place[Index],Moved);
            this.Last[Index]=Vector3.Transform(this.Last[Index],Moved);
        }
        this.Owed=MathF.Min(this.Owed+Seconds,Step*8f);
        var Pull=Vector3.TransformNormal(new Vector3(0f,GravityQuery.Visual.Y*Settings.Gravity,0f),Down);
        var Keep=1f-Math.Clamp(Settings.Damping,0f,1f);
        while(this.Owed>=Step){
            this.Owed-=Step;
            this.Clock+=Step;
            var Gust=0.6f+0.4f*MathF.Sin(this.Clock*2.3f)*MathF.Sin(this.Clock*0.9f+1f);
            var Wind=Vector3.TransformNormal(new Vector3(Settings.WindR,Settings.WindU,Settings.WindF)*Gust*4f,Down);
            for(var Guide=0;Guide<this.Guides;Guide++){
                var First=Guide*this.Points;
                this.Place[First]=this.Last[First]=this.Rest[First];
                var Flutter=Wind*(1f+0.5f*MathF.Sin(this.Clock*9f+Guide*1.7f));
                for(var Point=1;Point<this.Points;Point++){
                    var Index=First+Point;
                    var Old=this.Place[Index];
                    var Next=Old+(Old-this.Last[Index])*Keep+(Pull+Flutter)*(Step*Step);
                    // 根元ほど、生えた形へ強く戻る。
                    var Hold=Math.Clamp(Settings.Stiffness,0f,1f)*0.12f*(1f-Point/(float)this.Points)+0f;
                    Next=Vector3.Lerp(Next,this.Rest[Index],Hold);
                    this.Last[Index]=Old;
                    this.Place[Index]=Next;
                }
                for(var Pass=0;Pass<Relaxations;Pass++){
                    for(var Point=1;Point<this.Points;Point++){
                        ref var A=ref this.Place[First+Point-1];
                        ref var B=ref this.Place[First+Point];
                        var Along=B-A;
                        var Length=Along.Length();
                        if(Length>1e-7f){
                            var Correction=Along*((Length-this.Piece[Guide])/Length);
                            if(Point==1){B-=Correction;}else{A+=Correction*0.5f;B-=Correction*0.5f;}
                        }
                        if(this.Pushed){B=PushOut(B,Settings.RootRadius);}
                    }
                }
            }
        }
    }
    internal void Write(Vector3 Eye,in Hair Settings){
        for(var Strand=0;Strand<this.Followers.Length;Strand++){
            ref readonly var Follower=ref this.Followers[Strand];
            var Root=Vector3.Zero;
            for(var Point=0;Point<this.Points;Point++){
                var Mixed=this.Mix(this.Place,in Follower,Point);
                if(this.Apart.Length>0){
                    this.Line[Point]=Mixed+this.Apart[Strand*this.Points+Point];
                    continue;
                }
                if(Point==0){Root=Mixed;}
                var Fraction=Point/(float)(this.Points-1);
                var Wave=Settings.Curl*Fraction;
                var Phase=Follower.Phase+Fraction*9f;
                this.Line[Point]=Root+(Mixed-Root)*Follower.Scale+Follower.Offset*(1f+Fraction*0.4f)+new Vector3(MathF.Sin(Phase)*Wave,0f,MathF.Cos(Phase*1.3f)*Wave);
            }
            this.Strips.Write(Strand,this.Line,Settings.RootWidth,Settings.TipWidth,Eye,true);
        }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
[RunsBefore(typeof(TransformSync))]
public struct HairUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in Hair Hair,ref HairRuntime Runtime,HairAssets Assets,EffectServer Effects,EngineHost Host,ref State State){
        if(Host.Roster is not {} Roster||Host.Renderer is not {} Renderer||!(Hair.RootRadius>0f)
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToLocal)){return;}
        var Simulation=Runtime.Simulation;
        if(Hair.Strands<=0){
            if(Simulation is not null&&Roster.SetGeneratedMesh(Entity,in Transform,WorldTextBuild.Nothing,Host,ref State)){Runtime.Simulation=null;}
            return;
        }
        if(Simulation is null||!SameShape(Simulation.Built,Hair)){
            HairStrands?Asset=null;
            if(!string.IsNullOrEmpty(Hair.Asset)&&(Asset=Assets.Load(Hair.Asset)) is null){return;}
            Simulation=new(in Hair,Asset);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Simulation.Strips.Mesh,Host,ref State)){return;}
            Runtime.Simulation=Simulation;
            Runtime.HasPrevious=false;
            Runtime.Eye=new(float.NaN);
        }
        if(Hair.Stiffness>=1f){
            // 揺れない毛は、見る人が毛から見て動いたときだけ、帯の向きを直す。
            if(Vector3.DistanceSquared(Runtime.Eye,ToLocal.Translation)<=1e-4f*ToLocal.Translation.LengthSquared()){return;}
            Runtime.Eye=ToLocal.Translation;
            Simulation.Write(ToLocal.Translation,in Hair);
            Roster.SetGeneratedVertices(Entity,Simulation.Strips.Vertices,Renderer);
            return;
        }
        var Moved=Matrix4x4.Identity;
        if(Runtime.HasPrevious&&!AnimationMath.TryRelative(in Runtime.Previous,in World,out Moved)||Moved.Translation.LengthSquared()>4f){Moved=Matrix4x4.Identity;}
        Runtime.Previous=World;
        Runtime.HasPrevious=true;
        var Air=WindField.At(Effects.Scene,new(World.M41,World.M42,World.M43));
        Simulation.Advance(Moved,ToLocal,Math.Min(State.FrameDeltaSeconds,0.1f),Hair with{WindR=Hair.WindR+Air.X,WindU=Hair.WindU+Air.Y,WindF=Hair.WindF+Air.Z});
        // View はカメラを原点とするので、カメラの場所は原点を戻した点になる。
        Simulation.Write(ToLocal.Translation,in Hair);
        Roster.SetGeneratedVertices(Entity,Simulation.Strips.Vertices,Renderer,KeepsOrder:true);
    }
    private static bool SameShape(in Hair A,in Hair B)=>string.Equals(A.Asset,B.Asset,StringComparison.Ordinal)&&A.Strands==B.Strands&&A.Guides==B.Guides&&A.Segments==B.Segments&&A.Length==B.Length&&A.LengthJitter==B.LengthJitter&&A.RootRadius==B.RootRadius&&A.Coverage==B.Coverage;
}
