using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AIGameEngine.Contracts;
using AIGameEngine.Core;
using AIGameEngine.Numerics;

namespace AIGameEngine.Entities;

[RequiresUnreferencedCode("This reflection-based compatibility codec requires the component's complete public metadata. Use the generated World snapshot APIs in trimmed builds.")]
public static class EcsSnapshotComponentCodec<T>where T:struct {
    private static readonly JsonSerializerOptions Options=CreateOptions();
    public static bool IsTransient{get;}=typeof(IRuntimeComponent).IsAssignableFrom(typeof(T))&&!typeof(T).IsDefined(typeof(EcsSnapshotSavedAttribute),false)||typeof(T).IsDefined(typeof(EcsSnapshotTransientAttribute),false);
    public static EcsSnapshotComponentDescriptor Descriptor{get;}=CreateDescriptor();
    private static EcsSnapshotComponentDescriptor CreateDescriptor(){
        string Shape;
        if(IsTransient){Shape="transient";}else{Shape=Describe(typeof(T),new HashSet<Type>());}
        return new(CanonicalTypeId(typeof(T)),IsTransient,Shape);
    }
    public static byte[]Serialize(in T Value){
        if(IsTransient){throw new InvalidOperationException($"Transient snapshot component {Descriptor.TypeId} has no payload.");}
        return JsonSerializer.SerializeToUtf8Bytes(Value,Options);
    }
    public static bool TryDeserialize(byte[]Payload,out T Value,out string Error){
        Value=default;
        Error=string.Empty;
        if(IsTransient){Error=$"Transient snapshot component {Descriptor.TypeId} cannot be deserialized.";return false;}
        if(Payload is null||Payload.Length==0){Error=$"Snapshot component {Descriptor.TypeId} has an empty payload.";return false;}
        try{
            T Parsed=JsonSerializer.Deserialize<T>(Payload,Options);
            byte[]Canonical=JsonSerializer.SerializeToUtf8Bytes(Parsed,Options);
            if(!Payload.AsSpan().SequenceEqual(Canonical)){Error=$"Snapshot component {Descriptor.TypeId} payload is not canonical.";return false;}
            Value=Parsed;
            return true;
        }catch(Exception Ex)when(Ex is JsonException or NotSupportedException or FormatException or OverflowException){Error=$"Snapshot component {Descriptor.TypeId} cannot be read: {Ex.Message}";return false;}
    }
    private static JsonSerializerOptions CreateOptions(){
        var Resolver=new DefaultJsonTypeInfoResolver();
        Resolver.Modifiers.Add(static TypeInfo=>{
            int Order=0;
            foreach(JsonPropertyInfo Property in TypeInfo.Properties.OrderBy(static Property=>Property.Name,StringComparer.Ordinal)){Property.Order=Order++;}
        });
        var Result=new JsonSerializerOptions{IncludeFields=true,PropertyNamingPolicy=null,WriteIndented=false,TypeInfoResolver=Resolver};
        Result.Converters.Add(new LogicalScalarJsonConverter());
        Result.Converters.Add(new StableIdJsonConverter());
        Result.Converters.Add(new ReferenceFrameIdJsonConverter());
        Result.Converters.Add(new WorldCellIdJsonConverter());
        Result.Converters.Add(new PersistentEntityIdJsonConverter());
        Result.Converters.Add(new Hash256JsonConverter());
        Result.Converters.Add(new AssetIdJsonConverter());
        Result.Converters.Add(new SubAssetIdJsonConverter());
        Result.Converters.Add(new FixedSeriesJsonConverterFactory());
        Result.Converters.Add(new ConstructedValueJsonConverterFactory());
        return Result;
    }
    private static string Describe(Type Type,HashSet<Type>Stack){
        if(IsTerminal(Type)){return CanonicalTypeId(Type);}
        Type?Nullable=System.Nullable.GetUnderlyingType(Type);
        if(Nullable is not null){return "nullable("+Describe(Nullable,Stack)+")";}
        if(Type.IsEnum){return "enum("+CanonicalTypeId(Type)+":"+CanonicalTypeId(Enum.GetUnderlyingType(Type))+")";}
        if(FixedSeriesJsonConverterFactory.TryGetFormat(Type,out var Format)){return "series("+CanonicalTypeId(typeof(FixedScalar<>))+"["+CanonicalTypeId(Format)+"][])";}
        if(!Type.IsValueType){throw new NotSupportedException($"Snapshot component field type {CanonicalTypeId(Type)} must be a string or value type.");}
        if(Type.IsDefined(typeof(System.Runtime.CompilerServices.InlineArrayAttribute),false)){throw new NotSupportedException($"Snapshot component field type {CanonicalTypeId(Type)} is an inline array, which exposes only its first element.");}
        if(!Stack.Add(Type)){throw new NotSupportedException($"Snapshot component field type {CanonicalTypeId(Type)} is recursive.");}
        var Members=new List<(string Name,Type Type)>();
        if(ConstructedValueShape.TryGet(Type,out var Constructed)){
            // 検証済み値型の状態はコンストラクターのパラメーターで決まり、IsValidなどの計算プロパティは含まない。
            foreach(PropertyInfo Property in Constructed.Properties){Members.Add((Property.Name,Property.PropertyType));}
        }else{
            foreach(FieldInfo Field in Type.GetFields(BindingFlags.Instance|BindingFlags.Public)){Members.Add((Field.Name,Field.FieldType));}
            foreach(PropertyInfo Property in Type.GetProperties(BindingFlags.Instance|BindingFlags.Public)){
                if(Property.GetMethod is not null&&Property.GetIndexParameters().Length==0){Members.Add((Property.Name,Property.PropertyType));}
            }
        }
        string Result=CanonicalTypeId(Type)+"{"+string.Join(";",Members.OrderBy(static Member=>Member.Name,StringComparer.Ordinal).Select(Member=>Member.Name+":"+Describe(Member.Type,Stack)))+"}";
        Stack.Remove(Type);
        return Result;
    }
    private static bool IsTerminal(Type Type)=>Type.IsPrimitive||Type==typeof(string)||Type==typeof(Int128)||Type==typeof(UInt128)
        ||Type==typeof(LogicalScalar)||Type==typeof(StableId)||Type==typeof(ReferenceFrameId)||Type==typeof(WorldCellId)||Type==typeof(PersistentEntityId)
        ||Type==typeof(Hash256)||Type==typeof(AssetId)||Type==typeof(SubAssetId);
    private static string CanonicalTypeId(Type Type)=>Type.FullName??Type.Name;
}

