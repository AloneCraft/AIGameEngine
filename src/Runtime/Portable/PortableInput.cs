using System.Collections.Concurrent;
using System.Diagnostics;
using CSharpGameEngine.Core;
using CSharpGameEngine.Input;
using CursorPoint=CSharpGameEngine.Input.Pointer;

namespace CSharpGameEngine.Runtime.Windows;

internal sealed class PortableInput {
    private readonly ConcurrentQueue<(InputEvent? Event,CursorPoint? Position,bool? Down,bool IsFinger)> Pending=new();
    private static readonly InputDeviceId Keyboard=new(StableId.Parse("e7054d75-5021-442b-9caa-ba08bfc47134"));
    private static readonly InputDeviceId Pointer=new(StableId.Parse("c0419c13-d89b-4fb1-95d9-3b9ebb05c081"));
    private static readonly InputDeviceId Stick=new(StableId.Parse("18b25662-43cd-4e04-8327-3801500f28e1"));
    private long Sequence;
    private float Aspect;
    internal float AspectRatio=>Volatile.Read(ref this.Aspect);
    internal CursorPoint Cursor { get;private set; }
    private CursorPoint LatestPosition;

    /// <summary>指で押す場所の、縦と横の長さの下限。1 は 160 分の 1 インチなので、約 7 mm になる。</summary>
    private const float FingerLength=44f;
    private float Density=1f;
    /// <param name="Density">160 分の 1 インチが何画素になるか。</param>
    internal void Resize(int Width,int Height,float Density=1f){
        Volatile.Write(ref this.Density,Density);
        Volatile.Write(ref this.SurfaceWidth,Width);
        Volatile.Write(ref this.SurfaceHeight,Height);
        Volatile.Write(ref this.Aspect,Width>0&&Height>0?Width/(float)Height:0);
    }
    private int SurfaceWidth,SurfaceHeight;
    /// <summary>指す位置の割合の元になる、画面の大きさ。</summary>
    internal (int Width,int Height)Surface=>(Volatile.Read(ref this.SurfaceWidth),Volatile.Read(ref this.SurfaceHeight));
    /// <summary>最後に場所を知らせたのが指か。</summary>
    internal bool IsFinger { get;private set; }
    /// <summary>指で操作していて、今は触れていない。指を離すと、指す場所が無くなる。</summary>
    internal bool IsLifted { get;private set; }
    /// <summary>指で押す場所の長さの下限。画面の画素の数。指でなければ 0。</summary>
    internal float FingerReach{
        get{
            if(!this.IsFinger){ return 0f; }
            return FingerLength*Volatile.Read(ref this.Density);
        }
    }
    private volatile bool IsHeld;
    /// <summary>ゲームを止める画面が開いている間は true。指の動きを、移動と見回しに使わない。</summary>
    internal bool IsHeldByScreen{ set=>this.IsHeld=value; }
    internal void Point(float X,float Y,bool Inside,bool? Down=null,bool IsFinger=false){
        var Event=Down is bool Pressed
            ?CreateEvent(Pointer,new(InputDeviceKind.Mouse,"Left"),Pressed?InputEventKind.Pressed:InputEventKind.Released,
                Pressed?InputValue.Pressed:InputValue.Zero)
            :null;
        this.Pending.Enqueue((Event,new CursorPoint(X,Y,Inside),Down,IsFinger));
    }
    private InputEvent CreateEvent(InputDeviceId Device,InputControl Control,InputEventKind Kind,InputValue Value)=>
        new(new(Stopwatch.GetTimestamp()),WindowId.Primary,Device,(ulong)Interlocked.Increment(ref this.Sequence),Control,Kind,Value);
    private void Enqueue(InputDeviceId Device,InputControl Control,InputEventKind Kind,InputValue Value)=>
        this.Pending.Enqueue((CreateEvent(Device,Control,Kind,Value),null,null,false));
    internal void Key(int Key,bool Down)=>Enqueue(Keyboard,new(InputDeviceKind.Keyboard,InputControls.KeyCode(Key)),Down?InputEventKind.Pressed:InputEventKind.Released,Down?InputValue.Pressed:InputValue.Zero);
    internal void Look(float X,float Y){
        if(this.IsHeld){ return; }
        Enqueue(Pointer,new(InputDeviceKind.Mouse,"Delta",InputControlKind.RelativeAxis2D),InputEventKind.ValueChanged,new(X,Y));
    }
    internal void Move(float X,float Y){
        if(this.IsHeld){ (X,Y)=(0f,0f); }
        Enqueue(Stick,InputControls.GamepadLeftStick,InputEventKind.ValueChanged,new(X,Y));
        Enqueue(Stick,InputControls.GamepadLeftX,InputEventKind.ValueChanged,new(X,0));
        Enqueue(Stick,InputControls.GamepadLeftY,InputEventKind.ValueChanged,new(Y,0));
    }
    internal IEnumerable<InputEvent> Drain(){
        CursorPoint? ButtonPosition=null;
        var HasPressed=false;
        while(this.Pending.TryPeek(out var Update)){
            // 遅いフレームの間に押して離した時は、離した事を次のフレームに回す。一緒に渡すと、押した事が消える。
            if(HasPressed&&Update.Down==false){ break; }
            _=this.Pending.TryDequeue(out _);
            if(Update.Position is { } Position){
                this.IsFinger=Update.IsFinger;
                if(!Update.IsFinger||Update.Down==true){ this.IsLifted=false; }
                if(Update.IsFinger&&Update.Down==false){ this.IsLifted=true; }
                HasPressed|=Update.Down==true;
                this.LatestPosition=Position;
                if(Update.Event!=null){ButtonPosition=Position;}
            }
            if(Update.Event is { } Event){yield return Event;}
        }
        // Keep the location of the click until the next frame, even if a later hover was already queued.
        this.Cursor=ButtonPosition??this.LatestPosition;
    }
}
