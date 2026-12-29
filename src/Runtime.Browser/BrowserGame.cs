using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Buffers;
using System.Numerics;
using System.Reflection;
using CSharpGameEngine.Rendering;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Runtime.Browser;

/// <summary>Browser セッション内で 1 ゲーム分のループを進める契約。ゲーム側の生成コードが実装して登録する。</summary>
public interface IBrowserEngineLoop:IDisposable {
    bool IsEnabled { get; }
    void Update(long ElapsedCounter,long CounterFrequency);
}

[SupportedOSPlatform("browser")]
public static partial class BrowserGame {
    private static Func<EngineHost,IBrowserEngineLoop>?SessionLoopFactory;
    private static Assembly?ResourceAssembly;
    private static BrowserGameSession?Primary;

    /// <summary>ゲームの生成コードが ModuleInitializer から呼び出し、ブラウザ用ループ工場とアセット元アセンブリを登録する。</summary>
    public static void RegisterSessionFactory(Func<EngineHost,IBrowserEngineLoop>Factory,Assembly?GameAssembly=null){
        ArgumentNullException.ThrowIfNull(Factory);
        SessionLoopFactory=Factory;
        ResourceAssembly=GameAssembly;
    }

    [JSExport]
    public static void Start(){
        Stop();
        PortableScene.OpenContent("/cge",ResourceAssembly);
        var Factory=SessionLoopFactory??throw new InvalidOperationException("No browser engine session factory was registered by the game assembly.");
        Primary=new BrowserGameSession(Factory);
    }
    [JSExport]
    public static byte[] Frame(int Microseconds){
        var Frame=Primary?.Advance(Microseconds);
        if(Frame==null){return [];}
        const int HeaderSize=32;
        const int DrawStride=49;
        var Data=new float[HeaderSize+DrawStride*Frame.Draws.Length];
        Data[0]=Frame.Camera.FovYRadians;Data[1]=Frame.Camera.NearZ;Data[2]=Frame.Camera.FarZ;
        Data[3]=Frame.TowardLight.X;Data[4]=Frame.TowardLight.Y;Data[5]=Frame.TowardLight.Z;
        Data[6]=Frame.AutoExposure.HasValue?1:0;
        Data[7]=Frame.Sun.X;Data[8]=Frame.Sun.Y;Data[9]=Frame.Sun.Z;
        Data[10]=Frame.ShadowBiasMeters??-1f;
        Data[11]=Frame.WorldUp.X;Data[12]=Frame.WorldUp.Y;Data[13]=Frame.WorldUp.Z;
        Data[14]=Frame.WorldRight.X;Data[15]=Frame.WorldRight.Y;Data[16]=Frame.WorldRight.Z;
        Data[17]=Frame.Ambient.X;Data[18]=Frame.Ambient.Y;Data[19]=Frame.Ambient.Z;
        if(Frame.AtmosphereRadiance is { } Atmosphere){
            Data[20]=Atmosphere.X;Data[21]=Atmosphere.Y;Data[22]=Atmosphere.Z;Data[23]=1;
        }
        Data[24]=Frame.UnrealFilmic?1:0;
        Data[25]=Frame.LowerAmbient.X;Data[26]=Frame.LowerAmbient.Y;Data[27]=Frame.LowerAmbient.Z;
        Data[28]=Frame.Camera.PortableOrthographicSize;
        var Pixel=new PixelLookSettings(Frame.Camera.PixelWidth,Frame.Camera.PixelHeight,Frame.Camera.PixelColorLevels);
        if(Pixel.IsEnabled){
            Data[29]=Pixel.Width;Data[30]=Pixel.Height;Data[31]=Pixel.ColorLevels;
        }
        int I=HeaderSize;
        foreach(var Draw in Frame.Draws){
            Data[I++]=Draw.Mesh;var M=Draw.Pose;
            var Row=MemoryMarshal.Cast<float,System.Numerics.Matrix4x4>(Data.AsSpan(I,16));Row[0]=M;I+=16;
            Data[I++]=Draw.Color.X;Data[I++]=Draw.Color.Y;Data[I++]=Draw.Color.Z;Data[I++]=Draw.Color.W;
            MemoryMarshal.Cast<float,System.Numerics.Matrix4x4>(Data.AsSpan(I,16))[0]=Draw.GridPose;I+=16;
            var Grid=Draw.Grid;
            Data[I++]=Grid.GridSizeMeters;Data[I++]=Grid.SubGridDivisions;Data[I++]=Grid.WireHalfWidth;I++;
            Data[I++]=Grid.GridColor.X;Data[I++]=Grid.GridColor.Y;Data[I++]=Grid.GridColor.Z;I++;
            Data[I++]=Grid.SubGridColor.X;Data[I++]=Grid.SubGridColor.Y;Data[I++]=Grid.SubGridColor.Z;Data[I++]=Draw.CastsShadow?1f:0f;
        }
        return MemoryMarshal.AsBytes(Data.AsSpan()).ToArray();
    }
    /// <summary>このフレームの、粒の計算の命令。<c>effects.js</c> が読む。</summary>
    /// <param name="LensX">横の倍率。縦横比が掛かっている。</param>
    [JSExport]
    public static byte[] Effects(float LensX,float LensY)=>Primary?.Effects(LensX,LensY)??[];
    /// <summary>このフレームの画面の UI と、3D の絵を描き直すか。<see cref="Frame"/> の後に、1 フレームに 1 度だけ呼ぶ。<c>screen.js</c> が読む。</summary>
    [JSExport]
    public static byte[] Screen()=>Primary?.Screen()??new byte[BrowserScreen.HeaderBytes];
    [JSExport]
    public static string EffectText(int Number)=>Primary?.EffectText(Number)??string.Empty;
    [JSExport]
    public static byte[] ExposureMetering(){
        if(Primary?.Metering is not { } Metering){return [];}
        var EqualChannels=0f;
        if(Metering.MeterEqualChannels){ EqualChannels=1f; }
        Span<float> Values=stackalloc float[9] {
            Metering.Ev100,Metering.MaxEv100,Metering.SpeedUp,Metering.SpeedDown,Metering.Compensation,Metering.MeterStops,
            Metering.MeterFloor,Metering.MeterCeiling,EqualChannels
        };
        return MemoryMarshal.AsBytes(Values).ToArray();
    }
    [JSExport]
    public static byte[] AmbientOcclusion(){
        if(Primary?.Occlusion is not { } Occlusion){return [];}
        Span<float> Values=stackalloc float[2] { Occlusion.Intensity,Occlusion.RadiusMeters };
        return MemoryMarshal.AsBytes(Values).ToArray();
    }
    [JSExport]
    public static void Key(int Code,bool Down)=>Primary?.Controls.Key(Code,Down);
    [JSExport]
    public static void Look(int X,int Y)=>Primary?.Controls.Look(X,Y);
    /// <param name="Density">160 分の 1 インチが何画素になるか。</param>
    [JSExport]
    public static void Resize(int Width,int Height,float Density)=>Primary?.Controls.Resize(Width,Height,Density);
    /// <param name="X">画面全体の幅に対する割合。粗く描く時も同じ。</param>
    [JSExport]
    public static void Point(float X,float Y,bool Inside,int Button,bool IsFinger)=>
        Primary?.Controls.Point(X,Y,Inside,Button<0?null:Button!=0,IsFinger);
    [JSExport]
    public static byte[] Mesh(int Index)=>Primary?.Mesh(Index)??[];
    [JSExport]
    public static int ShadowAtlasSize()=>VirtualShadowPageWindow.AtlasSize;
    [JSExport]
    public static int ShadowTileSize()=>VirtualShadowPageWindow.TileSize;
    [JSExport]
    public static int ShadowPageCapacity()=>VirtualShadowPageWindow.Capacity;
    [JSExport]
    public static byte[] ShadowPages(float Aspect,float CoarseTexelMeters)=>Primary?.ShadowPages(0,0,Aspect,CoarseTexelMeters)??[];
    [JSExport]
    public static byte[] ShadowPagesForViewport(int Width,int Height,float CoarseTexelMeters){
        if(Width<=0||Height<=0){return [];}
        return Primary?.ShadowPages(Width,Height,Width/(float)Height,CoarseTexelMeters)??[];
    }
    [JSExport]
    public static void Stop(){
        var Session=Primary;
        Primary=null;
        Session?.Dispose();
    }
}

