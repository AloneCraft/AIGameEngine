using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Rendering;
/// <summary>1 フレーム分の画面の UI。渡した後は変わらない。</summary>
/// <param name="Vertices">画面の点の座標の三角形。</param>
/// <param name="HoldsScene">3D の絵を止めて敷くか。</param>
public sealed record ScreenLayerFrame(int Width,int Height,RenderScreenVertex[]Vertices,RenderScreenBatch[]Batches,bool HoldsScene) {
    /// <summary>このフレームの三角形が当てにしている、最後の書き足しの番号。</summary>
    internal long LastUpdate { get;init; }
    /// <summary>描く側を作り直した回数。違っていれば、このフレームの絵は描く側に無い。</summary>
    internal int Restarts { get;init; }
}
/// <summary>
/// 画面の UI を、ゲームの処理とは別の所で描く環境（ブラウザー、Android）へ渡す。
/// 三角形は、描く側が読み飛ばしてもよい。字と絵の書き足しは、飛ばすと戻らないので、番号を付けて順に取っておく。
/// </summary>
public sealed class ScreenLayerRecorder:IScreenSurface {
    private readonly record struct Update(long Number,RenderTextureResource Texture,int X,int Y,int Width,int Height,byte[]Rgba8);
    private readonly Lock Gate=new();
    /// <summary>まだ描く側へ渡していない書き足し。</summary>
    private readonly Queue<Update>Waiting=[];
    /// <summary>今までに書き足した絵。描く側を作り直した時に、全体を送り直す。</summary>
    private readonly HashSet<RenderTextureResource>Written=[];
    /// <summary>描く側へ全体を渡した、書き換えない絵。</summary>
    private readonly HashSet<RenderTextureResource>Shown=[];
    private long WaitingBytes,LastNumber;
    /// <summary>描く側を作り直した回数と、全体を送り直した回数。</summary>
    private int Restarts,Resent;
    /// <summary>作り直した後で、描く側へ 1 度でも渡したか。</summary>
    private bool IsUsed;
    private RenderScreenVertex[]Vertices=[];
    private RenderScreenBatch[]Batches=[];
    private bool IsHeld;
    public int SurfaceWidth { get;private set; }
    public int SurfaceHeight { get;private set; }
    public bool HoldsScene{ set=>this.IsHeld=value; }
    public void Resize(int Width,int Height)=>(this.SurfaceWidth,this.SurfaceHeight)=(Width,Height);
    public void UpdateTextureRegion(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8){
        ArgumentNullException.ThrowIfNull(Texture);
        lock(this.Gate){
            Texture.WriteRegion(X,Y,Width,Height,Rgba8);
            this.Written.Add(Texture);
            // 描く側が止まっている間に増え続けないように、絵の全体より多くなったら、全体 1 つにまとめる。
            if(this.WaitingBytes+Rgba8.Length>this.Written.Sum(static Item=>(long)Item.Pixels.Length)){
                this.SendWhole();
                return;
            }
            this.Add(Texture,X,Y,Width,Height,Rgba8.ToArray());
        }
    }
    private void Add(RenderTextureResource Texture,int X,int Y,int Width,int Height,byte[]Rgba8){
        this.Waiting.Enqueue(new(++this.LastNumber,Texture,X,Y,Width,Height,Rgba8));
        this.WaitingBytes+=Rgba8.Length;
    }
    private void SendWhole(){
        this.Waiting.Clear();
        this.WaitingBytes=0;
        foreach(var Texture in this.Written){ this.Add(Texture,0,0,Texture.Width,Texture.Height,Texture.Pixels.ToArray()); }
    }
    public void SetScreenLayer(ReadOnlySpan<RenderScreenVertex>Vertices,ReadOnlySpan<RenderScreenBatch>Batches){
        RenderScreenLayer.Validate(Vertices,Batches);
        this.Vertices=Vertices.ToArray();
        this.Batches=Batches.ToArray();
    }
    /// <summary>このフレームに渡された物を取り出す。ゲームの側が、1 フレームに 1 度呼ぶ。</summary>
    public ScreenLayerFrame Take(){
        lock(this.Gate){
            if(this.Resent!=this.Restarts){
                this.Resent=this.Restarts;
                this.SendWhole();
            }
            var Result=new ScreenLayerFrame(this.SurfaceWidth,this.SurfaceHeight,this.Vertices,this.Batches,this.IsHeld){ LastUpdate=this.LastNumber,Restarts=this.Resent };
            this.Vertices=[];
            this.Batches=[];
            return Result;
        }
    }
    /// <summary>描く側が、これから使い始めるか、持っていた絵を全部失った。描く側が呼ぶ。まだ何も渡していなければ、何も変わらない。</summary>
    public void Restart(){
        lock(this.Gate){
            if(!this.IsUsed){ return; }
            this.IsUsed=false;
            this.Restarts++;
            this.Shown.Clear();
        }
    }
    /// <summary>
    /// <paramref name="Frame"/> までの書き足しと、このフレームで初めて使う絵を、描く側へ渡す。後のフレームの書き足しは、まだ渡さない。
    /// 知らない絵は、全部の点が 0 の絵として始める。描く側に無い絵（描き先として使う絵など）のまとまりは、描かずに飛ばす。
    /// 描く側を作り直す前のフレームなら false。このフレームの UI は描かない。
    /// </summary>
    public bool TryApply(ScreenLayerFrame Frame,UiSheetSend Send){
        ArgumentNullException.ThrowIfNull(Frame);
        ArgumentNullException.ThrowIfNull(Send);
        lock(this.Gate){
            if(Frame.Restarts!=this.Restarts){ return false; }
            this.IsUsed=true;
            while(this.Waiting.TryPeek(out var Next)&&Next.Number<=Frame.LastUpdate){
                this.Waiting.Dequeue();
                this.WaitingBytes-=Next.Rgba8.Length;
                Send(Next.Texture,Next.X,Next.Y,Next.Width,Next.Height,Next.Rgba8);
            }
            foreach(var Batch in Frame.Batches){
                var Texture=Batch.Texture;
                if(Texture.IsDynamic||Texture.IsHalf||Texture.IsRenderTarget||!this.Shown.Add(Texture)){ continue; }
                Send(Texture,0,0,Texture.Width,Texture.Height,Texture.Pixels);
            }
            return true;
        }
    }
}
