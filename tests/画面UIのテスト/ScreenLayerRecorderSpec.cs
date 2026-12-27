using System.Numerics;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Tests;
/// <summary>画面の三角形と絵の書き足しを、別の所で描く環境（ブラウザー、Android）へ渡す。描く側は、フレームを飛ばすことも、作り直されることもある。</summary>
public class ScreenLayerRecorderSpec{
    private static readonly RenderTextureResource Sheet=RenderTextureResource.CreateDynamic(8,8,RenderTextureColorSpace.Linear);
    private static RenderTextureResource Paper()=>RenderTextureResource.CreateDynamic(8,8,RenderTextureColorSpace.Linear);
    private static RenderScreenVertex[]Triangle(float X)=>[new(new(X,0f),default,Vector4.One),new(new(X+1f,0f),default,Vector4.One),new(new(X,1f),default,Vector4.One)];
    private static byte[]Dots(int Count,byte Value)=>Enumerable.Repeat(Value,Count*4).ToArray();
    private sealed class Drawer{
        internal readonly List<(int X,int Y,int Width,int Height,byte First)>Sent=[];
        internal readonly byte[]Pixels=new byte[8*8*4];
        internal void Take(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8){
            this.Sent.Add((X,Y,Width,Height,Rgba8[0]));
            Assert.Equal(Width*Height*4,Rgba8.Length);
            for(var Row=0;Row<Height;Row++){ Rgba8.Slice(Row*Width*4,Width*4).CopyTo(this.Pixels.AsSpan(((Y+Row)*8+X)*4)); }
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 渡した後で書き換えても前のフレームは変わらない(){
        var Recorder=new ScreenLayerRecorder();
        Recorder.Resize(1920,1080);
        Assert.Equal((1920,1080),(Recorder.SurfaceWidth,Recorder.SurfaceHeight));
        var Vertices=Triangle(1f);
        Recorder.HoldsScene=true;
        Recorder.SetScreenLayer(Vertices,[new(Sheet,RenderScreenShading.Sheet,0,3)]);
        var First=Recorder.Take();
        Vertices[0]=Vertices[0] with { Position=new(99f,99f) };
        Recorder.HoldsScene=false;
        Recorder.Resize(640,480);
        var Second=Recorder.Take();
        Assert.Equal(Triangle(1f),First.Vertices);
        Assert.Equal((1920,1080,true,1),(First.Width,First.Height,First.HoldsScene,First.Batches.Length));
        //描く物を渡さなかったフレームは、前の三角形を出さない
        Assert.Equal((640,480,false,0,0),(Second.Width,Second.Height,Second.HoldsScene,Second.Vertices.Length,Second.Batches.Length));
        Assert.Equal(32,Unsafe.SizeOf<RenderScreenVertex>());
        //壊れた三角形は、Windows と同じように受け取らない
        Assert.Throws<ArgumentException>(()=>Recorder.SetScreenLayer(Triangle(1f),[new(Sheet,RenderScreenShading.Sheet,0,2)]));
    }

    [Fact,Trait("Category","Unit")]
    public void 飛ばしたフレームの書き足しも順に届きまだ先の分は届かない(){
        var (Recorder,Drawer,Texture)=(new ScreenLayerRecorder(),new Drawer(),Paper());
        Recorder.Resize(8,8);
        Recorder.UpdateTextureRegion(Texture,0,0,1,1,Dots(1,10));
        _=Recorder.Take();
        Recorder.UpdateTextureRegion(Texture,0,0,2,1,Dots(2,20));
        var Second=Recorder.Take();
        Recorder.UpdateTextureRegion(Texture,4,4,1,1,Dots(1,30));
        var Third=Recorder.Take();
        Assert.True(Recorder.TryApply(Second,Drawer.Take));
        Assert.Equal([(0,0,1,1,(byte)10),(0,0,2,1,(byte)20)],Drawer.Sent);
        Assert.True(Recorder.TryApply(Second,Drawer.Take));
        Assert.Equal(2,Drawer.Sent.Count);
        Assert.True(Recorder.TryApply(Third,Drawer.Take));
        Assert.Equal((4,4,1,1,(byte)30),Drawer.Sent[2]);
        Assert.Equal(Texture.Pixels.ToArray(),Drawer.Pixels);
    }

    [Fact,Trait("Category","Unit")]
    public void 描く側を作り直すと絵の全体を送り直しそれまでのフレームは描かない(){
        var (Recorder,Texture)=(new ScreenLayerRecorder(),Paper());
        Recorder.Resize(8,8);
        Recorder.UpdateTextureRegion(Texture,2,3,1,1,Dots(1,77));
        var Old=Recorder.Take();
        Assert.True(Recorder.TryApply(Old,new Drawer().Take));
        Recorder.Restart();
        var Drawer=new Drawer();
        Assert.False(Recorder.TryApply(Old,Drawer.Take));
        Assert.Empty(Drawer.Sent);
        Recorder.UpdateTextureRegion(Texture,5,5,1,1,Dots(1,88));
        Assert.True(Recorder.TryApply(Recorder.Take(),Drawer.Take));
        Assert.Equal(Texture.Pixels.ToArray(),Drawer.Pixels);
    }

    [Fact,Trait("Category","Unit")]
    public void 使い始めの合図では最初のフレームを捨てない(){
        var (Recorder,Texture)=(new ScreenLayerRecorder(),Paper());
        Recorder.Resize(8,8);
        Recorder.UpdateTextureRegion(Texture,2,3,1,1,Dots(1,77));
        var First=Recorder.Take();
        Recorder.Restart();
        var Drawer=new Drawer();
        Assert.True(Recorder.TryApply(First,Drawer.Take));
        Assert.Equal([(2,3,1,1,(byte)77)],Drawer.Sent);
        //別の描く側が、使いかけの記録を引き継ぐと、絵の全体が届く
        Recorder.Restart();
        var Next=new Drawer();
        Assert.False(Recorder.TryApply(First,Next.Take));
        Assert.True(Recorder.TryApply(Recorder.Take(),Next.Take));
        Assert.Equal(Texture.Pixels.ToArray(),Next.Pixels);
    }

    [Fact,Trait("Category","Unit")]
    public void 描く側が止まっていても控えは絵の全体より大きくならない(){
        var (Recorder,Texture)=(new ScreenLayerRecorder(),Paper());
        Recorder.Resize(8,8);
        for(var Turn=0;Turn<500;Turn++){
            Recorder.UpdateTextureRegion(Texture,Turn%8,Turn/8%8,1,1,Dots(1,(byte)Turn));
            _=Recorder.Take();
        }
        var Drawer=new Drawer();
        Assert.True(Recorder.TryApply(Recorder.Take(),Drawer.Take));
        Assert.Equal(Texture.Pixels.ToArray(),Drawer.Pixels);
        Assert.InRange(Drawer.Sent.Sum(static Item=>Item.Width*Item.Height),1,2*8*8);
    }
}
