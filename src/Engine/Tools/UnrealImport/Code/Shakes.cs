using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>目の揺れ（CameraShake の Blueprint）を、値の表に直す。</summary>
internal static class Shakes{
    internal static bool Is(BlueprintCode Code)=>Code.Chain().Any(static Item=>Item.ParentPath.Contains("CameraShake",StringComparison.Ordinal));
    internal static void Write(StringBuilder Text,IEnumerable<BlueprintCode> Items,Action<string> Miss){
        Text.Append("internal static class 揺れの表{\n    internal static readonly Dictionary<string,揺れの形> 全部=new(StringComparer.Ordinal){\n");
        foreach(var Item in Items){
            if(Shape(Item) is {} Found){Text.Append("        [").Append(Names.Quote(Item.Package)).Append("]=").Append(Found).Append(",\n");}else{Miss(T("目の揺れの形：","Camera shake pattern: ","Patrón de sacudida de cámara: ","镜头晃动的形式：","카메라 흔들림 형태: ")+Item.Package);}
        }
        Text.Append("    };\n}\n");
    }
    private static string Float(double Value)=>Value.ToString("R",CultureInfo.InvariantCulture)+"f";
    private static string Word(bool Value){
        if(Value){return "true";}
        return "false";
    }
    private static string? Shape(BlueprintCode Code){
        if(Code.Defaults is not {} Defaults){return null;}
        var Pattern=Defaults.Children.Find(static Item=>Item.Name=="RootShakePattern");
        var Axes=new StringBuilder();
        void Axis(double Amplitude,double Frequency,bool Noise,bool Shift){
            if(Axes.Length>0){Axes.Append(',');}
            Axes.Append('(').Append(Float(Amplitude)).Append(',').Append(Float(Frequency)).Append(',').Append(Word(Noise)).Append(',').Append(Word(Shift)).Append(')');
        }
        string Result(double Length,double In,double Out,bool Multiply)=>"new(){ 長さ="+Float(Length)+",入り="+Float(In)+",出="+Float(Out)+",一つだけ="+Word(UnrealText.Bool(Defaults.Get("bSingleInstance"),false))+",掛け合わせる="+Word(Multiply)+",値=["+Axes+"] }";
        if(Pattern?.Class.EndsWith(".PerlinNoiseCameraShakePattern",StringComparison.Ordinal)??false){
            double Number(string Name,double Default)=>UnrealText.Number(Pattern.Get(Name),Default);
            void Noise(string Name,double Amplitude,double Frequency,double Default){
                var Row=UnrealText.Struct(Pattern.Get(Name));
                Axis(UnrealText.Number(Row.GetValueOrDefault("Amplitude"),Default)*Amplitude,UnrealText.Number(Row.GetValueOrDefault("Frequency"),1)*Frequency,true,true);
            }
            foreach(var Name in new[]{"X","Y","Z"}){Noise(Name,Number("LocationAmplitudeMultiplier",1),Number("LocationFrequencyMultiplier",1),1);}
            foreach(var Name in new[]{"Pitch","Yaw","Roll"}){Noise(Name,Number("RotationAmplitudeMultiplier",0),Number("RotationFrequencyMultiplier",1),1);}
            Noise("FOV",1,1,0);
            return Result(Number("Duration",1),Number("BlendInTime",0.2),Number("BlendOutTime",0.2),true);
        }
        if(Pattern is not null&&!Pattern.Class.EndsWith(".LegacyCameraShakePattern",StringComparison.Ordinal)){return null;}
        void Wave(string? Value){
            var Row=UnrealText.Struct(Value);
            Axis(UnrealText.Number(Row.GetValueOrDefault("Amplitude"),0),UnrealText.Number(Row.GetValueOrDefault("Frequency"),0),Row.GetValueOrDefault("Waveform")=="PerlinNoise",(Row.GetValueOrDefault("InitialOffset")??"EOO_OffsetRandom")=="EOO_OffsetRandom");
        }
        var (Place,Turn)=(UnrealText.Struct(Defaults.Get("LocOscillation")),UnrealText.Struct(Defaults.Get("RotOscillation")));
        foreach(var Name in new[]{"X","Y","Z"}){Wave(Place.GetValueOrDefault(Name));}
        foreach(var Name in new[]{"Pitch","Yaw","Roll"}){Wave(Turn.GetValueOrDefault(Name));}
        Wave(Defaults.Get("FOVOscillation"));
        return Result(UnrealText.Number(Defaults.Get("OscillationDuration"),0),UnrealText.Number(Defaults.Get("OscillationBlendInTime"),0.1),UnrealText.Number(Defaults.Get("OscillationBlendOutTime"),0.2),false);
    }
}
