using System.Numerics;
using CSharpGameEngine.Rendering;
public sealed class AmbientImage{
    [Fact,Trait("Category","Unit")]public void IrradianceOf(){
        {
            //どこも同じ明るさなら、どの向きの面も明るさの π 倍を受ける
            var Coefficients=CSharpGameEngine.Rendering.AmbientImage.IrradianceOf(Picture(static (_,_)=>2f));
            foreach(var Normal in new[]{Vector3.UnitX,Vector3.UnitY,-Vector3.UnitZ,Vector3.Normalize(Vector3.One)}){Near(2f*MathF.PI,Irradiance(Coefficients,Normal));}
        }
        {
            //上の半分だけが明るければ、上を向いた面は全部、横を向いた面は半分、下を向いた面は受けない
            var Coefficients=CSharpGameEngine.Rendering.AmbientImage.IrradianceOf(Picture(static (_,Row)=>{
                if(Row<16){ return 1f; }
                return 0f;
            }));
            Near(MathF.PI,Irradiance(Coefficients,Vector3.UnitY));
            Near(MathF.PI/2f,Irradiance(Coefficients,Vector3.UnitX));
            Near(0f,Irradiance(Coefficients,-Vector3.UnitY));
        }
    }
    [Fact,Trait("Category","Unit")]public void DirectionAt(){
        {
            //まん中が +X、右から 1/4 の所が -Z、上の端が +Y
            Assert.True(Vector3.Distance(Vector3.UnitX,CSharpGameEngine.Rendering.AmbientImage.DirectionAt(.5f,.5f))<1e-4f);
            Assert.True(Vector3.Distance(-Vector3.UnitZ,CSharpGameEngine.Rendering.AmbientImage.DirectionAt(.75f,.5f))<1e-4f);
            Assert.True(Vector3.Distance(Vector3.UnitY,CSharpGameEngine.Rendering.AmbientImage.DirectionAt(.3f,0f))<1e-4f);
        }
    }
    private static void Near(float Expected,float Actual)=>Assert.InRange(Actual,Expected-.03f*MathF.PI,Expected+.03f*MathF.PI);
    private static RenderTextureResource Picture(Func<int,int,float>Light){
        var Pixels=new byte[64*32*8];
        for(var Index=0;Index<64*32*4;Index++){BitConverter.TryWriteBytes(Pixels.AsSpan(Index*2),(Half)Light(Index/4%64,Index/4/64));}
        return RenderTextureResource.CreateHalf(64,32,Pixels);
    }
    //Lumen.hlsl の ShBasis と同じ式
    private static float Irradiance(Vector3[]Coefficients,Vector3 N){
        ReadOnlySpan<float>Basis=[.282095f,.488603f*N.Y,.488603f*N.Z,.488603f*N.X,1.092548f*N.X*N.Y,1.092548f*N.Y*N.Z,.315392f*(3f*N.Z*N.Z-1f),1.092548f*N.X*N.Z,.546274f*(N.X*N.X-N.Y*N.Y)];
        var Sum=0f;
        for(var Index=0;Index<Basis.Length;Index++){Sum+=Coefficients[Index].X*Basis[Index];}
        return Sum;
    }
}
