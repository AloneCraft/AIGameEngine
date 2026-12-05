using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Core;
using CursorPoint=AIGameEngine.Engine.Core.Pointer;
namespace AIGameEngine.Runtime.Portable;
internal sealed class PortableInput{
    private readonly ConcurrentQueue<(InputEvent?Event,CursorPoint?Position)>Pending=new();
    private static readonly InputDeviceId Keyboard=new(StableId.Parse("e7054d75-5021-442b-9caa-ba08bfc47134"));
    private static readonly InputDeviceId Pointer=new(StableId.Parse("c0419c13-d89b-4fb1-95d9-3b9ebb05c081"));
    private static readonly InputDeviceId Stick=new(StableId.Parse("18b25662-43cd-4e04-8327-3801500f28e1"));
    private static readonly InputDeviceId PhysicalPad=new(StableId.Parse("85936fdb-eb66-4c5f-baeb-4a7e14cbc5a6"));
    private static readonly(int Index,string Code)[]StandardButtons=[
        (0,"Gamepad_FaceButton_Bottom"),(1,"Gamepad_FaceButton_Right"),(2,"Gamepad_FaceButton_Left"),(3,"Gamepad_FaceButton_Top"),
        (4,"Gamepad_LeftShoulder"),(5,"Gamepad_RightShoulder"),(8,"Gamepad_Special_Left"),(9,"Gamepad_Special_Right"),
    ];
    private int PadButtons;
    private Vector2 PadLeft,PadRight,PadTriggers;
    private long Sequence;
    private float Aspect;
    internal float AspectRatio=>Volatile.Read(ref this.Aspect);
    internal CursorPoint Cursor{get;private set;}
    private CursorPoint LatestPosition;
    internal void Resize(int Width,int Height){
        float 選んだ値;
        if(Width>0&&Height>0){
            選んだ値=Width/(float)Height;
        }else{
            選んだ値=0;
        }
        Volatile.Write(ref this.Aspect,選んだ値);
    }
    internal void Point(float X,float Y,bool Inside,bool?Down=null){
        InputEvent?Event;
        if(Down is bool Pressed){
            InputEventKind 選んだ値;
            if(Pressed){
                選んだ値=InputEventKind.Pressed;
            }else{
                選んだ値=InputEventKind.Released;
            }
            var 押した値=InputValue.Zero;
            if(Pressed){
                押した値=InputValue.Pressed;
            }
            Event=CreateEvent(Pointer,new(InputDeviceKind.Mouse,"Left"),選んだ値,
                押した値);
        }else{
            Event=null;
        }
        this.Pending.Enqueue((Event,new CursorPoint(X,Y,Inside)));
    }
    private InputEvent CreateEvent(InputDeviceId Device,InputControl Control,InputEventKind Kind,InputValue Value)=>
        new(new(Stopwatch.GetTimestamp()),WindowId.Primary,Device,(ulong)Interlocked.Increment(ref this.Sequence),Control,Kind,Value);
    private void Enqueue(InputDeviceId Device,InputControl Control,InputEventKind Kind,InputValue Value)=>
        this.Pending.Enqueue((CreateEvent(Device,Control,Kind,Value),null));
    internal void Key(int Key,bool Down){
        InputEventKind 選んだ値2;
        if(Down){
            選んだ値2=InputEventKind.Pressed;
        }else{
            選んだ値2=InputEventKind.Released;
        }
        var キーの値=InputValue.Zero;
        if(Down){
            キーの値=InputValue.Pressed;
        }
        Enqueue(Keyboard,new(InputDeviceKind.Keyboard,InputControls.KeyCode(Key)),選んだ値2,キーの値);
    }
    internal void Look(float X,float Y)=>Enqueue(Pointer,new(InputDeviceKind.Mouse,"Delta",InputControlKind.RelativeAxis2D),InputEventKind.ValueChanged,new(X,Y));
    internal void Move(float X,float Y){
        Enqueue(Stick,InputControls.GamepadLeftStick,InputEventKind.ValueChanged,new(X,Y));
        Enqueue(Stick,InputControls.GamepadLeftX,InputEventKind.ValueChanged,new(X,0));
        Enqueue(Stick,InputControls.GamepadLeftY,InputEventKind.ValueChanged,new(Y,0));
    }
    internal void Gamepad(int Buttons,float LeftX,float LeftY,float RightX,float RightY,float LeftTrigger,float RightTrigger){
        var Changed=Buttons^this.PadButtons;
        foreach(var(Index,Code)in StandardButtons){
            var Bit=1<<Index;
            if((Changed&Bit)==0){continue;}
            var Pressed=(Buttons&Bit)!=0;
            InputEventKind 選んだ値3;
            if(Pressed){
                選んだ値3=InputEventKind.Pressed;
            }else{
                選んだ値3=InputEventKind.Released;
            }
            var ボタンの値=InputValue.Zero;
            if(Pressed){
                ボタンの値=InputValue.Pressed;
            }
            this.Enqueue(PhysicalPad,new(InputDeviceKind.Gamepad,Code),選んだ値3,
                ボタンの値);
        }
        this.PadButtons=Buttons;
        this.RecordStick(ref this.PadLeft,new(LeftX,LeftY),InputControls.GamepadLeftStick,InputControls.GamepadLeftX,InputControls.GamepadLeftY);
        this.RecordStick(ref this.PadRight,new(RightX,RightY),InputControls.GamepadRightStick,InputControls.GamepadRightX,InputControls.GamepadRightY);
        this.RecordAxis(InputControls.GamepadLeftTrigger,this.PadTriggers.X,LeftTrigger);
        this.RecordAxis(InputControls.GamepadRightTrigger,this.PadTriggers.Y,RightTrigger);
        this.PadTriggers=new(LeftTrigger,RightTrigger);
    }
    private void RecordStick(ref Vector2 Previous,Vector2 Next,InputControl StickControl,InputControl X,InputControl Y){
        if(Previous==Next){return;}
        this.Enqueue(PhysicalPad,StickControl,InputEventKind.ValueChanged,new(Next.X,Next.Y));
        this.RecordAxis(X,Previous.X,Next.X);
        this.RecordAxis(Y,Previous.Y,Next.Y);
        Previous=Next;
    }
    private void RecordAxis(InputControl Control,float Previous,float Next){
        if(Previous!=Next){this.Enqueue(PhysicalPad,Control,InputEventKind.ValueChanged,new(Next,0));}
    }
    internal IEnumerable<InputEvent>Drain(){
        CursorPoint?ButtonPosition=null;
        while(this.Pending.TryDequeue(out var Update)){
            if(Update.Position is{}Position){
                this.LatestPosition=Position;
                if(Update.Event!=null){ButtonPosition=Position;}
            }
            if(Update.Event is{}Event){yield return Event;}
        }
        // Keep the location of the click until the next frame, even if a later hover was already queued.
        this.Cursor=ButtonPosition??this.LatestPosition;
    }
}
