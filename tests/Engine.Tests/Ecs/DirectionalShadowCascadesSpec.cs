using System.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;

public sealed class DirectionalShadowCascadesSpec{
    [Fact,Trait("Category","Unit")]public void BuildInto(){
        {
            //カメラが動いても、影の升目は世界に固定される（描画空間の原点がカメラ）
            var View=Matrix4x4.CreateLookAt(Vector3.Zero,Vector3.UnitZ,Vector3.UnitY)*Matrix4x4.CreateOrthographic(20f,11.25f,.1f,100f);
            var Toward=Vector3.Normalize(new(.3f,.8f,-.5f));
            var Rotation=Matrix4x4.CreateLookAt(Vector3.Zero,-Toward,Vector3.UnitY);
            var Start=new Vector3(12.3f,4.56f,-7.8f);
            var Before=new DirectionalShadowCascade[DirectionalShadowCascades.Count];
            var After=new DirectionalShadowCascade[DirectionalShadowCascades.Count];
            DirectionalShadowCascades.BuildInto(View,Vector3.Zero,Toward,Before,Anchor:new(0,0,0,Start));
            var Move=new Vector3(.6875f,.3125f,0);
            DirectionalShadowCascades.BuildInto(View,Vector3.Zero,Toward,After,Anchor:new(0,0,0,Start+Move));
            for(var Index=0;Index<DirectionalShadowCascades.Count;Index++){
                var Texel=2f*Before[Index].Radius/DirectionalShadowCascades.ResolutionPixels;
                var Difference=Vector3.Transform(After[Index].Center+Start+Move,Rotation)-Vector3.Transform(Before[Index].Center+Start,Rotation);
                Assert.Equal(MathF.Round(Difference.X/Texel),Difference.X/Texel,.05f);
                Assert.Equal(MathF.Round(Difference.Y/Texel),Difference.Y/Texel,.05f);
            }
        }
        {
            //影の距離を延ばすと、最後の段がその距離まで届く。細かさを上げると、同じ範囲の升目が細かくなる
            var View=Matrix4x4.CreateLookAt(Vector3.Zero,Vector3.UnitZ,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(1f,1.5f,.1f,5000f);
            var Toward=Vector3.Normalize(new(.3f,.8f,-.5f));
            var Short=DirectionalShadowCascades.Build(View,Vector3.Zero,Toward);
            var Long=new DirectionalShadowCascade[DirectionalShadowCascades.Count];
            DirectionalShadowCascades.BuildInto(View,Vector3.Zero,Toward,Long,1500f,Resolution:2048);
            var Far=new Vector3(0f,0f,1200f);
            Assert.Equal(200f,Short[^1].FarDistance,.01f);
            Assert.DoesNotContain(Short,Cascade=>Vector3.Distance(Cascade.Center,Far)<Cascade.Radius);
            Assert.Equal(1500f,Long[^1].FarDistance,.1f);
            Assert.Contains(Long,Cascade=>Vector3.Distance(Cascade.Center,Far)<Cascade.Radius);
            Assert.All(Long,static Cascade=>Assert.Equal(2048,Cascade.Tile.Width));
            var Fine=new DirectionalShadowCascade[DirectionalShadowCascades.Count];
            DirectionalShadowCascades.BuildInto(View,Vector3.Zero,Toward,Fine,Resolution:1024);
            for(var Index=0;Index<DirectionalShadowCascades.Count;Index++){
                Assert.Equal(Short[Index].Radius,Fine[Index].Radius);
                Assert.Equal(Short[Index].Tile.Width*2,Fine[Index].Tile.Width);
            }
        }
    }
    [Fact,Trait("Category","Unit")]public void Plan(){
        {
            //光源の計画が、段付きの影を、設定した距離と細かさで作る
            var Lights=new AIGameEngine.Rendering.Pipeline.StageLightSubmissions();
            Lights.SetDirectionalLight(Vector3.UnitY,Vector3.One,1f);
            var View=Matrix4x4.CreateLookAt(Vector3.Zero,Vector3.UnitZ,Vector3.UnitY)*Matrix4x4.CreatePerspectiveFieldOfView(1f,1f,.1f,5000f);
            Lights.Plan(new(View,View,Vector3.Zero,640,640,40,40,16,CascadeDistanceMeters:1000f,CascadeResolution:1024));
            Assert.Equal(1000f,Lights.Cascades![^1].FarDistance,.1f);
            Assert.All(Lights.Cascades!,static Cascade=>Assert.Equal(1024,Cascade.Tile.Width));
        }
        {
            //描画の計画が、伸ばした影の置き場の大きさを使う
            var Inputs=new StageFrameInputs(RenderPresentationMode.Lit,false,false,false,false,ShadowAtlasHeight:8192);
            var Atlas=StagePipelinePlanner.Build(new StagePipelinePlanKey(Inputs,Capture:false)).Graph.Resources.Single(static Resource=>Resource.Name=="ShadowAtlas");
            Assert.Equal((4096u,8192u),(Atlas.Descriptor.Width,Atlas.Descriptor.Height));
        }
    }
    [Fact,Trait("Category","Unit")]public void TileFor(){
        {
            //既定の細かさは、今までと同じ場所と大きさになる
            Assert.Equal(4096,DirectionalShadowCascades.AtlasHeightPixels(512));
            Assert.Equal([(0,0),(512,0),(0,512),(512,512)],Enumerable.Range(0,4).Select(static Cascade=>(DirectionalShadowCascades.TileFor(Cascade).X,DirectionalShadowCascades.TileFor(Cascade).Y)));
            Assert.Equal(new Vector4(.125f,.125f,.125f,.125f),DirectionalShadowCascades.TileFor(3).UvScaleOffsetIn(4096));
        }
        foreach(var Resolution in (int[])[1024,2048]){
            //細かくした段は、置き場に収まり、互いにも、ほかの光の枠とも重ならない
            var Height=DirectionalShadowCascades.AtlasHeightPixels(Resolution);
            var Cascades=Enumerable.Range(0,4).Select(Cascade=>DirectionalShadowCascades.TileFor(Cascade,Resolution)).ToArray();
            Assert.All(Cascades,Tile=>Assert.True(Tile.X>=0&&Tile.X+Tile.Width<=4096&&Tile.Y+Tile.Height<=Height));
            ShadowAtlasTile[]All=[..Cascades,..Enumerable.Range(1,PhysicalShadowAtlasPlan.TileCount-1).Select(ShadowAtlasTile.FromIndex)];
            for(var A=0;A<All.Length;A++){
                for(var B=0;B<A;B++){
                    Assert.False(All[A].X<All[B].X+All[B].Width&&All[B].X<All[A].X+All[A].Width&&All[A].Y<All[B].Y+All[B].Height&&All[B].Y<All[A].Y+All[A].Height);
                }
            }
        }
        {
            //選べない細かさは、理由を示して断る
            Assert.Throws<ArgumentOutOfRangeException>(static ()=>DirectionalShadowCascades.TileFor(0,700));
        }
    }
    [Fact,Trait("Category","Unit")]public void Settings(){
        {
            //既定の値は、今までと同じ 200 m と 512
            var Default=new DirectionalShadowSettings(DirectionalShadowMode.Cascaded);
            Assert.Equal((200f,512),(Default.CascadeDistanceMeters,Default.CascadeResolution));
            Assert.True(Default.IsValid);
        }
        {
            //使える値と、使えない値
            static bool Valid(float Distance,int Resolution)=>new DirectionalShadowSettings(DirectionalShadowMode.Cascaded,CascadeDistanceMeters:Distance,CascadeResolution:Resolution).IsValid;
            Assert.True(Valid(1f,1024));
            Assert.True(Valid(10000f,2048));
            Assert.All([0f,-1f,10001f,float.NaN,float.PositiveInfinity],static Distance=>Assert.False(Valid(Distance,512)));
            Assert.All([0,256,700,4096],static Resolution=>Assert.False(Valid(200f,Resolution)));
        }
    }
}
