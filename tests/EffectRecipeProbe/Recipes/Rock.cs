using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Recipes;
using CSharpGameEngine.Runtime.Windows;

namespace EffectRecipeProbe.Recipes;

/// <summary>でこぼこの石。球の面を細かく分け、場所ごとの乱れで押し引きする。</summary>
public sealed class Rock:IShapeRecipe {
    public float Radius=0.5f;
    /// <summary>1 つの面を縦横に分ける数。</summary>
    public int Detail=24;
    /// <summary>でこぼこの深さ（半径に対する割合）。</summary>
    public float Roughness=0.35f;
    public Vector3 Stretch=new(1.2f,0.8f,1f);

    public void Make(ProceduralShape Shape,ref EffectRandom Random){
        // 種から決めた場所の乱れを使うと、種ごとに違う石になる。
        var Offset=Random.InBox()*100f;
        Vector3 At(Vector3 Direction)=>Vector3.Normalize(Direction)*(this.Radius*(1f+this.Roughness*ShapeNoise.Rough(Vector3.Normalize(Direction)*1.3f+Offset,4)))*this.Stretch;
        foreach(var Side in (Vector3[])[Vector3.UnitX,-Vector3.UnitX,Vector3.UnitY,-Vector3.UnitY,Vector3.UnitZ,-Vector3.UnitZ]){
            var Across=new Vector3(Side.Y,Side.Z,Side.X);
            var Up=Vector3.Cross(Side,Across);
            var Points=new int[(this.Detail+1)*(this.Detail+1)];
            for(var Row=0;Row<=this.Detail;Row++){
                for(var Column=0;Column<=this.Detail;Column++){
                    var (U,V)=(Column*2f/this.Detail-1f,Row*2f/this.Detail-1f);
                    const float Small=0.01f;
                    Vector3 Around(float MoreU,float MoreV)=>At(Side+Across*(U+MoreU)+Up*(V+MoreV));
                    var AlongU=Around(Small,0f)-Around(-Small,0f);
                    var Normal=Vector3.Normalize(Vector3.Cross(AlongU,Around(0f,Small)-Around(0f,-Small)));
                    if(Vector3.Dot(Normal,Side+Across*U+Up*V)<0f){ Normal=-Normal; }
                    Points[Row*(this.Detail+1)+Column]=Shape.Point(Around(0f,0f),Normal,Vector3.Normalize(AlongU),new((U+1f)*this.Radius,(V+1f)*this.Radius));
                }
            }
            for(var Row=0;Row<this.Detail;Row++){
                for(var Column=0;Column<this.Detail;Column++){
                    var First=Row*(this.Detail+1)+Column;
                    Shape.Triangle(Points[First],Points[First+1],Points[First+this.Detail+2],Side);
                    Shape.Triangle(Points[First],Points[First+this.Detail+2],Points[First+this.Detail+1],Side);
                }
            }
        }
    }
}
