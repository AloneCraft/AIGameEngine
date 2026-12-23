using System.Collections.Concurrent;
using System.Diagnostics;
using CSharpGameEngine.Core;
using CSharpGameEngine.Input;
using CursorPoint=CSharpGameEngine.Input.Pointer;

namespace CSharpGameEngine.Runtime.Windows;

internal sealed class PortableInput {
    private readonly ConcurrentQueue<(InputEvent? Event,CursorPoint? Position)> Pending=new();
    private static readonly InputDeviceId Keyboard=new(StableId.Parse("e7054d75-5021-442b-9caa-ba08bfc47134"));
    private static readonly InputDeviceId Pointer=new(StableId.Parse("c0419c13-d89b-4fb1-95d9-3b9ebb05c081"));
    private static readonly InputDeviceId Stick=new(StableId.Parse("18b25662-43cd-4e04-8327-3801500f28e1"));
    private long Sequence;
    private float Aspect;
    internal float AspectRatio=>Volatile.Read(ref this.Aspect);
    internal CursorPoint Cursor { get;private set; }
    private CursorPoint LatestPosition;

    internal void Resize(int Width,int Height){
        Volatile.Write(ref this.SurfaceWidth,Width);
        Volatile.Write(ref this.SurfaceHeight,Height);
        Volatile.Write(ref this.Aspect,Width>0&&Height>0?Width/(float)Height:0);
    }
    private int SurfaceWidth,SurfaceHeight;
    /// <summary>指す位置の割合の元になる、画面の大きさ。</summary>
    internal (int Width,int Height)Surface=>(Volatile.Read(ref this.SurfaceWidth),Volatile.Read(ref this.SurfaceHeight));
    internal void Point(float X,float Y,bool Inside,bool? Down=null){
        var Event=Down is bool Pressed
            ?CreateEvent(Pointer,new(InputDeviceKind.Mouse,"Left"),Pressed?InputEventKind.Pressed:InputEventKind.Released,
                Pressed?InputValue.Pressed:InputValue.Zero)
            :null;
        this.Pending.Enqueue((Event,new CursorPoint(X,Y,Inside)));
    }
    private InputEvent CreateEvent(InputDeviceId Device,InputControl Control,InputEventKind Kind,InputValue Value)=>
        new(new(Stopwatch.GetTimestamp()),WindowId.Primary,Device,(ulong)Interlocked.Increment(ref this.Sequence),Control,Kind,Value);
    private void Enqueue(InputDeviceId Device,InputControl Control,InputEventKind Kind,InputValue Value)=>
        this.Pending.Enqueue((CreateEvent(Device,Control,Kind,Value),null));
    internal void Key(int Key,bool Down)=>Enqueue(Keyboard,new(InputDeviceKind.Keyboard,InputControls.KeyCode(Key)),Down?InputEventKind.Pressed:InputEventKind.Released,Down?InputValue.Pressed:InputValue.Zero);
    internal void Look(float X,float Y)=>Enqueue(Pointer,new(InputDeviceKind.Mouse,"Delta",InputControlKind.RelativeAxis2D),InputEventKind.ValueChanged,new(X,Y));
    internal void Move(float X,float Y){
        Enqueue(Stick,InputControls.GamepadLeftStick,InputEventKind.ValueChanged,new(X,Y));
        Enqueue(Stick,InputControls.GamepadLeftX,InputEventKind.ValueChanged,new(X,0));
        Enqueue(Stick,InputControls.GamepadLeftY,InputEventKind.ValueChanged,new(Y,0));
    }
    internal IEnumerable<InputEvent> Drain(){
        CursorPoint? ButtonPosition=null;
        while(this.Pending.TryDequeue(out var Update)){
            if(Update.Position is { } Position){
                this.LatestPosition=Position;
                if(Update.Event!=null){ButtonPosition=Position;}
            }
            if(Update.Event is { } Event){yield return Event;}
        }
        // Keep the location of the click until the next frame, even if a later hover was already queued.
        this.Cursor=ButtonPosition??this.LatestPosition;
    }
}
