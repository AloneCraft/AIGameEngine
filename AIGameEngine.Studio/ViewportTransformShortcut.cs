using AIGameEngine.Contracts;
using AIGameEngine.Engine.Core;
using Windows.System;

namespace AIGameEngine.Studio;

internal sealed class ViewportTransformShortcut {
    private static readonly StableId Scope=StableId.Parse("833f7f89-c69c-4a75-8c3a-104ae539fd25");
    private static readonly InputContextId Context=new(StableId.FromName(Scope,"SceneTransform"));
    private static readonly InputDeviceId Keyboard=new(StableId.FromName(Scope,"Keyboard"));
    private static readonly (VirtualKey Key,string Mode,string Label,InputActionId Action)[] Commands=[
        (VirtualKey.W,"Position","移動",new(StableId.FromName(Scope,"Translate"))),
        (VirtualKey.E,"Rotation","回転",new(StableId.FromName(Scope,"Rotate"))),
        (VirtualKey.R,"Scale","拡縮",new(StableId.FromName(Scope,"Scale"))),
    ];
    private readonly InputServer Server=new(new InputActionMap([
        new InputContext(Context,"Scene transform",1,Commands.Select(Command=>new InputBinding(Command.Action,Control(Command.Key))).ToArray()),
    ]));

    internal ViewportTransformShortcut()=>this.Server.SetContextActive(Context,true,default);

    private static InputControl Control(VirtualKey Key)=>new(InputDeviceKind.Keyboard,Key.ToString());

    internal (string Mode,string Label)? Resolve(VirtualKey Key){
        if(!Commands.Any(Command=>Command.Key==Key)){return null;}
        var Press=new InputEvent(default,WindowId.Primary,Keyboard,0,Control(Key),InputEventKind.Pressed,InputValue.Pressed);
        this.Server.ProcessEvents([Press,Press with {Sequence=1,Kind=InputEventKind.Released,Value=InputValue.Zero}]);
        foreach(var Action in this.Server.CurrentFrame){
            if(Action.Phase!=InputActionPhase.Started){continue;}
            var Command=Commands.Single(Command=>Command.Action==Action.ActionId);
            return (Command.Mode,Command.Label);
        }
        return null;
    }
}
