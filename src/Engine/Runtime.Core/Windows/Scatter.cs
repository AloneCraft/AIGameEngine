using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
namespace AIGameEngine.Runtime.Windows;
/// <summary><see cref="Scatter"/> が並べる形。</summary>
public enum ScatterKind:byte{
    /// <name ja="草" en="Grass" es="Hierba" zh="草" ko="풀"/>
    Grass,
    /// <name ja="茂み" en="Bush" es="Arbusto" zh="灌木" ko="덤불"/>
    Bush,
    /// <name ja="木" en="Tree" es="Árbol" zh="树" ko="나무"/>
    Tree,
    /// <name ja="岩" en="Rock" es="Roca" zh="岩石" ko="바위"/>
    Rock,
}
/// <summary>
/// 決めた規則で、草木や石を範囲いっぱいに置く。Entity の場所が範囲の中心で、範囲は Entity から見た R と F の四角。
/// 同じ値からは、いつも同じ並びになる。<see cref="ScatterBlocker"/> と <see cref="ScatterPath"/> の近くは空ける。数万本でも、まとめて 1 度に描く。
/// </summary>
/// <name ja="ばらまき" en="Scatter" es="Dispersión" zh="散布" ko="흩뿌리기"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,17)]
public struct Scatter(){
    /// <name ja="種類" en="Kind" es="Tipo" zh="种类" ko="종류"/>
    public ScatterKind Kind=ScatterKind.Grass;
    /// <name ja="幅" en="Width" es="Ancho" zh="宽度" ko="너비"/>
    public float Width=20f;
    /// <name ja="奥行き" en="Length" es="Longitud" zh="长度" ko="길이"/>
    public float Length=20f;
    /// <summary>となりとの間隔の目安（m）。</summary>
    /// <summary xml:lang="en">Approximate distance between neighbors (m).</summary>
    /// <summary xml:lang="es">Distancia aproximada entre vecinos (m).</summary>
    /// <summary xml:lang="zh">与相邻物体间距的大致值（m）。</summary>
    /// <summary xml:lang="ko">이웃과의 간격 기준(m).</summary>
    /// <name ja="間隔" en="Spacing" es="Separación" zh="间距" ko="간격"/>
    public float Spacing=0.5f;
    /// <summary>置く割合（0～1）。</summary>
    /// <summary xml:lang="en">Ratio placed (0 to 1).</summary>
    /// <summary xml:lang="es">Proporción colocada (0 a 1).</summary>
    /// <summary xml:lang="zh">放置比例（0～1）。</summary>
    /// <summary xml:lang="ko">놓는 비율(0~1).</summary>
    /// <name ja="密度" en="Density" es="Densidad" zh="密度" ko="밀도"/>
    public float Density=1f;
    /// <summary>群れになる強さ（0～1）と、群れの大きさ（m）。0 ならむらなく置く。</summary>
    /// <summary xml:lang="en">Strength of clumping (0 to 1) and clump size (m). 0 places evenly.</summary>
    /// <summary xml:lang="es">Intensidad de agrupamiento (0 a 1) y tamaño del grupo (m). Con 0 se coloca de forma uniforme.</summary>
    /// <summary xml:lang="zh">成簇强度（0～1）和簇大小（m）。为 0 时均匀放置。</summary>
    /// <summary xml:lang="ko">무리 짓는 강도(0~1)와 무리의 크기(m). 0이면 고르게 놓습니다.</summary>
    /// <name ja="群れの強さ" en="Patchiness" es="Agrupamiento" zh="成簇程度" ko="군집 정도"/>
    public float Patchiness=0f;
    /// <name ja="群れの大きさ" en="Patch size" es="Tamaño de grupo" zh="簇大小" ko="군집 크기"/>
    public float PatchSize=5f;
    /// <summary>並びの種。変えると別の並びになる。</summary>
    /// <summary xml:lang="en">Seed of the arrangement. Changing it gives a different arrangement.</summary>
    /// <summary xml:lang="es">Semilla de la disposición. Al cambiarla se obtiene otra distinta.</summary>
    /// <summary xml:lang="zh">排列的种子。改变后得到不同的排列。</summary>
    /// <summary xml:lang="ko">배치의 시드. 바꾸면 다른 배치가 됩니다.</summary>
    /// <name ja="乱数の種" en="Random seed" es="Semilla aleatoria" zh="随机种子" ko="랜덤 시드"/>
    public int Seed=1;
    /// <summary>高さの目安（m）と、大きさのばらつき（0～1）。</summary>
    /// <summary xml:lang="en">Approximate height (m) and size variation (0 to 1).</summary>
    /// <summary xml:lang="es">Altura aproximada (m) y variación de tamaño (0 a 1).</summary>
    /// <summary xml:lang="zh">高度的大致值（m）和大小偏差（0～1）。</summary>
    /// <summary xml:lang="ko">높이 기준(m)과 크기 편차(0~1).</summary>
    /// <name ja="高さ" en="Height" es="Altura" zh="高度" ko="높이"/>
    public float Size=0.4f;
    /// <name ja="大きさのばらつき" en="Size variation" es="Variación de tamaño" zh="大小偏差" ko="크기 편차"/>
    public float SizeVariation=0.4f;
    /// <summary>傾きのばらつき（回転数）。</summary>
    /// <summary xml:lang="en">Variation of tilt (in turns).</summary>
    /// <summary xml:lang="es">Variación de la inclinación (en vueltas).</summary>
    /// <summary xml:lang="zh">倾斜偏差（圈数）。</summary>
    /// <summary xml:lang="ko">기울기의 편차(회전수).</summary>
    /// <name ja="傾きのばらつき" en="Tilt variation" es="Variación de inclinación" zh="倾斜偏差" ko="기울기 편차"/>
    public float Tilt=0.02f;
    /// <summary>地形の高さに合わせる。地形の無い所には、Entity の高さに置く。</summary>
    /// <summary xml:lang="en">Matches the terrain height. Where there is no terrain, places at the entity's height.</summary>
    /// <summary xml:lang="es">Se ajusta a la altura del terreno. Donde no hay terreno, se coloca a la altura de la entidad.</summary>
    /// <summary xml:lang="zh">按地形高度放置。没有地形处放在 Entity 的高度。</summary>
    /// <summary xml:lang="ko">지형 높이에 맞춥니다. 지형이 없는 곳은 Entity 높이에 놓습니다.</summary>
    /// <name ja="地形に合わせる" en="On terrain" es="Sobre el terreno" zh="贴合地形" ko="지형에 맞춤"/>
    public bool OnTerrain=true;
    /// <summary>この傾き（0 = 平ら、1 = 垂直）より急な所には置かない。</summary>
    /// <summary xml:lang="en">Nothing is placed where steeper than this slope (0 = flat, 1 = vertical).</summary>
    /// <summary xml:lang="es">No se coloca donde la pendiente supere este valor (0 = plano, 1 = vertical).</summary>
    /// <summary xml:lang="zh">坡度超过此值（0 = 平坦，1 = 垂直）的地方不放置。</summary>
    /// <summary xml:lang="ko">이 기울기(0 = 평평, 1 = 수직)보다 가파른 곳에는 놓지 않습니다.</summary>
    /// <name ja="傾斜の上限" en="Maximum slope" es="Pendiente máxima" zh="最大坡度" ko="최대 경사"/>
    public float MaximumSlope=0.35f;
    /// <summary>葉か石の色と、幹の色。</summary>
    /// <summary xml:lang="en">Color of leaves or stones, and color of the trunk.</summary>
    /// <summary xml:lang="es">Color de las hojas o piedras y color del tronco.</summary>
    /// <summary xml:lang="zh">叶或石头的颜色，以及树干的颜色。</summary>
    /// <summary xml:lang="ko">잎이나 돌의 색과 줄기의 색.</summary>
    /// <name ja="色 R" en="Color R" es="Color R" zh="颜色 R" ko="색 R"/>
    public float ColorR=0.16f;
    /// <name ja="色 G" en="Color G" es="Color G" zh="颜色 G" ko="색 G"/>
    public float ColorG=0.32f;
    /// <name ja="色 B" en="Color B" es="Color B" zh="颜色 B" ko="색 B"/>
    public float ColorB=0.08f;
    /// <name ja="幹の色 R" en="Trunk color R" es="Color del tronco R" zh="树干颜色 R" ko="줄기 색 R"/>
    public float TrunkR=0.16f;
    /// <name ja="幹の色 G" en="Trunk color G" es="Color del tronco G" zh="树干颜色 G" ko="줄기 색 G"/>
    public float TrunkG=0.09f;
    /// <name ja="幹の色 B" en="Trunk color B" es="Color del tronco B" zh="树干颜色 B" ko="줄기 색 B"/>
    public float TrunkB=0.05f;
}
/// <summary>ばらまきを避けさせる丸。どこに置いてもよい。</summary>
/// <name ja="ばらまき除け" en="Scatter blocker" es="Bloqueo de dispersión" zh="散布阻挡" ko="흩뿌리기 차단"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,18)]
public struct ScatterBlocker(){
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반지름"/>
    public float Radius=1.5f;
}
/// <summary>道に沿って、ばらまきを避けさせる。<see cref="Spline"/> と同じ Entity に付ける。</summary>
/// <name ja="ばらまき除けの道" en="Scatter path" es="Camino sin dispersión" zh="散布避让路径" ko="흩뿌리기 제외 경로"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,19)]
public struct ScatterPath(){
    /// <summary>空ける幅（m）。</summary>
    /// <summary xml:lang="en">Width left clear (m).</summary>
    /// <summary xml:lang="es">Anchura que se deja libre (m).</summary>
    /// <summary xml:lang="zh">空出的宽度（m）。</summary>
    /// <summary xml:lang="ko">비우는 폭(m).</summary>
    /// <name ja="道の幅" en="Path width" es="Ancho del camino" zh="路径宽度" ko="경로 너비"/>
    public float Width=2f;
}
/// <summary><see cref="Scatter"/> の実行時の状態。</summary>
public struct ScatterRuntime:IRuntimeComponent<Scatter>{
    /// <summary>置いた数。</summary>
    public int Count;
    internal Scatter Built;
    internal FixedAffineTransform Place;
    internal int Field;
    internal int Ground;
    internal bool Ready;
}
/// <summary>避ける場所の集まりと、まとめて描くメッシュの置き場。</summary>
[EngineService]
public sealed class ScatterField{
    internal readonly record struct Spot(Logical.Vector3 Place,float Radius);
    private List<Spot>Now=[];
    private List<Spot>Next=[];
    internal IReadOnlyList<Spot>Spots=>this.Now;
    internal int Version{get;private set;}
    internal void Begin()=>this.Next.Clear();
    internal void Add(Logical.Vector3 Place,float Radius){
        if(Radius>0f&&float.IsFinite(Radius)){this.Next.Add(new(Place,Radius));}
    }
    internal void End(){
        if(this.Now.SequenceEqual(this.Next)){return;}
        (this.Now,this.Next)=(this.Next,this.Now);
        this.Version++;
    }
    internal readonly record struct Look(ScatterKind Kind,Vector3 Color,Vector3 Trunk,int Capacity);
    private readonly Dictionary<Entity,(Look Look,int Handle,Entity Drawn,bool Seen)>Owners=[];
    private readonly Dictionary<Look,Stack<int>>Free=[];
    /// <summary>この見た目と数を描けるメッシュの番号。見た目が変わったら、それを描く子の Entity ごと取り替える。</summary>
    internal int Take(Entity Entity,ReferenceFrameId Frame,in Scatter Scatter,InstancedMeshes Meshes,ref State State){
        var Look=new Look(Scatter.Kind,new(Scatter.ColorR,Scatter.ColorG,Scatter.ColorB),new(Scatter.TrunkR,Scatter.TrunkG,Scatter.TrunkB),ScatterRules.Capacity(in Scatter));
        if(this.Owners.TryGetValue(Entity,out var Held)){
            if(Held.Look==Look){return Held.Handle;}
            this.Return(Held.Look,Held.Handle,Meshes);
            State.World.DestroyDeferred(Held.Drawn);
        }
        if(!this.Free.TryGetValue(Look,out var Pool)||!Pool.TryPop(out var Handle)){Handle=Meshes.Add(ScatterShapes.Mesh(Look.Kind,Look.Capacity),ScatterShapes.Material(Look.Kind,Look.Color,Look.Trunk));}
        var Drawn=State.World.CreateDeferred(new Transform{Frame=Frame},new Parent{Value=Entity},new InstancedMesh{Handle=Handle});
        this.Owners[Entity]=(Look,Handle,Drawn,true);
        return Handle;
    }
    internal void Touch(Entity Entity){
        if(this.Owners.TryGetValue(Entity,out var Held)){this.Owners[Entity]=Held with{Seen=true};}
    }
    /// <summary>このフレームに現れなかった物のメッシュを空にして、次に回す。</summary>
    internal void ReleaseUnseen(InstancedMeshes Meshes,ref State State){
        List<Entity>?Gone=null;
        foreach(var (Entity,Held) in this.Owners){
            if(!Held.Seen){(Gone??=[]).Add(Entity);}
        }
        foreach(var Entity in this.Owners.Keys.ToArray()){this.Owners[Entity]=this.Owners[Entity] with{Seen=false};}
        if(Gone is null){return;}
        foreach(var Entity in Gone){
            this.Owners.Remove(Entity,out var Held);
            this.Return(Held.Look,Held.Handle,Meshes);
            State.World.DestroyDeferred(Held.Drawn);
        }
    }
    private void Return(Look Look,int Handle,InstancedMeshes Meshes){
        Meshes.Set(Handle,[]);
        if(!this.Free.TryGetValue(Look,out var Pool)){this.Free.Add(Look,Pool=new());}
        Pool.Push(Handle);
    }
}
/// <summary>置く場所の決め方。乱数の順番に頼らず、マスの番号だけから決める。</summary>
internal static class ScatterRules{
    internal const int MaximumCount=65535;
    /// <summary>数の上限を超えるなら、間隔を広げて範囲全体に行き渡らせる。</summary>
    private static (int Columns,int Rows,float Spacing)Grid(in Scatter Scatter){
        if(!(Scatter.Width>0f)||!(Scatter.Length>0f)||!(Scatter.Spacing>0f)||!(Scatter.Size>0f)||!float.IsFinite(Scatter.Width*Scatter.Length)){return (0,0,1f);}
        var Spacing=MathF.Max(Scatter.Spacing,MathF.Sqrt(Scatter.Width*Scatter.Length/MaximumCount)*1.01f);
        return (Math.Clamp((int)(Scatter.Width/Spacing),1,MaximumCount),Math.Clamp((int)(Scatter.Length/Spacing),1,MaximumCount),Spacing);
    }
    /// <summary>この設定で置きうる数。</summary>
    internal static int Capacity(in Scatter Scatter){
        var (Columns,Rows,_)=Grid(in Scatter);
        return (int)Math.Clamp((long)Columns*Rows,1L,MaximumCount);
    }
    internal static uint Hash(int Seed,int X,int Z,uint Salt){
        var Value=unchecked((uint)Seed*0x9E3779B1u^(uint)X*0x85EBCA77u^(uint)Z*0xC2B2AE3Du^Salt*0x27D4EB2Fu);
        Value=unchecked((Value^Value>>15)*0x2C1B3C6Du);
        Value=unchecked((Value^Value>>12)*0x297A2D39u);
        return Value^Value>>15;
    }
    /// <summary>0 以上 1 未満。</summary>
    internal static float Chance(int Seed,int X,int Z,uint Salt)=>(Hash(Seed,X,Z,Salt)>>8)*(1f/16777216f);
    /// <summary>場所で滑らかに変わる 0～1 の値。</summary>
    internal static float Noise(int Seed,float X,float Z){
        var X0=(int)MathF.Floor(X);
        var Z0=(int)MathF.Floor(Z);
        var U=X-X0;
        var V=Z-Z0;
        U=U*U*(3f-2f*U);
        V=V*V*(3f-2f*V);
        var Near=Chance(Seed,X0,Z0,9)*(1f-U)+Chance(Seed,X0+1,Z0,9)*U;
        var Far=Chance(Seed,X0,Z0+1,9)*(1f-U)+Chance(Seed,X0+1,Z0+1,9)*U;
        return Near*(1f-V)+Far*V;
    }
    /// <param name="Avoid">Entity から見た、避ける丸（X と Z、半径は Y）。</param>
    /// <param name="Ground">Entity から見た場所の地面の高さと法線。地面が無ければ null。</param>
    internal static StageMeshInstance[]Place(in Scatter Scatter,ReadOnlySpan<Vector3>Avoid,Func<Vector3,(float Height,Vector3 Normal)?>?Ground){
        var (Columns,Rows,Spacing)=Grid(in Scatter);
        var Result=new List<StageMeshInstance>(Capacity(in Scatter));
        for(var Row=0;Row<Rows;Row++){
            for(var Column=0;Column<Columns;Column++){
                if(Chance(Scatter.Seed,Column,Row,1)>=Scatter.Density){continue;}
                var X=(Column+0.5f+(Chance(Scatter.Seed,Column,Row,2)-0.5f)*0.8f)*Spacing-Columns*Spacing*0.5f;
                var Z=(Row+0.5f+(Chance(Scatter.Seed,Column,Row,3)-0.5f)*0.8f)*Spacing-Rows*Spacing*0.5f;
                if(Scatter.Patchiness>0f){
                    var Thick=Noise(Scatter.Seed,X/MathF.Max(Scatter.PatchSize,0.01f),Z/MathF.Max(Scatter.PatchSize,0.01f));
                    if(Chance(Scatter.Seed,Column,Row,4)<Scatter.Patchiness*Math.Clamp((0.62f-Thick)*4f,0f,1f)){continue;}
                }
                var Blocked=false;
                foreach(var Spot in Avoid){
                    if((Spot.X-X)*(Spot.X-X)+(Spot.Z-Z)*(Spot.Z-Z)<Spot.Y*Spot.Y){Blocked=true;break;}
                }
                if(Blocked){continue;}
                var Height=0f;
                if(Ground is not null&&Ground(new(X,0f,Z)) is{} Found){
                    if(1f-Found.Normal.Y>Scatter.MaximumSlope){continue;}
                    Height=Found.Height;
                }
                var Size=Scatter.Size*(1f+(Chance(Scatter.Seed,Column,Row,5)*2f-1f)*Math.Clamp(Scatter.SizeVariation,0f,0.95f));
                var Lean=(Chance(Scatter.Seed,Column,Row,6)*2f-1f)*Scatter.Tilt*MathF.Tau;
                var Rotation=Quaternion.CreateFromAxisAngle(Vector3.UnitY,Chance(Scatter.Seed,Column,Row,7)*MathF.Tau)*Quaternion.CreateFromAxisAngle(Vector3.UnitX,Lean);
                Result.Add(new(){Position=new(X,Height,Z),Rotation=Rotation,Scale=new(Size),UvOffset=new(0f,(int)(Chance(Scatter.Seed,Column,Row,8)*4f)*0.25f)});
                if(Result.Count==MaximumCount){return [.. Result];}
            }
        }
        return [.. Result];
    }
}
/// <summary>高さ 1 の、草・茂み・木・石の形。UV の横で色（左が葉か石、右が幹）、縦で明るさの違いを選ぶ。</summary>
internal static class ScatterShapes{
    private const float Main=0.25f;
    private const float Second=0.75f;
    private sealed class Builder{
        internal readonly List<Vector3>Positions=[];
        internal readonly List<Vector3>Normals=[];
        internal readonly List<Vector2>Uvs=[];
        internal readonly List<uint>Indices=[];
        internal uint Add(Vector3 Position,Vector3 Normal,float U){
            this.Positions.Add(Position);
            this.Normals.Add(Vector3.Normalize(Normal));
            this.Uvs.Add(new(U,0.125f));
            return (uint)this.Positions.Count-1;
        }
        /// <summary>法線と向きが合うように、回り方を選んで三角形を足す。</summary>
        internal void Triangle(uint A,uint B,uint C){
            var Face=Vector3.Cross(this.Positions[(int)B]-this.Positions[(int)A],this.Positions[(int)C]-this.Positions[(int)A]);
            if(Vector3.Dot(Face,this.Normals[(int)A]+this.Normals[(int)B]+this.Normals[(int)C])>0f){(B,C)=(C,B);}
            this.Indices.AddRange([A,B,C]);
        }
        /// <summary>下の輪から上の輪（半径 0 ならとがる）までの筒。</summary>
        internal void Cone(float Bottom,float Top,float BottomRadius,float TopRadius,int Sides,float U){
            var Rise=(BottomRadius-TopRadius)/MathF.Max(Top-Bottom,0.001f);
            for(var Side=0;Side<Sides;Side++){
                var From=Side*MathF.Tau/Sides;
                var To=(Side+1)*MathF.Tau/Sides;
                var Left=new Vector3(MathF.Cos(From),0f,MathF.Sin(From));
                var Right=new Vector3(MathF.Cos(To),0f,MathF.Sin(To));
                var A=this.Add(Left*BottomRadius+Vector3.UnitY*Bottom,Left+Vector3.UnitY*Rise,U);
                var B=this.Add(Right*BottomRadius+Vector3.UnitY*Bottom,Right+Vector3.UnitY*Rise,U);
                var C=this.Add(Left*TopRadius+Vector3.UnitY*Top,Left+Vector3.UnitY*Rise,U);
                if(TopRadius>0f){
                    var D=this.Add(Right*TopRadius+Vector3.UnitY*Top,Right+Vector3.UnitY*Rise,U);
                    this.Triangle(B,D,C);
                }
                this.Triangle(A,B,C);
            }
        }
        /// <summary>でこぼこの玉。面ごとに平らな影になる。</summary>
        internal void Lump(Vector3 Center,Vector3 Radius,float Rough,int Seed,float U){
            const int Rings=5;
            const int Sides=8;
            Vector3 Point(int Ring,int Side){
                var Around=Side%Sides*MathF.Tau/Sides;
                var Down=Ring*MathF.PI/Rings;
                var Unit=new Vector3(MathF.Sin(Down)*MathF.Cos(Around),MathF.Cos(Down),MathF.Sin(Down)*MathF.Sin(Around));
                var Side0=Ring is 0 or Rings?0:Side%Sides;
                return Center+Unit*Radius*(1f+(ScatterRules.Chance(Seed,Ring,Side0,1)-0.5f)*Rough);
            }
            for(var Ring=0;Ring<Rings;Ring++){
                for(var Side=0;Side<Sides;Side++){
                    var P=Point(Ring,Side);
                    var Q=Point(Ring,Side+1);
                    var R=Point(Ring+1,Side);
                    var S=Point(Ring+1,Side+1);
                    if(Ring>0){this.Flat(P,Q,R,Center,U);}
                    if(Ring<Rings-1){this.Flat(Q,S,R,Center,U);}
                }
            }
        }
        private void Flat(Vector3 P,Vector3 Q,Vector3 R,Vector3 Center,float U){
            var Normal=Vector3.Cross(Q-P,R-P);
            if(Vector3.Dot(Normal,(P+Q+R)/3f-Center)<0f){Normal=-Normal;}
            this.Triangle(this.Add(P,Normal,U),this.Add(Q,Normal,U),this.Add(R,Normal,U));
        }
    }
    internal static StageMeshCreateInfo Mesh(ScatterKind Kind,int Capacity){
        var Build=new Builder();
        switch(Kind){
            case ScatterKind.Grass:
                for(var Blade=0;Blade<7;Blade++){
                    var Turn=(Blade+ScatterRules.Chance(3,Blade,0,1)*0.6f)*MathF.Tau/7f;
                    var Out=new Vector3(MathF.Cos(Turn),0f,MathF.Sin(Turn));
                    var Side=new Vector3(-Out.Z,0f,Out.X)*0.045f;
                    var Tall=0.65f+ScatterRules.Chance(3,Blade,0,2)*0.35f;
                    var Bend=0.18f+ScatterRules.Chance(3,Blade,0,3)*0.3f;
                    var Root=Out*0.05f;
                    var Middle=Root+Out*(Bend*0.35f)+Vector3.UnitY*(Tall*0.55f);
                    // 法線を上へ寄せると、草むらがひとつながりの明るさになる。
                    var Normal=Vector3.UnitY*2f+Out;
                    var A=Build.Add(Root-Side,Normal,Main);
                    var B=Build.Add(Root+Side,Normal,Main);
                    var C=Build.Add(Middle-Side*0.75f,Normal,Main);
                    var D=Build.Add(Middle+Side*0.75f,Normal,Main);
                    var E=Build.Add(Root+Out*Bend+Vector3.UnitY*Tall,Normal,Main);
                    Build.Triangle(A,B,C);
                    Build.Triangle(B,D,C);
                    Build.Triangle(C,D,E);
                }
                break;
            case ScatterKind.Bush:
                Build.Lump(new(0f,0.42f,0f),new(0.5f,0.46f,0.5f),0.35f,11,Main);
                Build.Lump(new(0.34f,0.3f,0.12f),new(0.3f,0.3f,0.3f),0.35f,12,Main);
                Build.Lump(new(-0.26f,0.28f,0.26f),new(0.3f,0.28f,0.3f),0.35f,13,Main);
                break;
            case ScatterKind.Tree:
                Build.Cone(0f,0.4f,0.045f,0.03f,6,Second);
                Build.Cone(0.25f,0.62f,0.27f,0f,9,Main);
                Build.Cone(0.44f,0.82f,0.21f,0f,9,Main);
                Build.Cone(0.64f,1f,0.14f,0f,9,Main);
                break;
            default:
                Build.Lump(new(0f,0.32f,0f),new(0.62f,0.5f,0.5f),0.45f,21,Main);
                break;
        }
        return new(){
            Positions=[.. Build.Positions],Normals=[.. Build.Normals],Uvs=[.. Build.Uvs],Indices=[.. Build.Indices],
            Tangents=[.. Build.Normals.Select(static Normal=>new Vector4(Vector3.Normalize(Vector3.Cross(MathF.Abs(Normal.Y)<0.9f?Vector3.UnitY:Vector3.UnitX,Normal)),1f))],
            Instancing=new(){MaximumInstances=Capacity},
        };
    }
    /// <summary>左半分が葉か石、右半分が幹。縦に 4 段の明るさを並べる。</summary>
    internal static StageMaterialCreateInfo Material(ScatterKind Kind,Vector3 Color,Vector3 Trunk){
        const int Side=32;
        var Pixels=new byte[Side*Side*4];
        for(var Y=0;Y<Side;Y++){
            var Shade=0.72f+Y/(Side/4)*0.19f;
            for(var X=0;X<Side;X++){
                var Value=(X<Side/2?Color:Trunk)*Shade;
                var At=(Y*Side+X)*4;
                for(var Channel=0;Channel<3;Channel++){Pixels[At+Channel]=(byte)MathF.Round(AIGameEngine.World.Terrain.TerrainColor.LinearToSrgb(Value[Channel])*255f);}
                Pixels[At+3]=255;
            }
        }
        var Texture=RenderArtifactCodec.CreateProceduralTexture(Side,Side,Pixels);
        return new(){BaseColorFactor=Vector4.One,RoughnessFactor=0.9f,MetallicFactor=0f,BaseColorTexture=Texture,Surface=new(){TwoSided=Kind==ScatterKind.Grass}};
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(SplineEnd))]
public struct ScatterFieldBegin:IWorldSystem{
    public void Update(ScatterField Field,ref State State)=>Field.Begin();
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(ScatterFieldBegin))]
public struct ScatterBlockerCollect:ISystem{
    public void Update(Entity Entity,in Transform Transform,in ScatterBlocker Blocker,ScatterField Field,ref State State){
        if(RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)==FixedTransformResolveStatus.Success){Field.Add(new(World.M41,World.M42,World.M43),Blocker.Radius);}
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(ScatterBlockerCollect))]
public struct ScatterPathCollect:ISystem{
    public void Update(Entity Entity,in SplineRuntime Spline,in ScatterPath Path,ScatterField Field,ref State State){
        if(Spline.Curve is not{IsReady:true} Curve||!(Path.Width>0f)||!Curve.Length.TryToSingle(out var Length)
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){return;}
        var Steps=Math.Clamp((int)(Length/(Path.Width*0.25f))+1,2,2048);
        for(var Index=0;Index<=Steps;Index++){
            Curve.TryEvaluate(Curve.Length*LogicalScalar.FromRatio(Index,Steps),out var Point,out _);
            Field.Add(new(
                Point.R*World.M11+Point.U*World.M21+Point.F*World.M31+World.M41,
                Point.R*World.M12+Point.U*World.M22+Point.F*World.M32+World.M42,
                Point.R*World.M13+Point.U*World.M23+Point.F*World.M33+World.M43),Path.Width*0.5f);
        }
    }
}
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(ScatterPathCollect))]
public struct ScatterFieldEnd:IWorldSystem{
    public void Update(ScatterField Field,ref State State)=>Field.End();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsBefore(typeof(TransformSync))]
