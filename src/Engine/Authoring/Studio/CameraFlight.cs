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
