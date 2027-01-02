using System.Diagnostics;
using System.Net.Http.Headers;
using System.Numerics;
using System.Text;
using System.Text.Json;
using AIGameEngine.Contracts;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccMediaDeviceInfo(string Kind,string Id,string DisplayName,string Backend);

public sealed record DccMediaEnvironmentReport(bool HasFfmpeg,IReadOnlyList<DccMediaDeviceInfo> Devices,string Summary);

public sealed record DccVideoFrameRgba(int FrameIndex,int Width,int Height,byte[] Rgba8);

public sealed record DccHttpPoseInferenceConfig(
    string EndpointUrl,
    string ModelName="mediapipe-pose-v1",
    string ApiKeyEnvVarName="AIGE_POSE_API_KEY",
    int TimeoutSeconds=15);

/// <summary>
/// 動画／カメラフレーム（RGBA8）から 3D ポーズと表情パラメータを推定するプロバイダー契約。
/// </summary>
public interface IDccPoseInferenceProvider{
    string ProviderName{get;}
    DccVideoPoseSample EstimateFrame(DccVideoFrameRgba Frame,DccVideoFrameRgba? PreviousFrame);
}

/// <summary>
/// 外部ランタイム不要の純 C# 軽量モーション＆表情推定器（オフライン・フォールバック・単体検証用）。
/// 輝度重心・上下領域バランス・フレーム間差分から腰位置・足接地・口開き・笑顔・眉上げを決定論的に推定する。
/// </summary>
public sealed class DccBuiltinMotionPoseEstimator:IDccPoseInferenceProvider{
    public string ProviderName=>"BuiltinMotionPose";

    public DccVideoPoseSample EstimateFrame(DccVideoFrameRgba Frame,DccVideoFrameRgba? PreviousFrame){
        ArgumentNullException.ThrowIfNull(Frame);
        if(Frame.Width<=0||Frame.Height<=0||Frame.Rgba8.Length<Frame.Width*Frame.Height*4){
            throw new ArgumentException("Frame RGBA8 buffer is invalid.",nameof(Frame));
        }

        var W=Frame.Width;
        var H=Frame.Height;
        double SumWeight=0,SumX=0,SumY=0;
        double LeftLower=0,RightLower=0;
        double UpperMotion=0,TotalMotion=0;
        var HasPrev=PreviousFrame!=null&&PreviousFrame.Width==W&&PreviousFrame.Height==H&&PreviousFrame.Rgba8.Length>=W*H*4;

        for(var Y=0;Y<H;Y++){
            var Ny=(float)Y/Math.Max(1,H-1);
            for(var X=0;X<W;X++){
                var Idx=(Y*W+X)*4;
                var Luma=(0.299*Frame.Rgba8[Idx]+0.587*Frame.Rgba8[Idx+1]+0.114*Frame.Rgba8[Idx+2])/255.0;
                var Weight=Math.Max(0.02,Luma);
                SumWeight+=Weight;
                SumX+=((double)X/Math.Max(1,W-1))*Weight;
                SumY+=Ny*Weight;

                if(Ny>=0.65f){
                    if(X<W/2){LeftLower+=Luma;}else{RightLower+=Luma;}
                }
                if(HasPrev){
                    var PrevLuma=(0.299*PreviousFrame!.Rgba8[Idx]+0.587*PreviousFrame.Rgba8[Idx+1]+0.114*PreviousFrame.Rgba8[Idx+2])/255.0;
                    var Diff=Math.Abs(Luma-PrevLuma);
                    TotalMotion+=Diff;
                    if(Ny<=0.40f){UpperMotion+=Diff;}
                }
            }
        }

        var PixelCount=Math.Max(1,W*H);
        var Cx=(float)(SumX/Math.Max(1e-6,SumWeight));
        var Cy=(float)(SumY/Math.Max(1e-6,SumWeight));
        var MotionNorm=(float)Math.Clamp((TotalMotion/PixelCount)*6.0,0.0,1.0);
        var FaceMotionNorm=(float)Math.Clamp((UpperMotion/Math.Max(1,PixelCount*0.4))*8.0,0.0,1.0);

        var HipX=(Cx-0.5f)*0.8f;
        var HipY=Math.Clamp(0.75f+(1f-Cy)*0.45f,0.65f,1.25f);
        var HipZ=MotionNorm*0.25f;
        var LeftHeavy=LeftLower>=RightLower;
        var LeftPlanted=LeftHeavy||MotionNorm<0.25f;
        var RightPlanted=!LeftHeavy||MotionNorm<0.25f;

        var LeftFoot=new Vector3(HipX-0.14f,LeftPlanted?0f:0.08f,HipZ);
        var RightFoot=new Vector3(HipX+0.14f,RightPlanted?0f:0.08f,HipZ);
        var MouthOpen=Math.Clamp(0.12f+FaceMotionNorm*0.82f,0f,1f);
        var Smile=Math.Clamp(0.25f+(1f-MathF.Abs(Cx-0.5f)*2f)*0.45f,0f,1f);
        var BrowRaise=Math.Clamp(0.15f+MotionNorm*0.55f,0f,1f);

        return new DccVideoPoseSample(
            Frame.FrameIndex,
            new Vector3(HipX,HipY,HipZ),
            LeftFoot,
            RightFoot,
            LeftPlanted,
            RightPlanted,
            MouthOpen,
            Smile,
            BrowRaise);
    }
}

