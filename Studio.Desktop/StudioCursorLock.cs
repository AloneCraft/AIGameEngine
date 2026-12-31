using System.Runtime.InteropServices;

namespace AIGameEngine.Studio;

/// <summary>
/// ドラッグ操作中にマウスカーソルを非表示にして開始位置へ戻し続け、
/// 画面端で止まらずどこまでも操作できるようにするヘルパー（Windows 専用）。
/// 所有者オブジェクトで排他管理し、解除時に必ず ShowCursor 回数を元に戻す。
/// </summary>
internal sealed class StudioCursorLock{
    private object? Owner;
    private NativePoint Anchor;
    private double Scale=1.0;
    private int HiddenSteps;
    private bool Active;

    internal bool IsActive=>this.Active;
    internal bool IsHeldBy(object Candidate)=>this.Active&&ReferenceEquals(this.Owner,Candidate);

    internal void Begin(object Owner,double RasterizationScale){
        if(this.Active&&!ReferenceEquals(this.Owner,Owner)){
            this.Restore();
        }
        this.Owner=Owner;
        this.Scale=RasterizationScale>0&&double.IsFinite(RasterizationScale)?RasterizationScale:1.0;
        if(!OperatingSystem.IsWindows()){return;}
        if(this.Active){return;}
        if(!GetCursorPos(out var Pt)){return;}
        this.Anchor=Pt;
        this.Active=true;
        this.HiddenSteps=0;
        for(var Step=0;Step<16;Step++){
            var Count=ShowCursor(false);
            this.HiddenSteps++;
            if(Count<0){break;}
        }
    }

    /// <summary>開始位置からの相対移動量（論理 DIP）を返し、カーソルを開始位置へ戻す。</summary>
    internal (float Dx,float Dy,bool UsedLock) ConsumeDelta(object Owner){
        if(!this.IsHeldBy(Owner)||!OperatingSystem.IsWindows()){return (0,0,false);}
        if(!GetCursorPos(out var Now)){return (0,0,false);}
        var RawX=Now.X-this.Anchor.X;
        var RawY=Now.Y-this.Anchor.Y;
        if(RawX==0&&RawY==0){return (0,0,true);}
        _=SetCursorPos(this.Anchor.X,this.Anchor.Y);
        return ((float)(RawX/this.Scale),(float)(RawY/this.Scale),true);
    }

    internal void End(object Owner){
        if(!ReferenceEquals(this.Owner,Owner)){return;}
        this.Restore();
    }

    internal void EndAll()=>this.Restore();

    private void Restore(){
        this.Owner=null;
        if(!this.Active){return;}
        this.Active=false;
        if(!OperatingSystem.IsWindows()){
            this.HiddenSteps=0;
            return;
        }
        _=SetCursorPos(this.Anchor.X,this.Anchor.Y);
        while(this.HiddenSteps>0){
            this.HiddenSteps--;
            _=ShowCursor(true);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint{
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint Point);

    [DllImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int X,int Y);

    [DllImport("user32.dll")]
    private static extern int ShowCursor([MarshalAs(UnmanagedType.Bool)] bool Show);
}
