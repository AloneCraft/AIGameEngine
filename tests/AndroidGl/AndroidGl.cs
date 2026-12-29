using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Java.Nio;

// Android の GL の呼び口と同じ名前と形で、この機材の OpenGL ES を呼ぶ。AndroidEffects を、機材なしでそのまま動かすために使う。

namespace Java.Nio {
    internal sealed class ByteOrder {
        internal static ByteOrder?NativeOrder()=>new();
    }
    /// <summary>GC に動かされない置き場。</summary>
    internal sealed unsafe class ByteBuffer:IDisposable {
        internal byte*Address { get; private set; }
        internal int Length { get; }
        private ByteBuffer(int Length){
            this.Length=Length;
            this.Address=(byte*)NativeMemory.AllocZeroed((nuint)Length);
        }
        internal static ByteBuffer?AllocateDirect(int Length)=>new(Length);
        internal ByteBuffer Order(ByteOrder _)=>this;
        internal IntBuffer?AsIntBuffer()=>new(this);
        public void Dispose(){
            NativeMemory.Free(this.Address);
            this.Address=null;
        }
    }
    internal sealed unsafe class IntBuffer(ByteBuffer Owner):IDisposable {
        internal IntBuffer Put(int[]Source,int Start,int Count){
            Source.AsSpan(Start,Count).CopyTo(new(Owner.Address,Owner.Length/sizeof(int)));
            return this;
        }
        public void Dispose(){ }
    }
}

