using AIGameEngine.Contracts;
using AIGameEngine.Engine.Core;
using AIGameEngine.Runtime.Portable;
namespace AIGameEngine.Studio.Probe;
internal static class PortableInputProbe{
    internal static void Run(){
        var Context=new InputContextId(StableId.Parse("8fd88902-1bd7-4b35-8351-935ea96a09fa"));
        var Action=new InputActionId(StableId.Parse("5a003457-85c7-42ed-9f0e-595daae12763"));
        var Server=new InputServer(new([new(Context,"TopDown",0,[new(Action,new(InputDeviceKind.Mouse,"Left"))])]));
        Server.SetContextActive(Context,true,default);
        var Input=new PortableInput();
        var Other=new PortableInput();
        Input.Resize(800,600);
        Other.Resize(1280,720);
        Other.Point(.1f,.9f,true,true);
        Input.Point(.2f,.3f,true,true);
        Input.Point(.35f,.45f,true,false);
        Input.Point(.7f,.8f,true);
        Server.ProcessEvents(Input.Drain());
        if(!Server.CurrentFrame.Select(E=>E.Phase).SequenceEqual([InputActionPhase.Started,InputActionPhase.Canceled])){
            throw new InvalidDataException("同じフレームの押下と解放が入力アクションに届きません。");
        }
        if(Input.Cursor.X!=.35f||Input.Cursor.Y!=.45f||!Input.Cursor.Inside){
            throw new InvalidDataException("クリックの解放位置が後続のホバーで上書きされました。");
        }
        Server.ProcessEvents(Input.Drain());
        if(Input.Cursor.X!=.7f||Input.Cursor.Y!=.8f||Input.AspectRatio!=800f/600){
            throw new InvalidDataException("クリック後のポインター位置または画面比率が一致しません。");
        }
        Input.Point(.2f,.3f,true,true);
        Input.Point(0,0,false,false);
        Input.Point(.7f,.8f,true);
        Server.ProcessEvents(Input.Drain());
        if(Input.Cursor.Inside){throw new InvalidDataException("キャンセル済みのクリックが領域内として扱われました。");}
        if(Other.Drain().Count()!=1||Other.Cursor.X!=.1f||Other.Cursor.Y!=.9f||Other.AspectRatio!=1280f/720){
            throw new InvalidDataException("別セッションの入力が変化しました。");
        }
        Console.WriteLine("TopDown の短押し、解放位置、後続のホバー、キャンセルと別セッションの入力分離を確認しました。");
    }
}
