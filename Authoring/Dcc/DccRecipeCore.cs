using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>内蔵 DCC が扱う制作分野。</summary>
public enum DccDomain {
    Geometry3D,
    Material,
    Pixel2D,
    RigMotion,
    Audio,
    Sequence
}

/// <summary>名前を変えても参照を保てる要素の永続識別子。</summary>
[JsonConverter(typeof(DccElementIdJsonConverter))]
public readonly record struct DccElementId(string Value) {
    public bool IsValid=>!string.IsNullOrWhiteSpace(this.Value);

    public static DccElementId FromName(string Scope,string Key){
        if(string.IsNullOrWhiteSpace(Scope)){
            throw new ArgumentException("Scope must not be empty.",nameof(Scope));
        }
        if(string.IsNullOrWhiteSpace(Key)){
            throw new ArgumentException("Key must not be empty.",nameof(Key));
        }
        var Hash=SHA256.HashData(Encoding.UTF8.GetBytes(Scope+"\n"+Key));
        Hash[6]=(byte)((Hash[6]&0x0f)|0x50);
        Hash[8]=(byte)((Hash[8]&0x3f)|0x80);
        var Bytes=new byte[16];
        Array.Copy(Hash,Bytes,Bytes.Length);
        return new DccElementId(new Guid(Bytes).ToString("D",CultureInfo.InvariantCulture));
    }

    public override string ToString(){
        if(this.Value is null){
            return "";
        }
        return this.Value;
    }
}

file sealed class DccElementIdJsonConverter:JsonConverter<DccElementId> {
    public override DccElementId Read(ref Utf8JsonReader Reader,Type TypeToConvert,JsonSerializerOptions Options){
        var Text=Reader.GetString();
        if(Text is null){
            return default;
        }
        return new DccElementId(Text);
    }

    public override void Write(Utf8JsonWriter Writer,DccElementId Value,JsonSerializerOptions Options){
        Writer.WriteStringValue(Value.ToString());
    }
}

/// <summary>レシピ層の上へ非破壊に重ねる人間の手動差分（デルタ）1 件。</summary>
public sealed class DccDeltaEntry {
    public required string DeltaId { get; init; }
    public required DccElementId TargetId { get; init; }
    public required string Operation { get; init; }
    public required string Key { get; init; }
    public double? NumberValue { get; init; }
    public string? TextValue { get; init; }
}

/// <summary>全 DCC で共通に使うハイブリッド非破壊正本（設定・永続 ID・デルタ一覧の JSON 層）。</summary>
public sealed class DccRecipeDocument {
    private static readonly JsonSerializerOptions JsonOptions=CreateJsonOptions();

    public int FormatVersion { get; set; }=1;
    public required string AssetId { get; set; }
    public DccDomain Domain { get; set; }
    public required string RecipeType { get; set; }
    public uint Seed { get; set; }=1u;
    public string? ScriptPath { get; set; }
    public Dictionary<string,string> Settings { get; set; }=new(StringComparer.Ordinal);
    public List<DccDeltaEntry> Deltas { get; set; }=[];

    public static DccRecipeDocument ReadJson(string Json){
        if(string.IsNullOrWhiteSpace(Json)){
            throw new InvalidDataException("Recipe JSON must not be empty.");
        }
        DccRecipeDocument? Document;
        try{
            Document=JsonSerializer.Deserialize<DccRecipeDocument>(Json,JsonOptions);
        }catch(JsonException Error){
            throw new InvalidDataException("Recipe JSON could not be parsed.",Error);
        }
        if(Document is null||string.IsNullOrWhiteSpace(Document.AssetId)||string.IsNullOrWhiteSpace(Document.RecipeType)){
            throw new InvalidDataException("Recipe JSON requires AssetId and RecipeType.");
        }
        if(Document.Settings is null){
            Document.Settings=new Dictionary<string,string>(StringComparer.Ordinal);
        }else{
            Document.Settings=new Dictionary<string,string>(Document.Settings,StringComparer.Ordinal);
        }
        if(Document.Deltas is null){
            Document.Deltas=[];
        }
        return Document;
    }

