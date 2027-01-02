using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Contracts;
using AIGameEngine.Editor;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>演出の 1 コマずつを、ゲームと同じ描画で描く。画面とは別のプロセスを使うので、画面の表示は変わらない。</summary>
internal sealed class TimelineFrameRenderer:IDisposable{
    /// <summary>最初の絵とカットの替わり目で、間接光と、コマをまたぐ処理が落ち着くまで描く回数。</summary>
    private const int Settle=24;
    /// <summary>物かカメラが動いたコマで、輪郭をならすために重ねる回数。</summary>
    private const int Layers=8;
    /// <summary>前の時刻の絵を忘れるまでに描く回数。値が届くのが 1 回遅れても足りる数にする。</summary>
    private const int Forget=3;
    /// <summary>この回数だけ頼んでも絵が来なければ、描けないと判断する。</summary>
    private const int MostAsks=3600;
    private readonly RenderPreviewHostClient Client;
    private readonly string ImageName="AIGameEngine.Video."+Guid.NewGuid().ToString("N");
    private readonly MemoryMappedFile Memory;
    private readonly MemoryMappedViewAccessor View;
    private readonly GameViewSource Source;
    private readonly Func<string,string> Expand;
    private readonly (Vector3 Position,Quaternion Rotation,float FovDegrees) Usual;
    private readonly CancellationToken Stop;
    private bool Opened;
    private string? LastCamera;
    private string LastScene="";
    private (Vector3,Quaternion,float)? LastEye;

    /// <param name="Expand">中に置いた場面を展開する。</param>
    /// <param name="Usual">カットがない時刻に使う視点。</param>
    internal TimelineFrameRenderer(string Host,GameViewSource Source,Func<string,string> Expand,(Vector3 Position,Quaternion Rotation,float FovDegrees) Usual,CancellationToken Stop){
        if(!OperatingSystem.IsWindows()){throw new PlatformNotSupportedException(T("動画の書き出しには Windows が必要です。","Video export requires Windows.","Exportar vídeo requiere Windows.","导出视频需要 Windows。","동영상 내보내기에는 Windows가 필요합니다."));}
        (this.Source,this.Expand,this.Usual,this.Stop)=(Source,Expand,Usual,Stop);
        this.Memory=MemoryMappedFile.CreateNew(this.ImageName,RenderPreviewHostProtocol.MaximumImagePixels*4L);
        this.View=this.Memory.CreateViewAccessor();
        try{
            this.Client=RenderPreviewHostClient.Start(Host,TimeSpan.FromSeconds(120));
        }catch{
            this.View.Dispose();
            this.Memory.Dispose();
            throw;
        }
    }

    internal byte[] Render(DccTimelineFrame Frame){
        var Camera=CameraOf(Frame.Camera??this.Usual,Frame.Width,Frame.Height);
        var Scene=this.Expand(Frame.SceneText);
        var Shown=new RenderPreviewScene{Camera=Camera};
        var Differs=false;
        var Warm=0;
        if(!this.Opened){
            GameView.WithCode(this.Source,this.ImageName,(Shader,Runtime)=>Differs=this.Client.Open(0,Frame.Width,Frame.Height,Shader,Shown,Runtime,Scene).BuildRequired);
            (this.Opened,Warm)=(true,Settle);
        }else if(Scene!=this.LastScene||Frame.Camera!=this.LastEye){
            // 続けて描くと、物が去った所に前の時刻の色が残る。いちど重ねずに描いて忘れさせ、この時刻の絵だけを重ねる。
            this.Client.ReplaceScene(Shown,AIGameEngine.Authoring.SceneEditing.WithoutEarlierFrames(Scene));
            for(var Index=0;Index<Forget;Index++){this.Client.Render(false,new(){Camera=Camera});}
            Differs=this.Client.ReplaceScene(Shown,Scene).BuildRequired;
            Warm=Layers;
            if(Frame.CameraName!=this.LastCamera){Warm=Settle;}
        }
        if(Differs){throw new InvalidOperationException(T("作った版と、シーンにある物が合いません。シーンを保存してから、もう一度書き出してください。","The built version does not match the scene. Save the scene and export again.","La versión compilada no coincide con la escena. Guarda la escena y exporta de nuevo.","生成的版本与场景内容不一致。请保存场景后重新导出。","만든 버전과 씬의 내용이 맞지 않습니다. 씬을 저장한 뒤 다시 내보내세요."));}
        (this.LastCamera,this.LastScene,this.LastEye)=(Frame.CameraName,Scene,Frame.Camera);
        var Pixels=this.Draw(new(){Camera=Camera},Warm,Frame);
        for(var Index=3;Index<Pixels.Length;Index+=4){Pixels[Index]=255;}
        DccGameFeelTimeline.Apply(Pixels,Frame.Width,Frame.Height,(Frame.Camera??this.Usual).FovDegrees,Frame.Feel);
        if(Frame.Subtitle.Length>0){DrawSubtitle(Pixels,Frame.Width,Frame.Height,Frame.Subtitle);}
        return Pixels;
    }

