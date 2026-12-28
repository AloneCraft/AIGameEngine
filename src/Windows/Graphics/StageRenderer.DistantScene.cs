using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;
using CSharpGameEngine.Rendering.View;
namespace CSharpGameEngine.Graphics.D3D12;
/// <summary>
/// 遠くの物（絵を貼った空の球など）の色を、空の光に入れる（<see cref="SkyLightSettings.CaptureDistanceMeters"/>）。カメラの位置から 5 方向を、
/// 決めた距離より手前を切って描く。始めは全部の面を、そのあとは 1 フレームに 1 面ずつ撮り直す。
/// </summary>
public sealed unsafe partial class StageRenderer {
    private const int FirstDistantScenePass=FirstCapturePass+RenderSceneCapture.MaximumPerFrame;
    /// <summary>これより遠い物は、空の光に入れない（メートル）。</summary>
    private const float DistantSceneFarMeters=1e7f;
    /// <summary>面ごとの、見る向きと上の向き。並びは Atmosphere.hlsl の SampleDistantScene と同じ。</summary>
    private static readonly (Vector3 Forward,Vector3 Up)[]DistantSceneDirections=[
        (Vector3.UnitX,Vector3.UnitY),(-Vector3.UnitX,Vector3.UnitY),(Vector3.UnitY,-Vector3.UnitZ),(Vector3.UnitZ,Vector3.UnitY),(-Vector3.UnitZ,Vector3.UnitY),
    ];
    private int NextDistantFace;
    private void RecordDistantScene(){
        var Near=this.EnvironmentSettings.SkyLight?.CaptureDistanceMeters??0f;
        const int Size=StageAtmosphere.DistantSceneSize;
        if(Near<=0f||Near>=DistantSceneFarMeters||this.PresentationMode!=RenderPresentationMode.Lit||this.Width<Size||this.Height<Size){ return; }
        var Count=1;
        if(!this.Atmosphere!.HasDistantScene){ (this.NextDistantFace,Count)=(0,StageAtmosphere.DistantSceneFaces); }
        for(var Index=0;Index<Count;Index++){
            this.RecordDistantFace(this.NextDistantFace,Near);
            this.NextDistantFace=(this.NextDistantFace+1)%StageAtmosphere.DistantSceneFaces;
        }
    }
    private void RecordDistantFace(int Face,float Near){
        var Eye=this.CurrentCameraPosition;
        var (Forward,Up)=DistantSceneDirections[Face];
        var Camera=RenderCamera.CreateFirstPerson(Eye);
        if(!Camera.TrySetWorldOrientation(Forward,Up)){ return; }
        var View=RenderViewSource.Perspective(Camera.GetView(),Eye,new RadialViewParameters(MathF.PI*0.5f,Near,DistantSceneFarMeters)).Resolve(1f);
        this.BeginCapture(View,FirstDistantScenePass+Face,StageAtmosphere.DistantSceneSize,StageAtmosphere.DistantSceneSize,out _,out _,out _);
        this.DrawObjects(-1,StagePipelines.Lit,Proxy:true,FartherThan:Near);
        this.Atmosphere!.StoreDistantScene(this.CommandList,this.FrameIndex,this.CurrentAtmosphereFrame,this.SceneDistanceBuffer,this.HdrColorBuffer,Face,this.AutoExposureActive);
    }
    /// <summary>物を囲む球が、カメラから <paramref name="Distance"/> より遠くまで届くか。</summary>
    private bool ReachesBeyond(int ObjectIndex,float Distance){
        var Mesh=this.ObjectMeshIndices[ObjectIndex];
        var World=this.ObjectTransforms[ObjectIndex];
        var Scale=MathF.Sqrt(MathF.Max(new Vector3(World.M11,World.M12,World.M13).LengthSquared(),MathF.Max(new Vector3(World.M21,World.M22,World.M23).LengthSquared(),new Vector3(World.M31,World.M32,World.M33).LengthSquared())));
        var Radius=Vector3.Distance(this.MeshBoundsMinimums[Mesh],this.MeshBoundsMaximums[Mesh])*0.5f*Scale;
        return Vector3.Distance(Vector3.Transform(this.MeshBoundsCentres[Mesh],World),this.CurrentCameraPosition)+Radius>Distance;
    }
}
