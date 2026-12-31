using System.Diagnostics;
using System.Net.Http.Headers;
using System.Numerics;
using System.Text;
using System.Text.Json;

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
            throw new ArgumentException("有効な http/https の姿勢推定 API URL を指定してください。",nameof(Config));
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
            throw new HttpRequestException($"姿勢推定 API がエラーを返しました (HTTP {(int)Res.StatusCode})。");
        }
        var Json=Res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var Doc=JsonDocument.Parse(Json);
        var Root=Doc.RootElement;
        return new DccVideoPoseSample(
            Frame.FrameIndex,
            ReadVec3(Root,"hip",new Vector3(0f,0.92f,0f)),
            ReadVec3(Root,"leftFoot",new Vector3(-0.14f,0f,0f)),
            ReadVec3(Root,"rightFoot",new Vector3(0.14f,0f,0f)),
            ReadBool(Root,"leftPlanted",true),
            ReadBool(Root,"rightPlanted",true),
            Math.Clamp(ReadFloat(Root,"mouthOpen",0.2f),0f,1f),
            Math.Clamp(ReadFloat(Root,"smile",0.3f),0f,1f),
            Math.Clamp(ReadFloat(Root,"browRaise",0.2f),0f,1f));
    }

    private static Vector3 ReadVec3(JsonElement Root,string Name,Vector3 Fallback){
        if(Root.TryGetProperty(Name,out var Prop)&&Prop.ValueKind==JsonValueKind.Array&&Prop.GetArrayLength()>=3){
            return new Vector3(Prop[0].GetSingle(),Prop[1].GetSingle(),Prop[2].GetSingle());
        }
        return Fallback;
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
                    Devices.Add(new DccMediaDeviceInfo("Camera",VideoDev,$"V4L2 カメラ ({Path.GetFileName(VideoDev)})","v4l2"));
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
        var Summary=$"ffmpeg: {(HasFfmpeg?"利用可":"未導入")} · カメラ {CamCount} 台 / マイク {MicCount} 台";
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
            throw new FileNotFoundException("指定された動画ファイルが見つかりません。",VideoPath);
        }
        if(!DccMediaDeviceDiscovery.CheckCommandExists("ffmpeg","-version")){
            throw new InvalidOperationException("実写動画のデコードには ffmpeg が必要です（未導入環境ではポーズ JSON / WAV / 合成テストフレームを利用してください）。");
        }
        var Info=new ProcessStartInfo("ffmpeg"){
            RedirectStandardOutput=true,
            RedirectStandardError=true,
            UseShellExecute=false,
            CreateNoWindow=true
        };
        Info.ArgumentList.Add("-hide_banner");
        Info.ArgumentList.Add("-loglevel");
        Info.ArgumentList.Add("error");
        Info.ArgumentList.Add("-i");
        Info.ArgumentList.Add(VideoPath);
        Info.ArgumentList.Add("-vf");
        Info.ArgumentList.Add($"fps={Math.Clamp(TargetFps,1,60)},scale={Width}:{Height}");
        Info.ArgumentList.Add("-frames:v");
        Info.ArgumentList.Add(Math.Clamp(MaxFrames,1,600).ToString());
        Info.ArgumentList.Add("-f");
        Info.ArgumentList.Add("rawvideo");
        Info.ArgumentList.Add("-pix_fmt");
        Info.ArgumentList.Add("rgba");
        Info.ArgumentList.Add("pipe:1");
        return ReadRawRgbaFramesFromFfmpeg(Info,Width,Height,MaxFrames);
    }

    public static IReadOnlyList<DccVideoFrameRgba> CaptureFromCameraDevice(
        DccMediaDeviceInfo CameraDevice,
        double DurationSeconds=2.0,
        int Fps=15,
        int Width=96,
        int Height=96){
        ArgumentNullException.ThrowIfNull(CameraDevice);
        if(!DccMediaDeviceDiscovery.CheckCommandExists("ffmpeg","-version")){
            throw new InvalidOperationException("実カメラからの直接キャプチャには ffmpeg が必要です。");
        }
        var MaxFrames=Math.Clamp((int)Math.Ceiling(DurationSeconds*Fps),1,300);
        var Info=new ProcessStartInfo("ffmpeg"){
            RedirectStandardOutput=true,
            RedirectStandardError=true,
            UseShellExecute=false,
            CreateNoWindow=true
        };
        Info.ArgumentList.Add("-hide_banner");
        Info.ArgumentList.Add("-loglevel");
        Info.ArgumentList.Add("error");
        Info.ArgumentList.Add("-f");
        Info.ArgumentList.Add(CameraDevice.Backend);
        Info.ArgumentList.Add("-i");
        Info.ArgumentList.Add(CameraDevice.Id);
        Info.ArgumentList.Add("-t");
        Info.ArgumentList.Add(Math.Clamp(DurationSeconds,0.2,15.0).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture));
        Info.ArgumentList.Add("-vf");
        Info.ArgumentList.Add($"fps={Math.Clamp(Fps,1,30)},scale={Width}:{Height}");
        Info.ArgumentList.Add("-f");
        Info.ArgumentList.Add("rawvideo");
        Info.ArgumentList.Add("-pix_fmt");
        Info.ArgumentList.Add("rgba");
        Info.ArgumentList.Add("pipe:1");
        return ReadRawRgbaFramesFromFfmpeg(Info,Width,Height,MaxFrames);
    }

    public static (float[] MonoPcm,int SampleRate) CaptureFromMicrophoneDevice(
        DccMediaDeviceInfo MicDevice,
        double DurationSeconds=2.0,
        int SampleRate=22050){
        ArgumentNullException.ThrowIfNull(MicDevice);
        if(!DccMediaDeviceDiscovery.CheckCommandExists("ffmpeg","-version")){
            throw new InvalidOperationException("実マイクからの直接録音には ffmpeg が必要です。");
        }
        var TempWav=Path.Combine(Path.GetTempPath(),$"aige_mic_{Guid.NewGuid():N}.wav");
        try{
            var Info=new ProcessStartInfo("ffmpeg"){
                RedirectStandardOutput=true,
                RedirectStandardError=true,
                UseShellExecute=false,
                CreateNoWindow=true
            };
            Info.ArgumentList.Add("-y");
            Info.ArgumentList.Add("-hide_banner");
            Info.ArgumentList.Add("-loglevel");
            Info.ArgumentList.Add("error");
            Info.ArgumentList.Add("-f");
            Info.ArgumentList.Add(MicDevice.Backend);
            Info.ArgumentList.Add("-i");
            Info.ArgumentList.Add(MicDevice.Id);
            Info.ArgumentList.Add("-t");
            Info.ArgumentList.Add(Math.Clamp(DurationSeconds,0.2,15.0).ToString("0.##",System.Globalization.CultureInfo.InvariantCulture));
            Info.ArgumentList.Add("-ac");
            Info.ArgumentList.Add("1");
            Info.ArgumentList.Add("-ar");
            Info.ArgumentList.Add(SampleRate.ToString());
            Info.ArgumentList.Add("-sample_fmt");
            Info.ArgumentList.Add("s16");
            Info.ArgumentList.Add(TempWav);
            using var Proc=Process.Start(Info);
            if(Proc==null||!Proc.WaitForExit(20000)||Proc.ExitCode!=0||!File.Exists(TempWav)){
                throw new InvalidOperationException("マイク録音に失敗しました。");
            }
            return DccVideoFileWriter.ReadWavMono16(TempWav);
        }finally{
            try{if(File.Exists(TempWav)){File.Delete(TempWav);}}catch{}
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

    private static IReadOnlyList<DccVideoFrameRgba> ReadRawRgbaFramesFromFfmpeg(ProcessStartInfo Info,int Width,int Height,int MaxFrames){
        using var Proc=Process.Start(Info)??throw new InvalidOperationException("ffmpeg プロセスを起動できませんでした。");
        var FrameBytes=Width*Height*4;
        var Frames=new List<DccVideoFrameRgba>();
        var Buffer=new byte[FrameBytes];
        var Stream=Proc.StandardOutput.BaseStream;
        while(Frames.Count<MaxFrames){
            var ReadTotal=0;
            while(ReadTotal<FrameBytes){
                var Read=Stream.Read(Buffer,ReadTotal,FrameBytes-ReadTotal);
                if(Read<=0){break;}
                ReadTotal+=Read;
            }
            if(ReadTotal<FrameBytes){break;}
            var Copy=new byte[FrameBytes];
            Buffer.CopyTo(Copy,0);
            Frames.Add(new DccVideoFrameRgba(Frames.Count,Width,Height,Copy));
        }
        Proc.WaitForExit(15000);
        if(Frames.Count==0){
            throw new InvalidOperationException("動画／カメラからフレームを 1 枚も取得できませんでした。");
        }
        return Frames;
    }
}
