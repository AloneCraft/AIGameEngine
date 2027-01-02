using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Rendering;
/// <summary>
/// 幅の違うぼけを重ねる、光のにじみの設定。
/// </summary>
/// <param name="Threshold">この明るさから、にじみ始める。-1 以下なら、暗い所もすべてにじむ。</param>
/// <param name="SizeScale">どのぼけの幅にも掛ける倍率。</param>
/// <param name="Layers">重ねるぼけ。</param>
public readonly record struct BloomGlow(float Threshold,float SizeScale,BloomLayers Layers){
    public bool IsValid{
        get{
            if(!float.IsFinite(this.Threshold)||!(this.SizeScale>=0f&&this.SizeScale<=64f)){return false;}
            for(var Index=0;Index<BloomLayers.Count;Index++){
                var Layer=this.Layers[Index];
                if(!(Layer.W>=0f&&Layer.W<=1000f&&Vector4.Min(Layer,Vector4.Zero)==Vector4.Zero&&Vector4.Max(Layer,new(1000f))==new Vector4(1000f))){return false;}
            }
            return true;
        }
    }
    /// <summary>
    /// 強さ <paramref name="Intensity"/> で広げるときの、元の絵に残す割合と、ぼけに掛ける強さ。
    /// レンズは光を増やさないので、ぼけに回す分を元の絵から引く。一様な面の明るさは変わらない。
    /// <see cref="Threshold"/> を指定したときは作品の表現なので、元の絵は減らさない。
    /// </summary>
    public (Vector3 Scene,float Glow) Shares(float Intensity){
        if(this.Threshold>-1f){return (Vector3.One,Intensity);}
        var Scattered=Vector3.Zero;
        foreach(var Layer in this.Layers){
            if(Layer.W>0f){Scattered+=new Vector3(Layer.X,Layer.Y,Layer.Z);}
        }
        Scattered*=Intensity/BloomLayers.Count;
        // 全部の光より多くは、ぼけに回せない。
        var Most=Math.Max(Scattered.X,Math.Max(Scattered.Y,Scattered.Z));
        if(Most>1f){return (Vector3.One-Scattered/Most,Intensity/Most);}
        return (Vector3.One-Scattered,Intensity);
    }
}
/// <summary>重ねるぼけの一覧。XYZ が掛ける色、W が幅（画面の幅に対する％）。番号が大きいほど、小さく縮めた絵をぼかす。</summary>
[InlineArray(Count)]
public struct BloomLayers:IEquatable<BloomLayers>{
    public const int Count=6;
    private Vector4 First;
    /// <summary>Unreal の既定の値。</summary>
    public static BloomLayers Unreal{get;}=Create([
        new(0.3465f,0.3465f,0.3465f,0.3f),new(0.138f,0.138f,0.138f,1f),new(0.1176f,0.1176f,0.1176f,2f),
        new(0.066f,0.066f,0.066f,10f),new(0.066f,0.066f,0.066f,30f),new(0.061f,0.061f,0.061f,64f),
    ]);
    private static BloomLayers Create(ReadOnlySpan<Vector4> Values){
        var Result=default(BloomLayers);
        Values.CopyTo(Result);
        return Result;
    }
    /// <summary>「幅,赤,緑,青」を | で並べた文字を読む。書いていない段は Unreal の既定のまま。</summary>
    public static BloomLayers Parse(string Text){
        var Result=Unreal;
        if(string.IsNullOrWhiteSpace(Text)){return Result;}
        var Rows=Text.Split('|');
        if(Rows.Length>Count){throw new FormatException(T($"にじみのぼけは {Count} 枚まで：{Text}",$"At most {Count} bloom blurs are allowed: {Text}",$"Se admiten como máximo {Count} desenfoques de resplandor: {Text}",$"泛光模糊最多 {Count} 层：{Text}",$"번짐 블러는 {Count}개까지입니다: {Text}"));}
        for(var Index=0;Index<Rows.Length;Index++){
            if(string.IsNullOrWhiteSpace(Rows[Index])){continue;}
            var Cells=Rows[Index].Split(',');
            if(Cells.Length!=4){throw new FormatException(T($"にじみのぼけは「幅,赤,緑,青」で書く：{Rows[Index]}",$"Write a bloom blur as \"width,red,green,blue\": {Rows[Index]}",$"Escribe un desenfoque de resplandor como \"ancho,rojo,verde,azul\": {Rows[Index]}",$"泛光模糊按「宽度,红,绿,蓝」书写：{Rows[Index]}",$"번짐 블러는 \"너비,빨강,초록,파랑\"으로 씁니다: {Rows[Index]}"));}
            float Cell(int At)=>float.Parse(Cells[At],NumberStyles.Float,CultureInfo.InvariantCulture);
            Result[Index]=new(Cell(1),Cell(2),Cell(3),Cell(0));
        }
        return Result;
    }
    public readonly bool Equals(BloomLayers Other)=>((ReadOnlySpan<Vector4>)this).SequenceEqual(Other);
    public override readonly bool Equals(object?Value)=>Value is BloomLayers Other&&this.Equals(Other);
    public override readonly int GetHashCode(){
        var Hash=new HashCode();
        foreach(var Layer in this){Hash.Add(Layer);}
        return Hash.ToHashCode();
    }
    public static bool operator==(BloomLayers Left,BloomLayers Right)=>Left.Equals(Right);
    public static bool operator!=(BloomLayers Left,BloomLayers Right)=>!Left.Equals(Right);
}
