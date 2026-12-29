using System.IO.Compression;
using System.Runtime.CompilerServices;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Rendering.Server;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Runtime.Android;

/// <summary>Android 実行環境向けのプラットフォーム実装を自動登録する初期化子。</summary>
public static class AndroidRuntimeBootstrap {
    // プラットフォーム層モジュールロード時に Android バックエンドを RuntimePlatformRegistry へ自動登録する。
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    public static void Initialize(){
        RuntimePlatformRegistry.Register(AndroidRuntimePlatform.Instance);
    }
}

/// <summary>OpenGL ES / AudioTrack 向けの Android ポータブルプラットフォーム実装。</summary>
public sealed class AndroidRuntimePlatform:IRuntimePlatform {
    public static AndroidRuntimePlatform Instance { get; }=new();
    private AndroidRuntimePlatform(){}

    public string PlatformName=>"Android";
    public bool IsPortable=>true;
    public bool SupportsMeshDistanceFields=>false;
    public bool SupportsImageDecoding=>false;

    public IRuntimeWindow CreateWindow(string Title,int Width,int Height,bool Visible,bool IgnoreDeviceInput)=>
        throw new PlatformNotSupportedException("Android target presents through GameSurface and PortableScene.");

    public RenderServer CreateRenderer(nint Handle,int Width,int Height,bool?UseWarp,object?CustomDeviceOptions,
        string ShaderArtifactPath,IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects)=>
        throw new PlatformNotSupportedException("Android target presents through PortableScene.");

    public IAudioOutput CreateAudioOutput()=>new AndroidGameAudio();
    public RenderTextureResource?DecodeImageOptional(byte[]Bytes)=>null;
    public void SetVibration(float Low,float High){}
    public bool IsGamepadInjectionCode(string Code)=>false;
    public PortableInput GetPortableControls(EngineHost Host)=>AndroidGameHost.Input;
    public bool IsCloseRequested()=>AndroidGameHost.CloseRequested;
    public void OnPortableFramePresented(PortableFrame Frame)=>AndroidGameHost.EndFrame(Frame);
    public (long ElapsedCounter,long CounterFrequency)AdjustFrameTime(long ElapsedCounter,long CounterFrequency)=>AndroidGameHost.FrameTime(ElapsedCounter,CounterFrequency);
    public long StartPhysicsDetail()=>AndroidFrameReport.StartPhysicsDetail();
    public void RecordPhysicsDetail(string Name,long Started)=>AndroidFrameReport.RecordPhysicsDetail(Name,Started);
    public void ExtractModelArchive(Stream Archive,string ModelsDirectory)=>ZipFile.ExtractToDirectory(Archive,ModelsDirectory,true);
}
