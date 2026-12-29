using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;

namespace CSharpGameEngine.Drawing.Tests;

/// <summary>描く物 1 つ。<paramref name="Surface"/> が null なら、普通の不透明な表面。</summary>
internal sealed record Prop(Shape Shape,Matrix4x4 World,StageSurface?Surface) {
    internal Vector3 Color { get;init; }=new(0.5f);
    internal Vector3 Glow { get;init; }
    internal float Roughness { get;init; }=1f;
    /// <summary>基本色の画像の番号。0 は白、2 は左半分だけ透明な白。</summary>
    internal uint ColorTexture { get;init; }
    /// <summary>影だけを落とし、絵には出さない。</summary>
    internal bool ShadowOnly { get;init; }
    /// <summary>絵に使う入口を、表面の設定によらず選ぶ。</summary>
    internal string?PixelEntry { get;init; }
}

/// <summary>場面の光とカメラ。</summary>
internal sealed record Stage {
    internal const int Size=256;
    internal static readonly float Fov=MathF.PI/6f;
    internal Vector3 Eye { get;init; }=new(0f,0f,6f);
    /// <summary>太陽へ向かう向きと、明るさ。</summary>
    internal Vector3 Sun { get;init; }=Vector3.UnitX;
    internal Vector3 SunLight { get;init; }=new(MathF.PI);
    internal bool SunShadow { get;init; }
    internal Vector3 Ambient { get;init; }
    /// <summary>影のない点の光。x、y、z は位置、w は届く距離。</summary>
    internal Vector4?Lamp { get;init; }
    internal Vector3 LampLight { get;init; }
    internal float FogDensity { get;init; }
    internal Vector3 FogColor { get;init; }
    internal float Exposure { get;init; }=1f;
    internal bool Orthographic { get;init; }

    internal float OrthographicSize=>4f;
    /// <summary>カメラから <paramref name="Depth"/> だけ前での、1 画素の大きさ[m]。</summary>
    internal float PixelMeters(float Depth){
        if(this.Orthographic){ return this.OrthographicSize/Size; }
        return 2f*Depth*MathF.Tan(Fov*0.5f)/Size;
    }

    internal (Matrix4x4 ViewProjection,RenderViewDepth Depth)Camera(){
        var View=Matrix4x4.CreateLookAt(this.Eye,Vector3.Zero,Vector3.UnitY);
        if(this.Orthographic){
            var Flat=View*Matrix4x4.CreateOrthographic(this.OrthographicSize,this.OrthographicSize,0.1f,50f);
            return (Flat,RenderViewDepth.ForOrthographic(Flat));
        }
        Assert.True(RadialDepthProjection.TryCreate(RadialDepthCurve.Default,0.1f,1000f,Fov,1f,out var Projection));
        return (View*Projection.CreateAuxiliaryProjection(Fov,1f),RenderViewDepth.ForPerspective(Projection));
    }

    /// <summary>画素の中心を通る線。</summary>
    internal (Vector3 From,Vector3 Along)Ray(int X,int Y){
        Assert.True(Matrix4x4.Invert(this.Camera().ViewProjection,out var Inverse));
        Vector2 Place=new((X+0.5f)/Size*2f-1f,1f-(Y+0.5f)/Size*2f);
        var Near=Vector4.Transform(new Vector4(Place,0f,1f),Inverse);
        var Far=Vector4.Transform(new Vector4(Place,0.9f,1f),Inverse);
        var From=new Vector3(Near.X,Near.Y,Near.Z)/Near.W;
        return (From,Vector3.Normalize(new Vector3(Far.X,Far.Y,Far.Z)/Far.W-From));
    }
}

/// <summary>描き終えた絵。色は符号化したまま持つ。</summary>
internal sealed class StagePicture(Vector4[]Encoded,float[]Distances,float[]Depths) {
    internal Vector3 EncodedAt(int X,int Y)=>new(Encoded[Y*Stage.Size+X].X,Encoded[Y*Stage.Size+X].Y,Encoded[Y*Stage.Size+X].Z);
    /// <summary>対数を戻した、線形の色。式は製品の決まり（0 から 256 倍まで log2）を手で書いたもの。</summary>
    internal Vector3 At(int X,int Y){
        var Value=this.EncodedAt(X,Y);
        return new((MathF.Pow(2f,Value.X)-1f)/256f,(MathF.Pow(2f,Value.Y)-1f)/256f,(MathF.Pow(2f,Value.Z)-1f)/256f);
    }
    internal float DistanceAt(int X,int Y)=>Distances[Y*Stage.Size+X];
    internal float DepthAt(int X,int Y)=>Depths[Y*Stage.Size+X];
    internal bool IsEmpty(int X,int Y)=>Distances[Y*Stage.Size+X]==0f;

    internal static bool Near(Vector3 A,Vector3 B,float Tolerance=0.004f)=>Vector3.Abs(A-B) is var Gap&&Gap.X<Tolerance&&Gap.Y<Tolerance&&Gap.Z<Tolerance;
    internal static IEnumerable<(int X,int Y)>Pixels(){
        for(var Y=0;Y<Stage.Size;Y++){
            for(var X=0;X<Stage.Size;X++){ yield return (X,Y); }
        }
    }
    internal int Count(Vector3 Color)=>Pixels().Count(At=>!this.IsEmpty(At.X,At.Y)&&Near(this.At(At.X,At.Y),Color));

    internal static StagePicture Draw(Stage Stage,params Prop[]Props)=>VulkanStage.Shared.Draw(Stage,Props);
}
