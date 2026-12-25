using System.Numerics;
using System.Runtime.InteropServices;
using Android.Opengl;
using CSharpGameEngine.Runtime.Android;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>製品の <see cref="AndroidEffects"/> を、この機材の OpenGL ES で動かす。画面は出さない。</summary>
internal static unsafe class AndroidScreen {
    private const string EglLibrary="aige-egl";
    [DllImport(EglLibrary)]private static extern nint eglGetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)]string Name);
    [DllImport(EglLibrary)]private static extern int eglInitialize(nint Display,int*Major,int*Minor);
    [DllImport(EglLibrary)]private static extern int eglBindAPI(int Api);
    [DllImport(EglLibrary)]private static extern int eglChooseConfig(nint Display,int*Wanted,nint*Found,int Size,int*Count);
    [DllImport(EglLibrary)]private static extern nint eglCreateContext(nint Display,nint Config,nint Shared,int*Wanted);
    [DllImport(EglLibrary)]private static extern int eglDestroyContext(nint Display,nint Context);
    [DllImport(EglLibrary)]private static extern int eglMakeCurrent(nint Display,nint Draw,nint Read,nint Context);
    [DllImport(EglLibrary)]private static extern int eglGetError();
    private static readonly Lock Gate=new();
    private static readonly Lazy<nint>Display=new(Open);

    private static nint Open(){
        var Assembly=typeof(AndroidScreen).Assembly;
        // Windows には OpenGL ES がないので、D3D11 の上で動く ANGLE を使う。Linux では、入っている OpenGL ES を、画面を開かずに使う。
        string[]Names=["libGLESv2.so.2","libEGL.so.1"];
        var (Platform,Wanted)=(0x31DD,new[]{ 0x3038 });
        if(OperatingSystem.IsWindows()){
            Names=["libGLESv2","libEGL"];
            // EGL_PLATFORM_ANGLE_ANGLE、EGL_PLATFORM_ANGLE_TYPE_ANGLE=D3D11
            (Platform,Wanted)=(0x3202,[0x3203,0x3208,0x3038]);
        }
        var Gles=NativeLibrary.Load(Names[0],Assembly,null);
        var Egl=NativeLibrary.Load(Names[1],Assembly,null);
        NativeLibrary.SetDllImportResolver(Assembly,(Name,_,_)=>Name switch{ Es.Library=>Gles,EglLibrary=>Egl,_=>0 });
        var Get=(delegate* unmanaged<int,nint,int*,nint>)eglGetProcAddress("eglGetPlatformDisplayEXT");
        nint Display;
        fixed(int*At=Wanted){ Display=Get(Platform,0,At); }
        var (Major,Minor)=(0,0);
        Require(Display!=0&&eglInitialize(Display,&Major,&Minor)!=0,"eglInitialize");
        Require(eglBindAPI(0x30A0)!=0,"eglBindAPI");
        return Display;
    }
    private static void Require(bool Right,string Step){
        if(!Right){ throw new InvalidOperationException($"{Step}: EGL の間違い 0x{eglGetError():X}"); }
    }

    internal static PortableAnswer Run(PortableScene Scene,(EffectBatch?Batch,EffectView View)[]Frames,bool IsOld){
        // GL の状態は 1 組なので、1 つずつ動かす。
        lock(Gate){
            var Display=AndroidScreen.Display.Value;
            var Wanted=stackalloc int[]{ 0x3033,0,0x3040,0x40,0x3038 };
            nint Config;
            var Count=0;
            Require(eglChooseConfig(Display,Wanted,&Config,1,&Count)!=0&&Count==1,"eglChooseConfig");
            var Version=stackalloc int[]{ 0x3098,3,0x30FB,1,0x3038 };
            var Context=eglCreateContext(Display,Config,0,Version);
            Require(Context!=0&&eglMakeCurrent(Display,0,0,Context)!=0,"eglCreateContext");
            try{
                return Draw(Scene,Frames,IsOld);
            }finally{
                eglMakeCurrent(Display,0,0,0);
                eglDestroyContext(Display,Context);
            }
        }
    }
    private static int Texture(int Side,int Inner,int Format,int Type,void*Data){
        var Id=0;
        Es.glGenTextures(1,&Id);
        Es.glBindTexture(GLES20.GlTexture2d,Id);
        Es.glTexImage2D(GLES20.GlTexture2d,0,Inner,Side,Side,0,Format,Type,Data);
        Es.glTexParameteri(GLES20.GlTexture2d,GLES20.GlTextureMinFilter,GLES20.GlNearest);
        Es.glTexParameteri(GLES20.GlTexture2d,GLES20.GlTextureMagFilter,GLES20.GlNearest);
        Es.Check();
        return Id;
    }
    private static PortableAnswer Draw(PortableScene Scene,(EffectBatch?Batch,EffectView View)[]Frames,bool IsOld){
        var Side=Scene.Side;
        // 製品と同じ形。色は RGBA8 の対数、深度は 16 ビットの対数。
        var Colors=new byte[Side*Side*4];
        var Depths=new ushort[Side*Side];
        for(var Index=0;Index<Side*Side;Index++){
            for(var Channel=0;Channel<3;Channel++){ Colors[Index*4+Channel]=(byte)MathF.Round(Encode(Scene.Color[Channel])*255f); }
            Colors[Index*4+3]=255;
            Depths[Index]=(ushort)MathF.Round(Scene.DepthAt(Index%Side)*65535f);
        }
        int Color,Depth;
        fixed(byte*At=Colors){ Color=Texture(Side,GLES20.GlRgba,GLES20.GlRgba,GLES20.GlUnsignedByte,At); }
        fixed(ushort*At=Depths){ Depth=Texture(Side,GLES20.GlDepthComponent16,GLES20.GlDepthComponent,GLES20.GlUnsignedShort,At); }
        // 製品では、場面を描いたすぐ後に呼ばれる。
        var Drawing=0;
        Es.glGenFramebuffers(1,&Drawing);
        Es.glBindFramebuffer(GLES20.GlFramebuffer,Drawing);
        Es.glFramebufferTexture2D(GLES20.GlFramebuffer,GLES20.GlColorAttachment0,GLES20.GlTexture2d,Color,0);
        Es.glFramebufferTexture2D(GLES20.GlFramebuffer,0x8D00,GLES20.GlTexture2d,Depth,0);
        var Effects=new AndroidEffects();
        Effects.Start();
        if(IsOld){ Effects.UseVertexOnly(); }
        var Result=0;
        foreach(var (Batch,View) in Frames){
            Es.Shown=[];
            Es.glBindFramebuffer(GLES20.GlFramebuffer,Drawing);
            Result=Effects.Draw(Batch,View,Color,Depth,Side,Side,GLES20.GlNearest);
            Es.Check();
        }
        var Shown=new PortableShown[Es.Shown!.Count];
        // 最後につないだ置き場が、最後に進めた効果の物。
        uint[]Bound(int Slot){
            var Id=0;
            if(!IsOld&&Shown.Length>0){ Es.glGetIntegeri_v(0x90D3,Slot,&Id); }
            return Read(Id);
        }
        for(var Index=0;Index<Shown.Length;Index++){ Shown[Index]=new(Bound(1),Bound(5),Read(Es.Shown[Index])); }
        var Target=0;
        Es.glGenFramebuffers(1,&Target);
        Es.glBindFramebuffer(GLES20.GlFramebuffer,Target);
        Es.glFramebufferTexture2D(GLES20.GlFramebuffer,GLES20.GlColorAttachment0,GLES20.GlTexture2d,Result,0);
        var Pixels=new byte[Side*Side*4];
        fixed(byte*At=Pixels){ Es.glReadPixels(0,0,Side,Side,GLES20.GlRgba,GLES20.GlUnsignedByte,At); }
        Es.Check();
        var Image=new Vector4[Side*Side];
        for(var Index=0;Index<Image.Length;Index++){
            // GL の画像は下の行が先。
            var From=((Side-1-Index/Side)*Side+Index%Side)*4;
            Image[Index]=new(Decode(Pixels[From]),Decode(Pixels[From+1]),Decode(Pixels[From+2]),Pixels[From+3]/255f);
        }
        return new(Shown,Image);
    }
    private static float Encode(float Value)=>MathF.Min(MathF.Log2(1f+256f*Value)/16f,1f);
    private static float Decode(byte Value)=>(MathF.Pow(2f,Value/255f*16f)-1f)/256f;
    private static uint[]Read(int Id){
        if(Id==0){ return []; }
        Es.glMemoryBarrier(-1);
        Es.glBindBuffer(GLES20.GlArrayBuffer,Id);
        var Size=0;
        Es.glGetBufferParameteriv(GLES20.GlArrayBuffer,0x8764,&Size);
        var Words=new uint[Size/4];
        var From=Es.glMapBufferRange(GLES20.GlArrayBuffer,0,Size,1);
        Es.Check();
        new ReadOnlySpan<uint>(From,Words.Length).CopyTo(Words);
        Es.glUnmapBuffer(GLES20.GlArrayBuffer);
        return Words;
    }
}
