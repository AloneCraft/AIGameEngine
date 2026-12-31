using System.IO.Compression;
using System.Runtime.CompilerServices;
using AIGameEngine.Audio;
using AIGameEngine.Audio.XAudio2;
using AIGameEngine.Core;
using AIGameEngine.Entities;
using AIGameEngine.Graphics.D3D12;
using AIGameEngine.Input;
using AIGameEngine.Platform.Windows;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Server;

namespace AIGameEngine.Runtime.Windows;

/// <summary>Windows 実行環境向けのプラットフォーム実装を自動登録する初期化子。</summary>
public static class WindowsRuntimeBootstrap{
    // プラグイン／プラットフォーム層モジュールロード時に Windows バックエンドを RuntimePlatformRegistry へ自動登録する。
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    public static void Initialize(){
        // Windows 用とブラウザー用は同じ Engine.dll にあるので、動いている環境の物だけを登録する。
        if(OperatingSystem.IsWindows()){RuntimePlatformRegistry.Register(WindowsRuntimePlatform.Instance);}
    }
}

/// <summary>Win32 / D3D12 / XAudio2 / XInput / WIC による Windows プラットフォーム実装。</summary>
public sealed class WindowsRuntimePlatform:IRuntimePlatform{
    public static WindowsRuntimePlatform Instance{get;}=new();
    private WindowsRuntimePlatform(){}

    public string PlatformName=>"Windows";
    public bool IsPortable=>false;
    public bool SupportsMeshDistanceFields=>true;
    public bool SupportsImageDecoding=>true;

    public IRuntimeWindow CreateWindow(string Title,int Width,int Height,bool Visible,bool IgnoreDeviceInput)=>
        new Win32WindowAdapter(new Win32Window(new Win32WindowOptions{
            Title=Title,Width=Width,Height=Height,Visible=Visible,IgnoreDeviceInput=IgnoreDeviceInput,
        }));

    public RenderServer CreateRenderer(nint Handle,int Width,int Height,bool?UseWarp,object?CustomDeviceOptions,
        string ShaderArtifactPath,IReadOnlyList<StageMeshCreateInfo>Meshes,IReadOnlyList<StageMaterialCreateInfo>Materials,IReadOnlyList<StageObjectCreateInfo>Objects){
        GraphicsDeviceOptions Options;
        if(CustomDeviceOptions is GraphicsDeviceOptions Custom){
            Options=Custom;
        }else if(UseWarp is {} Warp){
            Options=new GraphicsDeviceOptions{UseWarp=Warp};
        }else{
            Options=GraphicsDeviceOptionsResolver.FromEnvironment();
        }
        return D3D12RenderServer.Create(Handle,Width,Height,Options,ShaderArtifactPath,Meshes,Materials,Objects);
    }

    public IAudioOutput CreateAudioOutput()=>new WindowsAudioOutput();
    public RenderTextureResource?DecodeImageOptional(byte[]Bytes)=>RenderTextureArtifactAdapter.DecodeOptional(Bytes);
    public void SetVibration(float Low,float High)=>XInputGamepad.SetVibration(Low,High);
    public bool IsGamepadInjectionCode(string Code)=>Win32InputEventAdapter.IsGamepadInjectionCode(Code);
    public PortableInput GetPortableControls(EngineHost Host)=>Host.LocalPortableControls;
    public bool IsCloseRequested()=>false;
    public void OnPortableFramePresented(PortableFrame Frame){}
    public (long ElapsedCounter,long CounterFrequency)AdjustFrameTime(long ElapsedCounter,long CounterFrequency)=>(ElapsedCounter,CounterFrequency);
    public long StartPhysicsDetail()=>0;
    public void RecordPhysicsDetail(string Name,long Started){}
    public void ExtractModelArchive(Stream Archive,string ModelsDirectory)=>ZipFile.ExtractToDirectory(Archive,ModelsDirectory,true);
}

