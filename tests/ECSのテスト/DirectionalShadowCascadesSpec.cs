using System.Numerics;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;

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
    }
}
