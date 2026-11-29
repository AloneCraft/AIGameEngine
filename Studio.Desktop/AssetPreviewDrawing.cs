using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace AIGameEngine.Studio;

internal static class AssetPreviewDrawing {
    internal const int ThumbnailWidth=152,ThumbnailHeight=76;
    internal static Canvas NewThumbnail()=>new(){Width=ThumbnailWidth,Height=ThumbnailHeight,
        Background=new SolidColorBrush(Color.FromArgb(255,20,38,51)),HorizontalAlignment=HorizontalAlignment.Left};

    internal static Vector3 CameraPoint(Vector3 Position)=>Vector3.Transform(Position,Quaternion.CreateFromYawPitchRoll(.54f,.36f,0));
    internal static Point ThumbnailPoint(Vector3 Position,float Scale)=>new(ThumbnailWidth*.5+Position.X*Scale,ThumbnailHeight*.5-Position.Y*Scale);

    internal static Canvas MeshThumbnail(ScenePreviewGeometry Geometry,int MaximumTriangles=240){
        var Canvas=NewThumbnail();
        var Vertices=Geometry.Vertices;
        const int Stride=ScenePreviewGeometry.VertexStride;
        var TriangleCount=Vertices.Length/(3*Stride);
        var Step=Math.Max(1,(TriangleCount+MaximumTriangles-1)/MaximumTriangles);
        var Scale=ThumbnailHeight*.44f/Math.Max(Geometry.Radius,.001f);
        Vector3 Position(int Offset)=>CameraPoint(new Vector3(Vertices[Offset],Vertices[Offset+1],Vertices[Offset+2])-Geometry.Center);
        var Triangles=new List<(Vector3 A,Vector3 B,Vector3 C,Color Tint)>();
        for(var I=0;I<TriangleCount;I+=Step){
            var Offset=I*3*Stride;
            var Light=.46f+.54f*Vertices[Offset+16];
            byte Channel(int ChannelOffset)=>(byte)Math.Clamp(255f*MathF.Sqrt(Math.Max(0,Vertices[Offset+ChannelOffset]*Light)),42f,255f);
            Triangles.Add((Position(Offset),Position(Offset+Stride),Position(Offset+2*Stride),Color.FromArgb(255,Channel(3),Channel(4),Channel(5))));
        }
        foreach(var Triangle in Triangles.OrderBy(Triangle=>Triangle.A.Z+Triangle.B.Z+Triangle.C.Z)){
            Canvas.Children.Add(new Polygon{Fill=new SolidColorBrush(Triangle.Tint),Points=new PointCollection{
                ThumbnailPoint(Triangle.A,Scale),ThumbnailPoint(Triangle.B,Scale),ThumbnailPoint(Triangle.C,Scale)}});
        }
        return Canvas;
    }
}
