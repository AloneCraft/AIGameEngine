using System.Diagnostics.CodeAnalysis;

namespace Android.Opengl {
    internal static unsafe partial class Es {
        internal static void glCopyBufferSubData(int From,int To,nint FromAt,nint ToAt,nint Size)=>((delegate* unmanaged<int,int,nint,nint,nint,void>)At())(From,To,FromAt,ToAt,Size);
    }
    /// <summary>置き場を写す呼び口。</summary>
    [SuppressMessage("Style","IDE1006",Justification="Android の名前に合わせる。")]
    internal static class BufferCopies {
        extension(GLES30){
            internal static int GlCopyReadBuffer=>0x8F36;
            internal static int GlCopyWriteBuffer=>0x8F37;
            internal static void GlCopyBufferSubData(int From,int To,int FromAt,int ToAt,int Size){
                Es.glCopyBufferSubData(From,To,FromAt,ToAt,Size);
                Es.Check();
            }
        }
        extension(GLES31){
            internal static int GlBufferUpdateBarrierBit=>0x200;
        }
    }
}
