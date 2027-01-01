using AIGameEngine.Rendering.View;
using Xunit;
namespace AIGameEngine.Rendering.Tests;
public sealed class CameraCutSpec{
    [Fact,Trait("Category","Unit")]public void Happened(){
        {
            //止まっている、歩き出す、走る車に乗る
            Assert.False(CameraCut.Happened(0f,0f));
            Assert.False(CameraCut.Happened(0.1f,0f));
            Assert.False(CameraCut.Happened(0.6f,0.5f));
        }
        {
            //速い乗り物が同じ速さで進む。1 コマが長くなることもある
            Assert.False(CameraCut.Happened(1000f,1000f));
            Assert.False(CameraCut.Happened(5000f,1000f));
        }
        {
            //止まった所からも、歩きながらでも、離れた場所へ飛ぶ
            Assert.True(CameraCut.Happened(60f,0f));
            Assert.True(CameraCut.Happened(60f,0.1f));
        }
        {
            //前の動きが分からないときは、止まっていたとみなす
            Assert.True(CameraCut.Happened(60f,float.NaN));
            Assert.False(CameraCut.Happened(0.5f,float.NaN));
        }
    }
}
