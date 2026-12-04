using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Ellipse=Microsoft.UI.Xaml.Shapes.Ellipse;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private readonly List<(Logical.Vector3 Position,Ellipse Marker)>PhysicsOverlayPoints=[];
    private void LoadPhysicsOverlay(Document Scene,JsonElement Report){
        using var SceneJson=JsonDocument.Parse(Scene.Text);
        var Namespace=ReportValue(SceneJson.RootElement,"namespace");
        var ClassName=ReportValue(SceneJson.RootElement,"className");
        if(Namespace=="—"||ClassName=="—"||!Report.TryGetProperty("physicsPrecision",out var Precision)
            ||ReportValue(Precision,"referenceFrameId")!=ReferenceFrameId.Root.ToString()
            ||!Precision.TryGetProperty("contactSamples",out var Samples)||Samples.ValueKind!=JsonValueKind.Array){return;}
        var Definition=$"{Namespace}.{ClassName}";
        foreach(var Contact in Samples.EnumerateArray()){
            if((ReportValue(Contact,"firstSceneDefinition")!=Definition&&ReportValue(Contact,"secondSceneDefinition")!=Definition)
                ||!Contact.TryGetProperty("points",out var Points)||Points.ValueKind!=JsonValueKind.Array){continue;}
            var(Label,Color)=PhysicsArithmeticStyle(ReportValue(Contact,"arithmetic"));
            foreach(var Point in Points.EnumerateArray()){
                if(!Point.TryGetProperty("positionMetres",out var Position)
                    ||!TryAxis(Position,"R",out var R)||!TryAxis(Position,"U",out var U)||!TryAxis(Position,"F",out var F)){continue;}
                var Marker=CreatePhysicsMarker(Label,Color);
                this.PhysicsOverlayPoints.Add((new(R,U,F),Marker));
                this.PhysicsViewportMarkers.Children.Add(Marker);
            }
        }
        if(this.PhysicsOverlayPoints.Count>0){
            this.PhysicsOverlayToggle.Visibility=Visibility.Visible;
            this.PhysicsOverlayToggle.IsChecked=true;
            this.DrawPhysicsOverlay();
        }
        static bool TryAxis(JsonElement Position,string Axis,out LogicalScalar Value)=>
            LogicalScalar.TryParseInvariant(ReportValue(Position,Axis),out Value);
    }
    private void TogglePhysicsOverlay(object Sender,RoutedEventArgs Args)=>this.DrawPhysicsOverlay();
    private void ClearPhysicsOverlay(){
        if(this.PhysicsOverlayPoints.Count==0){return;}
        this.PhysicsOverlayPoints.Clear();
        this.PhysicsViewportMarkers.Children.Clear();
        this.PhysicsViewportMarkers.Visibility=Visibility.Collapsed;
        this.PhysicsOverlayToggle.Visibility=Visibility.Collapsed;
        this.PhysicsOverlayToggle.IsChecked=false;
    }
    private void DrawPhysicsOverlay(){
        if(this.PhysicsOverlayPoints.Count==0){return;}
        var Enabled=this.PhysicsOverlayToggle.IsChecked==true&&this.SceneGeometry!=null;
        if(Enabled&&this.NavigationPreview.IsWebGpuInitialized==true){
            this.PhysicsViewportMarkers.Visibility=Visibility.Visible;
        }else{
            this.PhysicsViewportMarkers.Visibility=Visibility.Collapsed;
        }
        if(!Enabled){return;}
        foreach(var(Position,Marker)in this.PhysicsOverlayPoints){
            if(this.SceneGeometry!.TryProjectPosition(Position,out var Relative)
                &&this.NavigationPreview.ProjectStagePoint(Relative)is{}Screen){
                Canvas.SetLeft(Marker,Screen.X-Marker.Width/2);
                Canvas.SetTop(Marker,Screen.Y-Marker.Height/2);
                Marker.Visibility=Visibility.Visible;
            }else{Marker.Visibility=Visibility.Collapsed;}
        }
    }
}