/// <summary>
/// MediaPipe / ONNX Runtime / OpenPose 互換のローカルまたはリモート HTTP 姿勢推定 API へ接続するプロバイダー。
/// API キー本体は保持せず、必要な場合のみ環境変数名から実行時メモリに読み出す。
/// </summary>
public sealed class DccHttpPoseInferenceProvider:IDccPoseInferenceProvider{
    private readonly DccHttpPoseInferenceConfig Config;
    private readonly HttpClient Client;
    private readonly Func<string,string?> EnvLookup;

    public DccHttpPoseInferenceProvider(DccHttpPoseInferenceConfig Config,HttpClient? Client=null,Func<string,string?>? EnvLookup=null){
        ArgumentNullException.ThrowIfNull(Config);
        if(string.IsNullOrWhiteSpace(Config.EndpointUrl)||!Uri.TryCreate(Config.EndpointUrl,UriKind.Absolute,out var ParsedUri)
            ||(ParsedUri.Scheme!="https"&&ParsedUri.Scheme!="http")){
            throw new ArgumentException(UiText.T("有効な http/https の姿勢推定 API URL を指定してください。","Specify a valid http/https pose estimation API URL.","Indica una URL http/https válida de la API de estimación de poses.","请指定有效的 http/https 姿态估计 API URL。","유효한 http/https 자세 추정 API URL을 지정하세요."),nameof(Config));
        }
        this.Config=Config;
        this.Client=Client??new HttpClient{Timeout=TimeSpan.FromSeconds(Math.Clamp(Config.TimeoutSeconds,3,120))};
        this.EnvLookup=EnvLookup??Environment.GetEnvironmentVariable;
    }

    public string ProviderName=>$"HttpPoseAPI:{this.Config.ModelName}";

    public DccVideoPoseSample EstimateFrame(DccVideoFrameRgba Frame,DccVideoFrameRgba? PreviousFrame){
        ArgumentNullException.ThrowIfNull(Frame);
        var Payload=JsonSerializer.Serialize(new{
            model=this.Config.ModelName,
            frameIndex=Frame.FrameIndex,
            width=Frame.Width,
            height=Frame.Height,
            rgbaBase64=Convert.ToBase64String(Frame.Rgba8)
        });
        using var Req=new HttpRequestMessage(HttpMethod.Post,this.Config.EndpointUrl){
            Content=new StringContent(Payload,Encoding.UTF8,"application/json")
        };
        if(!string.IsNullOrWhiteSpace(this.Config.ApiKeyEnvVarName)){
            var Key=this.EnvLookup(this.Config.ApiKeyEnvVarName);
            if(!string.IsNullOrWhiteSpace(Key)){
                Req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",Key.Trim());
            }
        }
        using var Res=this.Client.SendAsync(Req).GetAwaiter().GetResult();
        if(!Res.IsSuccessStatusCode){
            throw new HttpRequestException(UiText.T($"姿勢推定 API がエラーを返しました (HTTP {(int)Res.StatusCode})。",$"The pose estimation API returned an error (HTTP {(int)Res.StatusCode}).",$"La API de estimación de poses devolvió un error (HTTP {(int)Res.StatusCode}).",$"姿态估计 API 返回了错误（HTTP {(int)Res.StatusCode}）。",$"자세 추정 API가 오류를 반환했습니다(HTTP {(int)Res.StatusCode})."));
        }
        var Json=Res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var Doc=JsonDocument.Parse(Json);
        var Root=Doc.RootElement;
        return new DccVideoPoseSample(
            Frame.FrameIndex,
            ReadVec3(Root,"hip"),
            ReadVec3(Root,"leftFoot"),
            ReadVec3(Root,"rightFoot"),
            ReadBool(Root,"leftPlanted",true),
            ReadBool(Root,"rightPlanted",true),
            Math.Clamp(ReadFloat(Root,"mouthOpen",0f),0f,1f),
            Math.Clamp(ReadFloat(Root,"smile",0f),0f,1f),
            Math.Clamp(ReadFloat(Root,"browRaise",0f),0f,1f));
    }

