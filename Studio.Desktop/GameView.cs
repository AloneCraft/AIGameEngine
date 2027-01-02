using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Contracts;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>どの版のゲームの、どのシーンを描くか。</summary>
internal sealed record GameViewSource(GameVersion Version,string SceneName){
    /// <summary>この版を作ったときの、シーンの物の構成。分からなければ null。画面のスレッドだけが使う。</summary>
    internal string? Shape{get;set;}
}
/// <summary>描いてほしい内容。前と同じなら、しばらくして描くのを休む。</summary>
internal sealed record GameViewWant(string Scene,int Width,int Height,RenderPreviewEffects Effects,RenderPreviewTransformOverride? Dragged,ViewportMoment Moment,RenderPreviewTransformOverride[]? LiveTransforms=null);

/// <summary>
/// ゲームの描画を別のプロセスに頼み、できた絵を受け取る。やり取りは専用のスレッドで行い、画面のスレッドを待たせない。
/// 知らせはすべて専用のスレッドから呼ぶ。
/// </summary>
internal sealed class GameView:IDisposable{
    /// <summary>最後の変更から描き続ける時間。間接光が落ち着くまで待つ。</summary>
    private static readonly TimeSpan Settle=TimeSpan.FromSeconds(2);
    /// <summary>大きさの変更が、この時間だけ止まってから描き直しの準備をする。</summary>
    private static readonly TimeSpan SizeHeld=TimeSpan.FromMilliseconds(120);
    /// <summary>変化がない間の、描く間隔。動く物が毎秒 120 回の画面でも滑らかに見える速さ。</summary>
    private static readonly TimeSpan Pace=TimeSpan.FromSeconds(1/120.0);
    /// <summary>描く画素数の上限。これより広い画面では、絵を引き伸ばす。</summary>
    private const double MostPixels=1920*1080;

    private readonly string Host;
    /// <summary>今描いている版。替えられなかったときは、前の版のまま。</summary>
    internal GameViewSource Source{get;private set;}
    private GameViewSource? Next;
    private volatile GameViewSource? Swapping;
    /// <summary>差し替えの返事を待っている版。待っていなければ null。</summary>
    internal GameViewSource? Trying=>this.Swapping;
    private volatile int Progress;
    /// <summary>読み込み、差し替え、描画を 1 つ終えるか始めるたびに変わる。変わらなければ、終わらない処理がある。</summary>
    internal int Steps=>this.Progress;
    private readonly AutoResetEvent Wake=new(false);
    private readonly object Gate=new();
    private readonly Action Drawn;
    private readonly Action<bool> StaleChanged;
    private readonly Action<GameViewSource,Exception?> Swapped;
    private readonly Action<Exception> Failed;
    private volatile GameViewWant Want;
    private volatile bool Stopping;
    private volatile RenderPreviewHostClient? Client;
    // 書いている絵、できた絵、画面が読んでいる絵の 3 枚を回す。
    private ViewportPicture Writing=new(),Ready=new(),Reading=new();
    private bool HasReady;
    /// <summary>できた絵の数。試験で、描き続けていないことを確かめる。</summary>
    internal int Pictures{get;private set;}
    /// <summary>描画のプロセスに残っている、使い終わった古い版の数。</summary>
    internal int Unreleased{get;private set;}

    internal GameView(string Host,GameViewSource Source,GameViewWant First,Action Drawn,Action<bool> StaleChanged,Action<GameViewSource,Exception?> Swapped,Action<Exception> Failed){
        (this.Host,this.Source,this.Want)=(Host,Source,First);
        (this.Drawn,this.StaleChanged,this.Swapped,this.Failed)=(Drawn,StaleChanged,Swapped,Failed);
        new Thread(this.Run){IsBackground=true,Name="ゲームと同じ表示"}.Start();
    }

