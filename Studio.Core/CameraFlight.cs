using System.Numerics;

namespace AIGameEngine.Studio;

[Flags]
internal enum FlightKeys{
    None=0,Forward=1,Back=2,Left=4,Right=8,Up=16,Down=32,Fast=64,
}

internal static class CameraFlight{
    internal static Vector3 Step(FlightKeys Keys,float Yaw,float Seconds,float Speed){
        float Axis(FlightKeys Positive,FlightKeys Negative)=>
            ((Keys&Positive)!=0?1:0)-((Keys&Negative)!=0?1:0);
        var Local=new Vector3(Axis(FlightKeys.Right,FlightKeys.Left),Axis(FlightKeys.Up,FlightKeys.Down),Axis(FlightKeys.Forward,FlightKeys.Back));
        if(Local==Vector3.Zero){return Vector3.Zero;}
        var World=Vector3.Transform(Vector3.Normalize(Local),Quaternion.CreateFromAxisAngle(Vector3.UnitY,Yaw));
        return World*(Speed*Math.Clamp(Seconds,0,.05f)*((Keys&FlightKeys.Fast)!=0?3:1));
    }
}
