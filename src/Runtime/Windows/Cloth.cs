using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Animation;
using CSharpGameEngine.Runtime.Deformable;
using CSharpGameEngine.Runtime.Physics;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>布の留め方。</summary>
public enum ClothPin {
    /// <summary>上の辺の全部（カーテン）。</summary>
    TopEdge,
    /// <summary>上の両端だけ（洗濯物）。</summary>
    TopCorners,
    /// <summary>左の辺の全部（旗）。</summary>
    LeftEdge,
    /// <summary>四すみ（天幕）。</summary>
    Corners,
    /// <summary>どこも留めない。</summary>
    None,
}
/// <summary>
/// 四角い布。Entity の場所が布の中心で、広げた形は R と U の面に置く。寝かせた布は、Entity を回して作る。
/// 風と重力で揺れ、<see cref="SoftCollider"/> と床（<see cref="Ground"/>）に当たり、自分を通り抜けない（<see cref="SelfContact"/>）。両面から見えるようにするには、<see cref="SurfaceMaterial"/> の両面を使う。
/// 見た目だけで、ゲームの状態には影響しない。
/// </summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,13)]
public struct Cloth() {
    public float Width=2f;
    public float Height=2f;
    /// <summary>横と縦の点の数（3～96）。</summary>
    public int Columns=33;
    public int Rows=33;
    public ClothPin Pin=ClothPin.TopEdge;
    /// <summary>伸びにくさ（0～1）と、曲がりにくさ（0～1）。</summary>
    public float Stiffness=1f;
    public float BendStiffness=0.1f;
    /// <summary>揺れが止まる強さ（1 秒あたり）。</summary>
    public float Damping=0.6f;
    public float Gravity=1f;
    /// <summary>風の速さ（m/s、世界の向き）と、むら（0～1）。</summary>
    public Vector3 Wind=Vector3.Zero;
    public float Gust=0.5f;
    /// <summary>押しのける物との隙間（m）。</summary>
    public float Thickness=0.02f;
    /// <summary>床の高さ（Entity の場所から上へ、m）。</summary>
    public float Ground=-1000f;
    /// <summary>触れた物の上でのすべりにくさ（0～1）。</summary>
    public float Friction=0.4f;
    /// <summary>布が自分を通り抜けないようにする。点の多い布では計算が重くなる。</summary>
    public bool SelfContact=true;
}
public struct ClothRuntime:IRuntimeComponent<Cloth> {
    internal ClothSimulation?Simulation;
    internal FixedAffineTransform Previous;
    internal bool HasPrevious;
}
/// <summary>布の点の動き。座標は Entity から見た値。</summary>
internal sealed class ClothSimulation {
    private const float Step=1f/240f;
    private readonly record struct Link(int A,int B,float Length,bool Bend);
    internal readonly Cloth Built;
    internal readonly DynamicSheet Sheet;
    internal readonly Vector3[]Place;
    private readonly Vector3[]Last;
    private readonly Vector3[]Rest;
    private readonly bool[]Fixed;
    private readonly Link[]Links;
    private readonly SurfaceContacts?Contacts;
    private readonly Vector3[]Start;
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
            if(Row+Down>=Rows||Column+Right>=Columns||Column+Right<0){ return; }
            var A=Row*Columns+Column;
            var B=(Row+Down)*Columns+Column+Right;
            Made.Add(new(A,B,Vector3.Distance(this.Rest[A],this.Rest[B]),Bend));
        }
        // 隣、斜め、1 つ飛ばしの順に、同じ向きのつながりをまとめて並べる。
        foreach(var (Down,Right,Bend) in ((int,int,bool)[])[(0,1,false),(1,0,false),(1,1,false),(1,-1,false),(0,2,true),(2,0,true)]){
            for(var Row=0;Row<Rows;Row++){
                for(var Column=0;Column<Columns;Column++){ Join(Row,Column,Down,Right,Bend); }
            }
        }
        this.Links=[.. Made];
        this.Place=[.. this.Rest];
        this.Last=[.. this.Rest];
        this.Sheet=new(Columns,Rows,this.Rest);
        this.Start=new Vector3[this.Rest.Length];
        if(Settings.SelfContact){
            var Surface=new SurfaceMesh(this.Rest,[.. this.Sheet.Mesh.Indices.Select(static Index=>(int)Index)]);
            // 幅や高さが無いに近い布は点がまとまるので、当てない。
            if(Surface.Rest.Length==this.Rest.Length){
                this.Contacts=new(Surface.Rest,Surface.Triangles,Surface.Edges,[.. this.Fixed.Select(static Value=>!Value)],
                    [.. Enumerable.Repeat(MathF.Max(Settings.Thickness,0.002f),this.Rest.Length)],new int[this.Rest.Length],[true]);
            }
        }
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
            this.Place.CopyTo(this.Start,0);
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
                    if(Length<1e-7f||Link.Bend&&Length>=Link.Length){ continue; }
                    var Correction=Along*((Length-Link.Length)/Length*(Link.Bend?Bend:Stretch));
                    var FixedA=this.Fixed[Link.A];
                    var FixedB=this.Fixed[Link.B];
                    if(FixedA&&FixedB){ continue; }
                    if(!FixedA){ this.Place[Link.A]=A+Correction*(FixedB?1f:0.5f); }
                    if(!FixedB){ this.Place[Link.B]=B-Correction*(FixedA?1f:0.5f); }
                }
            }
            this.Touch(Settings,Up,Bodies);
            this.Contacts?.Resolve(this.Start,this.Place);
        }
        this.Sheet.Write(this.Place);
    }
    private void Touch(in Cloth Settings,Vector3 Up,List<SoftBodies.Body>Bodies){
        var Hold=Math.Clamp(Settings.Friction,0f,1f);
        for(var Index=0;Index<this.Place.Length;Index++){
            if(this.Fixed[Index]){ continue; }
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
                if(Squared>=Reach*Reach||Squared<1e-12f){ continue; }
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
internal struct ClothUpdate:ISystem {
    public void Update(Entity Entity,in Transform Transform,in Cloth Cloth,ref ClothRuntime Runtime,SoftBodies Bodies,EngineHost Host,ref State State){
        if(Host.Roster is not { } Roster||Host.Renderer is not { } Renderer||!(Cloth.Width>0f)||!(Cloth.Height>0f)
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToLocal)){ return; }
        var Simulation=Runtime.Simulation;
        if(Simulation is null||!SameShape(Simulation.Built,Cloth)){
            Simulation=new(in Cloth);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Simulation.Sheet.Mesh,Host,ref State)){ return; }
            Runtime.Simulation=Simulation;
            Runtime.HasPrevious=false;
        }
        var Moved=Matrix4x4.Identity;
        if(Runtime.HasPrevious&&!Runtime.Previous.Equals(World)&&!AnimationMath.TryRelative(in Runtime.Previous,in World,out Moved)||Moved.Translation.LengthSquared()>16f){ Moved=Matrix4x4.Identity; }
        Runtime.Previous=World;
        Runtime.HasPrevious=true;
        List<SoftBodies.Body>Near=[];
        Bodies.In(in ToLocal,Near);
        var Reach=MathF.Max(Cloth.Width,Cloth.Height)*1.5f;
        Near.RemoveAll(Body=>SoftBodies.Nearest(in Body,Vector3.Zero).Length()>Reach+Body.Radius);
        Simulation.Advance(in Moved,in ToLocal,Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),in Cloth,Near);
        Roster.SetGeneratedVertices(Entity,Simulation.Sheet.Vertices,Renderer);
    }
    private static bool SameShape(in Cloth A,in Cloth B)=>A.Width==B.Width&&A.Height==B.Height&&A.Columns==B.Columns&&A.Rows==B.Rows&&A.Pin==B.Pin&&A.SelfContact==B.SelfContact&&A.Thickness==B.Thickness;
}