    /// <summary>位置がなければ断る。決まった値で埋めると、推定できた演技に見えてしまう。</summary>
    private static Vector3 ReadVec3(JsonElement Root,string Name){
        if(Root.TryGetProperty(Name,out var Prop)&&Prop.ValueKind==JsonValueKind.Array&&Prop.GetArrayLength()>=3){
            return new Vector3(Prop[0].GetSingle(),Prop[1].GetSingle(),Prop[2].GetSingle());
        }
        throw new InvalidDataException(UiText.T($"姿勢推定 API の返事に「{Name}」の位置がありません。",$"The pose estimation API response has no position for “{Name}”.",$"La respuesta de la API de estimación de poses no tiene la posición de “{Name}”.",$"姿态估计 API 的响应中没有“{Name}”的位置。",$"자세 추정 API의 응답에 '{Name}'의 위치가 없습니다."));
    }

    private static bool ReadBool(JsonElement Root,string Name,bool Fallback)=>
        Root.TryGetProperty(Name,out var Prop)&&(Prop.ValueKind==JsonValueKind.True||Prop.ValueKind==JsonValueKind.False)
            ?Prop.GetBoolean()
            :Fallback;

    private static float ReadFloat(JsonElement Root,string Name,float Fallback)=>
        Root.TryGetProperty(Name,out var Prop)&&Prop.ValueKind==JsonValueKind.Number
            ?Prop.GetSingle()
            :Fallback;
}

