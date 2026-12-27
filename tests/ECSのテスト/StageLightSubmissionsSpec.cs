using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;

public sealed class StageLightSubmissions{
    private static Matrix4x4 View()=>
        Matrix4x4.CreateLookAt(Vector3.Zero,Vector3.UnitZ,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(1f,1f,.1f,100f);
    private static EmissivePatch Panel(float Nits=1000f)=>new(new(0,0,5),-Vector3.UnitZ,-Vector3.UnitX,Vector3.UnitY,Vector3.One,Nits,1f,1f,2);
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
        {
            //間接光が動いていなければ、光る面はすべて直接光で数え、間接光から除く物は無い
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            for(var Index=0;Index<100;Index++){ Lights.SubmitEmissivePatch(Panel(),20f,false,0,0f,Index); }
            Lights.PlanLocal(View(),640,640,40,40,16);
            Assert.Equal(100,Lights.LocalLightCount);
            Assert.Empty(Lights.DirectEmission);
        }
        {
            //間接光が動いていれば、タイルに入った面だけを直接光で数え、溢れた面は間接光に任せる。どちらからも消えない
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            for(var Index=0;Index<100;Index++){ Lights.SubmitEmissivePatch(Panel(),20f,false,0,0f,Index); }
            Lights.PlanLocal(View(),640,640,40,40,16,static (_,_)=>true);
            Assert.Equal(64,Lights.LocalLightCount);
            Assert.Equal(0,Lights.DroppedLocalLightsThisFrame);
            Assert.Equal(Lights.SelectedLocals.Select(static Light=>Light.ObjectIndex).Order(),Lights.DirectEmission.Keys.Order());
            Assert.All(Lights.DirectEmission.Values,static Direct=>Assert.Equal(new CSharpGameEngine.Rendering.Pipeline.StageDirectEmission(1f,20f),Direct));
        }
        {
            //置いた光がタイルを埋めているときも、光る面は間接光に任せる
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            Lights.SubmitEmissivePatch(Panel(),20f,false,0,0f,7);
            for(var Index=0;Index<64;Index++){ Lights.AddPointLight(new(0,0,5),Vector3.One,1f,20f); }
            Lights.PlanLocal(View(),640,640,40,40,16,static (_,_)=>true);
            Assert.All(Lights.SelectedLocals,static Light=>Assert.Equal(StageLocalLightType.Point,Light.Type));
            Assert.Empty(Lights.DirectEmission);
        }
        {
            //間接光に映らない物は、溢れても直接光に残す
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            for(var Index=0;Index<100;Index++){ Lights.SubmitEmissivePatch(Panel(),20f,false,0,0f,Index); }
            Lights.PlanLocal(View(),640,640,40,40,16,static (_,_)=>false);
            Assert.Equal(100,Lights.LocalLightCount);
        }
        {
            //1 つの物の面が一部だけ溢れたら、入った面の強さの割合だけを間接光から除く
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            for(var Index=0;Index<64;Index++){ Lights.SubmitEmissivePatch(Panel(3000f),20f,false,0,0f,7); }
            for(var Index=0;Index<64;Index++){ Lights.SubmitEmissivePatch(Panel(),20f,false,0,0f,7); }
            Lights.PlanLocal(View(),640,640,40,40,16,static (_,_)=>true);
            Assert.Equal(.75f,Lights.DirectEmission[7].Share,3);
        }
        {
            //1024 灯に入らなかった面も、間接光から除かない
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            Lights.SubmitEmissivePatch(Panel(),20f,false,0,0f,7);
            for(var Index=0;Index<CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions.MaxLocalLights;Index++){ Lights.AddPointLight(new(0,0,-50),Vector3.One,1f,3f); }
            Lights.PlanLocal(View(),640,640,40,40,16,static (_,_)=>true);
            Assert.Equal(1,Lights.DroppedLocalLightsThisFrame);
            Assert.Empty(Lights.DirectEmission);
        }
        {
            //弱まる形は、点にもスポットにも灯りごとに渡る。書かなければ距離の 2 乗（0）
            var Lights=new CSharpGameEngine.Rendering.Pipeline.StageLightSubmissions();
            Lights.AddPointLight(new(0,0,5),Vector3.One,3f,5f);
            Lights.AddPointLight(new(0,0,5),Vector3.One,2f,5f,Falloff:new CSharpGameEngine.Lighting.LightFalloff(8f));
            Lights.AddSpotLight(new(0,0,5),Vector3.UnitZ,Vector3.One,1f,5f,.5f,.7f,Falloff:new CSharpGameEngine.Lighting.LightFalloff(2f));
            Lights.PlanLocal(View(),640,640,40,40,16);
            Assert.Equal(new[]{0f,2f,8f},Lights.SelectedLocals.Select(static Light=>Light.Right.Y).Order());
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
