using System.IO.Compression;
using System.Reflection;
using CSharpGameEngine.Audio;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Input;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Server;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>プラットフォームごとのウィンドウ操作と入力受け渡しを抽象化する契約。</summary>
public interface IRuntimeWindow:IDisposable {
    nint Handle { get; }
    int ClientWidth { get; }
    int ClientHeight { get; }
    bool IsMinimized { get; }
    bool IsClosed { get; }
    bool IsMouseCaptured { get; }
    event Action<int,int>?Resized;
    void SetTitle(string Title);
    void SetMouseCaptured(bool Captured);
    void PumpEvents();
    IReadOnlyList<InputEvent>DrainInputEvents();
    bool TryGetCursorClient(out int X,out int Y);
    void SetTextInput(bool Enabled,int X,int Y);
    IReadOnlyList<TextInputEvent>TakeTextInput();
    string ReadClipboardText();
    void WriteClipboardText(string Text);
    void InjectKey(string Code,bool Down);
    void InjectMouseButton(string Button,bool Down);
    void InjectMouseDelta(float DeltaX,float DeltaY);
    void InjectGamepad(string Code,float Value);
    void InjectTextInput(TextInputEvent Input);
}

/// <summary>プラットフォームごとの音声出力契約。Windows / Android / Browser で共通の Dispose ライフサイクルを保証する。</summary>
public interface IAudioOutput:IDisposable {
    AudioMixer Mixer { get; }
    IAudioStreamOutput?StreamOutput { get; }
    int OneShotsStarted { get; }
    int TracksStarted { get; }
    bool SupportsTracks { get; }
    bool PlayOneShot(PcmClip Clip,float Gain,float Pan);
    void ReapOneShots();
    void BeginTracks();
    void EndTracks();
    float SubmitTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished);
    float SubmitEchoTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished);
}

/// <summary>プラットフォーム固有の描画・入力・音声・デコード・プロファイリングを提供する差し替え口。</summary>
public interface IRuntimePlatform {
    string PlatformName { get; }
    bool IsPortable { get; }
    bool SupportsMeshDistanceFields { get; }
    bool SupportsImageDecoding { get; }
    IRuntimeWindow CreateWindow(string Title,int Width,int Height,bool Visible,bool IgnoreDeviceInput);
    RenderServer CreateRenderer(nint Handle,int Width,int Height,bool?UseWarp,object?CustomDeviceOptions,
        string ShaderArtifactPath,IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects);
    IAudioOutput CreateAudioOutput();
    RenderTextureResource?DecodeImageOptional(byte[]Bytes);
    void SetVibration(float Low,float High);
    bool IsGamepadInjectionCode(string Code);
    PortableInput GetPortableControls(EngineHost Host);
    bool IsCloseRequested();
    void OnPortableFramePresented(PortableFrame Frame);
    (long ElapsedCounter,long CounterFrequency)AdjustFrameTime(long ElapsedCounter,long CounterFrequency);
    long StartPhysicsDetail();
    void RecordPhysicsDetail(string Name,long Started);
    void ExtractModelArchive(Stream Archive,string ModelsDirectory);
}

/// <summary>実行中プラットフォームの登録先。Runtime.Windows / Runtime.Android / Runtime.Browser の ModuleInitializer から登録する。</summary>
public static class RuntimePlatformRegistry {
    private static IRuntimePlatform CurrentStorage=HeadlessRuntimePlatform.Instance;

    public static IRuntimePlatform Current=>Volatile.Read(ref CurrentStorage);

    public static void Register(IRuntimePlatform Platform){
        ArgumentNullException.ThrowIfNull(Platform);
        Volatile.Write(ref CurrentStorage,Platform);
    }

    public static void ResetToHeadless()=>Volatile.Write(ref CurrentStorage,HeadlessRuntimePlatform.Instance);
}

/// <summary>ゲーム実行アセンブリまたは既定アセンブリから埋め込みリソースを開くヘルパー。</summary>
public static class RuntimeResourceLoader {
    public static Stream?OpenEmbedded(string LogicalName,Assembly?PreferredAssembly=null){
        if(PreferredAssembly?.GetManifestResourceStream(LogicalName) is { } Preferred){ return Preferred; }
        if(Assembly.GetEntryAssembly()?.GetManifestResourceStream(LogicalName) is { } Entry){ return Entry; }
        return typeof(RuntimeResourceLoader).Assembly.GetManifestResourceStream(LogicalName);
    }
}

/// <summary>テストおよびヘッドレス環境用のサイレント音声出力。</summary>
public sealed class SilentAudioOutput:IAudioOutput {
    private readonly AudioMixer MixerStorage=new(AudioMixFormat.Default);
    public AudioMixer Mixer=>this.MixerStorage;
    public IAudioStreamOutput?StreamOutput=>null;
    public int OneShotsStarted=>0;
    public int TracksStarted=>0;
    public bool SupportsTracks=>false;
    public bool PlayOneShot(PcmClip Clip,float Gain,float Pan)=>false;
    public void ReapOneShots(){}
    public void BeginTracks(){}
    public void EndTracks(){}
    public float SubmitTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished)=>
        AudioPlayhead.Advance(Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Loop,out Finished);
    public float SubmitEchoTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished)=>
        AudioPlayhead.Advance(Elapsed,DeltaSeconds,Levels.Pitch,Clip.DurationSeconds,Loop,out Finished);
    public void Dispose(){}
}

/// <summary>プラットフォーム実装が未登録のとき（単体テスト・サーバー計算）に使う既定のヘッドレス実装。</summary>
public sealed class HeadlessRuntimePlatform:IRuntimePlatform {
    public static HeadlessRuntimePlatform Instance { get; }=new();
    private HeadlessRuntimePlatform(){}

    public string PlatformName=>"Headless";
    public bool IsPortable=>false;
    public bool SupportsMeshDistanceFields=>true;
    public bool SupportsImageDecoding=>false;

    public IRuntimeWindow CreateWindow(string Title,int Width,int Height,bool Visible,bool IgnoreDeviceInput)=>
        throw new PlatformNotSupportedException("No windowing platform backend is registered.");

    public RenderServer CreateRenderer(nint Handle,int Width,int Height,bool?UseWarp,object?CustomDeviceOptions,
        string ShaderArtifactPath,IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects)=>
        throw new PlatformNotSupportedException("No GPU rendering platform backend is registered.");

    public IAudioOutput CreateAudioOutput()=>new SilentAudioOutput();
    public RenderTextureResource?DecodeImageOptional(byte[]Bytes)=>null;
    public void SetVibration(float Low,float High){}
    public bool IsGamepadInjectionCode(string Code)=>false;
    public PortableInput GetPortableControls(EngineHost Host)=>Host.LocalPortableControls;
    public bool IsCloseRequested()=>false;
    public void OnPortableFramePresented(PortableFrame Frame){}
    public (long ElapsedCounter,long CounterFrequency)AdjustFrameTime(long ElapsedCounter,long CounterFrequency)=>(ElapsedCounter,CounterFrequency);
    public long StartPhysicsDetail()=>0;
    public void RecordPhysicsDetail(string Name,long Started){}
    public void ExtractModelArchive(Stream Archive,string ModelsDirectory)=>ZipFile.ExtractToDirectory(Archive,ModelsDirectory,true);
}