/// <summary>
/// OS のカメラ・マイク実デバイスと ffmpeg の有無を安全に検出するプローブ。
/// </summary>
public static class DccMediaDeviceDiscovery{
    public static DccMediaEnvironmentReport Probe(){
        var HasFfmpeg=CheckCommandExists("ffmpeg","-version");
        var Devices=new List<DccMediaDeviceInfo>();

        if(OperatingSystem.IsLinux()){
            if(Directory.Exists("/dev")){
                foreach(var VideoDev in Directory.GetFiles("/dev","video*").OrderBy(static P=>P,StringComparer.Ordinal)){
                    Devices.Add(new DccMediaDeviceInfo("Camera",VideoDev,UiText.T($"V4L2 カメラ ({Path.GetFileName(VideoDev)})",$"V4L2 camera ({Path.GetFileName(VideoDev)})",$"Cámara V4L2 ({Path.GetFileName(VideoDev)})",$"V4L2 摄像头（{Path.GetFileName(VideoDev)}）",$"V4L2 카메라({Path.GetFileName(VideoDev)})"),"v4l2"));
                }
            }
            var AlsaOut=TryRunProcessOutput("arecord","-l",2000);
            if(!string.IsNullOrWhiteSpace(AlsaOut)){
                foreach(var Line in AlsaOut.Split('\n')){
                    var Trimmed=Line.Trim();
                    if(Trimmed.StartsWith("card ",StringComparison.OrdinalIgnoreCase)){
                        Devices.Add(new DccMediaDeviceInfo("Microphone","default",Trimmed,"alsa"));
                    }
                }
            }
        }else if(OperatingSystem.IsWindows()&&HasFfmpeg){
            var DshowOut=TryRunProcessOutput("ffmpeg","-hide_banner -list_devices true -f dshow -i dummy",3000,IncludeStdErr:true);
            if(!string.IsNullOrWhiteSpace(DshowOut)){
                foreach(var Line in DshowOut.Split('\n')){
                    var Quote1=Line.IndexOf('"');
                    var Quote2=Quote1>=0?Line.IndexOf('"',Quote1+1):-1;
                    if(Quote1<0||Quote2<=Quote1){continue;}
                    var Name=Line[(Quote1+1)..Quote2];
                    if(Line.Contains("(video)",StringComparison.OrdinalIgnoreCase)){
                        Devices.Add(new DccMediaDeviceInfo("Camera",$"video={Name}",Name,"dshow"));
                    }else if(Line.Contains("(audio)",StringComparison.OrdinalIgnoreCase)){
                        Devices.Add(new DccMediaDeviceInfo("Microphone",$"audio={Name}",Name,"dshow"));
                    }
                }
            }
        }

        var CamCount=Devices.Count(static D=>D.Kind=="Camera");
        var MicCount=Devices.Count(static D=>D.Kind=="Microphone");
        var Ffmpeg=UiText.T("未導入","not installed","no instalado","未安装","미설치");
        if(HasFfmpeg){Ffmpeg=UiText.T("利用可","available","disponible","可用","사용 가능");}
        var Summary=UiText.T($"ffmpeg: {Ffmpeg} · カメラ {CamCount} 台 / マイク {MicCount} 台",$"ffmpeg: {Ffmpeg} · cameras {CamCount} / microphones {MicCount}",$"ffmpeg: {Ffmpeg} · cámaras {CamCount} / micrófonos {MicCount}",$"ffmpeg: {Ffmpeg} · 摄像头 {CamCount} 个 / 麦克风 {MicCount} 个",$"ffmpeg: {Ffmpeg} · 카메라 {CamCount}대 / 마이크 {MicCount}대");
        return new DccMediaEnvironmentReport(HasFfmpeg,Devices,Summary);
    }

    internal static bool CheckCommandExists(string FileName,string Args){
        try{
            var Info=new ProcessStartInfo(FileName,Args){
                RedirectStandardOutput=true,
                RedirectStandardError=true,
                UseShellExecute=false,
                CreateNoWindow=true
            };
            using var Proc=Process.Start(Info);
            return Proc!=null&&Proc.WaitForExit(2500)&&Proc.ExitCode==0;
        }catch{
            return false;
        }
    }

    private static string? TryRunProcessOutput(string FileName,string Args,int TimeoutMs,bool IncludeStdErr=false){
        try{
            var Info=new ProcessStartInfo(FileName,Args){
                RedirectStandardOutput=true,
                RedirectStandardError=true,
                UseShellExecute=false,
                CreateNoWindow=true
            };
            using var Proc=Process.Start(Info);
            if(Proc==null){return null;}
            var StdOut=Proc.StandardOutput.ReadToEnd();
            var StdErr=Proc.StandardError.ReadToEnd();
            Proc.WaitForExit(TimeoutMs);
            return IncludeStdErr?StdOut+"\n"+StdErr:StdOut;
        }catch{
            return null;
        }
    }
}

/// <summary>
/// 実写動画ファイル（.mp4 / .mov 等）およびカメラ／マイク実デバイスからフレーム・PCM を抽出し、
/// <see cref="IDccPoseInferenceProvider"/> 経由で <see cref="DccCapturedPerformance"/> を生成するパイプライン。
/// </summary>
public static class DccVideoFrameExtractor{
    /// <summary>1 回に取り込む長さの上限（秒）。</summary>
    public const double MostSeconds=40;

