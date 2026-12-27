using System.Numerics;
using System.Runtime.InteropServices;
namespace CSharpGameEngine.Platform.Windows;
/// <summary>正規化されたXInputコントローラー1台分の状態。スティックとトリガーは[-1, 1]／[0, 1]、Yは上向き。</summary>
public readonly record struct GamepadSnapshot(bool Connected,ushort Buttons,float LeftTrigger,float RightTrigger,Vector2 LeftStick,Vector2 RightStick);
/// <summary>
/// 最初のXInputコントローラーをポーリングする（ADR-0067）。Unreal Enhanced Inputと同様、デッドゾーン処理は入力バインディング側に任せる。
/// xinput1_4.dllがない場合は未接続として読み取る。
/// </summary>
public static partial class XInputGamepad {
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeGamepad {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLeftX;
        public short ThumbLeftY;
        public short ThumbRightX;
        public short ThumbRightY;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeState {
        public uint PacketNumber;
        public NativeGamepad Gamepad;
    }
    [LibraryImport("xinput1_4.dll",EntryPoint="XInputGetState")]
    private static partial uint GetState(uint UserIndex,out NativeState State);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeVibration {
        public ushort LeftMotor;
        public ushort RightMotor;
    }
    [LibraryImport("xinput1_4.dll",EntryPoint="XInputSetState")]
    private static partial uint SetState(uint UserIndex,ref NativeVibration Vibration);
    private static bool Unavailable;
    /// <summary>振動の強さ（0 から 1）を送る。左のモーターが大きくゆっくり、右が細かい振動。接続されていなければ false。</summary>
    public static bool SetVibration(float Low,float High,uint UserIndex=0){
        if(Unavailable){
            return false;
        }
        var Vibration=new NativeVibration{LeftMotor=Motor(Low),RightMotor=Motor(High)};
        try {
            return SetState(UserIndex,ref Vibration)==0;
        }
        catch(DllNotFoundException){
            Unavailable=true;
            return false;
        }
    }
    private static ushort Motor(float Value)=>(ushort)(float.IsFinite(Value)?Math.Clamp(Value,0f,1f)*ushort.MaxValue:0f);
    public static GamepadSnapshot Poll(uint UserIndex=0){
        if(Unavailable){
            return default;
        }
        try {
            if(GetState(UserIndex,out var State)!=0){
                return default;
            }
            var Pad=State.Gamepad;
            return new GamepadSnapshot(true,Pad.Buttons,Pad.LeftTrigger/255f,Pad.RightTrigger/255f,
                new Vector2(Axis(Pad.ThumbLeftX),Axis(Pad.ThumbLeftY)),new Vector2(Axis(Pad.ThumbRightX),Axis(Pad.ThumbRightY)));
        }
        catch(DllNotFoundException){
            Unavailable=true;
            return default;
        }
    }
    private static float Axis(short Value)=>Math.Clamp(Value/32767f,-1f,1f);
}