[SupportedOSPlatform("browser")]
internal sealed class BrowserGameSession:IDisposable {
    private readonly EngineHost Host=new();
    private readonly PortableVirtualShadowPages VirtualShadows=new();
    private readonly ArrayBufferWriter<float> ShadowPacket=new();
    private readonly BrowserEffects EffectWriter=new();
    private readonly BrowserScreen ScreenWriter=new();
    private readonly IBrowserEngineLoop Loop;
    private bool Disposed;

    internal BrowserGameSession(Func<EngineHost,IBrowserEngineLoop>Factory){
        try{
            this.Loop=Factory(this.Host);
        }catch{
            this.Host.Dispose();
            throw;
        }
    }

    internal PortableInput Controls=>this.Host.PortableControls;
    internal ExposureSettings? Metering=>this.Host.PortableScene.Latest?.AutoExposure;
    internal AmbientOcclusionSettings? Occlusion=>this.Host.PortableScene.Latest?.AmbientOcclusion;
    internal PortableFrame? Advance(int Microseconds){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(!this.Loop.IsEnabled){return null;}
        var Time=this.Host.FrameTime(Microseconds,1000000);
        this.Loop.Update(Time.ElapsedCounter,Time.CounterFrequency);
        return this.Host.PortableScene.Latest;
    }