    public static DccCapturedPerformance RunFramesPosePipeline(
        IReadOnlyList<DccVideoFrameRgba> Frames,
        IDccPoseInferenceProvider Provider,
        float GroundHeight=0f,
        int Fps=30){
        ArgumentNullException.ThrowIfNull(Frames);
        ArgumentNullException.ThrowIfNull(Provider);
        var Samples=new List<DccVideoPoseSample>(Frames.Count);
        DccVideoFrameRgba? Prev=null;
        foreach(var Frame in Frames){
            Samples.Add(Provider.EstimateFrame(Frame,Prev));
            Prev=Frame;
        }
        return DccPerformanceCapture.ExtractFromVideo("in-memory-frames",Samples,GroundHeight,Fps);
    }

    public static DccCapturedPerformance RunVideoPosePipeline(
        string VideoPath,
        IDccPoseInferenceProvider Provider,
        float GroundHeight=0f,
        int Fps=15,
        int Width=96,
        int Height=96,
        int MaxFrames=90){
        ArgumentNullException.ThrowIfNull(Provider);
        var Frames=ExtractFramesFromVideoFile(VideoPath,Fps,Width,Height,MaxFrames);
        return RunFramesPosePipeline(Frames,Provider,GroundHeight,Fps);
    }

    public static IReadOnlyList<DccVideoFrameRgba> ExtractFramesFromVideoFile(
        string VideoPath,
        int TargetFps=15,
        int Width=96,
        int Height=96,
        int MaxFrames=90){
        if(string.IsNullOrWhiteSpace(VideoPath)||!File.Exists(VideoPath)){
            throw new FileNotFoundException(UiText.T("指定された動画ファイルが見つかりません。","The specified video file was not found.","No se encontró el archivo de vídeo indicado.","找不到指定的视频文件。","지정한 동영상 파일을 찾을 수 없습니다."),VideoPath);
        }
        string[] Arguments=[
            "-hide_banner",
            "-loglevel",
            "error",
            "-i",
            VideoPath,
            "-vf",
            $"fps={Math.Clamp(TargetFps,1,60)},scale={Width}:{Height}",
            "-frames:v",
            Math.Clamp(MaxFrames,1,600).ToString(),
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgba",
            "pipe:1"
        ];
        return ReadFrames(Arguments,Width,Height,MaxFrames);
    }

