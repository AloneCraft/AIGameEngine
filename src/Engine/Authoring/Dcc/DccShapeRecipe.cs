using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccShapeKind{
    Sculpt,
    Curve,
    Parts
}

public enum DccShapeOperation{
    Smooth,
    Union,
    Subtract
}

/// <summary>粘土に付けた 1 回分の跡。場所は形の中心から測ったメートル。</summary>
public sealed record DccShapeStroke(Vector3 Center,float Radius,bool Subtract);

/// <summary>
/// 造形の編集データ。保存した後も、跡や点を 1 つずつ直せるように、できた三角形ではなく操作の方を持つ。
/// 座標は X が右、Y が上、Z が前で、シーンの座標（R、U、F）と同じ向き。
/// </summary>
public sealed class DccShapeRecipe{
    public const string Folder="Assets/Models";
    public const string Suffix=".shape.json";
    public static readonly IReadOnlyList<string> BaseShapes=["sphere","box","pillar","arch","hollow_box","smooth_union"];

    public required string Name{get;set;}
    public DccShapeKind Kind{get;set;}
    /// <summary>形の中心を置く、シーンの中の場所。</summary>
    public Vector3 Anchor{get;set;}
    /// <summary>粘土の元の形。<see cref="BaseShapes"/> のどれか。</summary>
    public string BaseShape{get;set;}="sphere";
    public float Scale{get;set;}=1f;
    public float Blend{get;set;}=0.22f;
    public List<DccShapeStroke> Strokes{get;set;}=[];
    public List<Vector3> CurvePoints{get;set;}=[];
    public float CurveRadius{get;set;}=0.12f;
    public DccShapeOperation Operation{get;set;}
    public float PartOffset{get;set;}=0.35f;
    public float PartBlend{get;set;}=0.22f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccShapeJsonContext.Default.DccShapeRecipe);

    public static DccShapeRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccShapeJsonContext.Default.DccShapeRecipe)
            ??throw new InvalidDataException(T("造形の編集データではありません。","This is not shape edit data.","No son datos de edición de formas.","这不是造型编辑数据。","조형 편집 데이터가 아닙니다."));
        if(!BaseShapes.Contains(Recipe.BaseShape)){throw new InvalidDataException(T($"元の形「{Recipe.BaseShape}」はありません。",$"There is no base shape “{Recipe.BaseShape}”.",$"No existe la forma base «{Recipe.BaseShape}».",$"没有基础形状“{Recipe.BaseShape}”。",$"기본 형태 ‘{Recipe.BaseShape}’이(가) 없습니다."));}
        if(!(Recipe.Scale>0f)||!float.IsFinite(Recipe.Scale)||Recipe.Strokes.Any(static Stroke=>!(Stroke.Radius>0f)||!float.IsFinite(Stroke.Radius)||!IsFinite(Stroke.Center))||
            Recipe.CurvePoints.Any(static Point=>!IsFinite(Point))||!IsFinite(Recipe.Anchor)){
            throw new InvalidDataException(T("大きさか場所に、使えない値があります。","The size or position has a value that cannot be used.","El tamaño o la posición tienen un valor no válido.","大小或位置中有无法使用的值。","크기나 위치에 사용할 수 없는 값이 있습니다."));
        }
        return Recipe;
    }

    /// <summary>今の形の中と外を表す。カーブは管の形なので持たない。</summary>
    public DccSdfNode BuildSdf(){
        if(this.Kind==DccShapeKind.Parts){
            var Box=DccSdfNode.Box(new Vector3(-0.22f,0f,0f),new Vector3(0.48f,0.48f,0.48f));
            var Sphere=DccSdfNode.Sphere(new Vector3(this.PartOffset,0.08f,0f),0.44f);
            if(this.Operation==DccShapeOperation.Union){return DccSdfNode.Union(Box,Sphere);}
            if(this.Operation==DccShapeOperation.Subtract){return DccSdfNode.Subtract(Box,Sphere);}
            return DccSdfNode.SmoothUnion(Box,Sphere,this.PartBlend);
        }
        var Base=BaseSdf(this.BaseShape,this.Scale,this.Blend);
        if(this.Strokes.Count==0){return Base;}
        return new StrokeSdf(Base,[..this.Strokes]);
    }

    public DccMeshData BuildMesh(){
        if(this.Kind==DccShapeKind.Curve){return DccCurveTube.Sweep(this.CurvePoints,this.CurveRadius,RadialSegments:10);}
        var (Min,Max)=this.Bounds();
        var Size=Max-Min;
        var Longest=MathF.Max(Size.X,MathF.Max(Size.Y,Size.Z));
        // 元の形を 24 に分ける細かさを、跡で外へ広がった分にも使う。
        var Resolution=Math.Clamp((int)MathF.Ceiling(Longest/(0.07f*this.Scale)),16,56);
        return DccSdfMesher.ToMesh(this.BuildSdf(),Min,Max,Resolution);
    }

    /// <summary>形が必ず収まる範囲。範囲の端にかかった形には面ができず、穴があくので、余白を取る。</summary>
    private (Vector3 Min,Vector3 Max) Bounds(){
        var Half=new Vector3(0.95f,0.7f,0.6f);
        if(this.Kind==DccShapeKind.Sculpt){
            if(this.BaseShape=="pillar"){Half=new Vector3(0.55f,1.1f,0.55f);}
            else if(this.BaseShape=="arch"){Half=new Vector3(0.9f,0.9f,0.4f);}
            else if(this.BaseShape!="smooth_union"){Half=new Vector3(0.7f);}
            Half*=this.Scale;
        }else{Half.X=MathF.Max(Half.X,MathF.Abs(this.PartOffset)+0.5f);}
        var Min=-Half;
        var Max=Half;
        if(this.Kind==DccShapeKind.Sculpt){
            foreach(var Stroke in this.Strokes){
                if(Stroke.Subtract){continue;}
                var Reach=new Vector3(Stroke.Radius*1.1f);
                Min=Vector3.Min(Min,Stroke.Center-Reach);
                Max=Vector3.Max(Max,Stroke.Center+Reach);
            }
        }
        var Margin=(Max-Min)*0.08f;
        return (Min-Margin,Max+Margin);
    }

    private static DccSdfNode BaseSdf(string Shape,float Scale,float Blend)=>Shape switch{
        "sphere"=>DccSdfNode.Sphere(Vector3.Zero,0.65f*Scale),
        "box"=>DccSdfNode.Box(Vector3.Zero,new Vector3(0.55f,0.55f,0.55f)*Scale),
        "pillar"=>DccSdfNode.SmoothUnion(
            DccSdfNode.Box(Vector3.Zero,new Vector3(0.28f,0.92f,0.28f)*Scale),
            DccSdfNode.Union(
                DccSdfNode.Box(new Vector3(0f,-0.88f,0f)*Scale,new Vector3(0.46f,0.14f,0.46f)*Scale),
                DccSdfNode.Box(new Vector3(0f,0.88f,0f)*Scale,new Vector3(0.46f,0.14f,0.46f)*Scale)),
            0.08f*Scale),
        "arch"=>DccSdfNode.Subtract(
            DccSdfNode.Box(Vector3.Zero,new Vector3(0.85f,0.85f,0.32f)*Scale),
            DccSdfNode.Sphere(new Vector3(0f,-0.25f,0f)*Scale,0.52f*Scale)),
        "hollow_box"=>DccSdfNode.Subtract(
            DccSdfNode.Box(Vector3.Zero,new Vector3(0.65f,0.65f,0.65f)*Scale),
            DccSdfNode.Sphere(Vector3.Zero,0.52f*Scale)),
        "smooth_union"=>DccSdfNode.SmoothUnion(
            DccSdfNode.Box(new Vector3(-0.20f,0f,0f)*Scale,new Vector3(0.46f,0.46f,0.46f)*Scale),
            DccSdfNode.Sphere(new Vector3(0.32f,0.08f,0f)*Scale,0.44f*Scale),
            Blend*Scale),
        _=>throw new InvalidDataException(T($"元の形「{Shape}」はありません。",$"There is no base shape “{Shape}”.",$"No existe la forma base «{Shape}».",$"没有基础形状“{Shape}”。",$"기본 형태 ‘{Shape}’이(가) 없습니다."))
    };

    private static bool IsFinite(Vector3 Value)=>float.IsFinite(Value.X)&&float.IsFinite(Value.Y)&&float.IsFinite(Value.Z);

    /// <summary>跡を順に当てる。跡は何百にもなるので、入れ子にせず 1 つの並びとして計算する。</summary>
    private sealed class StrokeSdf(DccSdfNode Base,DccShapeStroke[] Strokes):DccSdfNode{
        public override float Sample(Vector3 Point){
            var Result=Base.Sample(Point);
            foreach(var Stroke in Strokes){
                var Ball=Vector3.Distance(Point,Stroke.Center)-Stroke.Radius;
                if(Stroke.Subtract){
                    Result=MathF.Max(Result,-Ball);
                    continue;
                }
                var Smooth=Stroke.Radius*0.35f;
                var Share=Math.Clamp(0.5f+0.5f*(Ball-Result)/Smooth,0f,1f);
                Result=Ball+(Result-Ball)*Share-Smooth*Share*(1f-Share);
            }
            return Result;
        }
    }
}

/// <summary>Vector3 は値をフィールドで持つので、ほかの編集データとは分けて設定する。</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,
    WriteIndented=true,
    IncludeFields=true,
    UseStringEnumConverter=true)]
[JsonSerializable(typeof(DccShapeRecipe))]
[JsonSerializable(typeof(DccPoseRecipe))]
[JsonSerializable(typeof(DccMaterialRecipe))]
internal sealed partial class DccShapeJsonContext:JsonSerializerContext;
