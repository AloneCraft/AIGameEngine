using AIGameEngine.Numerics;
namespace AIGameEngine.Runtime.Physics;
/// <summary>固定小数点の軸平行ボックス。ECS に依存しないため、調理ツールからもコンパイルできる（M0096 G）。</summary>
public readonly record struct PhysicsAabb(Logical.Vector3 Min,Logical.Vector3 Max){
    public static PhysicsAabb FromCenterHalfExtents(in Logical.Vector3 Center,in Logical.Vector3 HalfExtents)=>new(Center-HalfExtents,Center+HalfExtents);
    public bool Intersects(in PhysicsAabb Other)=>this.Min.R<=Other.Max.R&&this.Max.R>=Other.Min.R
        &&this.Min.U<=Other.Max.U&&this.Max.U>=Other.Min.U&&this.Min.F<=Other.Max.F&&this.Max.F>=Other.Min.F;
    public bool Contains(in PhysicsAabb Other)=>this.Min.R<=Other.Min.R&&this.Min.U<=Other.Min.U&&this.Min.F<=Other.Min.F
        &&this.Max.R>=Other.Max.R&&this.Max.U>=Other.Max.U&&this.Max.F>=Other.Max.F;
    internal PhysicsAabb ExpandClamped(LogicalScalar Margin)=>new(
        new(Lower(this.Min.R,Margin),Lower(this.Min.U,Margin),Lower(this.Min.F,Margin)),
        new(Upper(this.Max.R,Margin),Upper(this.Max.U,Margin),Upper(this.Max.F,Margin)));
    internal PhysicsAabb IncludeTranslationClamped(Logical.Vector3 Offset)=>new(
        new(ExtendMin(this.Min.R,Offset.R),ExtendMin(this.Min.U,Offset.U),ExtendMin(this.Min.F,Offset.F)),
        new(ExtendMax(this.Max.R,Offset.R),ExtendMax(this.Max.U,Offset.U),ExtendMax(this.Max.F,Offset.F)));
    private static LogicalScalar ExtendMin(LogicalScalar Value,LogicalScalar Offset){
        if(Offset>=LogicalScalar.Zero){return Value;}
        if(LogicalScalar.TryAdd(Value,Offset,out var Result)){
            return Result;
        }else{
            return LogicalScalar.MinValue;
        }
    }
    private static LogicalScalar ExtendMax(LogicalScalar Value,LogicalScalar Offset){
        if(Offset<=LogicalScalar.Zero){return Value;}
        if(LogicalScalar.TryAdd(Value,Offset,out var Result)){
            return Result;
        }else{
            return LogicalScalar.MaxValue;
        }
    }
    private static LogicalScalar Lower(LogicalScalar Value,LogicalScalar Margin){
        if(LogicalScalar.TrySubtract(Value,Margin,out var Result)){
            return Result;
        }else{
            return LogicalScalar.MinValue;
        }
    }
    private static LogicalScalar Upper(LogicalScalar Value,LogicalScalar Margin){
        if(LogicalScalar.TryAdd(Value,Margin,out var Result)){
            return Result;
        }else{
            return LogicalScalar.MaxValue;
        }
    }
}
