using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Runtime.Windows;
/// <summary>動いた跡を残す帯（リボン）。Entity が通った所を、<see cref="Seconds"/> 秒の間つなぐ。帯はいつも見る人の方へ面を向ける。色と透け方は <see cref="PrimitiveMaterial"/> か <see cref="SurfaceMaterial"/> で決める。</summary>
/// <name ja="軌跡" en="Trail" es="Estela" zh="拖尾" ko="트레일"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,15)]
public struct Trail(){
    /// <summary>false にすると、今ある跡だけが消えるまで残る。</summary>
    /// <summary xml:lang="en">When set to false, only the existing trail remains until it disappears.</summary>
    /// <summary xml:lang="es">Si es false, solo queda la estela actual hasta que desaparece.</summary>
    /// <summary xml:lang="zh">设为 false 时，仅保留现有轨迹直到消失。</summary>
    /// <summary xml:lang="ko">false로 하면 지금 있는 자취만 사라질 때까지 남는다.</summary>
    /// <name ja="発生中" en="Emitting" es="Emitiendo" zh="发射中" ko="방출 중"/>
    public bool Emitting=true;
    /// <name ja="残る時間（秒）" en="Lifetime (s)" es="Duración (s)" zh="持续时间（秒）" ko="지속 시간(초)"/>
    public float Seconds=0.6f;
    /// <summary>帯を作る点の数（2～256）。</summary>
    /// <summary xml:lang="en">Number of points forming the ribbon (2 to 256).</summary>
    /// <summary xml:lang="es">Número de puntos que forman la cinta (2 a 256).</summary>
    /// <summary xml:lang="zh">构成带子的点数（2～256）。</summary>
    /// <summary xml:lang="ko">띠를 만드는 점의 수(2～256).</summary>
    /// <name ja="点の数" en="Point count" es="Número de puntos" zh="点数" ko="점 개수"/>
    public int Points=40;
    /// <summary>今いる所と、いちばん古い所の幅（m）。</summary>
    /// <summary xml:lang="en">Width at the current position and at the oldest position (m).</summary>
    /// <summary xml:lang="es">Anchura en la posición actual y en la más antigua (m).</summary>
    /// <summary xml:lang="zh">当前位置与最旧位置的宽度（米）。</summary>
    /// <summary xml:lang="ko">지금 있는 곳과 가장 오래된 곳의 너비(m).</summary>
    /// <name ja="始点の幅（m）" en="Start width (m)" es="Anchura inicial (m)" zh="起始宽度（米）" ko="시작 너비(m)"/>
    public float StartWidth=0.12f;
    /// <name ja="終点の幅（m）" en="End width (m)" es="Anchura final (m)" zh="末端宽度（米）" ko="끝 너비(m)"/>
    public float EndWidth=0f;
}
public struct TrailRuntime:IRuntimeComponent<Trail>{
    internal TrailLine?Line;
    internal FixedAffineTransform Previous;
}
/// <summary>通った所の並び。場所は、今の Entity から見た世界の向きの差（m）。新しい順。</summary>
internal sealed class TrailLine(int Points){
    private const int Kept=512;
    internal readonly DynamicStrips Strips=new(1,Points);
    internal readonly int Points=Points;
    private readonly List<(Vector3 Place,float Age)>Passed=[];
    private readonly Vector3[]Line=new Vector3[Points];
    internal void Advance(Vector3 Moved,float Seconds,in Trail Settings){
        for(var Index=0;Index<this.Passed.Count;Index++){this.Passed[Index]=(this.Passed[Index].Place-Moved,this.Passed[Index].Age+Seconds);}
        if(Settings.Emitting){this.Passed.Insert(0,(Vector3.Zero,0f));}
        var Limit=MathF.Max(Settings.Seconds,0f);
        // いちばん古い点は、寿命を過ぎた所で切る。間を取るので、帯の端が跳ばない。
        for(var Index=1;Index<this.Passed.Count;Index++){
            if(this.Passed[Index].Age<=Limit){continue;}
            var (New,Old)=(this.Passed[Index-1],this.Passed[Index]);
            if(New.Age<Limit&&Old.Age>New.Age){this.Passed[Index]=(Vector3.Lerp(New.Place,Old.Place,(Limit-New.Age)/(Old.Age-New.Age)),Limit);Index++;}
            this.Passed.RemoveRange(Index,this.Passed.Count-Index);
            break;
        }
        if(this.Passed.Count==1&&this.Passed[0].Age>Limit){this.Passed.Clear();}
        if(this.Passed.Count>Kept){this.Passed.RemoveRange(Kept,this.Passed.Count-Kept);}
    }
    /// <param name="ToLocal">世界の向きを、Entity から見た向きへ直す行列。</param>
    internal void Write(in Matrix4x4 ToLocal,in Trail Settings){
        var Total=0f;
        for(var Index=1;Index<this.Passed.Count;Index++){Total+=Vector3.Distance(this.Passed[Index-1].Place,this.Passed[Index].Place);}
        var Segment=1;
        var Before=0f;
        for(var Point=0;Point<this.Points;Point++){
            var Place=this.Passed.Count>0?this.Passed[0].Place:Vector3.Zero;
            var Along=Total*Point/(this.Points-1);
            while(Segment<this.Passed.Count){
                var Length=Vector3.Distance(this.Passed[Segment-1].Place,this.Passed[Segment].Place);
                if(Before+Length>=Along||Segment==this.Passed.Count-1){
                    Place=Length>0f?Vector3.Lerp(this.Passed[Segment-1].Place,this.Passed[Segment].Place,Math.Clamp((Along-Before)/Length,0f,1f)):this.Passed[Segment].Place;
                    break;
                }
                Before+=Length;
                Segment++;
            }
            this.Line[Point]=Vector3.TransformNormal(Place,ToLocal);
        }
        var Shown=Total>1e-4f?1f:0f;
        this.Strips.Write(0,this.Line,Settings.StartWidth*Shown,Settings.EndWidth*Shown,ToLocal.Translation,false);
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
[RunsBefore(typeof(TransformSync))]
public struct TrailUpdate:ISystem{
    public void Update(Entity Entity,in Transform Transform,in Trail Trail,ref TrailRuntime Runtime,EngineHost Host,ref State State){
        if(Host.Roster is not {} Roster||Host.Renderer is not {} Renderer
            ||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToLocal)){return;}
        var Points=Math.Clamp(Trail.Points,2,256);
        var Moved=Vector3.Zero;
        if(Runtime.Line is not {} Line||Line.Points!=Points){
            Line=new(Points);
            if(!Roster.SetGeneratedMesh(Entity,in Transform,Line.Strips.Mesh,Host,ref State)){return;}
            Runtime.Line=Line;
        }else if((World.M41-Runtime.Previous.M41).TryToSingle(out var R)&&(World.M42-Runtime.Previous.M42).TryToSingle(out var U)&&(World.M43-Runtime.Previous.M43).TryToSingle(out var F)){
            Moved=new(R,U,F);
        }
        Runtime.Previous=World;
        Line.Advance(Moved,Math.Clamp(State.FrameDeltaSeconds,0f,0.1f),in Trail);
        Line.Write(in ToLocal,in Trail);
        Roster.SetGeneratedVertices(Entity,Line.Strips.Vertices,Renderer);
    }
}