internal abstract class StringValueJsonConverter<T>:JsonConverter<T>{
    public override T Read(ref Utf8JsonReader Reader,Type TypeToConvert,JsonSerializerOptions Options){if(Reader.TokenType!=JsonTokenType.String){throw new JsonException();}return this.Parse(Reader.GetString()!);}
    public override void Write(Utf8JsonWriter Writer,T Value,JsonSerializerOptions Options)=>Writer.WriteStringValue(this.Format(Value));
    protected abstract T Parse(string Value);
    protected abstract string Format(T Value);
}
internal sealed class LogicalScalarJsonConverter:StringValueJsonConverter<LogicalScalar>{protected override LogicalScalar Parse(string Value)=>LogicalScalar.ParseInvariant(Value);protected override string Format(LogicalScalar Value)=>Value.ToStringInvariant();}
internal sealed class StableIdJsonConverter:StringValueJsonConverter<StableId>{protected override StableId Parse(string Value)=>StableId.Parse(Value);protected override string Format(StableId Value)=>Value.ToString();}
internal sealed class ReferenceFrameIdJsonConverter:StringValueJsonConverter<ReferenceFrameId>{protected override ReferenceFrameId Parse(string Value)=>ReferenceFrameId.Parse(Value);protected override string Format(ReferenceFrameId Value)=>Value.ToString();}
internal sealed class WorldCellIdJsonConverter:StringValueJsonConverter<WorldCellId>{protected override WorldCellId Parse(string Value)=>WorldCellId.Parse(Value);protected override string Format(WorldCellId Value)=>Value.ToString();}
internal sealed class PersistentEntityIdJsonConverter:StringValueJsonConverter<PersistentEntityId>{protected override PersistentEntityId Parse(string Value)=>PersistentEntityId.Parse(Value);protected override string Format(PersistentEntityId Value)=>Value.ToString();}
internal sealed class Hash256JsonConverter:StringValueJsonConverter<Hash256>{protected override Hash256 Parse(string Value)=>Hash256.Parse(Value);protected override string Format(Hash256 Value)=>Value.ToString();}
internal sealed class AssetIdJsonConverter:StringValueJsonConverter<AssetId>{protected override AssetId Parse(string Value)=>AssetId.Parse(Value);protected override string Format(AssetId Value)=>Value.ToString();}
internal sealed class SubAssetIdJsonConverter:StringValueJsonConverter<SubAssetId>{protected override SubAssetId Parse(string Value)=>SubAssetId.Parse(Value);protected override string Format(SubAssetId Value)=>Value.ToString();}