namespace Android.Opengl {
    internal static unsafe partial class Es {
        internal static void glActiveTexture(int Unit)=>((delegate* unmanaged<int,void>)At())(Unit);
        internal static void glAttachShader(int Program,int Shader)=>((delegate* unmanaged<int,int,void>)At())(Program,Shader);
        internal static void glBeginTransformFeedback(int Mode)=>((delegate* unmanaged<int,void>)At())(Mode);
        internal static void glBindBuffer(int Target,int Id)=>((delegate* unmanaged<int,int,void>)At())(Target,Id);
        internal static void glBindBufferBase(int Target,int Index,int Id)=>((delegate* unmanaged<int,int,int,void>)At())(Target,Index,Id);
        internal static void glBindFramebuffer(int Target,int Id)=>((delegate* unmanaged<int,int,void>)At())(Target,Id);
        internal static void glBindTexture(int Target,int Id)=>((delegate* unmanaged<int,int,void>)At())(Target,Id);
        internal static void glBindVertexArray(int Id)=>((delegate* unmanaged<int,void>)At())(Id);
        internal static void glBlendFuncSeparate(int Source,int Target,int SourceAlpha,int TargetAlpha)=>((delegate* unmanaged<int,int,int,int,void>)At())(Source,Target,SourceAlpha,TargetAlpha);
        internal static void glBufferData(int Target,nint Size,void*Data,int Usage)=>((delegate* unmanaged<int,nint,void*,int,void>)At())(Target,Size,Data,Usage);
        internal static int glCheckFramebufferStatus(int Target)=>((delegate* unmanaged<int,int>)At())(Target);
        internal static void glClear(int Mask)=>((delegate* unmanaged<int,void>)At())(Mask);
        internal static void glClearColor(float R,float G,float B,float A)=>((delegate* unmanaged<float,float,float,float,void>)At())(R,G,B,A);
        internal static void glCompileShader(int Shader)=>((delegate* unmanaged<int,void>)At())(Shader);
        internal static int glCreateProgram()=>((delegate* unmanaged<int>)At())();
        internal static int glCreateShader(int Type)=>((delegate* unmanaged<int,int>)At())(Type);
        internal static void glDeleteBuffers(int Count,int*Ids)=>((delegate* unmanaged<int,int*,void>)At())(Count,Ids);
        internal static void glDeleteFramebuffers(int Count,int*Ids)=>((delegate* unmanaged<int,int*,void>)At())(Count,Ids);
        internal static void glDeleteShader(int Shader)=>((delegate* unmanaged<int,void>)At())(Shader);
        internal static void glDeleteTextures(int Count,int*Ids)=>((delegate* unmanaged<int,int*,void>)At())(Count,Ids);
        internal static void glDisable(int Item)=>((delegate* unmanaged<int,void>)At())(Item);
        internal static void glDisableVertexAttribArray(int Index)=>((delegate* unmanaged<int,void>)At())(Index);
        internal static void glDispatchCompute(int X,int Y,int Z)=>((delegate* unmanaged<int,int,int,void>)At())(X,Y,Z);
        internal static void glDispatchComputeIndirect(nint Offset)=>((delegate* unmanaged<nint,void>)At())(Offset);
        internal static void glDrawArrays(int Mode,int First,int Count)=>((delegate* unmanaged<int,int,int,void>)At())(Mode,First,Count);
        internal static void glDrawArraysIndirect(int Mode,nint Offset)=>((delegate* unmanaged<int,nint,void>)At())(Mode,Offset);
        internal static void glDrawArraysInstanced(int Mode,int First,int Count,int Instances)=>((delegate* unmanaged<int,int,int,int,void>)At())(Mode,First,Count,Instances);
        internal static void glEnable(int Item)=>((delegate* unmanaged<int,void>)At())(Item);
        internal static void glEnableVertexAttribArray(int Index)=>((delegate* unmanaged<int,void>)At())(Index);
        internal static void glEndTransformFeedback()=>((delegate* unmanaged<void>)At())();
        internal static void glFramebufferTexture2D(int Target,int Slot,int Kind,int Texture,int Level)=>((delegate* unmanaged<int,int,int,int,int,void>)At())(Target,Slot,Kind,Texture,Level);
        internal static void glGenBuffers(int Count,int*Ids)=>((delegate* unmanaged<int,int*,void>)At())(Count,Ids);
        internal static void glGenFramebuffers(int Count,int*Ids)=>((delegate* unmanaged<int,int*,void>)At())(Count,Ids);
        internal static void glGenTextures(int Count,int*Ids)=>((delegate* unmanaged<int,int*,void>)At())(Count,Ids);
        internal static void glGenVertexArrays(int Count,int*Ids)=>((delegate* unmanaged<int,int*,void>)At())(Count,Ids);
        internal static int glGetError()=>((delegate* unmanaged<int>)At())();
        internal static void glGetIntegeri_v(int Name,int Index,int*Value)=>((delegate* unmanaged<int,int,int*,void>)At())(Name,Index,Value);
        internal static void glGetIntegerv(int Name,int*Value)=>((delegate* unmanaged<int,int*,void>)At())(Name,Value);
        internal static void glGetBufferParameteriv(int Target,int Name,int*Value)=>((delegate* unmanaged<int,int,int*,void>)At())(Target,Name,Value);
        internal static void glGetProgramInfoLog(int Program,int Size,int*Length,byte*Text)=>((delegate* unmanaged<int,int,int*,byte*,void>)At())(Program,Size,Length,Text);
        internal static void glGetProgramiv(int Program,int Name,int*Value)=>((delegate* unmanaged<int,int,int*,void>)At())(Program,Name,Value);
        internal static void glGetShaderInfoLog(int Shader,int Size,int*Length,byte*Text)=>((delegate* unmanaged<int,int,int*,byte*,void>)At())(Shader,Size,Length,Text);
        internal static void glGetShaderiv(int Shader,int Name,int*Value)=>((delegate* unmanaged<int,int,int*,void>)At())(Shader,Name,Value);
        internal static int glGetUniformLocation(int Program,string Name){
            fixed(byte*Text=System.Text.Encoding.UTF8.GetBytes(Name+"\0")){ return ((delegate* unmanaged<int,byte*,int>)At())(Program,Text); }
        }
        internal static void glLinkProgram(int Program)=>((delegate* unmanaged<int,void>)At())(Program);
        internal static void* glMapBufferRange(int Target,nint Offset,nint Length,int Access)=>((delegate* unmanaged<int,nint,nint,int,void*>)At())(Target,Offset,Length,Access);
        internal static void glMemoryBarrier(int Mask)=>((delegate* unmanaged<int,void>)At())(Mask);
        internal static void glReadPixels(int X,int Y,int Width,int Height,int Format,int Type,void*Target)=>((delegate* unmanaged<int,int,int,int,int,int,void*,void>)At())(X,Y,Width,Height,Format,Type,Target);
        internal static void glShaderSource(int Shader,int Count,byte**Texts,int*Lengths)=>((delegate* unmanaged<int,int,byte**,int*,void>)At())(Shader,Count,Texts,Lengths);
        internal static void glTexImage2D(int Target,int Level,int Inner,int Width,int Height,int Border,int Format,int Type,void*Data)=>((delegate* unmanaged<int,int,int,int,int,int,int,int,void*,void>)At())(Target,Level,Inner,Width,Height,Border,Format,Type,Data);
        internal static void glTexParameteri(int Target,int Name,int Value)=>((delegate* unmanaged<int,int,int,void>)At())(Target,Name,Value);
        internal static void glTransformFeedbackVaryings(int Program,int Count,byte**Names,int Mode)=>((delegate* unmanaged<int,int,byte**,int,void>)At())(Program,Count,Names,Mode);
        internal static void glUniform1i(int Place,int Value)=>((delegate* unmanaged<int,int,void>)At())(Place,Value);
        internal static void glUniform4f(int Place,float X,float Y,float Z,float W)=>((delegate* unmanaged<int,float,float,float,float,void>)At())(Place,X,Y,Z,W);
        internal static void glUniform4uiv(int Place,int Count,int*Values)=>((delegate* unmanaged<int,int,int*,void>)At())(Place,Count,Values);
        internal static void glUniformMatrix4fv(int Place,int Count,byte Transpose,float*Values)=>((delegate* unmanaged<int,int,byte,float*,void>)At())(Place,Count,Transpose,Values);
        internal static int glUnmapBuffer(int Target)=>((delegate* unmanaged<int,int>)At())(Target);
        internal static void glUseProgram(int Program)=>((delegate* unmanaged<int,void>)At())(Program);
        internal static void glVertexAttribDivisor(int Index,int Divisor)=>((delegate* unmanaged<int,int,void>)At())(Index,Divisor);
        internal static void glVertexAttribPointer(int Index,int Size,int Type,byte Normalized,int Stride,nint Offset)=>((delegate* unmanaged<int,int,int,byte,int,nint,void>)At())(Index,Size,Type,Normalized,Stride,Offset);
        internal static void glViewport(int X,int Y,int Width,int Height)=>((delegate* unmanaged<int,int,int,int,void>)At())(X,Y,Width,Height);

