using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 煙と炎の箱。箱の中を細かいマスに分け、空気の流れを GPU で計算する。中に置いた <see cref="GasEmitter"/> が煙と熱を足し、<see cref="SoftCollider"/> が押しのける。
/// 箱の中心は Entity の場所。底は床として空気を通さず、ほかの面からは外へ抜ける。見た目だけで、ゲームの状態には影響しない。
/// </summary>
/// <name ja="煙と炎の箱" en="Gas volume" es="Volumen de gas" zh="气体体积" ko="가스 볼륨"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,33)]
public struct GasVolume(){
    /// <summary>箱の大きさ（m）。</summary>
    /// <summary xml:lang="en">Size of the box (m).</summary>
    /// <summary xml:lang="es">Tamaño de la caja (m).</summary>
    /// <summary xml:lang="zh">箱体大小（m）。</summary>
    /// <summary xml:lang="ko">상자 크기(m).</summary>
    /// <name ja="大きさ" en="Size" es="Tamaño" zh="大小" ko="크기"/>
    public Vector3 Size=new(3f,5f,3f);
    /// <summary>いちばん長い辺のマスの数。計算の重さは、この 3 乗で増える。</summary>
    /// <summary xml:lang="en">Number of cells along the longest side. The computation cost grows with its cube.</summary>
    /// <summary xml:lang="es">Número de celdas en el lado más largo. El coste de cálculo crece con su cubo.</summary>
    /// <summary xml:lang="zh">最长边上的格子数。计算量按其 3 次方增长。</summary>
    /// <summary xml:lang="ko">가장 긴 변의 칸 수. 계산량은 이 값의 세제곱으로 늘어납니다.</summary>
    /// <name ja="解像度" en="Resolution" es="Resolución" zh="分辨率" ko="해상도"/>
    public int Resolution=112;
    /// <summary>熱い空気が浮き上がる強さと、煙が沈む強さ（m/s²）。</summary>
    /// <summary xml:lang="en">Strength with which hot air rises and smoke sinks (m/s²).</summary>
    /// <summary xml:lang="es">Fuerza con la que sube el aire caliente y baja el humo (m/s²).</summary>
    /// <summary xml:lang="zh">热空气上升和烟下沉的强度（m/s²）。</summary>
    /// <summary xml:lang="ko">뜨거운 공기가 떠오르고 연기가 가라앉는 강도(m/s²).</summary>
    /// <name ja="浮力" en="Buoyancy" es="Flotabilidad" zh="浮力" ko="부력"/>
    public float Buoyancy=9f;
    /// <name ja="煙の重さ" en="Smoke weight" es="Peso del humo" zh="烟重量" ko="연기 무게"/>
    public float SmokeWeight=0.4f;
    /// <summary>細かい渦を戻す強さ。</summary>
    /// <summary xml:lang="en">Strength of restoring fine eddies.</summary>
    /// <summary xml:lang="es">Fuerza con la que se recuperan los pequeños remolinos.</summary>
    /// <summary xml:lang="zh">恢复细小涡旋的强度。</summary>
    /// <summary xml:lang="ko">작은 소용돌이를 되살리는 강도.</summary>
    /// <name ja="渦の強さ" en="Swirl" es="Remolino" zh="涡旋强度" ko="소용돌이 강도"/>
    public float Swirl=1.2f;
    /// <summary>煙が消える速さと、冷める速さ（1 秒あたり）。</summary>
    /// <summary xml:lang="en">Speed at which smoke fades and at which it cools (per second).</summary>
    /// <summary xml:lang="es">Velocidad a la que se disipa el humo y a la que se enfría (por segundo).</summary>
    /// <summary xml:lang="zh">烟消散的速度和冷却的速度（每秒）。</summary>
    /// <summary xml:lang="ko">연기가 사라지는 속도와 식는 속도(초당).</summary>
    /// <name ja="煙が消える速さ" en="Smoke fading" es="Disipación del humo" zh="烟消散速度" ko="연기 소멸 속도"/>
    public float Fading=0.35f;
    /// <name ja="冷める速さ" en="Cooling" es="Enfriamiento" zh="冷却速度" ko="냉각 속도"/>
    public float Cooling=1.3f;
    /// <summary>煙の色と濃さ（1 m あたり）。</summary>
    /// <summary xml:lang="en">Color and density of the smoke (per 1 m).</summary>
    /// <summary xml:lang="es">Color y densidad del humo (por 1 m).</summary>
    /// <summary xml:lang="zh">烟的颜色和浓度（每 1 m）。</summary>
    /// <summary xml:lang="ko">연기의 색과 농도(1 m당).</summary>
    /// <name ja="煙の色" en="Smoke color" es="Color del humo" zh="烟颜色" ko="연기 색"/>
    public Vector3 Color=new(0.35f,0.34f,0.33f);
    /// <name ja="煙の濃さ" en="Smoke density" es="Densidad del humo" zh="烟浓度" ko="연기 농도"/>
    public float Thickness=7f;
    /// <summary>炎の明るさ。0 なら光らない。</summary>
    /// <summary xml:lang="en">Brightness of the flames. 0 means no glow.</summary>
    /// <summary xml:lang="es">Brillo de las llamas. Con 0 no brillan.</summary>
    /// <summary xml:lang="zh">火焰亮度。为 0 时不发光。</summary>
    /// <summary xml:lang="ko">불꽃의 밝기. 0이면 빛나지 않습니다.</summary>
    /// <name ja="炎の明るさ" en="Fire brightness" es="Brillo del fuego" zh="火焰亮度" ko="불꽃 밝기"/>
    public float FireBrightness=30000f;
    /// <summary>箱の中を吹く風（箱から見た R と F、m/s）。</summary>
    /// <summary xml:lang="en">Wind blowing inside the box (R and F as seen from the box, m/s).</summary>
    /// <summary xml:lang="es">Viento que sopla dentro de la caja (R y F vistos desde la caja, m/s).</summary>
    /// <summary xml:lang="zh">箱内吹的风（以箱体为基准的 R 和 F，m/s）。</summary>
    /// <summary xml:lang="ko">상자 안에 부는 바람(상자 기준 R과 F, m/s).</summary>
    /// <name ja="風 R" en="Wind R" es="Viento R" zh="风 R" ko="바람 R"/>
    public float WindR=0f;
    /// <name ja="風 F" en="Wind F" es="Viento F" zh="风 F" ko="바람 F"/>
    public float WindF=0f;
}
public struct GasVolumeRuntime:IRuntimeComponent<GasVolume>{
    internal ulong Serial;
}
/// <summary>煙と熱が出る所。いちばん近い <see cref="GasVolume"/> でなく、場所が中に入っている箱のすべてに効く。</summary>
/// <name ja="煙の発生源" en="Gas emitter" es="Emisor de gas" zh="气体发射器" ko="가스 이미터"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,34)]
public struct GasEmitter(){
    /// <name ja="放出する" en="Emitting" es="Emitiendo" zh="发射中" ko="방출"/>
    public bool Emitting=true;
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반지름"/>
    public float Radius=0.25f;
    /// <summary>1 秒に足す煙と熱の量。</summary>
    /// <summary xml:lang="en">Amount of smoke and heat added per second.</summary>
    /// <summary xml:lang="es">Cantidad de humo y calor añadida por segundo.</summary>
    /// <summary xml:lang="zh">每秒添加的烟和热量。</summary>
    /// <summary xml:lang="ko">1초에 더하는 연기와 열의 양.</summary>
    /// <name ja="煙の量" en="Smoke" es="Humo" zh="烟量" ko="연기량"/>
    public float Smoke=4f;
    /// <name ja="熱の量" en="Heat" es="Calor" zh="热量" ko="열량"/>
    public float Heat=6f;
    /// <summary>+U の向きへ吹き出す速さ（m/s）。</summary>
    /// <summary xml:lang="en">Speed of emission toward +U (m/s).</summary>
    /// <summary xml:lang="es">Velocidad de expulsión hacia +U (m/s).</summary>
    /// <summary xml:lang="zh">向 +U 方向喷出的速度（m/s）。</summary>
    /// <summary xml:lang="ko">+U 방향으로 뿜어내는 속도(m/s).</summary>
    /// <name ja="吹き出す速さ" en="Emission speed" es="Velocidad de emisión" zh="喷出速度" ko="분출 속도"/>
    public float Speed=1.5f;
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(GpuEffectsBegin))]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
public struct GasEmitterCollect:ISystem{
    public void Update(Entity Entity,in GasEmitter Emitter,GpuEffectCollector Collector,EngineHost Host,ref State State){
        if(!Emitter.Emitting||!(Emitter.Radius>0f)||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){return;}
        var Up=new Vector3(View.M21,View.M22,View.M23);
        Collector.GasEmitters.Add((View,Emitter,Up.LengthSquared()>1e-12f?Vector3.Normalize(Up)*Emitter.Speed:Vector3.Zero));
    }
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(GasEmitterCollect))]
[RunsAfter(typeof(SoftBodiesCollect))]
public struct GasVolumeUpdate:ISystem{
    public void Update(Entity Entity,in GasVolume Volume,ref GasVolumeRuntime Runtime,GpuEffectCollector Collector,SoftBodies Bodies,EngineHost Host,ref State State){
        if(Host.Renderer is null||!(Volume.Size.X>0f)||!(Volume.Size.Y>0f)||!(Volume.Size.Z>0f)
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success
            ||!Matrix4x4.Invert(View,out var ToVolume)){return;}
        var Size=Volume.Size;
        var Cell=MathF.Max(Size.X,MathF.Max(Size.Y,Size.Z))/Math.Clamp(Volume.Resolution,8,256);
        // マスの数の上限を超える箱は、全体を粗くする。
        var Wanted=Size.X*Size.Y*Size.Z/(Cell*Cell*Cell);
        if(Wanted>StageGasVolume.MaximumCells*0.9f){Cell*=MathF.Cbrt(Wanted/(StageGasVolume.MaximumCells*0.9f));}
        int Cells(float Length)=>Math.Max((int)(Length/Cell),4);
        List<StageGasSource>Sources=[];
        void Add(Vector3 Local,float Radius,Vector4 Amounts,Vector3 Velocity){
            var Reach=Vector3.Abs(Local)-Size*0.5f;
            if(Sources.Count<StageGasVolume.MaximumSources&&Reach.X<Radius&&Reach.Y<Radius&&Reach.Z<Radius){
                Sources.Add(new(){PositionAndRadius=new(Local/Size+new Vector3(0.5f),Radius/Size.Y),Amounts=Amounts,Velocity=new(Velocity,0f)});
            }
        }
        foreach(var (Place,Emitter,Velocity) in Collector.GasEmitters){
            Add(Vector3.Transform(Place.Translation,ToVolume),Emitter.Radius,new(Emitter.Smoke,Emitter.Heat,0f,0f),Vector3.TransformNormal(Velocity,ToVolume));
        }
        foreach(var Body in Bodies.Bodies){
            // カプセルは、並べた球で表す。
            var Length=Vector3.Distance(Body.Start,Body.End);
            var Balls=Math.Clamp((int)MathF.Ceiling(Length/MathF.Max(Body.Radius,1e-3f)),0,3);
            for(var Ball=0;Ball<=Balls;Ball++){
                var Center=Balls==0?Body.Start:Vector3.Lerp(Body.Start,Body.End,Ball/(float)Balls);
                Add(Vector3.Transform(Center,ToVolume),Body.Radius,new(0f,0f,1f,0f),Vector3.TransformNormal(Body.Velocity,ToVolume));
            }
        }
        Runtime.Serial++;
        Collector.Add(new StageGasVolume(GpuEffectCollector.KeyOf(Entity,1u),Cells(Size.X),Cells(Size.Y),Cells(Size.Z),Runtime.Serial,Matrix4x4.CreateScale(Size)*View,Size,Math.Clamp(State.FrameDeltaSeconds,0f,1f/30f),
            new(Volume.Buoyancy,Volume.SmokeWeight,Volume.Swirl,MathF.Max(Volume.Fading,0f)),new(Volume.Color,MathF.Max(Volume.Thickness,0f)),
            new(MathF.Max(Volume.FireBrightness,0f),MathF.Max(Volume.Cooling,0f),Volume.WindR,Volume.WindF),[.. Sources]));
    }
}
