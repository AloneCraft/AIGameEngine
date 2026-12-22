using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

/// <summary>
/// 回転を R・U・F の角度（1 = 1 回転）で見せる。四元数で保存された回転は表示用に変換し、変えたときだけ角度で書く。
/// </summary>
public static class RotationValue {
    public const string TypeName="LogicalQuaternion";
    private const string Euler="EulerRuf";
    private static readonly string[] Axes=["R","U","F"];

    public static string[] Read(JsonNode? Value){
        if(Value?[Euler] is JsonObject Angles){
            return Axes.Select(Axis=>Angles[Axis]?.ToJsonString()??"0").ToArray();
        }
        if(Value is not JsonObject Quaternion||Quaternion["W"]==null){return ["0","0","0"];}
        double Part(string Name)=>double.TryParse(Quaternion[Name]?.ToJsonString(),System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,out var Number)?Number:0;
        var (X,Y,Z,W)=(Part("R"),Part("U"),Part("F"),Part("W"));
        var Length=Math.Sqrt(X*X+Y*Y+Z*Z+W*W);
        if(Length==0){return ["0","0","0"];}
        (X,Y,Z,W)=(X/Length,Y/Length,Z/Length,W/Length);
        // 実行側と同じく、F、R、U の順に回す（CreateFromYawPitchRoll(U,R,F)）。
        var Sine=Math.Clamp(2*(W*X-Y*Z),-1,1);
        double Pitch=Math.Asin(Sine),Yaw,Roll;
        if(Math.Abs(Sine)>.9999995){
            // 真上と真下では U と F が同じ軸になるため、U にまとめる。
            Yaw=Math.Atan2(-2*(X*Z-W*Y),1-2*(Y*Y+Z*Z));
            Roll=0;
        }else{
            Yaw=Math.Atan2(2*(X*Z+W*Y),1-2*(X*X+Y*Y));
            Roll=Math.Atan2(2*(X*Y+W*Z),1-2*(X*X+Z*Z));
        }
        return new[]{Pitch,Yaw,Roll}.Select(Angle=>NumberInput.Shorten(
            ((decimal)(Angle/Math.Tau)).ToString(System.Globalization.CultureInfo.InvariantCulture),7)).ToArray();
    }

    public static JsonNode Write(string[] Turns)=>new JsonObject{[Euler]=new JsonObject(
        Axes.Select((Axis,Index)=>KeyValuePair.Create(Axis,JsonNode.Parse(Turns[Index]))))};
}
