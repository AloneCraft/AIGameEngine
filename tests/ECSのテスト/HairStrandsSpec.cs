using System.Numerics;
using CSharpGameEngine.Rendering;
using Xunit;
namespace HairStrandsTests;
public sealed class HairStrands {
    private static CSharpGameEngine.Rendering.HairStrands Two()=>new(3,[new(0f,0f,0f),new(0f,1f,0f),new(0f,2f,0f),new(1f,0f,0f),new(1f,1f,0.5f),new(1f,2f,1f)]);
    [Fact,Trait("Category","Unit")]public void Parse(){
        {
            //書いた物を読むと、同じ毛に戻る
            var Read=CSharpGameEngine.Rendering.HairStrands.Parse(Two().ToBytes());
            Assert.Equal((2,3),(Read.Count,Read.Points));
            Assert.Equal(new Vector3(1f,1f,0.5f),Read[1][1]);
        }
        {
            //違う形、途中で切れた物、余りのある物は受け付けない
            var Bytes=Two().ToBytes();
            Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.HairStrands.Parse([]));
            Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.HairStrands.Parse([1,.. Bytes[1..]]));
            Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.HairStrands.Parse(Bytes.AsSpan(0,Bytes.Length-1)));
            Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.HairStrands.Parse([.. Bytes,0]));
        }
        {
            //大きすぎる数を書いた物で、メモリを取りすぎない
            var Bytes=Two().ToBytes();
            BitConverter.TryWriteBytes(Bytes.AsSpan(8),int.MaxValue);
            Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.HairStrands.Parse(Bytes));
        }
        {
            //数でない点のある物は受け付けない
            var Bytes=Two().ToBytes();
            BitConverter.TryWriteBytes(Bytes.AsSpan(16),float.NaN);
            Assert.Throws<FormatException>(()=>CSharpGameEngine.Rendering.HairStrands.Parse(Bytes));
        }
    }
}
