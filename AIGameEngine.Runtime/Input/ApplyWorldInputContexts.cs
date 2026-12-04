using AIGameEngine.Entities;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Input;

[SystemPhase(SystemPhase.FrameInput)]
[RunsBefore(typeof(Window))]
internal struct ApplyWorldInputContexts:ISystem {
    public void Update(in Components.Input.InputContext Context,EngineHost Host){
        if(!string.IsNullOrWhiteSpace(Context.Name)){
            Host.Input.StageWorldContext(Context.Name,Context.Active);
        }
    }
}