    public static IReadOnlyList<DccVideoFrameRgba> CaptureFromCameraDevice(
        DccMediaDeviceInfo CameraDevice,
        double DurationSeconds=2.0,
        int Fps=15,
        int Width=96,
        int Height=96){
        ArgumentNullException.ThrowIfNull(CameraDevice);
        var MaxFrames=Math.Clamp((int)Math.Ceiling(Math.Min(DurationSeconds,MostSeconds)*Fps),1,(int)(MostSeconds*30));
        string[] Arguments=[
            "-hide_banner",
            "-loglevel",
            "error",
            "-f",
            CameraDevice.Backend,
            "-i",
            CameraDevice.Id,
            "-t",
            Math.Clamp(DurationSeconds,0.2,MostSeconds).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture),
            "-vf",
            $"fps={Math.Clamp(Fps,1,30)},scale={Width}:{Height}",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgba",
            "pipe:1"
        ];
        return ReadFrames(Arguments,Width,Height,MaxFrames);
    }

    public static (float[] MonoPcm,int SampleRate) CaptureFromMicrophoneDevice(
        DccMediaDeviceInfo MicDevice,
        double DurationSeconds=2.0,
        int SampleRate=22050){
        ArgumentNullException.ThrowIfNull(MicDevice);
        return ReadVoice(["-f",MicDevice.Backend,"-i",MicDevice.Id],DurationSeconds,SampleRate,UiText.T("録音できませんでした。","Could not record audio.","No se pudo grabar.","无法录音。","녹음하지 못했습니다."));
    }

    /// <summary>動画に入っている声を取り出す。音が入っていない動画では例外を投げる。</summary>
    public static (float[] MonoPcm,int SampleRate) ExtractVoiceFromVideoFile(string VideoPath,double DurationSeconds,int SampleRate=22050){
        if(string.IsNullOrWhiteSpace(VideoPath)||!File.Exists(VideoPath)){throw new FileNotFoundException(UiText.T("指定された動画ファイルが見つかりません。","The specified video file was not found.","No se encontró el archivo de vídeo indicado.","找不到指定的视频文件。","지정한 동영상 파일을 찾을 수 없습니다."),VideoPath);}
        return ReadVoice(["-i",VideoPath,"-vn"],DurationSeconds,SampleRate,UiText.T("動画から声を取り出せませんでした。","Could not extract audio from the video.","No se pudo extraer el audio del vídeo.","无法从视频中提取声音。","동영상에서 음성을 추출하지 못했습니다."));
    }

    private static (float[] MonoPcm,int SampleRate) ReadVoice(string[] From,double DurationSeconds,int SampleRate,string Failed){
        var TempWav=Path.Combine(Path.GetTempPath(),$"aige_mic_{Guid.NewGuid():N}.wav");
        var Seconds=Math.Clamp(DurationSeconds,0.2,MostSeconds);
        try{
            string[] Arguments=[
                "-y","-hide_banner","-loglevel","error",..From,
                "-t",Seconds.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture),
                "-ac","1","-ar",SampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture),"-sample_fmt","s16",TempWav
            ];
            var Problem=DccFfmpeg.Run(Arguments,TimeSpan.FromSeconds(30+Seconds));
            if(Problem!=null){throw new InvalidOperationException(Failed+Problem);}
            if(!File.Exists(TempWav)){throw new InvalidOperationException(Failed+UiText.T("音のファイルができていません。","No audio file was created.","No se creó el archivo de audio.","未生成声音文件。","소리 파일이 만들어지지 않았습니다."));}
            return DccVideoFileWriter.ReadWavMono16(TempWav);
        }finally{
            try{if(File.Exists(TempWav)){File.Delete(TempWav);}}catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){/* 一時ファイルが残るだけで、結果は変わらない。 */}
        }
    }

    public static IReadOnlyList<DccVideoFrameRgba> CreateSyntheticTestFrames(int FrameCount=24,int Width=48,int Height=48){
        var Frames=new List<DccVideoFrameRgba>(FrameCount);
        for(var F=0;F<FrameCount;F++){
            var T=FrameCount<=1?0f:(float)F/(FrameCount-1);
            var Pixels=new byte[Width*Height*4];
            var Cx=(int)Math.Round(Width*(0.35f+0.30f*MathF.Sin(T*MathF.PI*2f)));
            var Cy=(int)Math.Round(Height*(0.45f+0.08f*MathF.Cos(T*MathF.PI*4f)));
            for(var Y=0;Y<Height;Y++){
                for(var X=0;X<Width;X++){
                    var Dx=X-Cx;
                    var Dy=Y-Cy;
                    var Dist=MathF.Sqrt(Dx*Dx+Dy*Dy);
                    var Lum=(byte)(Dist<Width*0.22f?220:28);
                    var Idx=(Y*Width+X)*4;
                    Pixels[Idx]=Lum;
                    Pixels[Idx+1]=(byte)Math.Clamp(Lum+(Y<Height/2?20:0),0,255);
                    Pixels[Idx+2]=(byte)Math.Clamp(Lum+10,0,255);
                    Pixels[Idx+3]=255;
                }
            }
            Frames.Add(new DccVideoFrameRgba(F,Width,Height,Pixels));
        }
        return Frames;
    }

    private static IReadOnlyList<DccVideoFrameRgba> ReadFrames(IEnumerable<string> Arguments,int Width,int Height,int MaxFrames){
        var Frames=new List<DccVideoFrameRgba>();
        var Problem=DccFfmpeg.Run(Arguments,TimeSpan.FromSeconds(60+MaxFrames),From=>{
            while(Frames.Count<MaxFrames){
                var Pixels=new byte[Width*Height*4];
                if(From.ReadAtLeast(Pixels,Pixels.Length,false)<Pixels.Length){break;}
                Frames.Add(new(Frames.Count,Width,Height,Pixels));
            }
        });
        if(Problem!=null){throw new InvalidOperationException(Problem);}
        if(Frames.Count==0){throw new InvalidOperationException(UiText.T("動画／カメラからフレームを 1 枚も取得できませんでした。","Could not capture a single frame from the video or camera.","No se pudo obtener ningún fotograma del vídeo o la cámara.","未能从视频/摄像头获取任何帧。","동영상/카메라에서 프레임을 1장도 가져오지 못했습니다."));}
        return Frames;
    }
}
