using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIGameEngine.Authoring.Dcc;

public readonly record struct DccFixedMicroMeters3(long X,long Y,long Z) {
    public static DccFixedMicroMeters3 FromKilometers(double XKm,double YKm,double ZKm)=>new((long)Math.Round(XKm*1_000_000_000.0),(long)Math.Round(YKm*1_000_000_000.0),(long)Math.Round(ZKm*1_000_000_000.0));
}

public sealed record DccScaleGuidance(double CameraSpeedMetersPerSec,double GridStepMeters,double BrushRadiusMeters);

public sealed class DccUniverseWorkFrame {
    private const double MicroMetersPerMeter=1_000_000.0;

    public DccFixedMicroMeters3 LocalOrigin { get; }

    public DccUniverseWorkFrame(DccFixedMicroMeters3 LocalOrigin){
        this.LocalOrigin=LocalOrigin;
    }

    public Vector3 ToLocalMeters(DccFixedMicroMeters3 WorldPosition){
        var Dx=(WorldPosition.X-this.LocalOrigin.X)/MicroMetersPerMeter;
        var Dy=(WorldPosition.Y-this.LocalOrigin.Y)/MicroMetersPerMeter;
        var Dz=(WorldPosition.Z-this.LocalOrigin.Z)/MicroMetersPerMeter;
        return new Vector3((float)Dx,(float)Dy,(float)Dz);
    }

    public DccFixedMicroMeters3 ToWorldPosition(Vector3 LocalMeters){
        var Dx=(long)Math.Round(LocalMeters.X*MicroMetersPerMeter);
        var Dy=(long)Math.Round(LocalMeters.Y*MicroMetersPerMeter);
        var Dz=(long)Math.Round(LocalMeters.Z*MicroMetersPerMeter);
        return new DccFixedMicroMeters3(this.LocalOrigin.X+Dx,this.LocalOrigin.Y+Dy,this.LocalOrigin.Z+Dz);
    }

    public static DccScaleGuidance ComputeScaleGuidance(double FocusDistanceMeters){
        var Distance=Math.Max(FocusDistanceMeters,0.001);
        var Power=Math.Floor(Math.Log10(Distance));
        var GridStep=Math.Pow(10.0,Power-1.0);
        var CameraSpeed=Distance*1.5;
        var BrushRadius=Distance*0.08;
        return new DccScaleGuidance(CameraSpeed,GridStep,BrushRadius);
    }
}

public sealed record DccSculptStroke(DccElementId TargetId,Vector3 NormalizedCenter,float NormalizedRadius,float Strength,bool Subtract);

file sealed class Vector3JsonConverter:JsonConverter<Vector3> {
    public override Vector3 Read(ref Utf8JsonReader Reader,Type TypeToConvert,JsonSerializerOptions Options){
        if(Reader.TokenType!=JsonTokenType.StartArray){
            throw new JsonException("Expected Vector3 JSON array.");
        }
        Reader.Read();
        var X=Reader.GetSingle();
        Reader.Read();
        var Y=Reader.GetSingle();
        Reader.Read();
        var Z=Reader.GetSingle();
        Reader.Read();
        if(Reader.TokenType!=JsonTokenType.EndArray){
            throw new JsonException("Expected end of Vector3 JSON array.");
        }
        return new Vector3(X,Y,Z);
    }

    public override void Write(Utf8JsonWriter Writer,Vector3 Value,JsonSerializerOptions Options){
        Writer.WriteStartArray();
        Writer.WriteNumberValue(Value.X);
        Writer.WriteNumberValue(Value.Y);
        Writer.WriteNumberValue(Value.Z);
        Writer.WriteEndArray();
    }
}

public sealed class DccSculptLayer {
    private static readonly JsonSerializerOptions JsonOptions=CreateJsonOptions();

    public List<DccSculptStroke> Strokes { get; set; }=[];

    public DccSdfNode ApplyToSdf(DccSdfNode BaseSdf,Vector3 BoundsMin,Vector3 BoundsMax){
        ArgumentNullException.ThrowIfNull(BaseSdf);
        var Size=BoundsMax-BoundsMin;
        var MinExtent=MathF.Max(MathF.Min(Size.X,MathF.Min(Size.Y,Size.Z)),1e-4f);
        var Current=BaseSdf;
        foreach(var Stroke in this.Strokes){
            var Center=BoundsMin+new Vector3(
                Stroke.NormalizedCenter.X*Size.X,
                Stroke.NormalizedCenter.Y*Size.Y,
                Stroke.NormalizedCenter.Z*Size.Z);
            var Radius=MathF.Max(Stroke.NormalizedRadius*MinExtent*Math.Clamp(Stroke.Strength,0.05f,2f),1e-4f);
            var Brush=DccSdfNode.Sphere(Center,Radius);
            if(Stroke.Subtract){
                Current=DccSdfNode.Subtract(Current,Brush);
            }else{
                Current=DccSdfNode.SmoothUnion(Current,Brush,Radius*0.35f);
            }
        }
        return Current;
    }

    public string ToJson()=>JsonSerializer.Serialize(this,JsonOptions);

    public static DccSculptLayer ReadJson(string Json){
        var Layer=JsonSerializer.Deserialize<DccSculptLayer>(Json,JsonOptions);
        if(Layer is null){
            throw new InvalidDataException("Sculpt layer JSON is invalid.");
        }
        return Layer;
    }

    private static JsonSerializerOptions CreateJsonOptions(){
        var Options=new JsonSerializerOptions{
            PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
            WriteIndented=true
        };
        Options.Converters.Add(new Vector3JsonConverter());
        return Options;
    }
}
