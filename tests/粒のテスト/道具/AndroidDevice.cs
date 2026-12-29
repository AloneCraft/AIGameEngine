using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CSharpGameEngine.Effects.Tests {
    /// <summary>
    /// この機材の OpenGL ES 3.1 を、画面を出さずに使えるようにした状態。作ったスレッドで使い、使い終わったら閉じる。
    /// Windows では、GPU のドライバーが標準の窓口（WGL）で出す OpenGL ES を使う。Linux では、入っている EGL を使う。
    /// </summary>
    internal abstract class AndroidDevice:IDisposable {
        internal static AndroidDevice Open(){
            if(OperatingSystem.IsWindows()){ return new WindowsDevice(); }
            return new LinuxDevice();
        }
        /// <summary>GL の命令の場所。なければ 0。</summary>
        internal abstract nint Find(string Name);
        public abstract void Dispose();
    }

    internal sealed unsafe class LinuxDevice:AndroidDevice {
        private const string Library="libEGL.so.1";
        [DllImport(Library)]private static extern nint eglGetProcAddress([MarshalAs(UnmanagedType.LPUTF8Str)]string Name);
        [DllImport(Library)]private static extern int eglInitialize(nint Display,int*Major,int*Minor);
        [DllImport(Library)]private static extern int eglBindAPI(int Api);
        [DllImport(Library)]private static extern int eglChooseConfig(nint Display,int*Wanted,nint*Found,int Size,int*Count);
        [DllImport(Library)]private static extern nint eglCreateContext(nint Display,nint Config,nint Shared,int*Wanted);
        [DllImport(Library)]private static extern int eglDestroyContext(nint Display,nint Context);
        [DllImport(Library)]private static extern int eglMakeCurrent(nint Display,nint Draw,nint Read,nint Context);
        [DllImport(Library)]private static extern int eglGetError();
        private static readonly Lazy<nint>Gles=new(static()=>NativeLibrary.Load("libGLESv2.so.2"));
        private static readonly Lazy<nint>Shared=new(Start);
        private readonly nint Display=Shared.Value;
        private readonly nint Context;

        internal LinuxDevice(){
            var Wanted=stackalloc int[]{ 0x3033,0,0x3040,0x40,0x3038 };
            nint Config;
            var Count=0;
            Require(eglChooseConfig(this.Display,Wanted,&Config,1,&Count)!=0&&Count==1,"eglChooseConfig");
            var Version=stackalloc int[]{ 0x3098,3,0x30FB,1,0x3038 };
            this.Context=eglCreateContext(this.Display,Config,0,Version);
            Require(this.Context!=0&&eglMakeCurrent(this.Display,0,0,this.Context)!=0,"eglCreateContext");
        }
        private static nint Start(){
            var Get=(delegate* unmanaged<int,nint,int*,nint>)eglGetProcAddress("eglGetPlatformDisplayEXT");
            var Wanted=0x3038;
            // EGL_PLATFORM_SURFACELESS_MESA
            var Display=Get(0x31DD,0,&Wanted);
            var (Major,Minor)=(0,0);
            Require(Display!=0&&eglInitialize(Display,&Major,&Minor)!=0,"eglInitialize");
            Require(eglBindAPI(0x30A0)!=0,"eglBindAPI");
            return Display;
        }
        private static void Require(bool Right,string Step){
            if(!Right){ throw new InvalidOperationException($"{Step}: EGL の間違い 0x{eglGetError():X}"); }
        }
        internal override nint Find(string Name)=>NativeLibrary.TryGetExport(Gles.Value,Name,out var Place)?Place:0;
        public override void Dispose(){
            eglMakeCurrent(this.Display,0,0,0);
            eglDestroyContext(this.Display,this.Context);
        }
    }

    internal sealed unsafe class WindowsDevice:AndroidDevice {
        [StructLayout(LayoutKind.Sequential)]
        private struct PixelFormat {
            internal ushort Size,Version;
            internal uint Flags;
            internal byte Kind,ColorBits;
            internal fixed byte Rest[16];
            internal byte Layer,Reserved;
            internal uint LayerMask,VisibleMask,DamageMask;
        }
        [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]private static extern nint CreateWindowExW(uint More,string Class,string Name,uint Style,int X,int Y,int Width,int Height,nint Parent,nint Menu,nint Module,nint Value);
        [DllImport("user32")]private static extern int DestroyWindow(nint Window);
        [DllImport("user32")]private static extern nint GetDC(nint Window);
        [DllImport("user32")]private static extern int ReleaseDC(nint Window,nint Place);
        [DllImport("gdi32",SetLastError=true)]private static extern int ChoosePixelFormat(nint Place,PixelFormat*Format);
        [DllImport("gdi32",SetLastError=true)]private static extern int SetPixelFormat(nint Place,int Index,PixelFormat*Format);
        [DllImport("opengl32",SetLastError=true)]private static extern nint wglCreateContext(nint Place);
        [DllImport("opengl32")]private static extern int wglDeleteContext(nint Context);
        [DllImport("opengl32",SetLastError=true)]private static extern int wglMakeCurrent(nint Place,nint Context);
        [DllImport("opengl32")]private static extern nint wglGetProcAddress([MarshalAs(UnmanagedType.LPStr)]string Name);
        private static readonly Lazy<nint>Old=new(static()=>NativeLibrary.Load("opengl32.dll"));
        private nint Window,Place,Context;

        internal WindowsDevice(){
            try{
                // 窓は見せない。GL の状態を作るのに要る。作ったスレッドが終わると消えるので、使うたびに作る。
                this.Window=CreateWindowExW(0,"STATIC","",0x80000000,0,0,1,1,0,0,0,0);
                Require(this.Window!=0,"CreateWindowExW");
                this.Place=GetDC(this.Window);
                var Format=new PixelFormat{ Size=(ushort)sizeof(PixelFormat),Version=1,Flags=0x4|0x20,ColorBits=32 };
                var Index=ChoosePixelFormat(this.Place,&Format);
                Require(Index!=0&&SetPixelFormat(this.Place,Index,&Format)!=0,"SetPixelFormat");
                // OpenGL ES の状態を作る命令は、普通の状態を一度作ってから探す。
                this.Context=wglCreateContext(this.Place);
                Require(this.Context!=0&&wglMakeCurrent(this.Place,this.Context)!=0,"wglCreateContext");
                var Create=(delegate* unmanaged<nint,nint,int*,nint>)wglGetProcAddress("wglCreateContextAttribsARB");
                Require(Create!=null,"wglCreateContextAttribsARB");
                // 版 3.1、WGL_CONTEXT_ES2_PROFILE_BIT_EXT
                var Wanted=stackalloc int[]{ 0x2091,3,0x2092,1,0x9126,4,0 };
                var Made=Create(this.Place,0,Wanted);
                Require(Made!=0,"OpenGL ES 3.1 の状態");
                wglMakeCurrent(0,0);
                wglDeleteContext(this.Context);
                this.Context=Made;
                Require(wglMakeCurrent(this.Place,Made)!=0,"wglMakeCurrent");
            }catch{
                this.Dispose();
                throw;
            }
        }
        private static void Require(bool Right,string Step){
            if(!Right){ throw new InvalidOperationException($"{Step}: この機材の GPU のドライバーで OpenGL ES 3.1 を使えない（0x{Marshal.GetLastPInvokeError():X}）"); }
        }
        internal override nint Find(string Name){
            var Found=wglGetProcAddress(Name);
            // 1.1 からある命令は、窓口の部品が直接持つ。見つからないとき、ドライバーによって 0 のほかに 1、2、3、-1 を返す。
            if(Found is (>=-1 and <=3)&&!NativeLibrary.TryGetExport(Old.Value,Name,out Found)){ return 0; }
            return Found;
        }
        public override void Dispose(){
            wglMakeCurrent(0,0);
            if(this.Context!=0){ wglDeleteContext(this.Context); }
            if(this.Place!=0){ ReleaseDC(this.Window,this.Place); }
            if(this.Window!=0){ DestroyWindow(this.Window); }
        }
    }
}

namespace Android.Opengl {
    internal static unsafe partial class Es {
        private static readonly Dictionary<string,nint>Places=[];
        private static CSharpGameEngine.Effects.Tests.AndroidDevice?Device;
        /// <summary>GL の命令を、この状態から探す。前に見つけた場所は使わない。</summary>
        internal static void Use(CSharpGameEngine.Effects.Tests.AndroidDevice?Device){
            Es.Device=Device;
            Places.Clear();
        }
        /// <summary>同じ名前の GL の命令の場所。</summary>
        private static void*At([CallerMemberName]string Name=""){
            if(!Places.TryGetValue(Name,out var Place)){
                Place=Device!.Find(Name);
                if(Place==0){ throw new EntryPointNotFoundException($"{Name}: この機材の OpenGL ES にない"); }
                Places.Add(Name,Place);
            }
            return (void*)Place;
        }
    }
}
