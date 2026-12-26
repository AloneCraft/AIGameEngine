using System.Text.Json;
using CSharpGameEngine.Numerics;
namespace CSharpGameEngine.Runtime.Behaviour;
public enum SequenceProperty:byte { Position,Rotation,Scale,Color,Emissive,Light,Fov,Morph,Visible,Clip,Camera,Event,Effect }
/// <summary>ある時刻の値。数の項目は <see cref="Number"/>、名前の項目は <see cref="Text"/>。</summary>
public readonly record struct SequenceValue(Logical.Vector3 Number,string?Text);
/// <summary>読み込んだ時間割。</summary>
public sealed class SequenceAsset {
    private enum Ease:byte { Linear,Smooth,In,Out,Step }
    private readonly record struct Key(LogicalScalar Time,SequenceValue Value,Ease Ease);
    private sealed record Track(string Node,SequenceProperty Property,Key[]Keys);
    private readonly Track[]Tracks;
    public LogicalScalar Length { get; }
    private SequenceAsset(LogicalScalar Length,Track[]Tracks){ this.Length=Length;this.Tracks=Tracks; }
    public static SequenceAsset Parse(string Json){
        try{
            using var Document=JsonDocument.Parse(Json);
            var Root=Document.RootElement;
            var Length=Number(Root.GetProperty("length"));
            if(Length<=LogicalScalar.Zero){ throw new InvalidDataException("The length of a sequence must be greater than 0."); }
            return new(Length,[.. Root.GetProperty("tracks").EnumerateArray().Select(static Item=>ReadTrack(Item))]);
        }
        catch(Exception Failure) when(Failure is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){ throw new InvalidDataException("The sequence is not valid: "+Failure.Message); }
    }
    private static Track ReadTrack(JsonElement Source){
        var Name=Source.GetProperty("property").GetString();
        if(!Enum.TryParse<SequenceProperty>(Name,true,out var Property)||!Enum.IsDefined(Property)){ throw new InvalidDataException($"A sequence track has the unknown property '{Name}'."); }
        var Named=Property is SequenceProperty.Clip or SequenceProperty.Camera or SequenceProperty.Event;
        Key[]Keys=[.. Source.GetProperty("keys").EnumerateArray().Select(Item=>ReadKey(Item,Property,Named))];
        if(Keys.Length==0){ throw new InvalidDataException($"The sequence track '{Name}' has no key."); }
        for(var Index=1;Index<Keys.Length;Index++){
            if(Keys[Index].Time<=Keys[Index-1].Time){ throw new InvalidDataException($"The keys of the sequence track '{Name}' must be in order of time."); }
        }
        return new(Source.TryGetProperty("node",out var Node)?Node.GetString()??string.Empty:string.Empty,Property,Keys);
    }
    private static Key ReadKey(JsonElement Source,SequenceProperty Property,bool Named){
        var Time=Number(Source.GetProperty("t"));
        var Curve=Ease.Linear;
        if(Source.TryGetProperty("ease",out var Text)&&!Enum.TryParse(Text.GetString(),true,out Curve)){ throw new InvalidDataException($"A sequence key has the unknown ease '{Text.GetString()}'."); }
        if(Named){ return new(Time,new(default,Source.GetProperty("text").GetString()??string.Empty),Ease.Step); }
        var Value=Source.GetProperty("v");
        if(Property==SequenceProperty.Visible){ return new(Time,new(Value.GetBoolean()?Logical.Vector3.UnitR:default,null),Ease.Step); }
        if(Property is SequenceProperty.Light or SequenceProperty.Fov or SequenceProperty.Morph or SequenceProperty.Effect){ return new(Time,new(new(Number(Value),LogicalScalar.Zero,LogicalScalar.Zero),null),Curve); }
        return Value.GetArrayLength()!=3?throw new InvalidDataException($"A key of '{Property}' needs 3 numbers."):new(Time,new(new(Number(Value[0]),Number(Value[1]),Number(Value[2])),null),Curve);
    }
    // 指数の書き方（1e-3）は固定小数点の読み取りが受けないので、そのときだけ float を通す。
    private static LogicalScalar Number(JsonElement Value)=>LogicalScalar.TryParseInvariant(Value.GetRawText(),out var Result)?Result:LogicalScalar.FromSingle(Value.GetSingle());
    /// <summary>ある時刻の、全部の項目の値。</summary>
    public void Evaluate(LogicalScalar Time,Action<string,SequenceProperty,SequenceValue>Write){
        foreach(var Track in this.Tracks){
            if(Track.Property==SequenceProperty.Event){ continue; }
            var Next=0;
            while(Next<Track.Keys.Length&&Track.Keys[Next].Time<=Time){ Next++; }
            if(Next==0){ Write(Track.Node,Track.Property,Track.Keys[0].Value);continue; }
            var From=Track.Keys[Next-1];
            if(Next==Track.Keys.Length||Track.Keys[Next].Ease==Ease.Step){ Write(Track.Node,Track.Property,From.Value);continue; }
            var To=Track.Keys[Next];
            var Weight=Shape((Time-From.Time)/(To.Time-From.Time),To.Ease);
            Write(Track.Node,Track.Property,new(From.Value.Number+(To.Value.Number-From.Value.Number)*Weight,null));
        }
    }
    private static LogicalScalar Shape(LogicalScalar Weight,Ease Ease){
        var Rest=LogicalScalar.One-Weight;
        return Ease switch {
            Ease.Smooth=>Weight*Weight*(LogicalScalar.FromInt64(3)-Weight-Weight),
            Ease.In=>Weight*Weight,
            Ease.Out=>LogicalScalar.One-Rest*Rest,
            _=>Weight,
        };
    }
    /// <summary><paramref name="From"/> から <paramref name="To"/> までに通り過ぎる event。<paramref name="IncludeStart"/> なら始めの時刻ちょうどの物も入れる。</summary>
    public void Collect(LogicalScalar From,LogicalScalar To,bool IncludeStart,List<string>Result){
        foreach(var Track in this.Tracks){
            if(Track.Property!=SequenceProperty.Event){ continue; }
            foreach(var Key in Track.Keys){
                if(From<=To?(Key.Time>From||IncludeStart&&Key.Time==From)&&Key.Time<=To:Key.Time>=To&&Key.Time<From){ Result.Add(Key.Value.Text!); }
            }
        }
    }
}
