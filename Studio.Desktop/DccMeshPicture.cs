using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>編集中の形を絵にする。造形の画面と、3D ビューポートの直接編集の両方が使う。</summary>
internal static class DccMeshPicture{
    private static readonly Vector3 Clay=new(0.60f,0.50f,0.88f);

    /// <summary>三角形を、遠い物から順に塗る。描けない場所にある頂点を含む三角形は飛ばす。</summary>
    /// <param name="Project">頂点を、絵の中の画素の場所と、手前からの距離にする。カメラの後ろなら null。</param>
    /// <param name="Forward">見ている向き。</param>
    /// <param name="Tints">頂点ごとの表示色（0～1）。省くと粘土の色になる。</param>
    internal static void Draw(SKCanvas Canvas,DccMeshData Mesh,Vector3 Offset,Vector3 Forward,Func<Vector3,(SKPoint At,float Depth)?> Project,IReadOnlyList<Vector3>? Tints=null){
        var Count=Mesh.Positions.Length;
        var Places=new SKPoint[Count];
        var Depths=new float[Count];
        var Colors=new SKColor[Count];
        var Light=Vector3.Normalize(new Vector3(0.35f,0.8f,0f)-Forward);
        for(var Index=0;Index<Count;Index++){
            Depths[Index]=float.NaN;
            if(Project(Mesh.Positions[Index]+Offset) is not {} Seen){continue;}
            Places[Index]=Seen.At;
            Depths[Index]=Seen.Depth;
            var Normal=Mesh.Normals[Index];
            var Lit=0.28f+0.62f*Math.Max(0f,Vector3.Dot(Normal,Light))+0.10f*Math.Max(0f,Normal.Y);
            var Base=Clay;
            if(Tints!=null){Base=Tints[Index];}
            Colors[Index]=new SKColor(Shade(Base.X*Lit),Shade(Base.Y*Lit),Shade(Base.Z*Lit));
        }
        var Order=new int[Mesh.Indices.Length/3];
        var Keys=new float[Order.Length];
        var Used=0;
        for(var Triangle=0;Triangle<Order.Length;Triangle++){
            var Far=Depths[Mesh.Indices[Triangle*3]]+Depths[Mesh.Indices[Triangle*3+1]]+Depths[Mesh.Indices[Triangle*3+2]];
            if(float.IsNaN(Far)){continue;}
            Order[Used]=Triangle;
            Keys[Used]=-Far;
            Used++;
        }
        if(Used==0){return;}
        Array.Sort(Keys,Order,0,Used);
        var Corners=new SKPoint[Used*3];
        var Paints=new SKColor[Used*3];
        for(var Index=0;Index<Used;Index++){
            for(var Corner=0;Corner<3;Corner++){
                var Vertex=Mesh.Indices[Order[Index]*3+Corner];
                Corners[Index*3+Corner]=Places[Vertex];
                Paints[Index*3+Corner]=Colors[Vertex];
            }
        }
        using var Paint=new SKPaint{IsAntialias=false};
        using var Vertices=SKVertices.CreateCopy(SKVertexMode.Triangles,Corners,Paints);
        Canvas.DrawVertices(Vertices,SKBlendMode.Dst,Paint);
    }

    /// <summary>縦横 2 倍で描いてから縮めて、形の縁の階段を目立たなくする。画素がとても多い絵は、段が細かいので、そのまま描く。</summary>
    /// <param name="Scale">描く側の座標の 1 が、<paramref name="Target"/> の何画素になるか。</param>
    internal static void DrawSmooth(SKBitmap Target,float Scale,Action<SKCanvas> Draw){
        const int MostPixels=1_500_000;
        using var Canvas=new SKCanvas(Target);
        if(Target.Width*Target.Height>MostPixels){
            Canvas.Scale(Scale);
            Draw(Canvas);
            Canvas.Flush();
            return;
        }
        using var Fine=new SKBitmap(Target.Info.WithSize(Target.Width*2,Target.Height*2));
        using(var Large=new SKCanvas(Fine)){
            Large.Scale(Scale*2);
            Draw(Large);
            Large.Flush();
        }
        using var Pixels=Fine.PeekPixels();
        using var Picture=SKImage.FromPixels(Pixels);
        Canvas.Clear(SKColors.Transparent);
        Canvas.DrawImage(Picture,new SKRect(0,0,Target.Width,Target.Height),new SKSamplingOptions(SKFilterMode.Linear));
        Canvas.Flush();
    }

    private static byte Shade(float Linear)=>(byte)(255f*Math.Clamp(Linear,0f,1f));
}
