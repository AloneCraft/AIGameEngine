using System.Numerics;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
namespace AIGameEngine.Studio;
internal static class SceneGizmoOverlay{
    private static readonly Color[]Colors=[
        Color.FromArgb(255,255,100,100),Color.FromArgb(255,101,220,133),Color.FromArgb(255,96,172,255),
    ];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Canvas,Visuals>Cache=new();
    internal static void Draw(Canvas Target,SceneGizmo?Gizmo)=>Cache.GetValue(Target,Canvas=>new Visuals(Canvas)).Update(Gizmo);
    private sealed class Visuals{
        private readonly Canvas Lights=new(){IsHitTestVisible=false};
        private readonly List<Polyline>LightLines=[];
        private readonly List<TextBlock>LightHandles=[];
        private readonly SolidColorBrush LightBrush=new(Microsoft.UI.Colors.Khaki);
        private readonly Line[]Lines=[new(),new(),new()];
        private readonly Polygon[]Arrows=[new(),new(),new()];
        private readonly Polygon[]Planes=[new(),new(),new()];
        private readonly Rectangle[]Ends=[new(),new(),new()];
        private readonly Polyline[]Rings=[new(),new(),new()];
        private readonly Rectangle Center=new(){Width=12,Height=12,Fill=new SolidColorBrush(Microsoft.UI.Colors.White)};
        private readonly Polygon Sector=new(){Fill=new SolidColorBrush(Color.FromArgb(85,255,210,80)),
            Stroke=new SolidColorBrush(Microsoft.UI.Colors.Gold),StrokeThickness=1};
        private readonly Polyline Radii=new(){Stroke=new SolidColorBrush(Microsoft.UI.Colors.Gold),StrokeThickness=2};
        private readonly TextBlock Angle=new(){Foreground=new SolidColorBrush(Microsoft.UI.Colors.White),FontSize=13};
        private readonly SolidColorBrush[]Brushes=Colors.Select(Color=>new SolidColorBrush(Color)).ToArray();
        private readonly SolidColorBrush Active=new(Microsoft.UI.Colors.Gold);
        private readonly SolidColorBrush White=new(Microsoft.UI.Colors.White);
        private readonly SolidColorBrush PlaneActive=new(Color.FromArgb(150,255,215,0));
        private readonly SolidColorBrush[]PlaneFills=[
            new(Color.FromArgb(72,245,175,95)),new(Color.FromArgb(72,91,213,215)),new(Color.FromArgb(72,196,138,248)),
        ];
        internal Visuals(Canvas Target){
            Target.Children.Add(this.Lights);
            Target.Children.Add(this.Sector);
            foreach(var Plane in this.Planes){Target.Children.Add(Plane);}
            for(var I=0;I<3;I++){
                this.Lines[I].StrokeThickness=this.Rings[I].StrokeThickness=2;
                this.Ends[I].Width=this.Ends[I].Height=8;
                Target.Children.Add(this.Lines[I]);Target.Children.Add(this.Arrows[I]);
                Target.Children.Add(this.Ends[I]);Target.Children.Add(this.Rings[I]);
            }
            Target.Children.Add(this.Center);Target.Children.Add(this.Radii);Target.Children.Add(this.Angle);
        }
        internal void Update(SceneGizmo?Gizmo){
            this.UpdateLights(Gizmo?.LightGuides()??[]);
            var Rotation=Gizmo?.Mode=="Rotation";
            var Scale=Gizmo?.Mode=="Scale";
            for(var I=0;I<3;I++){
                var Selected=Gizmo?.HighlightedAxis;
                (int,int)PlaneSelected;
                if(Selected is>=4){
                    PlaneSelected=SceneGizmo.PlaneAxes(Selected.Value-4);
                }else{
                    PlaneSelected=(-1,-1);
                }
                SolidColorBrush Brush;
                if(Selected==I||PlaneSelected.Item1==I||PlaneSelected.Item2==I){
                    Brush=this.Active;
                }else{
                    Brush=this.Brushes[I];
                }
                Vector2[]Plane;
                if(Rotation){
                    Plane=[];
                }else{
                    Plane=Gizmo?.ScreenPlane(I)??[];
                }
                this.Planes[I].Visibility=Visible(Plane.Length==4);
                if(Plane.Length==4){
                    if(Selected==4+I){
                        this.Planes[I].Fill=this.PlaneActive;
                    }else{
                        this.Planes[I].Fill=this.PlaneFills[I];
                    }
                    if(Selected==4+I){
                        this.Planes[I].Stroke=this.Active;
                    }else{
                        this.Planes[I].Stroke=this.Brushes[I];
                    }
                    SetPoints(this.Planes[I].Points,Plane);
                }
                Vector2[]Ring;
                if(Rotation){
                    Ring=Gizmo!.ScreenRotationRing(I);
                }else{
                    Ring=[];
                }
                var ShowRing=Ring.Length>1;
                this.Rings[I].Visibility=Visible(ShowRing);
                if(ShowRing){this.Rings[I].Stroke=Brush;SetPoints(this.Rings[I].Points,Ring);}
                (Vector2 A,Vector2 B)?Axis;
                if(Rotation){
                    Axis=null;
                }else{
                    Axis=Gizmo?.ScreenAxis(I);
                }
                var ShowAxis=Axis is{}Segment&&Vector2.DistanceSquared(Segment.A,Segment.B)>=1;
                this.Lines[I].Visibility=Visible(ShowAxis);
                this.Arrows[I].Visibility=Visible(ShowAxis&&!Scale);
                this.Ends[I].Visibility=Visible(ShowAxis&&Scale);
                if(!ShowAxis||Axis is not{}Pair){continue;}
                var(Start,End)=Pair;
                var Line=this.Lines[I];
                (Line.X1,Line.Y1,Line.X2,Line.Y2)=(Start.X,Start.Y,End.X,End.Y);
                Line.Stroke=Brush;
                if(Scale){
                    this.Ends[I].Fill=Brush;
                    Place(this.Ends[I],End,4);
                }else{
                    var Direction=Vector2.Normalize(End-Start);
                    var Base=End-Direction*10;
                    var Side=new Vector2(-Direction.Y,Direction.X)*4;
                    this.Arrows[I].Fill=Brush;
                    SetPoints(this.Arrows[I].Points,[End,Base+Side,Base-Side]);
                }
            }
            var Pivot=Gizmo?.ScreenPivot;
            this.Center.Visibility=Visible(!Rotation&&Pivot!=null);
            if(Gizmo?.HighlightedAxis==3){
                this.Center.Fill=this.Active;
            }else{
                this.Center.Fill=this.White;
            }
            double 選んだ値;
            if(Scale){
                選んだ値=0;
            }else{
                選んだ値=6;
            }
            this.Center.RadiusX=this.Center.RadiusY=選んだ値;
            if(!Rotation&&Pivot is{}Middle){Place(this.Center,Middle,6);}
            var Points=Gizmo?.RotationSector()??[];
            var Radii=Gizmo?.RotationRadii()??[];
            this.Sector.Visibility=this.Angle.Visibility=this.Radii.Visibility=Visible(Points.Length>2&&Radii.Length==3);
            if(Points.Length>2&&Radii.Length==3){
                SetPoints(this.Sector.Points,Points);
                SetPoints(this.Radii.Points,Radii);
                this.Angle.Text=(Gizmo!.AppliedAngle*180/MathF.PI).ToString("+0.#;-0.#;0")+"°";
                Place(this.Angle,Radii[^1]+new Vector2(8,8),0);
            }
        }
        private void UpdateLights(SceneGizmo.LightGuide[]Guides){
            var LineCount=0;
            var HandleCount=0;
            foreach(var Guide in Guides){
                if(Guide.Handle is{}Position){
                    if(HandleCount==this.LightHandles.Count){
                        var Label=new TextBlock{Foreground=this.LightBrush,FontSize=11};
                        this.LightHandles.Add(Label);this.Lights.Children.Add(Label);
                    }
                    var Handle=this.LightHandles[HandleCount++];
                    if(Guide.Highlighted){
                        Handle.Foreground=this.Active;
                    }else{
                        Handle.Foreground=this.LightBrush;
                    }
                    Handle.Text="◆ "+Guide.Label;
                    Place(Handle,Position-new Vector2(4,7),0);
                    Handle.Visibility=Visibility.Visible;
                }else{
                    if(LineCount==this.LightLines.Count){
                        var Line=new Polyline{Stroke=this.LightBrush,StrokeThickness=1};
                        this.LightLines.Add(Line);this.Lights.Children.Add(Line);
                    }
                    var Shape=this.LightLines[LineCount++];
                    SetPoints(Shape.Points,Guide.Points);
                    Shape.Visibility=Visibility.Visible;
                }
            }
            for(var I=LineCount;I<this.LightLines.Count;I++){this.LightLines[I].Visibility=Visibility.Collapsed;}
            for(var I=HandleCount;I<this.LightHandles.Count;I++){this.LightHandles[I].Visibility=Visibility.Collapsed;}
        }
        private static Visibility Visible(bool Show){
            if(Show){
                return Visibility.Visible;
            }else{
                return Visibility.Collapsed;
            }
        }
        private static void Place(FrameworkElement Element,Vector2 Position,float Half){
            Canvas.SetLeft(Element,Position.X-Half);Canvas.SetTop(Element,Position.Y-Half);
        }
        private static void SetPoints(PointCollection Target,ReadOnlySpan<Vector2>Vertices){
            while(Target.Count>Vertices.Length){Target.RemoveAt(Target.Count-1);}
            for(var I=0;I<Vertices.Length;I++){
                var Point=new Point(Vertices[I].X,Vertices[I].Y);
                if(I<Target.Count){Target[I]=Point;}else{Target.Add(Point);}
            }
        }
    }
}