        /// <summary>命令のすぐ後で、GL の間違いを見つける。</summary>
        internal static void Check([System.Runtime.CompilerServices.CallerMemberName]string Name=""){
            var Error=glGetError();
            if(Error!=0){ throw new InvalidOperationException($"{Name}: GL の間違い 0x{Error:X}"); }
        }
        /// <summary>描く物として読ませた置き場。描いた順。</summary>
        [ThreadStatic]internal static List<int>?Shown;
    }

    [SuppressMessage("Style","IDE1006",Justification="Android の名前に合わせる。")]
    internal static unsafe class GLES20 {
        internal const int GlZero=0,GlOne=1,GlPoints=0,GlTriangles=4,GlOneMinusSrcAlpha=0x303,GlBlend=0xBE2,GlDepthTest=0xB71;
        internal const int GlUnsignedByte=0x1401,GlUnsignedShort=0x1403,GlUnsignedInt=0x1405,GlFloat=0x1406,GlRgba=0x1908,GlDepthComponent=0x1902,GlDepthComponent16=0x81A5;
        internal const int GlTexture2d=0xDE1,GlNearest=0x2600,GlLinear=0x2601,GlTextureMagFilter=0x2800,GlTextureMinFilter=0x2801,GlTextureWrapS=0x2802,GlTextureWrapT=0x2803,GlClampToEdge=0x812F,GlTexture0=0x84C0,GlTexture1=0x84C1;
        internal const int GlArrayBuffer=0x8892,GlStreamDraw=0x88E0,GlFragmentShader=0x8B30,GlVertexShader=0x8B31,GlCompileStatus=0x8B81,GlLinkStatus=0x8B82;
        internal const int GlFramebuffer=0x8D40,GlColorAttachment0=0x8CE0,GlFramebufferComplete=0x8CD5,GlColorBufferBit=0x4000;
        private delegate void Log(int Id,int Size,int*Length,byte*Text);
        private static string TextOf(Log Read,int Id){
            var Length=0;
            var Text=stackalloc byte[4000];
            Read(Id,4000,&Length,Text);
            return Marshal.PtrToStringUTF8((nint)Text,Length);
        }
        internal static void GlActiveTexture(int Unit)=>Es.glActiveTexture(Unit);
        internal static void GlAttachShader(int Program,int Shader)=>Es.glAttachShader(Program,Shader);
        internal static void GlBindBuffer(int Target,int Id)=>Es.glBindBuffer(Target,Id);
        internal static void GlBindFramebuffer(int Target,int Id)=>Es.glBindFramebuffer(Target,Id);
        internal static void GlBindTexture(int Target,int Id)=>Es.glBindTexture(Target,Id);
        internal static void GlBlendFuncSeparate(int Source,int Target,int SourceAlpha,int TargetAlpha)=>Es.glBlendFuncSeparate(Source,Target,SourceAlpha,TargetAlpha);
        internal static void GlBufferData(int Target,int Size,ByteBuffer?Data,int Usage){
            byte*From=null;
            if(Data is not null){ From=Data.Address;if(Size<0||Size>Data.Length){ throw new ArgumentOutOfRangeException(nameof(Size)); } }
            Es.glBufferData(Target,Size,From,Usage);
            Es.Check();
        }
        internal static int GlCheckFramebufferStatus(int Target)=>Es.glCheckFramebufferStatus(Target);
        internal static void GlClear(int Mask)=>Es.glClear(Mask);
        internal static void GlClearColor(float R,float G,float B,float A)=>Es.glClearColor(R,G,B,A);
        internal static void GlCompileShader(int Shader)=>Es.glCompileShader(Shader);
        internal static int GlCreateProgram()=>Es.glCreateProgram();
        internal static int GlCreateShader(int Type)=>Es.glCreateShader(Type);
        internal static void GlDeleteBuffers(int Count,int[]?Ids,int Start){ fixed(int*At=Ids){ Es.glDeleteBuffers(Count,At+Start); } }
        internal static void GlDeleteFramebuffers(int Count,int[]?Ids,int Start){ fixed(int*At=Ids){ Es.glDeleteFramebuffers(Count,At+Start); } }
        internal static void GlDeleteShader(int Shader)=>Es.glDeleteShader(Shader);
        internal static void GlDeleteTextures(int Count,int[]?Ids,int Start){ fixed(int*At=Ids){ Es.glDeleteTextures(Count,At+Start); } }
        internal static void GlDisable(int Item)=>Es.glDisable(Item);
        internal static void GlDisableVertexAttribArray(int Index)=>Es.glDisableVertexAttribArray(Index);
        internal static void GlDrawArrays(int Mode,int First,int Count){
            Es.glDrawArrays(Mode,First,Count);
            Es.Check();
        }
        internal static void GlEnable(int Item)=>Es.glEnable(Item);
        internal static void GlEnableVertexAttribArray(int Index)=>Es.glEnableVertexAttribArray(Index);
        internal static void GlFramebufferTexture2D(int Target,int Slot,int Kind,int Texture,int Level)=>Es.glFramebufferTexture2D(Target,Slot,Kind,Texture,Level);
        internal static void GlGenBuffers(int Count,int[]?Ids,int Start){ fixed(int*At=Ids){ Es.glGenBuffers(Count,At+Start); } }
        internal static void GlGenFramebuffers(int Count,int[]?Ids,int Start){ fixed(int*At=Ids){ Es.glGenFramebuffers(Count,At+Start); } }
        internal static void GlGenTextures(int Count,int[]?Ids,int Start){ fixed(int*At=Ids){ Es.glGenTextures(Count,At+Start); } }
        internal static void GlGetIntegerv(int Name,int[]?Values,int Start){ fixed(int*At=Values){ Es.glGetIntegerv(Name,At+Start); } }
        internal static string GlGetProgramInfoLog(int Program)=>TextOf(Es.glGetProgramInfoLog,Program);
        internal static void GlGetProgramiv(int Program,int Name,int[]?Values,int Start){ fixed(int*At=Values){ Es.glGetProgramiv(Program,Name,At+Start); } }
        internal static string GlGetShaderInfoLog(int Shader)=>TextOf(Es.glGetShaderInfoLog,Shader);
        internal static void GlGetShaderiv(int Shader,int Name,int[]?Values,int Start){ fixed(int*At=Values){ Es.glGetShaderiv(Shader,Name,At+Start); } }
        internal static int GlGetUniformLocation(int Program,string Name){
            var Place=Es.glGetUniformLocation(Program,Name);
            return Place;
        }
        internal static void GlLinkProgram(int Program)=>Es.glLinkProgram(Program);
        internal static void GlShaderSource(int Shader,string Source){
            var Bytes=System.Text.Encoding.UTF8.GetBytes(Source);
            var Length=Bytes.Length;
            fixed(byte*Text=Bytes){ Es.glShaderSource(Shader,1,&Text,&Length); }
        }
        internal static void GlTexImage2D(int Target,int Level,int Inner,int Width,int Height,int Border,int Format,int Type,ByteBuffer?Data){
            byte*From=null;
            if(Data is not null){ From=Data.Address; }
            Es.glTexImage2D(Target,Level,Inner,Width,Height,Border,Format,Type,From);
            Es.Check();
        }
        internal static void GlTexParameteri(int Target,int Name,int Value)=>Es.glTexParameteri(Target,Name,Value);
        internal static void GlUniform1i(int Place,int Value)=>Es.glUniform1i(Place,Value);
        internal static void GlUniform4f(int Place,float X,float Y,float Z,float W)=>Es.glUniform4f(Place,X,Y,Z,W);
        internal static void GlUniformMatrix4fv(int Place,int Count,bool Transpose,float[]?Values,int Start){ fixed(float*At=Values){ Es.glUniformMatrix4fv(Place,Count,Transpose?(byte)1:(byte)0,At+Start); } }
        internal static void GlUseProgram(int Program){
            Es.glUseProgram(Program);
            Es.Check();
        }
        internal static void GlVertexAttribPointer(int Index,int Size,int Type,bool Normalized,int Stride,int Offset){
            if(Index==0){
                var Id=0;
                Es.glGetIntegerv(0x8894,&Id);
                (Es.Shown??=[]).Add(Id);
            }
            Es.glVertexAttribPointer(Index,Size,Type,Normalized?(byte)1:(byte)0,Stride,Offset);
            Es.Check();
        }
        internal static void GlViewport(int X,int Y,int Width,int Height)=>Es.glViewport(X,Y,Width,Height);
    }
    [SuppressMessage("Style","IDE1006",Justification="Android の名前に合わせる。")]
    internal static unsafe class GLES30 {
        internal const int GlDynamicCopy=0x88EA,GlHalfFloat=0x140B,GlInterleavedAttribs=0x8C8C,GlMajorVersion=0x821B,GlMinorVersion=0x821C;
        internal const int GlRasterizerDiscard=0x8C89,GlRgba16f=0x881A,GlRgba32ui=0x8D70,GlRgbaInteger=0x8D99,GlTransformFeedbackBuffer=0x8C8E,GlUniformBuffer=0x8A11;
        internal static void GlBeginTransformFeedback(int Mode)=>Es.glBeginTransformFeedback(Mode);
        internal static void GlBindBufferBase(int Target,int Index,int Id){
            Es.glBindBufferBase(Target,Index,Id);
            Es.Check();
        }
        internal static void GlBindVertexArray(int Id)=>Es.glBindVertexArray(Id);
        internal static void GlDrawArraysInstanced(int Mode,int First,int Count,int Instances){
            Es.glDrawArraysInstanced(Mode,First,Count,Instances);
            Es.Check();
        }
        internal static void GlEndTransformFeedback(){
            Es.glEndTransformFeedback();
            Es.Check();
        }
        internal static void GlGenVertexArrays(int Count,int[]?Ids,int Start){ fixed(int*At=Ids){ Es.glGenVertexArrays(Count,At+Start); } }
        internal static void GlTransformFeedbackVaryings(int Program,string[]Names,int Mode){
            var Texts=stackalloc byte*[Names.Length];
            for(var Index=0;Index<Names.Length;Index++){ Texts[Index]=(byte*)Marshal.StringToCoTaskMemUTF8(Names[Index]); }
            Es.glTransformFeedbackVaryings(Program,Names.Length,Texts,Mode);
            for(var Index=0;Index<Names.Length;Index++){ Marshal.FreeCoTaskMem((nint)Texts[Index]); }
            Es.Check();
        }
        internal static void GlUniform4uiv(int Place,int Count,int[]?Values,int Start){ fixed(int*At=Values){ Es.glUniform4uiv(Place,Count,At+Start); } }
        internal static void GlVertexAttribDivisor(int Index,int Divisor)=>Es.glVertexAttribDivisor(Index,Divisor);
    }
    [SuppressMessage("Style","IDE1006",Justification="Android の名前に合わせる。")]
    internal static class GLES31 {
        internal const int GlComputeShader=0x91B9,GlDispatchIndirectBuffer=0x90EE,GlDrawIndirectBuffer=0x8F3F,GlMaxComputeShaderStorageBlocks=0x90DB,GlMaxShaderStorageBufferBindings=0x90DD;
        internal const int GlShaderStorageBuffer=0x90D2,GlShaderStorageBarrierBit=0x2000,GlCommandBarrierBit=0x40,GlVertexAttribArrayBarrierBit=1;
        internal static void GlDispatchCompute(int X,int Y,int Z){
            Es.glDispatchCompute(X,Y,Z);
            Es.Check();
        }
        internal static void GlDispatchComputeIndirect(long Offset){
            Es.glDispatchComputeIndirect((nint)Offset);
            Es.Check();
        }
        internal static void GlDrawArraysIndirect(int Mode,long Offset){
            Es.glDrawArraysIndirect(Mode,(nint)Offset);
            Es.Check();
        }
        internal static void GlMemoryBarrier(int Mask)=>Es.glMemoryBarrier(Mask);
    }
}
