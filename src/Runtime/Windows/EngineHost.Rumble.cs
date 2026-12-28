#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
using CSharpGameEngine.Platform.Windows;
#endif
using CSharpGameEngine.Entities;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>画面の更新ごとに 1 回、振動の時間を進めて装置へ送る。ゲームが出した振動は、遅くとも次の更新で届く。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct RumbleSync:IWorldSystem{
    public void Update(EngineHost Host,ref State State){
        Host.FlushRumble(Math.Clamp(State.FrameDeltaSeconds,0f,0.25f));
    }
}

public sealed partial class EngineHost{
    private Rumble?RumbleStorage;
    /// <summary>ゲームパッドの振動の入口。</summary>
    public Rumble Rumble=>this.RumbleStorage??=new Rumble();

    /// <summary>振動の時間を進め、強さが変わったら装置へ送る。</summary>
    internal void FlushRumble(float DeltaSeconds){
        if(this.RumbleStorage is not {} Service||!Service.Advance(DeltaSeconds,out var Levels)){return;}
#if !CGE_PLATFORM_ANDROID && !CGE_PLATFORM_BROWSER
        // 自動操作の間は、入力と同じく装置に触れない。
        if(this.Window is not null&&this.Automation is null){XInputGamepad.SetVibration(Levels.Low,Levels.High);}
#endif
    }
    /// <summary>終了する時に、震えたまま残さない。</summary>
    private void StopRumble(){
        if(this.RumbleStorage is null){return;}
        this.RumbleStorage.Stop();
        this.FlushRumble(0f);
    }
}
