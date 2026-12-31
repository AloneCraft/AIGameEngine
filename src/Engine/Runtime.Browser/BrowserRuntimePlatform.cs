using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Server;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Browser;

/// <summary>Browser 実行環境向けのプラットフォーム実装を自動登録する初期化子。</summary>
public static class BrowserRuntimeBootstrap{
    // プラットフォーム層モジュールロード時に Browser バックエンドを RuntimePlatformRegistry へ自動登録する。
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    public static void Initialize(){
        // Windows 用とブラウザー用は同じ Engine.dll にあるので、動いている環境の物だけを登録する。
        if(OperatingSystem.IsBrowser()){RuntimePlatformRegistry.Register(BrowserRuntimePlatform.Instance);}
    }
}

/// <summary>WebGPU / WebAudio 向けの Browser ポータブルプラットフォーム実装。</summary>
public sealed class BrowserRuntimePlatform:IRuntimePlatform{
    public static BrowserRuntimePlatform Instance{get;}=new();
    private BrowserRuntimePlatform(){}

    public string PlatformName=>"Browser";
    public bool IsPortable=>true;
    public bool SupportsMeshDistanceFields=>false;
    public bool SupportsImageDecoding=>false;

    public IRuntimeWindow CreateWindow(string Title,int Width,int Height,bool Visible,bool IgnoreDeviceInput)=>
        throw new PlatformNotSupportedException("Browser target presents through PortableScene and HTML Canvas.");

    public RenderServer CreateRenderer(nint Handle,int Width,int Height,bool?UseWarp,object?CustomDeviceOptions,
        string ShaderArtifactPath,IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects)=>
        throw new PlatformNotSupportedException("Browser target presents through PortableScene.");

    [SupportedOSPlatform("browser")]
    private static IAudioOutput CreateBrowserAudio()=>new BrowserGameAudio();

    public IAudioOutput CreateAudioOutput(){
        if(OperatingSystem.IsBrowser()){return CreateBrowserAudio();}
        return new SilentAudioOutput();
    }

    public RenderTextureResource?DecodeImageOptional(byte[]Bytes)=>null;
    public void SetVibration(float Low,float High){}
    public bool IsGamepadInjectionCode(string Code)=>false;
    public PortableInput GetPortableControls(EngineHost Host)=>Host.LocalPortableControls;
    public bool IsCloseRequested()=>false;
    public void OnPortableFramePresented(PortableFrame Frame){}
    public (long ElapsedCounter,long CounterFrequency)AdjustFrameTime(long ElapsedCounter,long CounterFrequency)=>(ElapsedCounter,CounterFrequency);
    public long StartPhysicsDetail()=>0;
    public void RecordPhysicsDetail(string Name,long Started){}

    public void ExtractModelArchive(Stream Archive,string ModelsDirectory){
        using var Zip=new ZipArchive(Archive,ZipArchiveMode.Read,leaveOpen:true);
        var DirectoryPrefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(ModelsDirectory))+Path.DirectorySeparatorChar;
        foreach(var Entry in Zip.Entries){
            var Relative=Entry.FullName.Replace('\\','/');
            var Destination=Path.GetFullPath(Path.Combine(DirectoryPrefix,Relative));
            if(!Destination.StartsWith(DirectoryPrefix,StringComparison.Ordinal)){
                throw new InvalidDataException("A model archive entry escapes its content directory.");
            }
            if(Relative.EndsWith('/')){
                Directory.CreateDirectory(Destination);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Destination)!);
            // Emscripten の utimensat は ZIP 展開時のタイムスタンプ復元に使うフラグに対応しない。
            using var Source=Entry.Open();
            using var Output=File.Create(Destination);
            Source.CopyTo(Output);
        }
    }
}
