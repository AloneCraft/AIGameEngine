using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

/// <summary>
/// 窓の辺と角をつかめる幅を広げる。題名の帯を自前にした窓では、OS がつかめる場所は見える枠の内側の 7～8 点だけになるので、
/// 窓が受ける「ここは何か」の問い合わせ（WM_NCHITTEST）に先に答える。最大化している間と、窓のボタンの上は、元の答えのままにする。
/// </summary>
internal static partial class WindowResizeGrip{
    /// <summary>辺をつかめる幅と、角をつかめる正方形の辺の長さ。画面の倍率が 100% のときの点の数。</summary>
    internal const int EdgeWidth=12,CornerSize=24;
    private const uint HitTestMessage=0x0084,DestroyMessage=0x0082;
    private const int Client=1,Caption=2,Left=10,Right=11,Top=12,TopLeft=13,TopRight=14,Bottom=15,BottomLeft=16,BottomRight=17;
    private static readonly unsafe nint Handler=(nint)(delegate* unmanaged[Stdcall]<nint,uint,nint,nint,nuint,nuint,nint>)&Handle;

    internal static unsafe void Attach(nint Window){
        if(Window==0){return;}
        SetWindowSubclass(Window,Handler,1,0);
    }

    /// <summary>窓の左上から (<paramref name="X"/>,<paramref name="Y"/>) の点が、辺か角をつかむ場所なら、その番号。違えば 0。</summary>
    internal static int ZoneAt(int X,int Y,int Width,int Height,int Edge,int Corner){
        if(X<0||Y<0||X>=Width||Y>=Height){return 0;}
        var (NearLeft,NearRight,NearTop,NearBottom)=(X<Corner,X>=Width-Corner,Y<Corner,Y>=Height-Corner);
        if(NearTop&&NearLeft){return TopLeft;}
        if(NearTop&&NearRight){return TopRight;}
        if(NearBottom&&NearLeft){return BottomLeft;}
        if(NearBottom&&NearRight){return BottomRight;}
        if(X<Edge){return Left;}
        if(X>=Width-Edge){return Right;}
        if(Y<Edge){return Top;}
        if(Y>=Height-Edge){return Bottom;}
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs=[typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint Handle(nint Window,uint Message,nint First,nint Second,nuint Id,nuint Data){
        var Answer=DefSubclassProc(Window,Message,First,Second);
        if(Message==DestroyMessage){
            unsafe{RemoveWindowSubclass(Window,Handler,Id);}
            return Answer;
        }
        // 本文、題名の帯、OS がすでに辺や角と答えた場所だけを置き換える。最小化などのボタンはそのままにする。
        if(Message!=HitTestMessage||(Answer!=Client&&Answer!=Caption&&(Answer<Left||Answer>BottomRight))){return Answer;}
        if(IsZoomed(Window)||!GetWindowRect(Window,out var Area)){return Answer;}
        var Scale=GetDpiForWindow(Window)/96d;
        var X=(short)(Second&0xFFFF)-Area.Left;
        var Y=(short)((Second>>16)&0xFFFF)-Area.Top;
        var Zone=ZoneAt(X,Y,Area.Right-Area.Left,Area.Bottom-Area.Top,(int)Math.Round(EdgeWidth*Scale),(int)Math.Round(CornerSize*Scale));
        if(Zone==0){return Answer;}
        return Zone;
    }

    [StructLayout(LayoutKind.Sequential)]private struct Area{internal int Left,Top,Right,Bottom;}
    [LibraryImport("comctl32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool SetWindowSubclass(nint Window,nint Procedure,nuint Id,nuint Data);
    [LibraryImport("comctl32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool RemoveWindowSubclass(nint Window,nint Procedure,nuint Id);
    [LibraryImport("comctl32.dll")]private static partial nint DefSubclassProc(nint Window,uint Message,nint First,nint Second);
    [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool GetWindowRect(nint Window,out Area Area);
    [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool IsZoomed(nint Window);
    [LibraryImport("user32.dll")]private static partial uint GetDpiForWindow(nint Window);
}
