using AIGameEngine.Contracts;
using AIGameEngine.Engine.Core;
using AIGameEngine.Generated;
using AIGameEngine.Runtime.Input;
namespace AIGameEngine.Tests;
using AIGameEngine.Runtime;
[InputActions]
public partial struct GameplayInputProbe{
    [Keys(Key.F7)]public Button Use;
}
[InputActions(Priority=10,InitiallyActive=false)]
public partial struct MenuInputProbe{
    [Keys(Key.F7)]public Button Confirm;
}
public sealed class InputBindingSettings{
    [Fact,Trait("Category","Unit")]public void BindingSettingsRestoreTheAssignedKeyAndKeepThePreviousMapAfterFailure(){
        var Default=GeneratedInputActions.CreateServer();
        var Original=GameplayInputProbe.CreateContext();
        var Action=Assert.Single(Original.Bindings);
        var Remapped=Action.Control with{Code="F8"};
        Assert.True(Default.TryRebind(Original.Id,Action.ActionId,Remapped,out var Error),Error);
        var Settings=Runtime.Input.InputBindingSettings.Save(Default);
        var Reader=new MessagePack.MessagePackReader(Settings.AsMemory());
        Assert.Equal(2,Reader.ReadArrayHeader());
        Assert.Equal(1,Reader.ReadInt32());
        var Fresh=GeneratedInputActions.CreateServer();
        Assert.True(Runtime.Input.InputBindingSettings.TryLoad(Fresh,Settings,out Error),Error);
        Assert.Equal(Settings,Runtime.Input.InputBindingSettings.Save(Fresh));
        var Press=new InputEvent(new(1),WindowId.Primary,new InputDeviceId(StableId.New()),0,Remapped,InputEventKind.Pressed,InputValue.Pressed);
        Fresh.ProcessEvents([Press]);
        Assert.Equal(Action.ActionId,Assert.Single(Fresh.CurrentFrame).ActionId);
        Assert.Equal(InputValue.Pressed,Fresh.ReadValue(Action.ActionId));
        Assert.False(Runtime.Input.InputBindingSettings.TryLoad(Fresh,Settings.AsMemory(0,Settings.Length-1),out _));
        Assert.False(Fresh.TryApplyBindingOverrides([
            new(Original.Id,Action.ActionId,Action.Control),new(new InputContextId(StableId.New()),Action.ActionId,Remapped),
        ],out _));
        Assert.Equal(Settings,Runtime.Input.InputBindingSettings.Save(Fresh));
        Assert.Equal(InputValue.Pressed,Fresh.ReadValue(Action.ActionId));
        Assert.True(Runtime.Input.InputBindingSettings.TryLoad(Fresh,Runtime.Input.InputBindingSettings.Save(GeneratedInputActions.CreateServer()),out Error),Error);
        Assert.Empty(Fresh.GetBindingOverrides());
        Assert.Equal(InputReleaseReason.Rebound,Fresh.CurrentFrame.Last().ReleaseReason);
        Fresh.ProcessEvents([Press with{Timestamp=new(2),Control=Action.Control}]);
        Assert.Equal(Action.ActionId,Assert.Single(Fresh.CurrentFrame).ActionId);
    }
    [Fact,Trait("Category","Unit")]public void WorldContextTakesPriorityAndReturnsToGeneratedDefaultsWhenRemoved(){
        var Server=GeneratedInputActions.CreateServer();
        var Gameplay=GameplayInputProbe.CreateContext();
        var Menu=MenuInputProbe.CreateContext();
        var Action=Assert.Single(Gameplay.Bindings);
        var MenuAction=Assert.Single(Menu.Bindings);
        var Keyboard=new InputDeviceId(StableId.New());
        Assert.False(Menu.InitiallyActive);
        Assert.Equal(10,Menu.Priority);
        var Press=new InputEvent(new(1),WindowId.Primary,Keyboard,0,Action.Control,InputEventKind.Pressed,InputValue.Pressed);
        Server.ProcessEvents([Press]);
        Assert.Equal(Action.ActionId,Assert.Single(Server.CurrentFrame).ActionId);
        Assert.Equal(InputValue.Pressed,Server.ReadValue(Action.ActionId));
        Server.StageWorldContext(Menu.Name,true);
        Server.StageWorldContext(Menu.Name,false);
        Server.ProcessEvents([]);
        var Cancel=Assert.Single(Server.CurrentFrame);
        Assert.Equal(Action.ActionId,Cancel.ActionId);
        Assert.Equal(InputActionPhase.Canceled,Cancel.Phase);
        Assert.Equal(InputReleaseReason.ContextChanged,Cancel.ReleaseReason);
        Assert.Equal(InputValue.Zero,Server.ReadValue(Action.ActionId));
        Assert.Equal(InputValue.Pressed,Server.ReadValue(MenuAction.ActionId));
        Server.StageWorldContext(Menu.Name,true);
        Server.ProcessEvents([Press with{Timestamp=new(2),Kind=InputEventKind.Released,Value=InputValue.Zero},Press with{Timestamp=new(3)}]);
        Assert.Equal(MenuAction.ActionId,Assert.Single(Server.CurrentFrame).ActionId);
        Server.ProcessEvents([]);
        Assert.Equal(MenuAction.ActionId,Assert.Single(Server.CurrentFrame).ActionId);
        Assert.Equal(InputValue.Zero,Server.ReadValue(MenuAction.ActionId));
        Assert.Equal(InputValue.Pressed,Server.ReadValue(Action.ActionId));
    }
}
