using System.Numerics;
using Android.Opengl;
using CSharpGameEngine.Runtime.Android;

namespace CSharpGameEngine.Effects.Tests;

/// <summary>製品の <see cref="AndroidEffects"/> を、この機材の OpenGL ES で動かす。画面は出さない。</summary>
internal static unsafe class AndroidScreen {
    private static readonly Lock Gate=new();

    internal static PortableAnswer Run(PortableScene Scene,(EffectBatch?Batch,EffectView View)[]Frames,bool IsOld){
        // GL の状態は 1 組なので、1 つずつ動かす。
        lock(Gate){
            using var Device=AndroidDevice.Open();
            Es.Use(Device);
            try{
                return Draw(Scene,Frames,IsOld);
            }finally{
                Es.Use(null);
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