/// <summary>
/// 検証済み値型（監査AUD-001）を表す。公開フィールドを持たず、setterのないプロパティだけを持つ構造体であり、
/// その状態は、型のプロパティをそれぞれ1つずつ指定する公開コンストラクターのパラメーターで決まる。
/// 物理ライト量の型はこの条件を満たす。System.Text.Jsonだけではプロパティを設定できないため、スナップショットコーデックは
/// コンストラクターを通じて再構築する。コンストラクターの範囲検証は復元時にも行われる。IsValidなど、対応する引数名のないプロパティは状態に含まない。
/// </summary>
[RequiresUnreferencedCode("The reflection-based snapshot codec requires the value type's public metadata.")]
internal sealed class ConstructedValueShape{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type,ConstructedValueShape?>Shapes=new();
    private ConstructedValueShape(ConstructorInfo Constructor,PropertyInfo[]Properties){
        this.Constructor=Constructor;
        this.Properties=Properties;
    }
    internal ConstructorInfo Constructor{get;}
    /// <summary>状態を保持するプロパティ。コンストラクターのパラメーター順に並ぶ。</summary>
    internal PropertyInfo[]Properties{get;}
    internal static bool TryGet(Type Type,out ConstructedValueShape Shape){
        Shape=Shapes.GetOrAdd(Type,Find)!;
        return Shape is not null;
    }
    private static ConstructedValueShape?Find(Type Type){
        if(!Type.IsValueType||Type.IsPrimitive||Type.IsEnum||Nullable.GetUnderlyingType(Type) is not null){return null;}
        if(Type.GetFields(BindingFlags.Instance|BindingFlags.Public).Length!=0){return null;}
        PropertyInfo[]Properties=[.. Type.GetProperties(BindingFlags.Instance|BindingFlags.Public).Where(static Property=>Property.GetIndexParameters().Length==0)];
        if(Properties.Any(static Property=>Property.SetMethod is not null)){return null;}
        ConstructorInfo[]Constructors=Type.GetConstructors(BindingFlags.Instance|BindingFlags.Public);
        if(Constructors.Length!=1){return null;}
        ParameterInfo[]Parameters=Constructors[0].GetParameters();
        if(Parameters.Length==0){return null;}
        var State=new PropertyInfo[Parameters.Length];
        for(var Index=0;Index<Parameters.Length;Index++){
            ParameterInfo Parameter=Parameters[Index];
            PropertyInfo?Property=Properties.FirstOrDefault(Candidate=>string.Equals(Candidate.Name,Parameter.Name,StringComparison.OrdinalIgnoreCase)
                &&Candidate.PropertyType==Parameter.ParameterType);
            if(Property is null){return null;}
            State[Index]=Property;
        }
        return new ConstructedValueShape(Constructors[0],State);
    }
}

/// <summary>固定小数点の並びを、生成した保存と同じ 1 つの文字列で読み書きする。</summary>
[RequiresUnreferencedCode("The reflection-based snapshot codec requires the value type's public metadata.")]
internal sealed class FixedSeriesJsonConverterFactory:JsonConverterFactory{
    internal static bool TryGetFormat(Type Type,[NotNullWhen(true)]out Type?Format){
        Format=null;
        if(!Type.IsSZArray||Type.GetElementType() is not{IsGenericType:true}Element||Element.GetGenericTypeDefinition()!=typeof(FixedScalar<>)){return false;}
        Format=Element.GetGenericArguments()[0];
        return true;
    }
    public override bool CanConvert(Type TypeToConvert)=>TryGetFormat(TypeToConvert,out _);
    public override JsonConverter CreateConverter(Type TypeToConvert,JsonSerializerOptions Options){
        if(!TryGetFormat(TypeToConvert,out var Format)){throw new NotSupportedException($"Snapshot type {TypeToConvert} is not a fixed-point series.");}
        return (JsonConverter)Activator.CreateInstance(typeof(FixedSeriesJsonConverter<>).MakeGenericType(Format))!;
    }
}