    internal void Ask(GameViewWant Next){
        if(Next==this.Want){return;}
        this.Want=Next;
        this.Wake.Set();
    }
    /// <summary>
    /// プロセスを残したまま、新しい版に替える。最初の絵ができるまで、前の絵が残る。
    /// 終わったら、頼んだ版を付けて <c>Swapped</c> で知らせる。替えられなかったときは、理由を付けて、前の版を描き続ける。
    /// </summary>
    internal void Swap(GameViewSource Source){
        Volatile.Write(ref this.Next,Source);
        this.Wake.Set();
    }
    /// <summary>変化がなくても、もう一度描く。捨てた絵の代わりが要るときに呼ぶ。</summary>
    internal void Redraw(){
        this.Again=true;
        this.Wake.Set();
    }
    private volatile bool Again;
    /// <summary>まだ渡していない新しい絵。次に呼ぶまで、中身は変わらない。</summary>
    internal ViewportPicture? Take(){
        lock(this.Gate){
            if(!this.HasReady){return null;}
            this.HasReady=false;
            (this.Reading,this.Ready)=(this.Ready,this.Reading);
            return this.Reading;
        }
    }
    /// <summary>待たずに止める。描画のプロセスは、専用のスレッドが片付ける。</summary>
    public void Dispose(){
        this.Stopping=true;
        this.Wake.Set();
        if(this.Client is {} Active){
            _=Task.Run(()=>{
                try{Active.Abort();}
                catch(Exception Error)when(Error is IOException or TimeoutException or InvalidOperationException){Trace.WriteLine(Error.Message);}
            });
        }
    }

