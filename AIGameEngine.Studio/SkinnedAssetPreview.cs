using System.Numerics;
using AIGameEngine.Import.Gltf;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using static AIGameEngine.Studio.AssetPreviewDrawing;
namespace AIGameEngine.Studio;
internal static class SkinnedAssetPreview{
    internal sealed record ThumbnailClip(ImportedSkin Skin,ImportedAnimationClip Clip,ThumbnailTriangle[]Surface);
    internal readonly record struct ThumbnailVertex(Vector3 Position,(ushort Joint,float Weight)[]Influences){
        internal Vector3 Project(Matrix4x4[]Palette){
            var Position=Vector3.Zero;
            foreach(var(Joint,Weight)in this.Influences){Position+=Vector3.Transform(this.Position,Palette[Joint])*Weight;}
            Vector3 選んだ値;
            if(this.Influences.Length==0){
                選んだ値=this.Position;
            }else{
                選んだ値=Position;
            }
            return CameraPoint(選んだ値);
        }
    }
    internal readonly record struct ThumbnailTriangle(ThumbnailVertex A,ThumbnailVertex B,ThumbnailVertex C,Vector4 Color);
    private static ThumbnailTriangle[]ReadThumbnailSurface(ImportedScene Scene,int SkinIndex){
        const int Limit=192;
        var Nodes=Scene.Nodes.Where(Node=>Node.SkinIndex==SkinIndex&&Node.MeshIndex is int Mesh&&Scene.Meshes[Mesh].Influences!=null).ToArray();
        var Count=Nodes.Sum(Node=>(long)Scene.Meshes[Node.MeshIndex!.Value].Indices.Count/3);
        var Step=Math.Max(1,(Count+Limit-1)/Limit);
        var JointCount=Scene.Skins[SkinIndex].JointNames.Count;
        var Surface=new List<ThumbnailTriangle>();
        long TriangleIndex=0;
        foreach(var Node in Nodes){
            var Mesh=Scene.Meshes[Node.MeshIndex!.Value];
            var Influence=Mesh.Influences!;
            Vector4 Color;
            if(Node.MaterialIndex is int Material){
                Color=Scene.Materials[Material].BaseColorFactor;
            }else{
                Color=Vector4.One;
            }
            ThumbnailVertex Vertex(int VertexIndex){
                var Offset=VertexIndex*ImportedSkinInfluences.InfluencesPerVertex;
                var Weights=new List<(ushort Joint,float Weight)>(ImportedSkinInfluences.InfluencesPerVertex);
                for(var Slot=0;Slot<ImportedSkinInfluences.InfluencesPerVertex;Slot++){
                    var Joint=Influence.JointIndices[Offset+Slot];
                    var Weight=Influence.Weights[Offset+Slot];
                    if(Joint<JointCount&&Weight>0){Weights.Add((Joint,Weight));}
                }
                return new(Mesh.Positions[VertexIndex],Weights.ToArray());
            }
            for(var Index=0;Index<Mesh.Indices.Count;Index+=3,TriangleIndex++){
                if(TriangleIndex%Step!=0){continue;}
                Surface.Add(new(Vertex((int)Mesh.Indices[Index]),Vertex((int)Mesh.Indices[Index+1]),Vertex((int)Mesh.Indices[Index+2]),Color));
            }
        }
        return Surface.ToArray();
    }
    private sealed class ThumbnailSurface{
        private static readonly Vector3 Light=Vector3.Normalize(new(.4f,.75f,-.5f));
        private readonly ThumbnailTriangle[]Triangles;
        private readonly(Vector3 A,Vector3 B,Vector3 C)[]Projected;
        private readonly(float Depth,int Index)[]Depths;
        private readonly Polygon[]Shapes;
        internal ThumbnailSurface(Canvas View,ThumbnailTriangle[]Surface,int Limit){
            var Step=Math.Max(1,(Surface.Length+Limit-1)/Limit);
            this.Triangles=Surface.Where((_,Index)=>Index%Step==0).ToArray();
            this.Projected=new(Vector3,Vector3,Vector3)[this.Triangles.Length];
            this.Depths=new(float,int)[this.Triangles.Length];
            this.Shapes=new Polygon[this.Triangles.Length];
            for(var Index=0;Index<this.Shapes.Length;Index++){
                var Shape=new Polygon{Fill=new SolidColorBrush(),IsHitTestVisible=false};
                this.Shapes[Index]=Shape;
                View.Children.Add(Shape);
            }
        }
        internal bool HasGeometry=>this.Shapes.Length>0;
        internal void Project(Matrix4x4[]Palette){
            for(var Index=0;Index<this.Triangles.Length;Index++){
                var Triangle=this.Triangles[Index];
                this.Projected[Index]=(Triangle.A.Project(Palette),Triangle.B.Project(Palette),Triangle.C.Project(Palette));
            }
        }
        internal void ExtendBounds(ref Vector3 Min,ref Vector3 Max){
            foreach(var(A,B,C)in this.Projected){
                Min=Vector3.Min(Min,Vector3.Min(A,Vector3.Min(B,C)));
                Max=Vector3.Max(Max,Vector3.Max(A,Vector3.Max(B,C)));
            }
        }
        internal void Draw(Vector3 Center,float Scale){
            for(var Index=0;Index<this.Shapes.Length;Index++){
                var(A,B,C)=this.Projected[Index];
                var Shape=this.Shapes[Index];
                Shape.Points=new PointCollection{ThumbnailPoint(A-Center,Scale),ThumbnailPoint(B-Center,Scale),ThumbnailPoint(C-Center,Scale)};
                var Normal=Vector3.Cross(B-A,C-A);
                float Brightness;
                if(Normal.LengthSquared()>0){
                    Brightness=.4f+.6f*MathF.Abs(Vector3.Dot(Vector3.Normalize(Normal),Light));
                }else{
                    Brightness=.4f;
                }
                var Tint=this.Triangles[Index].Color;
                byte Channel(float Value)=>(byte)Math.Clamp(255*MathF.Sqrt(Math.Max(0,Value)*Brightness),0f,255f);
                ((SolidColorBrush)Shape.Fill).Color=Color.FromArgb(255,Channel(Tint.X),Channel(Tint.Y),Channel(Tint.Z));
                this.Depths[Index]=(A.Z+B.Z+C.Z,Index);
            }
            Array.Sort(this.Depths);
            for(var Rank=0;Rank<this.Depths.Length;Rank++){Canvas.SetZIndex(this.Shapes[this.Depths[Rank].Index],Rank);}
        }
    }
    internal static bool HasCompatibleSkin(ImportedScene Scene,ImportedAnimationClip Clip)=>FindSkin(Scene,Clip)>=0;
    internal static ThumbnailClip?PrepareThumbnailClip(ImportedScene Scene,ImportedAnimationClip Clip){
        var Index=FindSkin(Scene,Clip);
        if(Index<0){
            return null;
        }else{
            return new(Scene.Skins[Index],Clip,ReadThumbnailSurface(Scene,Index));
        }
    }
    private static int FindSkin(ImportedScene Scene,ImportedAnimationClip Clip){
        for(var Index=0;Index<Scene.Skins.Count;Index++){
            var Skin=Scene.Skins[Index];
            if(Clip.Tracks.Any(Track=>Skin.JointNames.Contains(Track.JointName))){return Index;}
        }
        return-1;
    }
    private static T Sample<T>(ImportedKeys<T>?Keys,float Time,T Rest,Func<T,T,float,T>Interpolate)where T:struct{
        if(Keys==null||Keys.Times.Count==0){return Rest;}
        var Index=0;
        while(Index+1<Keys.Times.Count&&Time>=Keys.Times[Index+1]){Index++;}
        if(Keys.Step||Time<=Keys.Times[Index]||Index+1>=Keys.Times.Count){return Keys.Values[Index];}
        var Fraction=(Time-Keys.Times[Index])/(Keys.Times[Index+1]-Keys.Times[Index]);
        return Interpolate(Keys.Values[Index],Keys.Values[Index+1],Fraction);
    }
    internal static(Canvas View,Action<float>Draw)CreateThumbnailClip(ThumbnailClip Preview,int MaximumTriangles=192){
        var(Skin,Clip,Surface)=Preview;
        var Canvas=NewThumbnail();
        var Tracks=Clip.Tracks.GroupBy(Track=>Track.JointName).ToDictionary(Group=>Group.Key,Group=>Group.First());
        var Count=Skin.JointNames.Count;
        var Joints=new Matrix4x4[Count];
        var Palette=new Matrix4x4[Count];
        var Resolved=new bool[Count];
        var MeshPreview=new ThumbnailSurface(Canvas,Surface,MaximumTriangles);
        int MarkerCount;
        if(MeshPreview.HasGeometry){
            MarkerCount=0;
        }else{
            MarkerCount=Count;
        }
        var Tint=new SolidColorBrush(Color.FromArgb(255,118,202,235));
        var Lines=Enumerable.Range(0,MarkerCount).Select(_=>new Line{Stroke=Tint,StrokeThickness=1.4}).ToArray();
        var Markers=Enumerable.Range(0,MarkerCount).Select(_=>new Ellipse{Width=3,Height=3,Fill=Tint}).ToArray();
        for(var Index=0;Index<MarkerCount;Index++){if(Skin.ParentIndices[Index]>=0){Canvas.Children.Add(Lines[Index]);}}
        foreach(var Marker in Markers){Canvas.Children.Add(Marker);}
        Matrix4x4 Joint(int Index,float Time){
            if(Resolved[Index]){return Joints[Index];}
            Tracks.TryGetValue(Skin.JointNames[Index],out var Track);
            var Local=Matrix4x4.CreateScale(Sample(Track?.Scale,Time,Skin.RestScales[Index],Vector3.Lerp))
                *Matrix4x4.CreateFromQuaternion(Sample(Track?.Rotation,Time,Skin.RestRotations[Index],Quaternion.Slerp))
                *Matrix4x4.CreateTranslation(Sample(Track?.Translation,Time,Skin.RestTranslations[Index],Vector3.Lerp));
            var Parent=Skin.ParentIndices[Index];
            Matrix4x4 選んだ値2;
            if(Parent<0){
                選んだ値2=Skin.SkeletonTransform;
            }else{
                選んだ値2=Joint(Parent,Time);
            }
            var Model=Local*選んだ値2;
            Resolved[Index]=true;
            return Joints[Index]=Model;
        }
        var Min=new Vector3(float.PositiveInfinity);
        var Max=new Vector3(float.NegativeInfinity);
        void Pose(float Time){
            Array.Clear(Resolved);
            for(var Index=0;Index<Count;Index++){Palette[Index]=Skin.InverseBindMatrices[Index]*Joint(Index,Time);}
        }
        for(var SampleIndex=0;SampleIndex<=12;SampleIndex++){
            var Time=Clip.DurationSeconds*SampleIndex/12;
            Pose(Time);
            if(MeshPreview.HasGeometry){
                MeshPreview.Project(Palette);
                MeshPreview.ExtendBounds(ref Min,ref Max);
            }else{
                foreach(var JointMatrix in Joints){
                    var Position=CameraPoint(JointMatrix.Translation);
                    Min=Vector3.Min(Min,Position);
                    Max=Vector3.Max(Max,Position);
                }
            }
        }
        var Center=(Min+Max)*.5f;
        var Scale=.8f*Math.Min(ThumbnailHeight/Math.Max(Max.Y-Min.Y,.001f),ThumbnailWidth/Math.Max(Max.X-Min.X,.001f));
        void Draw(float Time){
            Pose(Time);
            if(MeshPreview.HasGeometry){
                MeshPreview.Project(Palette);
                MeshPreview.Draw(Center,Scale);
                return;
            }
            for(var Index=0;Index<MarkerCount;Index++){
                var B=ThumbnailPoint(CameraPoint(Joints[Index].Translation)-Center,Scale);
                Microsoft.UI.Xaml.Controls.Canvas.SetLeft(Markers[Index],B.X-1.5);
                Microsoft.UI.Xaml.Controls.Canvas.SetTop(Markers[Index],B.Y-1.5);
                var Parent=Skin.ParentIndices[Index];
                if(Parent<0){continue;}
                var A=ThumbnailPoint(CameraPoint(Joints[Parent].Translation)-Center,Scale);
                (Lines[Index].X1,Lines[Index].Y1,Lines[Index].X2,Lines[Index].Y2)=(A.X,A.Y,B.X,B.Y);
            }
        }
        Draw(0);
        return(Canvas,Draw);
    }
}
