using System.Numerics;
namespace AIGameEngine.Studio;
[Flags]
internal enum FlightKeys{
    None=0,Forward=1,Back=2,Left=4,Right=8,Up=16,Down=32,Fast=64,
}
internal static class CameraFlight{
    internal static Vector3 Step(FlightKeys Keys,float Yaw,float Seconds,float Speed){
        float Axis(FlightKeys Positive,FlightKeys Negative){
            var 値=0f;
            if((Keys&Positive)!=0){
                値+=1;
            }
            if((Keys&Negative)!=0){
                値-=1;
            }
            return 値;
        }
        var Local=new Vector3(Axis(FlightKeys.Right,FlightKeys.Left),Axis(FlightKeys.Up,FlightKeys.Down),Axis(FlightKeys.Forward,FlightKeys.Back));
        if(Local==Vector3.Zero){return Vector3.Zero;}
        var World=Vector3.Transform(Vector3.Normalize(Local),Quaternion.CreateFromAxisAngle(Vector3.UnitY,Yaw));
        float 前の値=Speed*Math.Clamp(Seconds,0,.05f);
        float 選んだ値;
        if((Keys&FlightKeys.Fast)!=0){
            選んだ値=3;
        }else{
            選んだ値=1;
        }
        return World*(前の値*選んだ値);
    }
}
