using System.Numerics;

namespace CSharpGameEngine.Recipes.Tests;

/// <summary>計算済みの動きのファイル。</summary>
public sealed class MotionClipSpec {
    /// <summary>1 点が、0 → 100 → 40 の目へ動く。真ん中のコマは 3 番。</summary>
    private static MotionClip Sample()=>new(10f,6,[new(0.25f,0.5f)],[0u,0u,0u],[0,3,5],new(1f,2f,3f),0.01f,[0,0,0,100,0,65535,40,7,0]);
    [Fact]public void Read(){
        using var Output=new MemoryStream();
        Sample().Write(Output);
        {
            //書いた物が、そのまま戻る
            Output.Position=0;
            var Read=MotionClip.Read(Output);
            Assert.Equal((10f,6,1,0.5f),(Read.FramesPerSecond,Read.FrameCount,Read.PointCount,Read.Length));
            Assert.Equal([0,3,5],Read.Keys);
            Assert.Equal([new(0.25f,0.5f)],Read.Uvs);
            Span<Vector3>Points=stackalloc Vector3[1];
            Read.Sample(0.3f,Points);
            Assert.InRange(Vector3.Distance(Points[0],new(2f,2f,658.35f)),0f,0.001f);
            Read.Sample(0.5f,Points);
            Assert.InRange(Vector3.Distance(Points[0],new(1.4f,2.07f,3f)),0f,0.001f);
        }
        {
            //途中で切れたファイル、違うファイル、版の違うファイルは断る
            var Bytes=Output.ToArray();
            Assert.Throws<InvalidDataException>(()=>MotionClip.Read(new MemoryStream(Bytes[..(Bytes.Length/2)])));
            Assert.Throws<InvalidDataException>(()=>MotionClip.Read(new MemoryStream([1,2,3])));
            Bytes[7]++;
            Assert.Throws<InvalidDataException>(()=>MotionClip.Read(new MemoryStream(Bytes)));
        }
    }
    [Fact]public void Between(){
        var Clip=Sample();
        Span<Vector3>Points=stackalloc Vector3[1];
        {
            //残したコマの間は、まっすぐ補う
            Clip.Sample(0.15f,Points);
            Assert.InRange(MathF.Abs(Points[0].X-1.5f),0f,1e-5f);
            Clip.Sample(0.4f,Points);
            Assert.InRange(MathF.Abs(Points[0].X-1.7f),0f,1e-5f);
        }
        {
            //範囲の外は端になる
            foreach(var (Seconds,Wanted) in ((float,float)[])[(-3f,1f),(float.NaN,1f),(0f,1f),(9f,1.4f)]){
                Clip.Sample(Seconds,Points);
                Assert.InRange(MathF.Abs(Points[0].X-Wanted),0f,1e-5f);
            }
        }
    }
}