internal sealed class FixedSeriesJsonConverter<TFormat>:JsonConverter<FixedScalar<TFormat>[]>where TFormat:unmanaged,IFixedCoordinateFormat<TFormat>{
    public override FixedScalar<TFormat>[]?Read(ref Utf8JsonReader Reader,Type TypeToConvert,JsonSerializerOptions Options){
        using var Document=JsonDocument.ParseValue(ref Reader);
        return EcsSnapshotValueCodec.ReadFixedSeries<TFormat>(Document.RootElement);
    }
    public override void Write(Utf8JsonWriter Writer,FixedScalar<TFormat>[]Value,JsonSerializerOptions Options)=>EcsSnapshotValueCodec.WriteFixedSeries(Writer,Value);
}

[RequiresUnreferencedCode("The reflection-based snapshot codec requires the value type's public metadata.")]
internal sealed class ConstructedValueJsonConverterFactory:JsonConverterFactory{
    public override bool CanConvert(Type TypeToConvert)=>ConstructedValueShape.TryGet(TypeToConvert,out _);
    public override JsonConverter CreateConverter(Type TypeToConvert,JsonSerializerOptions Options){
        ConstructedValueShape.TryGet(TypeToConvert,out var Shape);
        return (JsonConverter)Activator.CreateInstance(typeof(ConstructedValueJsonConverter<>).MakeGenericType(TypeToConvert),Shape)!;
    }
}

[RequiresUnreferencedCode("The reflection-based snapshot codec requires the value type's public metadata.")]
internal sealed class ConstructedValueJsonConverter<T>(ConstructedValueShape Shape):JsonConverter<T>{
    /// <summary>ほかの各メンバーと同様、コーデックが序数名順で書き込む。</summary>
    private readonly PropertyInfo[]Ordered=[.. Shape.Properties.OrderBy(static Property=>Property.Name,StringComparer.Ordinal)];
    public override T Read(ref Utf8JsonReader Reader,Type TypeToConvert,JsonSerializerOptions Options){
        if(Reader.TokenType!=JsonTokenType.StartObject){throw new JsonException($"{typeof(T).FullName} must be an object.");}
        var Values=new object?[Shape.Properties.Length];
        var Seen=new bool[Values.Length];
        while(Reader.Read()&&Reader.TokenType!=JsonTokenType.EndObject){
            string?Name=null;
            if(Reader.TokenType==JsonTokenType.PropertyName){Name=Reader.GetString();}
            int Index=Array.FindIndex(Shape.Properties,Property=>Property.Name==Name);
            if(Index<0||Seen[Index]){throw new JsonException($"{typeof(T).FullName} has no member {Name} or repeats it.");}
            Reader.Read();
            Values[Index]=JsonSerializer.Deserialize(ref Reader,Shape.Properties[Index].PropertyType,Options);
            Seen[Index]=true;
        }
        if(Reader.TokenType!=JsonTokenType.EndObject||Seen.Contains(false)){throw new JsonException($"{typeof(T).FullName} is missing a member.");}
        try{
            return (T)Shape.Constructor.Invoke(Values);
        }catch(TargetInvocationException Ex)when(Ex.InnerException is ArgumentException Invalid){
            throw new JsonException($"{typeof(T).FullName}: {Invalid.Message}",Invalid);
        }
    }
    public override void Write(Utf8JsonWriter Writer,T Value,JsonSerializerOptions Options){
        Writer.WriteStartObject();
        foreach(PropertyInfo Property in this.Ordered){
            Writer.WritePropertyName(Property.Name);
            JsonSerializer.Serialize(Writer,Property.GetValue(Value),Property.PropertyType,Options);
        }
        Writer.WriteEndObject();
    }
}