    public string ToJson(){
        var OrderedSettings=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var Key in this.Settings.Keys.Order(StringComparer.Ordinal)){
            OrderedSettings[Key]=this.Settings[Key];
        }
        var Canonical=new DccRecipeDocument{
            FormatVersion=this.FormatVersion,
            AssetId=this.AssetId,
            Domain=this.Domain,
            RecipeType=this.RecipeType,
            Seed=this.Seed,
            ScriptPath=this.ScriptPath,
            Settings=OrderedSettings,
            Deltas=[..this.Deltas]
        };
        return JsonSerializer.Serialize(Canonical,JsonOptions);
    }

    private static JsonSerializerOptions CreateJsonOptions(){
        var Options=new JsonSerializerOptions{
            PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
            WriteIndented=true,
            DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull
        };
        Options.Converters.Add(new JsonStringEnumConverter());
        return Options;
    }
}

/// <summary>レシピ評価が生み出す永続 ID 付き要素。</summary>
public sealed class DccElement {
    public required DccElementId Id { get; init; }
    public string Name { get; set; }="";
    public Dictionary<string,double> Values { get; }=new(StringComparer.Ordinal);
    public Dictionary<string,string> Tags { get; }=new(StringComparer.Ordinal);
}

/// <summary>レシピ変更で貼り先が消えたため隔離された未適用デルタ。</summary>
public sealed record DccOrphanedDelta(DccDeltaEntry Delta,string Reason);

/// <summary>レシピとデルタを評価した結果。</summary>
public sealed class DccEvaluationResult {
    public required IReadOnlyList<DccElement> Elements { get; init; }
    public required IReadOnlyList<DccOrphanedDelta> OrphanedDeltas { get; init; }
    public required byte[] CanonicalBytes { get; init; }
    public required string ContentHash { get; init; }
}

/// <summary>同じ種とストリームから常に同じ列を返す決定論的乱数。</summary>
public struct DccRandom {
    private ulong State;

    public DccRandom(uint Seed,uint Stream=0u){
        this.State=(((ulong)Seed<<32)|Stream)^0x9E3779B97F4A7C15UL;
    }

    public uint NextUInt(){
        this.State+=0x9E3779B97F4A7C15UL;
        var Mixed=this.State;
        Mixed=(Mixed^(Mixed>>30))*0xBF58476D1CE4E5B9UL;
        Mixed=(Mixed^(Mixed>>27))*0x94D049BB133111EBUL;
        Mixed^=Mixed>>31;
        return (uint)(Mixed>>32);
    }

    public double NextUnit()=>this.NextUInt()/4294967296.0;
}

/// <summary>C# で記述されたレシピ計算本体の共通契約。</summary>
public interface IDccRecipeEvaluator {
    string RecipeType { get; }
    IReadOnlyList<DccElement> Generate(DccRecipeDocument Document,ref DccRandom Random);
}

/// <summary>ハイブリッド非破壊正本の決定論的評価とデルタ結合を行う入口。</summary>
public static class DccRecipePipeline {
    public static DccEvaluationResult Evaluate(DccRecipeDocument Document,IDccRecipeEvaluator Evaluator,bool VerifyDeterminism=true){
        ArgumentNullException.ThrowIfNull(Document);
        ArgumentNullException.ThrowIfNull(Evaluator);
        if(!string.Equals(Document.RecipeType,Evaluator.RecipeType,StringComparison.Ordinal)){
            throw new InvalidOperationException($"RecipeType '{Document.RecipeType}' does not match evaluator '{Evaluator.RecipeType}'.");
        }
        var First=EvaluateOnce(Document,Evaluator);
        if(VerifyDeterminism){
            var Second=EvaluateOnce(Document,Evaluator);
            if(!First.CanonicalBytes.AsSpan().SequenceEqual(Second.CanonicalBytes)){
                throw new InvalidOperationException($"Recipe '{Document.RecipeType}' produced non-deterministic output for seed {Document.Seed}.");
            }
        }
        return First;
    }

    private static DccEvaluationResult EvaluateOnce(DccRecipeDocument Document,IDccRecipeEvaluator Evaluator){
        var Random=new DccRandom(Document.Seed,0u);
        var Generated=Evaluator.Generate(Document,ref Random);
        var Elements=new List<DccElement>(Generated.Count);
        var ById=new Dictionary<DccElementId,DccElement>();
        foreach(var Source in Generated){
            if(!Source.Id.IsValid){
                throw new InvalidOperationException("Generated element must have a valid persistent DccElementId.");
            }
            var Copy=CloneElement(Source);
            if(!ById.TryAdd(Copy.Id,Copy)){
                throw new InvalidOperationException($"Duplicate DccElementId '{Copy.Id}' generated by recipe '{Document.RecipeType}'.");
            }
            Elements.Add(Copy);
        }
        var Orphaned=new List<DccOrphanedDelta>();
        foreach(var Delta in Document.Deltas){
            if(!ById.TryGetValue(Delta.TargetId,out var Target)){
                Orphaned.Add(new DccOrphanedDelta(Delta,$"Target element '{Delta.TargetId}' was not found."));
                continue;
            }
            ApplyDelta(Target,Delta,Orphaned);
        }
        var CanonicalBytes=EncodeCanonical(Document,Elements,Orphaned);
        var ContentHash=Convert.ToHexStringLower(SHA256.HashData(CanonicalBytes));
        return new DccEvaluationResult{
            Elements=Elements,
            OrphanedDeltas=Orphaned,
            CanonicalBytes=CanonicalBytes,
            ContentHash=ContentHash
        };
    }

