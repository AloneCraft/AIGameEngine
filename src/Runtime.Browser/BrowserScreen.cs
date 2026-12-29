using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Pipeline;

namespace CSharpGameEngine.Runtime.Browser;

/// <summary>画面の UI の 1 フレーム分を、1 つの列に書く。<c>screen.js</c> が読む。</summary>
internal sealed class BrowserScreen {
    private const int HeaderWords=8,BatchWords=8,UploadWords=8;
    internal const int HeaderBytes=HeaderWords*sizeof(int);
    private readonly ArrayBufferWriter<byte>Bytes=new();
    private readonly ArrayBufferWriter<byte>Uploads=new();
    private readonly Dictionary<RenderTextureResource,int>Numbers=[];
    private readonly SceneHold Scene=new();
    private (int Width,int Height,Vector2 Pixel)Size;
    private int UploadCount;

    /// <summary>
    /// 先頭は、画面の幅と高さ、3D の絵の扱い（<see cref="StageSceneHold"/>）、まとまり、頂点、書き足す絵の数。その後ろに、それぞれの中身が続く。
    /// 呼んだフレームは、必ず描く。
    /// </summary>
    /// <param name="Pixel">粗く描く時の大きさ。粗く描かないなら 0。</param>
    internal byte[]Write(ScreenLayerRecorder Recorder,ScreenLayerFrame Frame,Vector2 Pixel){
        this.Uploads.Clear();
        this.UploadCount=0;
        // 書き足しと三角形は同じフレームの物なので、断られることは無い。
        _=Recorder.TryApply(Frame,this.Upload);
        if(this.Size!=(Frame.Width,Frame.Height,Pixel)){
            this.Size=(Frame.Width,Frame.Height,Pixel);
            this.Scene.Forget();
        }
        var Hold=this.Scene.Next(Frame.HoldsScene);
        this.Scene.Settle(Hold);
        this.Bytes.Clear();
        var Header=this.Words(HeaderWords);
        (Header[0],Header[1],Header[2],Header[3],Header[4],Header[5])=(Frame.Width,Frame.Height,(int)Hold,Frame.Batches.Length,Frame.Vertices.Length,this.UploadCount);
        foreach(var Batch in Frame.Batches){
            var Words=this.Words(BatchWords);
            (Words[0],Words[1],Words[2],Words[3])=(this.NumberOf(Batch.Texture),(int)Batch.Shading,Batch.FirstVertex,Batch.VertexCount);
            var Values=MemoryMarshal.Cast<int,float>(Words);
            (Values[4],Values[5],Values[6])=(Batch.PixelScale,Batch.PixelOrigin.X,Batch.PixelOrigin.Y);
        }
        this.Bytes.Write(MemoryMarshal.AsBytes(Frame.Vertices.AsSpan()));
        this.Bytes.Write(this.Uploads.WrittenSpan);
        return this.Bytes.WrittenSpan.ToArray();
    }
    private Span<int>Words(int Count)=>Words(this.Bytes,Count);
    private static Span<int>Words(ArrayBufferWriter<byte>Target,int Count){
        var Result=MemoryMarshal.Cast<byte,int>(Target.GetSpan(Count*sizeof(int))[..(Count*sizeof(int))]);
        Result.Clear();
        Target.Advance(Count*sizeof(int));
        return Result;
    }
    private void Upload(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8){
        var Words=BrowserScreen.Words(this.Uploads,UploadWords);
        (Words[0],Words[1],Words[2])=(this.NumberOf(Texture),Texture.Width,Texture.Height);
        (Words[3],Words[4],Words[5],Words[6])=(X,Y,Width,Height);
        this.Uploads.Write(Rgba8);
        this.UploadCount++;
    }
    private int NumberOf(RenderTextureResource Texture){
        if(!this.Numbers.TryGetValue(Texture,out var Number)){
            Number=this.Numbers.Count+1;
            this.Numbers.Add(Texture,Number);
        }
        return Number;
    }
}