public struct ScatterUpdate:ISystem{
    public void Spawn(ref Transform Transform,ref Parent Parent,ref InstancedMesh Mesh){}
    public void Update(Entity Entity,in Transform Transform,in Scatter Scatter,ref ScatterRuntime Runtime,ScatterField Field,TerrainGround Ground,EngineHost Host,ref State State){
        if(!Host.InstancedMeshes.IsReady||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success){return;}
        Field.Touch(Entity);
        var Handle=Field.Take(Entity,Transform.Frame,in Scatter,Host.InstancedMeshes,ref State);
        if(Runtime.Ready&&Runtime.Built.Equals(Scatter)&&Runtime.Field==Field.Version&&(!Scatter.OnTerrain||Runtime.Ground==Ground.Version)&&Runtime.Place.Equals(World)){return;}
        if(World.TryToCameraRelativeMatrix(World,out var Turn)!=FixedTransformStatus.Success||!Matrix4x4.Invert(Turn,out var Back)){return;}
        var Origin=new Logical.Vector3(World.M41,World.M42,World.M43);
        var Reach=MathF.Sqrt(Scatter.Width*Scatter.Width+Scatter.Length*Scatter.Length)*0.5f;
        List<Vector3>Avoid=[];
        foreach(var Spot in Field.Spots){
            if(!(Spot.Place-Origin).TryToSingle(out Vector3 Offset)){continue;}
            var Local=Vector3.Transform(Offset,Back);
            if(MathF.Abs(Local.X)<Reach+Spot.Radius&&MathF.Abs(Local.Z)<Reach+Spot.Radius){Avoid.Add(new(Local.X,Spot.Radius,Local.Z));}
        }
        Func<Vector3,(float,Vector3)?>?Level=null;
        if(Scatter.OnTerrain){
            Level=Point=>{
                var Offset=Vector3.Transform(Point,Turn);
                var Moved=new Logical.Vector3(LogicalScalar.FromSingle(Offset.X),LogicalScalar.FromSingle(Offset.Y),LogicalScalar.FromSingle(Offset.Z));
                if(!Ground.TryFind(Origin+Moved,out var Height,out var Normal)||!(Height-Origin.U).TryToSingle(out var Rise)){return null;}
                return (Rise,Normal);
            };
        }
        var Placed=ScatterRules.Place(in Scatter,System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Avoid),Level);
        Host.InstancedMeshes.Set(Handle,Placed);
        Runtime.Count=Placed.Length;
        Runtime.Built=Scatter;
        Runtime.Field=Field.Version;
        Runtime.Ground=Ground.Version;
        Runtime.Place=World;
        Runtime.Ready=true;
    }
}
/// <summary>無くなったばらまきのメッシュを片付ける。1 つも無いフレームでも動く。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(ScatterUpdate))]
public struct ScatterRelease:ISystem{
    public void Update(ref AppHostRuntime Runtime,ScatterField Field,EngineHost Host,ref State State){
        if(Host.InstancedMeshes.IsReady){Field.ReleaseUnseen(Host.InstancedMeshes,ref State);}
    }
}