    private void Run(){
        try{this.Work();}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){if(!this.Stopping){this.Failed(Error);}}
        finally{this.Client=null;}
    }
    private void Work(){
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("ゲームと同じ表示には Windows が必要です。","The same view as the game requires Windows.","La vista como en el juego requiere Windows.","与游戏相同的显示需要 Windows。","게임과 같은 표시에는 Windows가 필요합니다."));}
        var Name="AIGameEngine.View."+Guid.NewGuid().ToString("N");
        using var Memory=MemoryMappedFile.CreateNew(Name,RenderPreviewHostProtocol.MaximumImagePixels*4L);
        using var View=Memory.CreateViewAccessor();
        using var Client=RenderPreviewHostClient.Start(this.Host,TimeSpan.FromSeconds(120));
        this.Client=Client;
        if(this.Stopping){return;}
        var Sent=this.Want;
        var Size=Fit(Sent);
        var Stale=false;
        WithCode(this.Source,Name,(Shader,Runtime)=>Stale=Client.Open(0,Size.Width,Size.Height,Shader,new RenderPreviewScene{Camera=CameraOf(Sent,Size)},Runtime,Sent.Scene).BuildRequired);
        if(Stale){this.StaleChanged(true);}
        var Clock=Stopwatch.StartNew();
        var (ChangedAt,SizeAt)=(TimeSpan.Zero,TimeSpan.Zero);
        var AskedSize=Size;
        // 描画を重ねて進めるので、受け取る絵は前に頼んだものになる。どの頼みの絵かを、ここから引く。
        GameViewWant?[] Asked=[null,null,null];
        // 今の版の絵が、もう届いたか。届くまでは休まない。
        var Arrived=false;
        while(!this.Stopping){
            this.Progress++;
            if(Interlocked.Exchange(ref this.Next,null) is {} Newer){
                this.Progress++;
                var (OldSent,OldSize,Before)=(Sent,Size,Stale);
                Sent=this.Want;
                AskedSize=Size=Fit(Sent);
                Exception? Problem=null;
                this.Swapping=Newer;
                var SwapAt=Clock.Elapsed;
                try{
                    WithCode(Newer,Name,(Shader,Runtime)=>Stale=Client.Swap(Size.Width,Size.Height,Shader,new RenderPreviewScene{Camera=CameraOf(Sent,Size)},Runtime,Sent.Scene).BuildRequired);
                    this.Source=Newer;
                    // 前の版に頼んだ絵は、もう届かない。
                    Asked=[null,null,null];
                    Arrived=false;
                    lock(this.Gate){this.HasReady=false;}
                }catch(RenderPreviewHostException Error)when(!Error.SessionTerminated){
                    // 前の版は、前に頼んだままの状態で続いている。
                    (Problem,Sent,Size)=(Error,OldSent,OldSize);
                }
                // 替わった後もまだ合わないときも、もう一度知らせる。
                if(Stale||Before){this.StaleChanged(Stale);}
                Trace.WriteLine(T($"差し替えを受け付けた {(Clock.Elapsed-SwapAt).TotalMilliseconds:0} ms",$"Swap request accepted {(Clock.Elapsed-SwapAt).TotalMilliseconds:0} ms",$"Sustitución aceptada {(Clock.Elapsed-SwapAt).TotalMilliseconds:0} ms",$"已接受替换请求 {(Clock.Elapsed-SwapAt).TotalMilliseconds:0} ms",$"교체 요청 수락 {(Clock.Elapsed-SwapAt).TotalMilliseconds:0} ms"));
                this.Swapping=null;
                this.Swapped(Newer,Problem);
            }
            if(this.Again){(this.Again,Arrived)=(false,false);}
            var Next=this.Want;
            if(Next!=Sent){
                ChangedAt=Clock.Elapsed;
                var LiveCleared=(Sent.LiveTransforms?.Length??0)>0&&(Next.LiveTransforms?.Length??0)==0;
                // ドラッグをやめたとき・実行終了で同期値を外したときは、保存してある値へ戻すために、同じ文字でももう一度渡す。
                if(Next.Scene!=Sent.Scene||(Sent.Dragged!=null&&Next.Dragged==null)||LiveCleared){
                    var Differs=Client.ReplaceScene(new RenderPreviewScene{Camera=CameraOf(Next,Size)},Next.Scene).BuildRequired;
                    if(Differs!=Stale){
                        Stale=Differs;
                        this.StaleChanged(Stale);
                    }
                }
                if(Fit(Next)!=AskedSize){(AskedSize,SizeAt)=(Fit(Next),Clock.Elapsed);}
                Sent=Next;
            }
            if(Arrived&&Clock.Elapsed-ChangedAt>Settle){
                this.Wake.WaitOne();
                continue;
            }
            if(AskedSize!=Size&&Clock.Elapsed-SizeAt>=SizeHeld){
                Size=AskedSize;
                Client.Resize(Size.Width,Size.Height);
            }
            Asked=[Sent,..Asked.AsSpan(0,Asked.Length-1)];
            var Began=Clock.Elapsed;
            var Done=Client.Render(false,new RenderPreviewFrame{
                Camera=CameraOf(Sent,Size),Effects=Sent.Effects,
                // 構成が違う間は、番号がずれて、ほかの物を動かしてしまう。
                TransformOverrides=Stale?[]:MergeTransformOverrides(Sent.Dragged,Sent.LiveTransforms),
            });
            this.Unreleased=Done.UnreleasedGames;
            // 始めた直後と、大きさを変えた直後は、絵がまだない。
            var Shown=Done.ImageWidth>0&&Done.ImageAge<Asked.Length?Asked[Done.ImageAge]:null;
            if(Shown!=null){
                // レベルの読み込みにかかった時間は、落ち着くまでの時間に数えない。
                if(!Arrived){
                    (Arrived,ChangedAt)=(true,Clock.Elapsed);
                    Trace.WriteLine(T("今の版の最初の絵が届いた","First frame of the new version arrived","Llegó la primera imagen de la nueva versión","新版本的首帧已到达","새 버전의 첫 화면이 도착함"));
                }
                this.Copy(View,Done.ImageWidth,Done.ImageHeight,Shown.Moment);
                this.Drawn();
            }
            // 今の頼みの絵がまだ届いていなければ、すぐに次を頼んで受け取る。
            if(Shown!=Sent){continue;}
            // 変化がなければ、間を空けて描く。
            // 描いている間に受けた合図が残っていて、すぐに戻ることがあるので、頼みが替わったかを毎回確かめる。
            while(this.Want==Sent&&Volatile.Read(ref this.Next)==null&&!this.Again&&!this.Stopping){
                var Rest=Pace-(Clock.Elapsed-Began);
                if(Rest<=TimeSpan.Zero){break;}
                this.Wake.WaitOne(Rest);
            }
        }
    }
    /// <summary>メモリの中で作った dll は、共有メモリで渡す。ファイルには書かない。</summary>
    internal static void WithCode(GameViewSource Source,string Image,Action<string,RenderPreviewRuntimeView> Send){
        var Content=Path.GetDirectoryName(Source.Version.AssemblyPath)!;
        var Runtime=new RenderPreviewRuntimeView{AssemblyPath=Source.Version.AssemblyPath,ContentDirectory=Content,SceneName=Source.SceneName,ImageName=Image};
        var Shader=Path.Combine(Content,"Shaders","Stage.cgeshaderartifact");
        if(Source.Version.Code is not {} Code){
            Send(Shader,Runtime);
            return;
        }
        Runtime.CodeName="AIGameEngine.Code."+Guid.NewGuid().ToString("N");
        (Runtime.AssemblyLength,Runtime.SymbolsLength)=(Code.Assembly.Length,Code.Symbols.Length);
        using var Memory=MemoryMappedFile.CreateNew(Runtime.CodeName,(long)Code.Assembly.Length+Code.Symbols.Length);
        using(var To=Memory.CreateViewStream()){
            To.Write(Code.Assembly);
            To.Write(Code.Symbols);
        }
        Send(Shader,Runtime);
    }
    private void Copy(MemoryMappedViewAccessor From,int Width,int Height,ViewportMoment Moment){
        var To=this.Writing;
        var Bytes=Width*Height*4;
        if(To.Pixels.Length<Bytes){To.Pixels=new byte[Bytes];}
        From.SafeMemoryMappedViewHandle.ReadSpan((ulong)From.PointerOffset,To.Pixels.AsSpan(0,Bytes));
        (To.Width,To.Height,To.Moment)=(Width,Height,Moment);
        lock(this.Gate){
            (this.Writing,this.Ready)=(this.Ready,this.Writing);
            this.HasReady=true;
            this.Pictures++;
        }
    }
    private static RenderPreviewTransformOverride[] MergeTransformOverrides(RenderPreviewTransformOverride? Dragged,RenderPreviewTransformOverride[]? Live){
        if(Live is not {Length:>0}){return Dragged is {} Only?[Only]:[];}
        if(Dragged is not {} Active){return Live;}
        var Merged=new List<RenderPreviewTransformOverride>(Live.Length+1);
        foreach(var Item in Live){
            if(!string.Equals(Item.ObjectId,Active.ObjectId,StringComparison.Ordinal)){Merged.Add(Item);}
        }
        Merged.Add(Active);
        return [..Merged];
    }
    private static (int Width,int Height) Fit(GameViewWant Want){
        var Shrink=Math.Min(1,Math.Sqrt(MostPixels/((double)Want.Width*Want.Height)));
        return (Math.Max(1,(int)(Want.Width*Shrink)),Math.Max(1,(int)(Want.Height*Shrink)));
    }
    private static RenderPreviewCamera CameraOf(GameViewWant Want,(int Width,int Height) Size){
        var (At,Turn)=(Want.Moment.Position,System.Numerics.Quaternion.CreateFromYawPitchRoll(Want.Moment.Yaw,Want.Moment.Pitch,0));
        var Lens=Want.Moment.Lens??ViewLens.Usual;
        var Camera=new RenderPreviewCamera{
            Position=[At.X,At.Y,At.Z],Rotation=[Turn.X,Turn.Y,Turn.Z,Turn.W],FovYRadians=Lens.FovY,NearZ=.04f,FarZ=10000,
        };
        // ゲームの描画はカメラの場所、向き、画角だけを使う。約束の検査を通すために、射影の形を書いておく。
        Camera.ViewProjection.Values[0]=Lens.Scale*Size.Height/Size.Width;
        Camera.ViewProjection.Values[5]=Lens.Scale;
        Camera.ViewProjection.Values[11]=1;
        Camera.ViewProjection.Values[15]=0;
        return Camera;
    }
}
