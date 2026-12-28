using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

public enum DccAttributeScope {
    Point,
    Edge,
    Face,
    Corner,
    CurvePoint,
    Volume,
    Pixel,
    Layer,
    Frame,
    Tile,
    Note,
    Track,
    Section,
    Key,
    Clip,
    Notify,
    Detail
}

public enum DccAttributeKind {
    Float,
    Double,
    Int,
    Bool,
    String,
    Vec2,
    Vec3,
    Vec4
}

public sealed record DccAttributeDescriptor(string Name,DccAttributeScope Scope,DccAttributeKind Kind,bool RuntimeVisible,string? Description=null);

public sealed class DccAttributeSchema {
    private readonly Dictionary<string,DccAttributeDescriptor> Descriptors=new(StringComparer.Ordinal);

    public void Register(DccAttributeDescriptor Descriptor){
        ArgumentNullException.ThrowIfNull(Descriptor);
        if(string.IsNullOrWhiteSpace(Descriptor.Name)){
            throw new ArgumentException("Attribute name must not be empty.",nameof(Descriptor));
        }
        if(!this.Descriptors.TryAdd(Descriptor.Name,Descriptor)){
            throw new ArgumentException($"Attribute '{Descriptor.Name}' is already registered.",nameof(Descriptor));
        }
    }

    public bool TryGet(string Name,out DccAttributeDescriptor Descriptor)=>this.Descriptors.TryGetValue(Name,out Descriptor!);

    public IReadOnlyCollection<DccAttributeDescriptor> All=>this.Descriptors.Values;
}

public sealed class DccAttributeTable {
    private readonly DccAttributeSchema Schema;
    private readonly Dictionary<DccElementId,Dictionary<string,object>> Values=new();

    public DccAttributeTable(DccAttributeSchema Schema){
        ArgumentNullException.ThrowIfNull(Schema);
        this.Schema=Schema;
    }

    public void Set(DccElementId ElementId,string AttributeName,object Value){
        if(!ElementId.IsValid){
            throw new ArgumentException("ElementId must be valid.",nameof(ElementId));
        }
        ArgumentNullException.ThrowIfNull(Value);
        if(!this.Schema.TryGet(AttributeName,out var Descriptor)){
            throw new KeyNotFoundException($"Attribute '{AttributeName}' is not registered in schema.");
        }
        if(!MatchesKind(Descriptor.Kind,Value)){
            throw new ArgumentException($"Attribute '{AttributeName}' expects {Descriptor.Kind}, got {Value.GetType().Name}.",nameof(Value));
        }
        if(!this.Values.TryGetValue(ElementId,out var Row)){
            Row=new Dictionary<string,object>(StringComparer.Ordinal);
            this.Values[ElementId]=Row;
        }
        Row[AttributeName]=Value;
    }

    public T Get<T>(DccElementId ElementId,string AttributeName){
        if(!this.Values.TryGetValue(ElementId,out var Row)||!Row.TryGetValue(AttributeName,out var Raw)){
            throw new KeyNotFoundException($"Attribute '{AttributeName}' was not found on element '{ElementId}'.");
        }
        return (T)Raw;
    }

    public bool Has(DccElementId ElementId,string AttributeName)=>this.Values.TryGetValue(ElementId,out var Row)&&Row.ContainsKey(AttributeName);

    public IReadOnlyCollection<string> GetAttributeNames(DccElementId ElementId){
        if(!this.Values.TryGetValue(ElementId,out var Row)){
            return [];
        }
        return [..Row.Keys.Order(StringComparer.Ordinal)];
    }

    public void Inherit(DccElementId SourceId,DccElementId TargetId,IReadOnlyCollection<string>? OnlyNames=null){
        if(!this.Values.TryGetValue(SourceId,out var SourceRow)){
            return;
        }
        HashSet<string>? Filter=null;
        if(OnlyNames is not null){
            Filter=new HashSet<string>(OnlyNames,StringComparer.Ordinal);
        }
        foreach(var (Name,Value) in SourceRow){
            if(Filter is not null&&!Filter.Contains(Name)){
                continue;
            }
            this.Set(TargetId,Name,Value);
        }
    }

    public DccAttributeTable StripUnusedForRuntime(IReadOnlySet<string> RequiredRuntimeNames){
        ArgumentNullException.ThrowIfNull(RequiredRuntimeNames);
        var Stripped=new DccAttributeTable(this.Schema);
        foreach(var (ElementId,Row) in this.Values){
            foreach(var (Name,Value) in Row){
                if(!RequiredRuntimeNames.Contains(Name)){
                    continue;
                }
                if(!this.Schema.TryGet(Name,out var Descriptor)||!Descriptor.RuntimeVisible){
                    continue;
                }
                Stripped.Set(ElementId,Name,Value);
            }
        }
        return Stripped;
    }

    private static bool MatchesKind(DccAttributeKind Kind,object Value){
        return Kind switch{
            DccAttributeKind.Float=>Value is float,
            DccAttributeKind.Double=>Value is double,
            DccAttributeKind.Int=>Value is int,
            DccAttributeKind.Bool=>Value is bool,
            DccAttributeKind.String=>Value is string,
            DccAttributeKind.Vec2=>Value is Vector2,
            DccAttributeKind.Vec3=>Value is Vector3,
            DccAttributeKind.Vec4=>Value is Vector4,
            _=>false
        };
    }
}
