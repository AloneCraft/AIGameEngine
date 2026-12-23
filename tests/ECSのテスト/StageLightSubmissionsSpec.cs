using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;

public sealed class StageLightSubmissions{
    private static Matrix4x4 View()=>
        Matrix4x4.CreateLookAt(Vector3.Zero,Vector3.UnitZ,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(1f,1f,.1f,100f);
    [Fact,Trait("Category","Unit")]public void PlanLocal(){
        {
            //光る面の光は、先に提出しても、明るくても、置いた光の後になる
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            Lights.SubmitEmissivePatch(new EmissivePatch(new(0,0,5),-Vector3.UnitZ,-Vector3.UnitX,Vector3.UnitY,Vector3.One,100000f,1f,1f,2),20f,false,0,0f);
            Lights.AddPointLight(new(0,0,5),Vector3.One,1f,3f);
            Lights.PlanLocal(View(),640,640,40,40,16);
            Assert.Equal(StageLocalLightType.Point,Lights.SelectedLocals[0].Type);
        }
        {
            //面の光は面積も掛けて比べる
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            Lights.AddAreaLight(new(0,0,5),Vector3.UnitZ,Vector3.UnitX,Vector3.UnitY,Vector3.One,1000f,.01f,.01f,3f,0,false,0f,PhysicalLightKind.Area);
            Lights.AddPointLight(new(0,0,5),Vector3.One,10f,3f);
            Lights.PlanLocal(View(),640,640,40,40,16);
            Assert.Equal(StageLocalLightType.Point,Lights.SelectedLocals[0].Type);
        }
    }
    [Fact,Trait("Category","Unit")]public void SubmitEmissivePatch(){
        {
            //小さく弱い面は、届く範囲を縮める。強い面は指定の範囲まで
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            Lights.SubmitEmissivePatch(new EmissivePatch(new(0,0,5),-Vector3.UnitZ,-Vector3.UnitX,Vector3.UnitY,Vector3.One,1f,.01f,.01f,2),20f,false,0,0f);
            Lights.SubmitEmissivePatch(new EmissivePatch(new(0,0,5),-Vector3.UnitZ,-Vector3.UnitX,Vector3.UnitY,Vector3.One,10000f,2f,2f,2),20f,false,0,0f);
            Lights.PlanLocal(View(),640,640,40,40,16);
            Assert.Equal(new[]{.25f,20f},Lights.SelectedLocals.Select(static Light=>Light.Range).Order());
        }
    }
}
