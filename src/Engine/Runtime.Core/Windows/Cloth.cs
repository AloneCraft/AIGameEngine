using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Effects;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Animation;
using AIGameEngine.Runtime.Physics;
namespace AIGameEngine.Runtime.Windows;
/// <summary>布の留め方。</summary>
public enum ClothPin{
    /// <summary>上の辺の全部（カーテン）。</summary>
    /// <name ja="上の辺" en="Top edge" es="Borde superior" zh="上边缘" ko="위쪽 가장자리"/>
    TopEdge,
    /// <summary>上の両端だけ（洗濯物）。</summary>
    /// <name ja="上の両端" en="Top corners" es="Esquinas superiores" zh="上方两角" ko="위쪽 두 모서리"/>
    TopCorners,
    /// <summary>左の辺の全部（旗）。</summary>
    /// <name ja="左の辺" en="Left edge" es="Borde izquierdo" zh="左边缘" ko="왼쪽 가장자리"/>
    LeftEdge,
    /// <summary>四すみ（天幕）。</summary>
    /// <name ja="四隅" en="Corners" es="Esquinas" zh="四角" ko="네 모서리"/>
    Corners,
    /// <summary>どこも留めない。</summary>
    /// <name ja="なし" en="None" es="Ninguno" zh="无" ko="없음"/>
    None,
}
/// <summary>
/// 四角い布。Entity の場所が布の中心で、広げた形は R と U の面に置く。寝かせた布は、Entity を回して作る。
/// 風（<see cref="Wind"/> と、場面の <see cref="WindSource"/>）と重力で揺れ、<see cref="SoftCollider"/> と床（<see cref="Ground"/>）に当たる。両面から見えるようにするには、<see cref="SurfaceMaterial"/> の両面を使う。
/// 見た目だけで、ゲームの状態には影響しない。
/// </summary>
/// <name ja="布" en="Cloth" es="Tela" zh="布料" ko="천"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,13)]
public struct Cloth(){
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public float Width=2f;
    /// <name ja="高さ" en="Height" es="Alto" zh="高度" ko="높이"/>
    public float Height=2f;
    /// <summary>横と縦の点の数（3～96）。</summary>
    /// <summary xml:lang="en">Number of points across and down (3 to 96).</summary>
    /// <summary xml:lang="es">Número de puntos a lo ancho y a lo alto (3 a 96).</summary>
    /// <summary xml:lang="zh">横向和纵向的点数（3～96）。</summary>
    /// <summary xml:lang="ko">가로와 세로의 점 수(3~96).</summary>
    /// <name ja="横の点の数" en="Columns" es="Columnas" zh="列数" ko="열 수"/>
    public int Columns=33;
    /// <name ja="縦の点の数" en="Rows" es="Filas" zh="行数" ko="행 수"/>
    public int Rows=33;
    /// <name ja="留め方" en="Pin" es="Fijación" zh="固定方式" ko="고정 방식"/>
    public ClothPin Pin=ClothPin.TopEdge;
    /// <summary>伸びにくさ（0～1）と、曲がりにくさ（0～1）。</summary>
    /// <summary xml:lang="en">Resistance to stretching (0 to 1) and to bending (0 to 1).</summary>
    /// <summary xml:lang="es">Resistencia al estiramiento (0 a 1) y a la flexión (0 a 1).</summary>
    /// <summary xml:lang="zh">抗拉伸程度（0～1）和抗弯曲程度（0～1）。</summary>
    /// <summary xml:lang="ko">늘어나기 어려운 정도(0~1)와 구부러지기 어려운 정도(0~1).</summary>
    /// <name ja="伸びにくさ" en="Stretch stiffness" es="Rigidez al estiramiento" zh="拉伸刚度" ko="신장 강성"/>
    public float Stiffness=1f;
    /// <name ja="曲がりにくさ" en="Bending stiffness" es="Rigidez a la flexión" zh="弯曲刚度" ko="굽힘 강성"/>
    public float BendStiffness=0.1f;
    /// <summary>揺れが止まる強さ（1 秒あたり）。</summary>
    /// <summary xml:lang="en">How strongly the swinging dies down (per second).</summary>
    /// <summary xml:lang="es">Intensidad con la que se detiene el balanceo (por segundo).</summary>
    /// <summary xml:lang="zh">摆动停止的强度（每秒）。</summary>
    /// <summary xml:lang="ko">흔들림이 멈추는 강도(초당).</summary>
    /// <name ja="減衰" en="Damping" es="Amortiguación" zh="阻尼" ko="감쇠"/>
    public float Damping=0.6f;
    /// <name ja="重力の倍率" en="Gravity scale" es="Escala de gravedad" zh="重力缩放" ko="중력 배율"/>
    public float Gravity=1f;
    /// <summary>風の速さ（m/s、世界の向き）と、むら（0～1）。</summary>
    /// <summary xml:lang="en">Wind speed (m/s, world direction) and its unevenness (0 to 1).</summary>
    /// <summary xml:lang="es">Velocidad del viento (m/s, dirección en el mundo) y su irregularidad (0 a 1).</summary>
    /// <summary xml:lang="zh">风速（m/s，世界方向）和不均匀度（0～1）。</summary>
    /// <summary xml:lang="ko">바람의 속도(m/s, 월드 방향)와 불규칙함(0~1).</summary>
    /// <name ja="風の速さ" en="Wind velocity" es="Velocidad del viento" zh="风速" ko="바람 속도"/>
    public Vector3 Wind=Vector3.Zero;
    /// <name ja="風のむら" en="Gust" es="Ráfagas" zh="阵风" ko="돌풍"/>
    public float Gust=0.5f;
    /// <summary>押しのける物との隙間（m）。</summary>
    /// <summary xml:lang="en">Gap to objects that push the cloth away (m).</summary>
    /// <summary xml:lang="es">Separación respecto a los objetos que apartan la tela (m).</summary>
    /// <summary xml:lang="zh">与推开布料的物体之间的间隙（m）。</summary>
    /// <summary xml:lang="ko">밀어내는 물체와의 간격(m).</summary>
    /// <name ja="隙間" en="Collision thickness" es="Grosor de colisión" zh="碰撞厚度" ko="충돌 두께"/>
    public float Thickness=0.02f;
    /// <summary>床の高さ（Entity の場所から上へ、m）。</summary>
    /// <summary xml:lang="en">Floor height (m, upward from the entity's position).</summary>
    /// <summary xml:lang="es">Altura del suelo (m, hacia arriba desde la posición de la entidad).</summary>
    /// <summary xml:lang="zh">地面高度（从 Entity 位置向上，m）。</summary>
    /// <summary xml:lang="ko">바닥 높이(Entity 위치에서 위로, m).</summary>
    /// <name ja="床の高さ" en="Ground height" es="Altura del suelo" zh="地面高度" ko="바닥 높이"/>
    public float Ground=-1000f;
    /// <summary>触れた物の上でのすべりにくさ（0～1）。</summary>
    /// <summary xml:lang="en">How hard it is to slide on a touched object (0 to 1).</summary>
    /// <summary xml:lang="es">Resistencia a deslizarse sobre un objeto tocado (0 a 1).</summary>
    /// <summary xml:lang="zh">在接触物体上的不易滑动程度（0～1）。</summary>
    /// <summary xml:lang="ko">닿은 물체 위에서 미끄러지기 어려운 정도(0~1).</summary>
    /// <name ja="摩擦" en="Friction" es="Fricción" zh="摩擦力" ko="마찰"/>
    public float Friction=0.4f;
}
public struct ClothRuntime:IRuntimeComponent<Cloth>{
    internal ClothSimulation?Simulation;
    internal FixedAffineTransform Previous;
    internal bool HasPrevious;
}
/// <summary>布の点の動き。座標は Entity から見た値。</summary>
internal sealed class ClothSimulation{
    private const float Step=1f/240f;
    private readonly record struct Link(int A,int B,float Length,bool Bend);
    internal readonly Cloth Built;
    internal readonly DynamicSheet Sheet;
    internal readonly Vector3[]Place;
    private readonly Vector3[]Last;
    private readonly Vector3[]Rest;
    private readonly bool[]Fixed;
    private readonly Link[]Links;
    private float Owed;
    private float Clock;
    internal ClothSimulation(in Cloth Settings){
        this.Built=Settings;
        var Columns=Math.Clamp(Settings.Columns,3,96);
        var Rows=Math.Clamp(Settings.Rows,3,96);
        this.Rest=new Vector3[Columns*Rows];
        this.Fixed=new bool[this.Rest.Length];
        List<Link>Made=[];
        for(var Row=0;Row<Rows;Row++){
            for(var Column=0;Column<Columns;Column++){
                var Index=Row*Columns+Column;
                this.Rest[Index]=new((Column/(float)(Columns-1)-0.5f)*Settings.Width,(0.5f-Row/(float)(Rows-1))*Settings.Height,0f);
                var Side=Column==0||Column==Columns-1;
                this.Fixed[Index]=Settings.Pin switch{
                    ClothPin.TopEdge=>Row==0,ClothPin.TopCorners=>Row==0&&Side,ClothPin.LeftEdge=>Column==0,ClothPin.Corners=>Side&&(Row==0||Row==Rows-1),_=>false,
                };
            }
        }
        void Join(int Row,int Column,int Down,int Right,bool Bend){
            if(Row+Down>=Rows||Column+Right>=Columns||Column+Right<0){return;}
            var A=Row*Columns+Column;
            var B=(Row+Down)*Columns+Column+Right;
            Made.Add(new(A,B,Vector3.Distance(this.Rest[A],this.Rest[B]),Bend));
        }
        // 隣、斜め、1 つ飛ばしの順に、同じ向きのつながりをまとめて並べる。
        foreach(var (Down,Right,Bend) in ((int,int,bool)[])[(0,1,false),(1,0,false),(1,1,false),(1,-1,false),(0,2,true),(2,0,true)]){
            for(var Row=0;Row<Rows;Row++){
                for(var Column=0;Column<Columns;Column++){Join(Row,Column,Down,Right,Bend);}
            }
        }
        this.Links=[.. Made];
        this.Place=[.. this.Rest];
        this.Last=[.. this.Rest];
        this.Sheet=new(Columns,Rows,this.Rest);
    }
    /// <param name="Moved">前のフレームの座標から今の座標への変換。</param>
    /// <param name="Down">世界の向きを、Entity から見た向きへ直す行列。</param>
    internal void Advance(in Matrix4x4 Moved,in Matrix4x4 Down,float Seconds,in Cloth Settings,List<SoftBodies.Body>Bodies){
        if(Moved!=Matrix4x4.Identity){
            for(var Index=0;Index<this.Place.Length;Index++){
                this.Place[Index]=Vector3.Transform(this.Place[Index],Moved);
                this.Last[Index]=Vector3.Transform(this.Last[Index],Moved);
            }
        }
        this.Owed=MathF.Min(this.Owed+Seconds,Step*12f);
        var Up=Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY,Down));
        var Keep=MathF.Exp(-MathF.Max(Settings.Damping,0f)*Step);
        var Stretch=Math.Clamp(Settings.Stiffness,0f,1f);
        var Bend=Math.Clamp(Settings.BendStiffness,0f,1f)*0.5f;
        while(this.Owed>=Step){
            this.Owed-=Step;
            this.Clock+=Step;
            var Gust=1f+Math.Clamp(Settings.Gust,0f,1f)*(MathF.Sin(this.Clock*1.7f)*0.5f+MathF.Sin(this.Clock*4.3f+1f)*0.35f);
            var Air=Vector3.TransformNormal(Settings.Wind*Gust,Down);
            var Blows=Air.LengthSquared()>1e-8f;
            for(var Index=0;Index<this.Place.Length;Index++){
                if(this.Fixed[Index]){
                    this.Place[Index]=this.Last[Index]=this.Rest[Index];
                    continue;
                }
                var Old=this.Place[Index];
                var Velocity=Old-this.Last[Index];
                var Push=Up*(GravityQuery.Visual.Y*Settings.Gravity);
                if(Blows){
                    // 面を正面から吹く風ほど、強く押す。場所ごとに少しずれた波が、布を伝わる。
                    var Normal=this.Sheet.Vertices[Index].Normal;
                    var Local=Air*(1f+0.35f*MathF.Sin(this.Clock*6f-Old.X*2.6f-Old.Y*1.7f))-Velocity/Step;
                    Push+=Normal*(Vector3.Dot(Normal,Local)*2.2f)+Local*0.12f;
                }
                this.Last[Index]=Old;
                this.Place[Index]=Old+Velocity*Keep+Push*(Step*Step);
            }
            for(var Pass=0;Pass<3;Pass++){
                foreach(ref readonly var Link in this.Links.AsSpan()){
                    var A=this.Place[Link.A];
                    var B=this.Place[Link.B];
                    var Along=B-A;
                    var Length=Along.Length();
                    // 曲げは、近づきすぎたときだけ押し返す。
                    if(Length<1e-7f||Link.Bend&&Length>=Link.Length){continue;}
                    var Correction=Along*((Length-Link.Length)/Length*(Link.Bend?Bend:Stretch));
                    var FixedA=this.Fixed[Link.A];
                    var FixedB=this.Fixed[Link.B];
                    if(FixedA&&FixedB){continue;}
                    if(!FixedA){this.Place[Link.A]=A+Correction*(FixedB?1f:0.5f);}
                    if(!FixedB){this.Place[Link.B]=B-Correction*(FixedA?1f:0.5f);}
                }
            }
            this.Touch(Settings,Up,Bodies);
        }
        this.Sheet.Write(this.Place);
    }
    private void Touch(in Cloth Settings,Vector3 Up,List<SoftBodies.Body>Bodies){
        var Hold=Math.Clamp(Settings.Friction,0f,1f);
        for(var Index=0;Index<this.Place.Length;Index++){
            if(this.Fixed[Index]){continue;}
            var Point=this.Place[Index];
            var Height=Vector3.Dot(Point,Up);
            if(Height<Settings.Ground+Settings.Thickness){
                Point+=Up*(Settings.Ground+Settings.Thickness-Height);
                var Slide=Point-this.Last[Index];
                Slide-=Up*Vector3.Dot(Slide,Up);
                Point-=Slide*Hold;
            }
            foreach(var Body in Bodies){
                var Away=Point-SoftBodies.Nearest(in Body,Point);
                var Reach=Body.Radius+Settings.Thickness;
                var Squared=Away.LengthSquared();
                if(Squared>=Reach*Reach||Squared<1e-12f){continue;}
                var Normal=Away/MathF.Sqrt(Squared);
                Point+=Normal*(Reach-MathF.Sqrt(Squared));
                var Slide=Point-this.Last[Index]-Body.Velocity*Step;
                Slide-=Normal*Vector3.Dot(Slide,Normal);
                Point-=Slide*Hold;
            }
            this.Place[Index]=Point;
        }
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SoftBodiesCollect))]
[RunsBefore(typeof(TransformSync))]
public struct ClothUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in Cloth Cloth,ref ClothRuntime Runtime,SoftBodies Bodies,EffectServer Effects,EngineHost Host,ref State State){
        if(Host.Roster is not {} Roster||Host.Renderer is not {} Renderer||!(Cloth.Width>0f)||!(Cloth.Height>0f)
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToLocal)){return;}
        var Simulation=Runtime.Simulation;
        if(Simulation is null||!SameShape(Simulation.Built,Cloth)){
            Simulation=new(in Cloth);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Simulation.Sheet.Mesh,Host,ref State)){return;}
            Runtime.Simulation=Simulation;
            Runtime.HasPrevious=false;
        }
        var Moved=Matrix4x4.Identity;
        if(Runtime.HasPrevious&&!Runtime.Previous.Equals(World)&&!AnimationMath.TryRelative(in Runtime.Previous,in World,out Moved)||Moved.Translation.LengthSquared()>16f){Moved=Matrix4x4.Identity;}
        Runtime.Previous=World;
        Runtime.HasPrevious=true;
        List<SoftBodies.Body>Near=[];
        Bodies.In(in ToLocal,Near);
        var Reach=MathF.Max(Cloth.Width,Cloth.Height)*1.5f;
        Near.RemoveAll(Body=>SoftBodies.Nearest(in Body,Vector3.Zero).Length()>Reach+Body.Radius);
        Simulation.Advance(in Moved,in ToLocal,Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),Cloth with{Wind=Cloth.Wind+WindField.At(Effects.Scene,new(World.M41,World.M42,World.M43))},Near);
        Roster.SetGeneratedVertices(Entity,Simulation.Sheet.Vertices,Renderer,KeepsOrder:true);
    }
    private static bool SameShape(in Cloth A,in Cloth B)=>A.Width==B.Width&&A.Height==B.Height&&A.Columns==B.Columns&&A.Rows==B.Rows&&A.Pin==B.Pin;
}