    private static DccElement CloneElement(DccElement Source){
        var Copy=new DccElement{
            Id=Source.Id,
            Name=Source.Name
        };
        foreach(var (Key,Value) in Source.Values){
            Copy.Values[Key]=Value;
        }
        foreach(var (Key,Value) in Source.Tags){
            Copy.Tags[Key]=Value;
        }
        return Copy;
    }

    private static void ApplyDelta(DccElement Target,DccDeltaEntry Delta,List<DccOrphanedDelta> Orphaned){
        if(string.Equals(Delta.Operation,"AddValue",StringComparison.Ordinal)){
            if(!Delta.NumberValue.HasValue||!double.IsFinite(Delta.NumberValue.Value)){
                Orphaned.Add(new DccOrphanedDelta(Delta,"AddValue delta requires a finite NumberValue."));
                return;
            }
            var Current=Target.Values.GetValueOrDefault(Delta.Key,0.0);
            Target.Values[Delta.Key]=Current+Delta.NumberValue.Value;
            return;
        }
        if(string.Equals(Delta.Operation,"SetValue",StringComparison.Ordinal)){
            if(!Delta.NumberValue.HasValue||!double.IsFinite(Delta.NumberValue.Value)){
                Orphaned.Add(new DccOrphanedDelta(Delta,"SetValue delta requires a finite NumberValue."));
                return;
            }
            Target.Values[Delta.Key]=Delta.NumberValue.Value;
            return;
        }
        if(string.Equals(Delta.Operation,"SetTag",StringComparison.Ordinal)){
            var Text="";
            if(Delta.TextValue is not null){
                Text=Delta.TextValue;
            }
            Target.Tags[Delta.Key]=Text;
            return;
        }
        Orphaned.Add(new DccOrphanedDelta(Delta,$"Unsupported delta operation '{Delta.Operation}'."));
    }

    private static byte[] EncodeCanonical(DccRecipeDocument Document,List<DccElement> Elements,List<DccOrphanedDelta> Orphaned){
        using var Stream=new MemoryStream();
        using(var Writer=new BinaryWriter(Stream,Encoding.UTF8,leaveOpen:true)){
            Writer.Write(Document.FormatVersion);
            Writer.Write(Document.AssetId);
            Writer.Write((int)Document.Domain);
            Writer.Write(Document.RecipeType);
            var OrderedElements=Elements.OrderBy(static Item=>Item.Id.Value,StringComparer.Ordinal).ToList();
            Writer.Write(OrderedElements.Count);
            foreach(var Element in OrderedElements){
                Writer.Write(Element.Id.ToString());
                Writer.Write(Element.Name);
                var ValueKeys=Element.Values.Keys.Order(StringComparer.Ordinal).ToList();
                Writer.Write(ValueKeys.Count);
                foreach(var Key in ValueKeys){
                    Writer.Write(Key);
                    var Value=Element.Values[Key];
                    if(Value==0.0){
                        Value=0.0;
                    }
                    Writer.Write(BitConverter.DoubleToInt64Bits(Value));
                }
                var TagKeys=Element.Tags.Keys.Order(StringComparer.Ordinal).ToList();
                Writer.Write(TagKeys.Count);
                foreach(var Key in TagKeys){
                    Writer.Write(Key);
                    Writer.Write(Element.Tags[Key]);
                }
            }
            Writer.Write(Orphaned.Count);
            foreach(var Item in Orphaned){
                Writer.Write(Item.Delta.DeltaId);
                Writer.Write(Item.Delta.TargetId.ToString());
                Writer.Write(Item.Delta.Operation);
                Writer.Write(Item.Delta.Key);
                Writer.Write(Item.Reason);
            }
        }
        return Stream.ToArray();
    }
}
