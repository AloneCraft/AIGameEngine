using System.Numerics;

namespace AIGameEngine.Studio;

[Flags]
internal enum FlightKeys{
    None=0,Forward=1,Back=2,Left=4,Right=8,Up=16,Down=32,Fast=64,
}

internal static class CameraFlight{
    internal static Vector3 Step(FlightKeys Keys,float Yaw,float Seconds,float Speed)=>
        Step(Keys,Yaw,0,Seconds,Speed);

    /// <summary>視点の向き（<paramref name="Yaw"/>・<paramref name="Pitch"/>）を基準にカメラを移動する。</summary>
    internal static Vector3 Step(FlightKeys Keys,float Yaw,float Pitch,float Seconds,float Speed){
        float Axis(FlightKeys Positive,FlightKeys Negative)=>
            ((Keys&Positive)!=0?1:0)-((Keys&Negative)!=0?1:0);
        var Local=new Vector3(Axis(FlightKeys.Right,FlightKeys.Left),Axis(FlightKeys.Up,FlightKeys.Down),Axis(FlightKeys.Forward,FlightKeys.Back));
        if(Local==Vector3.Zero){return Vector3.Zero;}
        var Sin=MathF.Sin(Yaw);var Cos=MathF.Cos(Yaw);
        var Tilt=MathF.Cos(Pitch);var Tip=MathF.Sin(Pitch);
        var Right=new Vector3(Cos,0,-Sin);
        var Forward=new Vector3(Sin*Tilt,-Tip,Cos*Tilt);
        var World=Right*Local.X+Vector3.UnitY*Local.Y+Forward*Local.Z;
        if(World.LengthSquared()<1e-8f){return Vector3.Zero;}
        return Vector3.Normalize(World)*(Speed*Math.Clamp(Seconds,0,.05f)*((Keys&FlightKeys.Fast)!=0?3:1));
    }
}

/// <summary>
/// UE5 ビューポート準拠の加速・慣性つき移動状態。
/// キーを押し続けると速度が滑らかに上がり、離すと短い慣性で減速する。
/// </summary>
internal struct FlightMomentum{
    private const float MaxAccelerationSeconds=1.4f;
    private const float MaxAccelerationMultiplier=5.5f;
    private const float FastMultiplier=3f;
    private const float ReleaseDamping=14f;
    private const float StopThreshold=0.01f;

    internal Vector3 Velocity;
    internal float HeldSeconds;
    private Vector3 LastDirection;

    internal readonly bool IsMoving=>this.Velocity.LengthSquared()>StopThreshold*StopThreshold;

    internal void Reset(){
        this.Velocity=Vector3.Zero;
        this.HeldSeconds=0;
        this.LastDirection=Vector3.Zero;
    }

    internal Vector3 Step(FlightKeys Keys,float Yaw,float Pitch,float Seconds,float BaseSpeed){
        var Dt=Math.Clamp(Seconds,0,.05f);
        if(Dt<=0){return Vector3.Zero;}
        float Axis(FlightKeys Positive,FlightKeys Negative)=>
            ((Keys&Positive)!=0?1:0)-((Keys&Negative)!=0?1:0);
        var Local=new Vector3(Axis(FlightKeys.Right,FlightKeys.Left),Axis(FlightKeys.Up,FlightKeys.Down),Axis(FlightKeys.Forward,FlightKeys.Back));
        if(Local!=Vector3.Zero){
            var Sin=MathF.Sin(Yaw);var Cos=MathF.Cos(Yaw);
            var Tilt=MathF.Cos(Pitch);var Tip=MathF.Sin(Pitch);
            var Right=new Vector3(Cos,0,-Sin);
            var Forward=new Vector3(Sin*Tilt,-Tip,Cos*Tilt);
            var World=Right*Local.X+Vector3.UnitY*Local.Y+Forward*Local.Z;
            if(World.LengthSquared()>=1e-8f){
                var Dir=Vector3.Normalize(World);
                // 反対方向へ切り替えたときだけ加速をリセットし、自然な旋回は加速を維持する。
                if(this.LastDirection!=Vector3.Zero&&Vector3.Dot(Dir,this.LastDirection)<-0.2f){
                    this.HeldSeconds=0;
                }
                this.LastDirection=Dir;
                this.HeldSeconds=MathF.Min(MaxAccelerationSeconds,this.HeldSeconds+Dt);
                var Ratio=this.HeldSeconds/MaxAccelerationSeconds;
                var Curve=Ratio*Ratio*(3f-2f*Ratio);
                var Ramp=1f+(MaxAccelerationMultiplier-1f)*Curve;
                var TargetSpeed=BaseSpeed*Ramp*((Keys&FlightKeys.Fast)!=0?FastMultiplier:1f);
                var TargetVelocity=Dir*TargetSpeed;
                // 加速時は機敏に立ち上がりつつ、連続移動で UE5 のようにぐっと伸びる。
                var Blend=1f-MathF.Exp(-10f*Dt);
                this.Velocity=Vector3.Lerp(this.Velocity,TargetVelocity,Blend);
                return this.Velocity*Dt;
            }
        }
        this.HeldSeconds=0;
        this.LastDirection=Vector3.Zero;
        if(!this.IsMoving){
            this.Velocity=Vector3.Zero;
            return Vector3.Zero;
        }
        this.Velocity*=MathF.Exp(-ReleaseDamping*Dt);
        if(!this.IsMoving){
            this.Velocity=Vector3.Zero;
            return Vector3.Zero;
        }
        return this.Velocity*Dt;
    }
}
