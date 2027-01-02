using System.Numerics;
using AIGameEngine.Authoring;
using AIGameEngine.Entities;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Animation;
namespace AIGameEngine.Runtime.Windows;
/// <summary>
/// 布・水面・煙を押しのける丸い形。物理の <c>Collider</c> とは別で、見た目の計算だけが使う。物理の物を布や水にも効かせるときは、両方を付ける。
/// <see cref="HalfHeight"/> が 0 なら球、正なら +U に沿ったカプセル。
/// </summary>
/// <name ja="やわらかい当たり形状" en="Soft collider" es="Colisionador blando" zh="软体碰撞体" ko="소프트 콜라이더"/>
[SceneComponentOrder(SceneComponentCategory.Rendering,12)]
public struct SoftCollider(){
    /// <name ja="半径" en="Radius" es="Radio" zh="半径" ko="반지름"/>
    public float Radius=0.5f;
    /// <name ja="半分の高さ" en="Half height" es="Media altura" zh="半高" ko="절반 높이"/>
    public float HalfHeight=0f;
}
public struct SoftColliderRuntime:IRuntimeComponent<SoftCollider>{
    internal FixedAffineTransform Previous;
    internal bool HasPrevious;
}
/// <summary>このフレームの <see cref="SoftCollider"/> の一覧。場所はカメラを原点とする描画の座標。</summary>
[EngineService]
public sealed class SoftBodies{
    /// <param name="Velocity">世界の向きでの速さ（m/s）。</param>
    internal readonly record struct Body(Vector3 Start,Vector3 End,float Radius,Vector3 Velocity);
    internal readonly List<Body>Bodies=[];
    /// <summary>物を <paramref name="ToLocal"/> の座標へ移した一覧を作る。</summary>
    internal void In(in Matrix4x4 ToLocal,List<Body>Result){
        Result.Clear();
        foreach(var Body in this.Bodies){
            Result.Add(new(Vector3.Transform(Body.Start,ToLocal),Vector3.Transform(Body.End,ToLocal),Body.Radius,Vector3.TransformNormal(Body.Velocity,ToLocal)));
        }
    }
    internal static Vector3 Nearest(in Body Body,Vector3 Point){
        var Along=Body.End-Body.Start;
        var Squared=Along.LengthSquared();
        return Squared<1e-12f?Body.Start:Body.Start+Along*Math.Clamp(Vector3.Dot(Point-Body.Start,Along)/Squared,0f,1f);
    }
}
[SystemPhase(SystemPhase.Presentation)]
public struct SoftBodiesBegin:IWorldSystem{
    public void Update(SoftBodies Bodies,ref State State)=>Bodies.Bodies.Clear();
}
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(SoftBodiesBegin))]
[RunsAfter(typeof(CameraOriginSync))]
[RunsAfter(typeof(JointAttachmentUpdate))]
public struct SoftBodiesCollect:ISystem{
    public void Update(Entity Entity,in SoftCollider Collider,ref SoftColliderRuntime Runtime,SoftBodies Bodies,EngineHost Host,ref State State){
        if(!(Collider.Radius>0f)||RuntimeWorldTransform.TryResolveWorld(Entity,State.World,out FixedAffineTransform World,out _)!=FixedTransformResolveStatus.Success
            ||RuntimeWorldTransform.TryGetCameraRelativeMatrix(Entity,State.World,Host,out var View,out _)!=FixedTransformStatus.Success){return;}
        var Velocity=Vector3.Zero;
        if(Runtime.HasPrevious&&State.FrameDeltaSeconds>1e-5f&&(World.M41-Runtime.Previous.M41).TryToSingle(out var R)&&(World.M42-Runtime.Previous.M42).TryToSingle(out var U)&&(World.M43-Runtime.Previous.M43).TryToSingle(out var F)){
            Velocity=new Vector3(R,U,F)/State.FrameDeltaSeconds;
            // 瞬間移動した物には、速さが無いとみなす。
            if(Velocity.LengthSquared()>1e4f){Velocity=Vector3.Zero;}
        }
        Runtime.Previous=World;
        Runtime.HasPrevious=true;
        var Up=new Vector3(View.M21,View.M22,View.M23)*MathF.Max(Collider.HalfHeight,0f);
        var Size=MathF.Max(new Vector3(View.M11,View.M12,View.M13).Length(),new Vector3(View.M31,View.M32,View.M33).Length());
        Bodies.Bodies.Add(new(View.Translation-Up,View.Translation+Up,Collider.Radius*Size,Velocity));
    }
}
