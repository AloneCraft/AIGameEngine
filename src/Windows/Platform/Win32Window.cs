using System.Runtime.InteropServices;
using AIGameEngine.Core;
using AIGameEngine.Input;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.GWLP;
using static TerraFX.Interop.Windows.PM;
using static TerraFX.Interop.Windows.SW;
using static TerraFX.Interop.Windows.Windows;
using static TerraFX.Interop.Windows.WM;
using static TerraFX.Interop.Windows.WS;

namespace AIGameEngine.Platform.Windows;

/// <summary>
/// Win32の<c>HWND</c>を1つだけ所有し、作成、メッセージキュー処理、破棄を行う。
/// スレッドセーフではないため、作成、メッセージ処理、破棄はすべて同じスレッドで実行すること。
/// </summary>
public sealed unsafe class Win32Window:IDisposable {
    /// <summary>ゲームの dll を読み込むプロセスが、自分の窓の種類に付ける名前の終わり。ゲームの側と重ならないようにする。</summary>
    public const string ClassSuffixName="AIGameEngine.WindowClassSuffix";
    /// <summary>窓の種類の名前はプロセスで 1 つしか登録できない。この dll を 2 つ読むプロセス（Studio の描画）では、別の名前を付ける。</summary>
    private static readonly string ClassName="AIGameEngine.Win32Window"+(AppContext.GetData(ClassSuffixName) as string)+
        (System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(Win32Window).Assembly)==System.Runtime.Loader.AssemblyLoadContext.Default?"":"."+Guid.NewGuid().ToString("N"));
    private const uint RidInput=0x10000003;
    private const uint RidevDevNotify=0x00002000;
    private static readonly char*IDC_ARROW=(char*)0x7F00;

    private static readonly object RegistrationLock=new();
    private static bool ClassRegistered;

    private GCHandle SelfHandle;
    private HWND Hwnd;
    private bool Destroyed;
    private bool Disposed;

    private readonly Win32InputEventAdapter InputAdapter;
    private bool MouseCaptured;
    private bool CaptureApplied;
    private readonly bool IgnoreDeviceInput;

    public event Action<int,int>?Resized;

    public Win32Window(Win32WindowOptions Options){
        ArgumentNullException.ThrowIfNull(Options);
        this.InputAdapter=new Win32InputEventAdapter(Options.WindowId.IsValid?Options.WindowId:WindowId.Primary);
        this.IgnoreDeviceInput=Options.IgnoreDeviceInput;

        EnsureDpiAwareness();
        EnsureClassRegistered();

        this.SelfHandle=GCHandle.Alloc(this,GCHandleType.Normal);

        const uint Style=WS_OVERLAPPEDWINDOW;

        RECT WindowRect=new(){ left=0,top=0,right=Options.Width,bottom=Options.Height };
        _=AdjustWindowRect(&WindowRect,Style,FALSE);
        var WindowWidth=WindowRect.right-WindowRect.left;
        var WindowHeight=WindowRect.bottom-WindowRect.top;

        HWND Hwnd;
        fixed(char*ClassName= Win32Window.ClassName)
        fixed(char*Title= Options.Title){
            Hwnd= CreateWindowExW(
                0,
                ClassName,
                Title,
                Style,
                CW_USEDEFAULT,
                CW_USEDEFAULT,
                WindowWidth,
                WindowHeight,
                HWND.NULL,
                HMENU.NULL,
                GetModuleHandleForCurrentProcess(),
                (void*)GCHandle.ToIntPtr(this.SelfHandle));
        }

        if(Hwnd==HWND.NULL){
            this.SelfHandle.Free();
            var Error=Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"CreateWindowExW failed with Win32 error 0x{Error:X8}.");
        }

        this.Hwnd=Hwnd;
        this.RegisterRawInput();
        // 文字の入力（SetTextInput）を始めるまでは、入力メソッドを外しておく。IME（ひらがな入力モードの日本語IMEなど）が開いていると、処理したキーは
        // VK_PROCESSKEYに変わり、W／A／S／Dがゲームへ届かなくなる。
        _=NativeImmAssociateContextEx((nint)Hwnd.Value,0,0);
        this.RefreshClientSize();

        if(Options.Visible){
            _=ShowWindow(Hwnd,SW_SHOW);
            _=UpdateWindow(Hwnd);
        }
    }

    public nint Handle=>(nint)this.Hwnd.Value;

    public int ClientWidth { get;private set;}

    public int ClientHeight { get;private set;}

    public bool IsClosed { get;private set;}

    public bool IsMinimized { get;private set;}

    public WindowId WindowId=>this.InputAdapter.WindowId;

    public long InputTimestampFrequency=>Win32InputEventAdapter.TimestampFrequency;

    /// <summary>ゲームパッドをポーリングし、前回の呼び出し以降に記録した入力イベントをすべて返して消去する。</summary>
    public IReadOnlyList<InputEvent>DrainInputEvents(){
        if(!this.IgnoreDeviceInput){
            this.InputAdapter.RecordGamepad(XInputGamepad.Poll());
        }
        return this.InputAdapter.Drain();
    }

    public void SetTitle(string Title){
        ObjectDisposedException.ThrowIf(this.Disposed,this);

        fixed(char*PTitle=Title){
            _=SetWindowTextW(this.Hwnd,PTitle);
        }
    }

    /// <summary>現在このスレッドにキューイングされているすべてのメッセージを、ブロックせずに処理する。</summary>
    public void PumpEvents(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);

        MSG Msg;
        while(PeekMessageW(&Msg,HWND.NULL,0,0,PM_REMOVE)){
            _=TranslateMessage(&Msg);
            _=DispatchMessageW(&Msg);
        }
    }

    public bool IsMouseCaptured=> this.MouseCaptured;

    private const uint DefaultInputContext=0x0010;
    private readonly List<TextInputEvent>TextInputs=[];
    private bool TextInputEnabled;
    private (int X,int Y)CompositionPosition=(int.MinValue,int.MinValue);

    /// <summary>
    /// 文字の入力を受け付けるか。受け付ける間だけ変換（日本語IMEなど）をつなぎ、変換中の文字の窓をクライアント領域の指定の位置に出す。
    /// 切ると変換を外し、変換中の文字と受け取っていない文字を捨てる。
    /// </summary>
    public void SetTextInput(bool Enabled,int X,int Y){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.TextInputEnabled!=Enabled){
            this.TextInputEnabled=Enabled;
            this.TextInputs.Clear();
            this.CompositionPosition=(int.MinValue,int.MinValue);
            // スクリプトによる自動実行では、実際のキーボードを使わないので、変換もつながない。
            _=NativeImmAssociateContextEx((nint)this.Hwnd.Value,0,Enabled&&!this.IgnoreDeviceInput?DefaultInputContext:0);
        }
        // 位置は毎フレーム渡されることがある。変わったときだけ伝える。
        if(!Enabled||this.CompositionPosition==(X,Y)){ return; }
        this.CompositionPosition=(X,Y);
        var Context=NativeImmGetContext((nint)this.Hwnd.Value);
        if(Context!=0){
            const uint AtPoint=0x0002;
            NativeCompositionForm Form=new(){ Style=AtPoint,Position=new POINT { x=X,y=Y } };
            _=NativeImmSetCompositionWindow(Context,&Form);
            _=NativeImmReleaseContext((nint)this.Hwnd.Value,Context);
        }
    }

    /// <summary>前の呼び出しからこれまでに入力された文字と編集のキーを返して消す。</summary>
    public IReadOnlyList<TextInputEvent>TakeTextInput(){
        if(this.TextInputs.Count==0){ return []; }
        TextInputEvent[]Result=[.. this.TextInputs];
        this.TextInputs.Clear();
        return Result;
    }

    /// <summary>これを入力した場合と同様に記録する（スクリプトによる自動実行入力）。文字の入力を受け付けていなければ無視する。</summary>
    public void InjectTextInput(TextInputEvent Input){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.TextInputEnabled){ this.TextInputs.Add(Input); }
    }

    private void RecordTextInput(char Character,TextEditKey Key){
        if(!this.TextInputEnabled||this.IgnoreDeviceInput){ return; }
        this.TextInputs.Add(new TextInputEvent(Character,Key,GetKeyState(0x10)<0,GetKeyState(0x11)<0));
    }

    private const uint UnicodeText=13;
    /// <summary>スクリプトによる自動実行では、利用者のクリップボードを読まず、書き換えない。代わりにここへ置く。</summary>
    private string ScriptedClipboard=string.Empty;

    /// <summary>クリップボードの文字。文字が無いか、ほかのアプリが使っていて開けなければ空。</summary>
    public string ReadClipboardText(){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        if(this.IgnoreDeviceInput){ return this.ScriptedClipboard; }
        if(!this.TryOpenClipboard()){ return string.Empty; }
        try {
            var Memory=(HGLOBAL)GetClipboardData(UnicodeText).Value;
            var Characters=Memory==HGLOBAL.NULL?null:(char*)GlobalLock(Memory);
            if(Characters is null){ return string.Empty; }
            try {
                // 終わりの印が無いデータでも、確保された範囲の外は読まない。
                ReadOnlySpan<char>All=new(Characters,(int)Math.Min(GlobalSize(Memory)/sizeof(char),int.MaxValue));
                var End=All.IndexOf('\0');
                return new string(End<0?All:All[..End]);
            } finally {
                _=GlobalUnlock(Memory);
            }
        } finally {
            _=CloseClipboard();
        }
    }

    /// <summary>クリップボードの中身を、この文字に置き換える。ほかのアプリが使っていて開けなければ何もしない。</summary>
    public void WriteClipboardText(string Text){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        ArgumentNullException.ThrowIfNull(Text);
        if(this.IgnoreDeviceInput){ this.ScriptedClipboard=Text;return; }
        const uint Moveable=0x0002;
        var Memory=GlobalAlloc(Moveable,(nuint)(Text.Length+1)*sizeof(char));
        if(Memory==HGLOBAL.NULL){ return; }
        Span<char>Target=new(GlobalLock(Memory),Text.Length+1);
        Text.CopyTo(Target);
        Target[Text.Length]='\0';
        _=GlobalUnlock(Memory);
        var Given=false;
        if(this.TryOpenClipboard()){
            // 渡せたら、メモリの持ち主は Windows になる。
            Given=EmptyClipboard()&&SetClipboardData(UnicodeText,(HANDLE)Memory.Value)!=HANDLE.NULL;
            _=CloseClipboard();
        }
        if(!Given){ _=GlobalFree(Memory); }
    }

    /// <summary>ほかのアプリが開いている間は開けない。普通はすぐ閉じるので、少しだけ待つ。</summary>
    private bool TryOpenClipboard(){
        for(var Attempt=0;Attempt<10;Attempt++){
            if(OpenClipboard(this.Hwnd)){ return true; }
            Thread.Sleep(2);
        }
        return false;
    }

    /// <summary>このウィンドウがキー入力を受け取った場合と同様に、キーボードキーを記録する（スクリプトによる自動実行入力）。</summary>
    public void InjectKey(string Code,bool Pressed){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.InputAdapter.RecordKeyCode(Code,Pressed);
    }

    /// <summary>このウィンドウが受け取った場合と同様に、マウスボタン（<c>Left</c>、<c>Right</c>、<c>Middle</c>）を記録する（スクリプトによる自動実行入力）。</summary>
    public void InjectMouseButton(string Code,bool Pressed){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.InputAdapter.RecordMouseButton(Code,Pressed);
    }

    /// <summary>スクリプト指定のゲームパッドコントロールを設定する（<see cref="Win32InputEventAdapter.InjectGamepad"/>。自動実行入力）。</summary>
    public void InjectGamepad(string Code,float Value){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.InputAdapter.InjectGamepad(Code,Value);
    }

    /// <summary>指定したカウント数だけ、このウィンドウ上でマウスを移動させた場合と同様に記録する（スクリプトによる自動実行入力）。</summary>
    public void InjectMouseDelta(float DeltaX,float DeltaY){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        this.InputAdapter.RecordMouseDelta(DeltaX,DeltaY);
    }

    /// <summary>クライアント領域のピクセル座標で表すカーソル位置。位置を読み取れない場合と、<see cref="Win32WindowOptions.IgnoreDeviceInput"/>の場合はfalse。</summary>
    public bool TryGetCursorClient(out int X,out int Y){
        ObjectDisposedException.ThrowIf(this.Disposed,this);
        POINT Point;
        if(this.IgnoreDeviceInput||!GetCursorPos(&Point)||!ScreenToClient(this.Hwnd,&Point)){
            X=0;
            Y=0;
            return false;
        }

        X=Point.x;
        Y=Point.y;
        return true;
    }

    /// <summary>
    /// カーソルを非表示にしてこのウィンドウ内へクリップする（マウスルック型の捕捉）、または捕捉を解除する。
    /// 捕捉中は、タイムスタンプ付き入力イベントで相対移動を通知する。
    /// </summary>
    public void SetMouseCaptured(bool Captured){
        ObjectDisposedException.ThrowIf(this.Disposed,this);

        if(Captured== this.MouseCaptured){
            return;
        }

        this.MouseCaptured=Captured;

        if(Captured){
            // カーソルのクリップはシステム全体に適用されるため、フォーカスを失ったウィンドウではWM_SETFOCUS時に適用する。
            this.ApplyCapture(GetFocus()==this.Hwnd);
        } else {
            this.ApplyCapture(false);
            this.InputAdapter.RecordCaptureReleased();
        }
    }

    /// <summary>ShowCursorの呼び出し回数が釣り合うように保ちながら、カーソルを非表示にしてクリップするか、元に戻す。</summary>
    private void ApplyCapture(bool Apply){
        if(Apply==this.CaptureApplied){
            return;
        }
        this.CaptureApplied=Apply;
        if(Apply){
            _=ShowCursor(FALSE);
            this.ClipCursorToClientArea();
        } else {
            _=ShowCursor(TRUE);
            _=ClipCursor(null);
        }
    }

    private void ClipCursorToClientArea(){
        RECT ClientRect;
        if(!GetClientRect(this.Hwnd,&ClientRect)){
            return;
        }

        POINT TopLeft=new(){ x=ClientRect.left,y=ClientRect.top };
        POINT BottomRight=new(){ x=ClientRect.right,y=ClientRect.bottom };
        _=ClientToScreen(this.Hwnd,&TopLeft);
        _=ClientToScreen(this.Hwnd,&BottomRight);

        RECT ScreenRect=new(){ left=TopLeft.x,top=TopLeft.y,right=BottomRight.x,bottom=BottomRight.y };
        _=ClipCursor(&ScreenRect);
    }

    private void RefreshClientSize(){
        RECT ClientRect;
        if(GetClientRect(this.Hwnd,&ClientRect)){
            this.ClientWidth=ClientRect.right-ClientRect.left;
            this.ClientHeight=ClientRect.bottom-ClientRect.top;
        }
    }

    private void RegisterRawInput(){
        NativeRawInputDevice*Devices=stackalloc NativeRawInputDevice[2];
        Devices[0]=new NativeRawInputDevice { UsagePage=1,Usage=2,Flags=RidevDevNotify,Target=(nint)this.Hwnd.Value };
        Devices[1]=new NativeRawInputDevice { UsagePage=1,Usage=6,Flags=RidevDevNotify,Target=(nint)this.Hwnd.Value };
        if(!NativeRegisterRawInputDevices(Devices,2,(uint)sizeof(NativeRawInputDevice))){
            var Error=Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"RegisterRawInputDevices failed with Win32 error 0x{Error:X8}.");
        }
    }

    private void HandleRawInput(nint RawInputHandle){
        if(this.IgnoreDeviceInput){
            return;
        }
        uint Size=0;
        if(NativeGetRawInputData(RawInputHandle,RidInput,null,&Size,(uint)sizeof(NativeRawInputHeader))==uint.MaxValue||Size<(uint)sizeof(NativeRawInputHeader)){ return; }
        var Buffer=stackalloc byte[(int)Size];
        if(NativeGetRawInputData(RawInputHandle,RidInput,Buffer,&Size,(uint)sizeof(NativeRawInputHeader))==uint.MaxValue){ return; }
        var Header=(NativeRawInputHeader*)Buffer;
        if(Header->Type!=0||Size<(uint)(sizeof(NativeRawInputHeader)+sizeof(NativeRawMouse))){ return; }
        var Mouse=(NativeRawMouse*)(Buffer+sizeof(NativeRawInputHeader));
        this.InputAdapter.RecordMouseDelta(Mouse->LastX,Mouse->LastY);
        var Flags=Mouse->ButtonFlags;
        this.RecordRawMouseButton(Flags,0x0001,0x0002,"Left");
        this.RecordRawMouseButton(Flags,0x0004,0x0008,"Right");
        this.RecordRawMouseButton(Flags,0x0010,0x0020,"Middle");
        this.RecordRawMouseButton(Flags,0x0040,0x0080,"X1");
        this.RecordRawMouseButton(Flags,0x0100,0x0200,"X2");
        if((Flags&0x0400)!=0){ this.InputAdapter.RecordMouseWheel((short)Mouse->ButtonData/120f); }
    }

    private void RecordRawMouseButton(ushort Flags,ushort Down,ushort Up,string Code){
        if((Flags&Down)!=0){ this.InputAdapter.RecordMouseButton(Code,true); }
        if((Flags&Up)!=0){ this.InputAdapter.RecordMouseButton(Code,false); }
    }

    private LRESULT HandleMessage(HWND Hwnd,uint Msg,WPARAM WParam,LPARAM LParam){
        switch(Msg){
            case WM_CLOSE:
                _=DestroyWindow(Hwnd);
                return 0;

            case WM_DESTROY:
                this.InputAdapter.RecordWindowDestroyed();
                this.Destroyed=true;
                this.IsClosed=true;
                return 0;

            case WM_SIZE:{
                this.IsMinimized=(uint)WParam.Value.ToUInt64()==SIZE_MINIMIZED;

                    var Lp=LParam.Value.ToInt64();
                    var Width=(int)(Lp&0xFFFF);
                    var Height=(int)((Lp >> 16)&0xFFFF);

                    this.ClientWidth=Width;
                    this.ClientHeight=Height;

                    if(!this.IsMinimized){
                        this.Resized?.Invoke(Width,Height);
                    }

                    return 0;
                }

            case WM_NCDESTROY:{
                    var Result=DefWindowProcW(Hwnd,Msg,WParam,LParam);
                    if(this.SelfHandle.IsAllocated){
                        this.SelfHandle.Free();
                    }
                    return Result;
                }

            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:{
                    var VirtualKeyCode=(int)WParam.Value.ToUInt64();
                    if(!this.IgnoreDeviceInput){
                        this.InputAdapter.RecordKey(VirtualKeyCode,true);
                    }
                    // 変換中のキーは VK_PROCESSKEY になるので、変換の操作はここに来ない。押し続けたときの繰り返しも 1 つずつ届く。
                    var EditKey=Msg==WM_SYSKEYDOWN?TextEditKey.None:VirtualKeyCode switch {
                        0x23=>TextEditKey.End,0x24=>TextEditKey.Home,0x25=>TextEditKey.Left,0x27=>TextEditKey.Right,0x2D=>TextEditKey.Insert,0x2E=>TextEditKey.Delete,
                        _=>TextEditKey.None,
                    };
                    if(EditKey!=TextEditKey.None){ this.RecordTextInput('\0',EditKey); }
                    // SYSKEYはDefWindowProcWへ渡す必要がある（Alt+F4、システムメニューなど）。通常の
                    // WM_KEYDOWNは、既定のテキスト入力やアクセラレーター動作を維持する必要がないゲームウィンドウのため、
                    // すべて処理済みとして消費する。
                    return Msg==WM_SYSKEYDOWN?DefWindowProcW(Hwnd,Msg,WParam,LParam):0;
                }

            case WM_KEYUP:
            case WM_SYSKEYUP:{
                    var VirtualKeyCode=(int)WParam.Value.ToUInt64();
                    if(!this.IgnoreDeviceInput){
                        this.InputAdapter.RecordKey(VirtualKeyCode,false);
                    }
                    return Msg==WM_SYSKEYUP?DefWindowProcW(Hwnd,Msg,WParam,LParam):0;
                }

            case WM_CHAR:
                this.RecordTextInput((char)WParam.Value.ToUInt64(),TextEditKey.None);
                return 0;

            case WM_KILLFOCUS:
                // 別ウィンドウが入力フォーカスを持っている間、キー状態は確実に追跡できない。Alt+Tab中に押したキーが復帰後も「押しっぱなし」にならないよう、
                // すべての状態をクリアする。
                // 注入されたキーは物理デバイスに属さないため、フォーカスが変わっても押下状態を維持する。
                if(!this.IgnoreDeviceInput){
                    this.InputAdapter.RecordFocusLost();
                }
                this.ApplyCapture(false);
                return DefWindowProcW(Hwnd,Msg,WParam,LParam);

            case WM_SETFOCUS:
                if(this.MouseCaptured){
                    this.ApplyCapture(true);
                }
                return DefWindowProcW(Hwnd,Msg,WParam,LParam);

            case 0x00FF:
                this.HandleRawInput(LParam.Value);
                return DefWindowProcW(Hwnd,Msg,WParam,LParam);

            case 0x00FE:
                if(WParam.Value.ToUInt64()==2){ this.InputAdapter.RecordDeviceRemoved(); }
                return DefWindowProcW(Hwnd,Msg,WParam,LParam);

            default:
                return DefWindowProcW(Hwnd,Msg,WParam,LParam);
        }
    }

    public void Dispose(){
        if(this.Disposed){
            return;
        }

        this.Disposed=true;

        this.ApplyCapture(false);
        this.MouseCaptured=false;

        if(!this.Destroyed&& this.Hwnd!=HWND.NULL){
            _=DestroyWindow(this.Hwnd);
        }

        this.Hwnd=HWND.NULL;
    }

    private static void EnsureDpiAwareness(){
        const int PerMonitorAwareV2=-4;
        _=SetProcessDpiAwarenessContext((DPI_AWARENESS_CONTEXT)(nint)PerMonitorAwareV2);
    }

    private static void EnsureClassRegistered(){
        if(ClassRegistered){
            return;
        }

        lock(RegistrationLock){
            if(ClassRegistered){
                return;
            }

            fixed(char*ClassName= Win32Window.ClassName){
                WNDCLASSEXW Wc =new(){
                    cbSize=(uint)sizeof(WNDCLASSEXW),
                    style=0,
                    lpfnWndProc=&WndProc,
                    hInstance= GetModuleHandleForCurrentProcess(),
                    hCursor= LoadCursorW(HINSTANCE.NULL, IDC_ARROW),
                    lpszClassName= ClassName,
                };

                if(RegisterClassExW(&Wc) ==0){
                    var Error= Marshal.GetLastWin32Error();
                    throw new InvalidOperationException($"RegisterClassExW failed with Win32 error 0x{Error:X8}.");
                }
            }

            ClassRegistered=true;
        }
    }

    private static HINSTANCE GetModuleHandleForCurrentProcess()=>(HINSTANCE)(void*)GetModuleHandleW(null);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRawInputDevice { public ushort UsagePage;public ushort Usage;public uint Flags;public nint Target; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRawInputHeader { public uint Type;public uint Size;public nint Device;public nint WParam; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRawMouse { public ushort Flags;public ushort ButtonFlags;public ushort ButtonData;public uint RawButtons;public int LastX;public int LastY;public uint ExtraInformation; }
    [DllImport("user32.dll",EntryPoint="RegisterRawInputDevices",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeRegisterRawInputDevices(NativeRawInputDevice*Devices,uint DeviceCount,uint StructureSize);
    [DllImport("user32.dll",EntryPoint="GetRawInputData",SetLastError=true)]
    private static extern uint NativeGetRawInputData(nint RawInput,uint Command,void*Data,uint*Size,uint HeaderSize);
    [DllImport("imm32.dll",EntryPoint="ImmAssociateContextEx")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeImmAssociateContextEx(nint Hwnd,nint Context,uint Flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCompositionForm { public uint Style;public POINT Position;public RECT Area; }
    [DllImport("imm32.dll",EntryPoint="ImmGetContext")]
    private static extern nint NativeImmGetContext(nint Hwnd);
    [DllImport("imm32.dll",EntryPoint="ImmReleaseContext")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeImmReleaseContext(nint Hwnd,nint Context);
    [DllImport("imm32.dll",EntryPoint="ImmSetCompositionWindow")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool NativeImmSetCompositionWindow(nint Context,NativeCompositionForm*Form);

    [UnmanagedCallersOnly]
    private static LRESULT WndProc(HWND Hwnd,uint Msg,WPARAM WParam,LPARAM LParam){
        if(Msg==WM_NCCREATE){
            var CreateStruct=(CREATESTRUCTW*)LParam.Value;
            var SelfHandle=(nint)CreateStruct->lpCreateParams;
            _=SetWindowLongPtrW(Hwnd,GWLP_USERDATA,SelfHandle);
            return DefWindowProcW(Hwnd,Msg,WParam,LParam);
        }

        var UserData=GetWindowLongPtrW(Hwnd,GWLP_USERDATA);
        if(UserData!=0){
            var Handle=GCHandle.FromIntPtr(UserData);
            if(Handle.Target is Win32Window Window){
                try {
                    return Window.HandleMessage(Hwnd,Msg,WParam,LParam);
                } catch(global::System.Exception CaughtFailure)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(CaughtFailure)) {
                    return 0;
                }
            }
        }

        return DefWindowProcW(Hwnd,Msg,WParam,LParam);
    }
}