    internal byte[] Mesh(int Index)=>MemoryMarshal.AsBytes(this.Host.PortableScene.Mesh(Index).ToFlatVertices().AsSpan()).ToArray();

    internal byte[] Effects(float LensX,float LensY){
        if(this.Host.PortableScene.Latest is not { } Frame){return [];}
        return MemoryMarshal.AsBytes(this.EffectWriter.Write(Frame.Effects,Frame.EffectView(LensX,LensY)).Span).ToArray();
    }
    internal string EffectText(int Number)=>this.EffectWriter.TextOf(Number);
    internal byte[]?Screen(){
        if(this.Host.PortableScene.Latest is not { } Frame){return null;}
        return this.ScreenWriter.Write(Frame.ScreenLayers,Frame.Screen,new(Frame.Camera.PixelWidth,Frame.Camera.PixelHeight));
    }

    internal byte[] ShadowPages(int Width,int Height,float Aspect,float CoarseTexelMeters){
        var Frame=this.Host.PortableScene.Latest;
        if(Frame?.ShadowBiasMeters is not { } Bias||Bias<0||!Frame.Draws.Any(static Draw=>Draw.CastsShadow)){
            this.VirtualShadows.Reset();
            return [];
        }
        this.VirtualShadows.Prepare(Frame,Width,Height,Aspect,Bias,CoarseTexelMeters);
        if(!this.VirtualShadows.Ready){return [];}

        var Writer=this.ShadowPacket;
        Writer.Clear();
        // WGSL VirtualShadowData: 行列、設定、ページ表（u32 をそのまま転送する）。
        const int SlotOffset=24;
        const int DetailMatrixOffset=SlotOffset+VirtualShadowPageWindow.SlotCount;
        const int DetailSlotOffset=DetailMatrixOffset+16;
        bool WithDetail=Width>0&&Height>0;
        int HeaderSize=WithDetail?DetailSlotOffset+VirtualShadowPageWindow.DetailSlotCount:DetailMatrixOffset;
        var Header=Writer.GetSpan(HeaderSize)[..HeaderSize];
        Header.Clear();
        MemoryMarshal.Cast<float,Matrix4x4>(Header[..16])[0]=this.VirtualShadows.WindowProjection;
        Header[16]=this.VirtualShadows.Bias;
        Header[17]=VirtualShadowPageWindow.Side;
        Header[18]=VirtualShadowPageWindow.SlotsPerAxis;
        Header[19]=VirtualShadowPageWindow.TileSize;
        Header[20]=VirtualShadowPageWindow.Gutter;
        Header[21]=VirtualShadowPageWindow.PageTexels;
        this.VirtualShadows.Slots.CopyTo(MemoryMarshal.Cast<float,int>(Header[SlotOffset..]));
        if(WithDetail){
            Header[22]=this.VirtualShadows.DetailBias;
            Header[23]=VirtualShadowPageWindow.DetailSide;
            MemoryMarshal.Cast<float,Matrix4x4>(Header.Slice(DetailMatrixOffset,16))[0]=this.VirtualShadows.DetailProjection;
            this.VirtualShadows.DetailSlots.CopyTo(MemoryMarshal.Cast<float,int>(Header[DetailSlotOffset..]));
        }
        Writer.Advance(HeaderSize);
        foreach(var Page in this.VirtualShadows.DirtyPages){
            var Indices=this.VirtualShadows.DrawIndices(Page);
            var Record=Writer.GetSpan(checked(19+Indices.Length));
            MemoryMarshal.Cast<float,Matrix4x4>(Record[..16])[0]=Page.Projection;
            Record[16]=Page.X;Record[17]=Page.Y;
            Record[18]=Indices.Length;
            for(var I=0;I<Indices.Length;I++){
                Record[19+I]=Indices[I];
            }
            Writer.Advance(19+Indices.Length);
        }
        return MemoryMarshal.AsBytes(Writer.WrittenSpan).ToArray();
    }

    public void Dispose(){
        if(this.Disposed){return;}
        this.Disposed=true;
        try{this.Loop.Dispose();}
        finally{this.Host.Dispose();}
    }
}