    /// <summary>描画は重ねて進むので、このコマを頼んだ後に描いた絵が届くまで頼み続ける。</summary>
    private byte[] Draw(RenderPreviewFrame Want,int Warm,DccTimelineFrame Frame){
        for(var Asked=0;Asked<MostAsks;Asked++){
            this.Stop.ThrowIfCancellationRequested();
            var Done=this.Client.Render(false,Want);
            if(Done.ImageWidth==0){
                // 場面を読み込んでいる。落ち着くまでの回数は、絵が来てから数える。
                if(Warm>0){Warm=Asked+1+Settle;}
                continue;
            }
            if(Asked-Done.ImageAge<Warm){continue;}
            if(Done.ImageWidth!=Frame.Width||Done.ImageHeight!=Frame.Height){throw new InvalidOperationException(T($"{Frame.Width}×{Frame.Height} を頼みましたが、{Done.ImageWidth}×{Done.ImageHeight} の絵が届きました。",$"Requested {Frame.Width}×{Frame.Height} but received a {Done.ImageWidth}×{Done.ImageHeight} image.",$"Se pidió {Frame.Width}×{Frame.Height} pero llegó una imagen de {Done.ImageWidth}×{Done.ImageHeight}.",$"请求的是 {Frame.Width}×{Frame.Height}，收到的图像是 {Done.ImageWidth}×{Done.ImageHeight}。",$"{Frame.Width}×{Frame.Height}을 요청했지만 {Done.ImageWidth}×{Done.ImageHeight} 그림이 도착했습니다."));}
            var Pixels=new byte[Frame.Width*Frame.Height*4];
            this.View.SafeMemoryMappedViewHandle.ReadSpan((ulong)this.View.PointerOffset,Pixels.AsSpan());
            return Pixels;
        }
        throw new TimeoutException(T("シーンの絵が届きません。","No scene image received.","No llega la imagen de la escena.","未收到场景图像。","씬 그림이 도착하지 않습니다."));
    }

    private static RenderPreviewCamera CameraOf((Vector3 Position,Quaternion Rotation,float FovDegrees) Eye,int Width,int Height){
        var Fov=Eye.FovDegrees*MathF.PI/180f;
        var Scale=1f/MathF.Tan(Fov/2f);
        var Camera=new RenderPreviewCamera{
            Position=[Eye.Position.X,Eye.Position.Y,Eye.Position.Z],Rotation=[Eye.Rotation.X,Eye.Rotation.Y,Eye.Rotation.Z,Eye.Rotation.W],FovYRadians=Fov,NearZ=.04f,FarZ=10000,
        };
        Camera.ViewProjection.Values[0]=Scale*Height/Width;
        Camera.ViewProjection.Values[5]=Scale;
        Camera.ViewProjection.Values[11]=1;
        Camera.ViewProjection.Values[15]=0;
        return Camera;
    }

    /// <summary>画面の下の中央に、縁取りした文を描く。幅に入らない行は折り返す。</summary>
    internal static void DrawSubtitle(byte[] Pixels,int Width,int Height,string Text){
        var Handle=GCHandle.Alloc(Pixels,GCHandleType.Pinned);
        try{
            using var Surface=SKSurface.Create(new SKImageInfo(Width,Height,SKColorType.Rgba8888,SKAlphaType.Opaque),Handle.AddrOfPinnedObject(),Width*4);
            using var Font=StudioPage.MakeUiFont(Height*0.045f);
            using var Fill=new SKPaint{Color=SKColors.White,IsAntialias=true};
            using var Edge=new SKPaint{Color=SKColors.Black,IsAntialias=true,Style=SKPaintStyle.Stroke,StrokeWidth=Height*0.008f,StrokeJoin=SKStrokeJoin.Round};
            var Lines=new List<string>();
            foreach(var Paragraph in Text.Split('\n')){
                var Line="";
                foreach(var Letter in Paragraph.EnumerateRunes()){
                    if(Line.Length>0&&Font.MeasureText(Line+Letter)>Width*0.86f){
                        Lines.Add(Line);
                        Line="";
                    }
                    Line+=Letter;
                }
                Lines.Add(Line);
            }
            var Step=Height*0.06f;
            for(var Index=0;Index<Lines.Count;Index++){
                var Y=Height*0.92f-(Lines.Count-1-Index)*Step;
                Surface.Canvas.DrawText(Lines[Index],Width*0.5f,Y,SKTextAlign.Center,Font,Edge);
                Surface.Canvas.DrawText(Lines[Index],Width*0.5f,Y,SKTextAlign.Center,Font,Fill);
            }
            Surface.Flush();
        }finally{Handle.Free();}
    }

    public void Dispose(){
        try{
            if(this.Stop.IsCancellationRequested){this.Client.Abort();}
            this.Client.Dispose();
        }catch(Exception Error)when(Error is IOException or TimeoutException or InvalidOperationException or RenderPreviewHostException){
            System.Diagnostics.Trace.WriteLine(Error.Message);
        }
        this.View.Dispose();
        this.Memory.Dispose();
    }
}
