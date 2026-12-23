using System.Numerics;
using CSharpGameEngine.Rendering;
using Target=CSharpGameEngine.Rendering.ShadowRange;
namespace CSharpGameEngine.Entities.Tests;
public sealed class ShadowRangeSpec {
    [Fact,Trait("Category","Unit")]public void Intersects(){
        var Unit=new Target(Matrix4x4.CreateOrthographicOffCenter(0f,1f,0f,1f,0f,10f));
        {
            // 中、外、角だけ触れる箱。
            Assert.True(Unit.Intersects(new(0.2f,0.2f,-5f),new(0.4f,0.4f,-4f)));
            Assert.False(Unit.Intersects(new(1.1f,0f,-5f),new(2f,1f,-4f)));
            Assert.False(Unit.Intersects(new(0f,0f,-12f),new(1f,1f,-11f)));
            Assert.True(Unit.Intersects(new(1f,1f,-5f),new(2f,2f,-4f)));
        }
        {
            // 範囲を丸ごと囲む箱、大きさ 0 の箱、数でない箱。
            Assert.True(Unit.Intersects(new(-100f),new(100f)));
            Assert.True(Unit.Intersects(new(0.5f,0.5f,-1f),new(0.5f,0.5f,-1f)));
            Assert.True(Unit.Intersects(new(float.NaN),new(1f)));
        }
        {
            // 8 隅を高い精度で写した答えが「触れる」なら、必ず触れると答える。触れないと答える箱も十分ある。
            var Random=new Random(7);
            float Next(float Size)=>(Random.NextSingle()*2f-1f)*Size;
            var Rejected=0;
            for(var Case=0;Case<20000;Case++){
                var Rotation=VirtualShadowMapPlanner.LightRotation(Vector3.Normalize(new(Next(1f),Random.NextSingle()+0.05f,Next(1f))));
                var Offset=new Vector3(Next(1024f),Next(1024f),Next(1024f));
                var Center=new Vector3(Next(20f),Next(20f),Next(20f));
                var Light=Vector3.TransformNormal(Center+Offset,Rotation);
                var Width=8f/128f*MathF.ScaleB(1f,Random.Next(8));
                var X=MathF.Floor(Light.X/Width)*Width;
                var Y=MathF.Floor(Light.Y/Width)*Width;
                var Projection=Matrix4x4.CreateTranslation(Offset)*Rotation*Matrix4x4.CreateOrthographicOffCenter(X,X+Width,Y,Y+Width,-4096f,4096f);
                var Low=Center+new Vector3(Next(Width*4f),Next(Width*4f),Next(Width*4f));
                var High=Low+new Vector3(Random.NextSingle(),Random.NextSingle(),Random.NextSingle())*Width*2f;
                var Expected=TouchesExactly(Projection,Low,High);
                var Actual=new Target(Projection).Intersects(Low,High);
                Assert.True(Actual||!Expected);
                if(!Actual){ Rejected++; }
            }
            Assert.True(Rejected>5000);
        }
    }
    private static bool TouchesExactly(in Matrix4x4 M,Vector3 Low,Vector3 High){
        Span<double>Minimum=[double.MaxValue,double.MaxValue,double.MaxValue];
        Span<double>Maximum=[double.MinValue,double.MinValue,double.MinValue];
        for(var Corner=0;Corner<8;Corner++){
            double X=(Corner&1)==0?Low.X:High.X,Y=(Corner&2)==0?Low.Y:High.Y,Z=(Corner&4)==0?Low.Z:High.Z;
            for(var Axis=0;Axis<3;Axis++){
                var Value=X*M[0,Axis]+Y*M[1,Axis]+Z*M[2,Axis]+M[3,Axis];
                Minimum[Axis]=Math.Min(Minimum[Axis],Value);
                Maximum[Axis]=Math.Max(Maximum[Axis],Value);
            }
        }
        return Maximum[0]>=-1&&Minimum[0]<=1&&Maximum[1]>=-1&&Minimum[1]<=1&&Maximum[2]>=0&&Minimum[2]<=1;
    }
}
