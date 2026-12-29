using System.Diagnostics.CodeAnalysis;
using Java.Nio;

namespace Android.Opengl {
    internal static unsafe partial class Es {
        internal static void glTexImage3D(int Target,int Level,int Inner,int Width,int Height,int Depth,int Border,int Format,int Type,void*Data)=>((delegate* unmanaged<int,int,int,int,int,int,int,int,int,void*,void>)At())(Target,Level,Inner,Width,Height,Depth,Border,Format,Type,Data);
        internal static void glTexSubImage3D(int Target,int Level,int X,int Y,int Z,int Width,int Height,int Depth,int Format,int Type,nint Offset)=>((delegate* unmanaged<int,int,int,int,int,int,int,int,int,int,nint,void>)At())(Target,Level,X,Y,Z,Width,Height,Depth,Format,Type,Offset);
    }
    /// <summary>立体の画像の呼び口。</summary>
    [SuppressMessage("Style","IDE1006",Justification="Android の名前に合わせる。")]
    internal static unsafe class VolumeTextures {
        extension(GLES30){
            internal static int GlTexture3d=>0x806F;
            internal static int GlTextureWrapR=>0x8072;
            internal static int GlPixelUnpackBuffer=>0x88EC;
            internal static void GlTexImage3D(int Target,int Level,int Inner,int Width,int Height,int Depth,int Border,int Format,int Type,ByteBuffer?Data){
                byte*From=null;
                if(Data is not null){ From=Data.Address; }
                Es.glTexImage3D(Target,Level,Inner,Width,Height,Depth,Border,Format,Type,From);
                Es.Check();
            }
            internal static void GlTexSubImage3D(int Target,int Level,int X,int Y,int Z,int Width,int Height,int Depth,int Format,int Type,int Offset){
                Es.glTexSubImage3D(Target,Level,X,Y,Z,Width,Height,Depth,Format,Type,Offset);
                Es.Check();
            }
        }
        extension(GLES31){
            internal static int GlPixelBufferBarrierBit=>0x80;
        }
    }
}