internal sealed class Win32WindowAdapter:IRuntimeWindow{
    private readonly Win32Window Inner;

    internal Win32WindowAdapter(Win32Window Inner){
        this.Inner=Inner;
        this.Inner.Resized+=(Width,Height)=>this.Resized?.Invoke(Width,Height);
    }

    public nint Handle=>this.Inner.Handle;
    public int ClientWidth=>this.Inner.ClientWidth;
    public int ClientHeight=>this.Inner.ClientHeight;
    public bool IsMinimized=>this.Inner.IsMinimized;
    public bool IsClosed=>this.Inner.IsClosed;
    public bool IsMouseCaptured=>this.Inner.IsMouseCaptured;
    public event Action<int,int>?Resized;

    public void SetTitle(string Title)=>this.Inner.SetTitle(Title);
    public void SetMouseCaptured(bool Captured)=>this.Inner.SetMouseCaptured(Captured);
    public void PumpEvents()=>this.Inner.PumpEvents();
    public IReadOnlyList<InputEvent>DrainInputEvents()=>this.Inner.DrainInputEvents();
    public bool TryGetCursorClient(out int X,out int Y)=>this.Inner.TryGetCursorClient(out X,out Y);
    public void SetTextInput(bool Enabled,int X,int Y)=>this.Inner.SetTextInput(Enabled,X,Y);
    public IReadOnlyList<TextInputEvent>TakeTextInput()=>this.Inner.TakeTextInput();
    public string ReadClipboardText()=>this.Inner.ReadClipboardText();
    public void WriteClipboardText(string Text)=>this.Inner.WriteClipboardText(Text);
    public void InjectKey(string Code,bool Down)=>this.Inner.InjectKey(Code,Down);
    public void InjectMouseButton(string Button,bool Down)=>this.Inner.InjectMouseButton(Button,Down);
    public void InjectMouseDelta(float DeltaX,float DeltaY)=>this.Inner.InjectMouseDelta(DeltaX,DeltaY);
    public void InjectGamepad(string Code,float Value)=>this.Inner.InjectGamepad(Code,Value);
    public void InjectTextInput(TextInputEvent Input)=>this.Inner.InjectTextInput(Input);
    public void Dispose()=>this.Inner.Dispose();
}

internal sealed class WindowsAudioOutput:IAudioOutput{
    private readonly AudioDeviceServer Device=new(AllowSilentFallback:true);
    private AudioSourceTracks<Entity>?Tracks;
    private AudioSourceTracks<Entity>?EchoTracks;

    public AudioMixer Mixer=>this.Device.Mixer;
    public IAudioStreamOutput?StreamOutput=>this.Device;
    public int OneShotsStarted=>this.Device.OneShotsStarted;
    public int TracksStarted=>this.Tracks?.Started??0;
    public bool SupportsTracks=>true;

    public bool PlayOneShot(PcmClip Clip,float Gain,float Pan)=>this.Device.PlayOneShot(Clip,Gain,Pan);
    public void ReapOneShots()=>this.Device.ReapOneShots();

    public void BeginTracks(){
        this.Tracks?.Begin();
        this.EchoTracks?.Begin();
    }

    public void EndTracks(){
        this.Tracks?.End();
        this.EchoTracks?.End();
    }

    public float SubmitTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished){
        this.Tracks??=new(this.Device);
        return this.Tracks.Submit(Entity,Clip,Loop,Elapsed,DeltaSeconds,Levels,out Finished);
    }

    public float SubmitEchoTrack(Entity Entity,PcmClip Clip,bool Loop,float Elapsed,float DeltaSeconds,in AudioTrackLevels Levels,out bool Finished){
        this.EchoTracks??=new(this.Device);
        return this.EchoTracks.Submit(Entity,Clip,Loop,Elapsed,DeltaSeconds,Levels,out Finished);
    }

    public void Dispose()=>this.Device.Dispose();
}
