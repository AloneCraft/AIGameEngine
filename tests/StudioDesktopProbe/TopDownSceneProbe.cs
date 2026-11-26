using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Studio;
using CSharpGameEngine.Contracts;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;

internal sealed class TopDownSceneProbe(WorkspaceOptions Options):Application {
    private Window? Window;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{await Check(Page);}
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private async Task Check(StudioPage Page){
        CheckGizmo();
        T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(string Name)=>((IInvokeProvider)new ButtonAutomationPeer(Find<Button>(Name))).Invoke();
        Find<CheckBox>("Audio").IsChecked=false;
        const string Scene="Scenes/Lvl_TopDown.json";
        const string Game="TopDown UI";
        var Workspace=Options.Open();
        var Before=Workspace.Read(Game,Scene);
        var Existing=SceneEditing.Outline(Before).Select(Node=>Node.Id).ToHashSet();
        if(Find<ListView>("Files").SelectedItem as string!=Scene){throw new InvalidDataException("TopDown のレベルを開けませんでした。");}
        Click("AddFloorButton");
        await Task.Yield();
        var Collider=Find<Button>("AddBoxColliderButton");
        if(Find<TextBlock>("EntityTitle").Text!="Floor"||!Collider.IsEnabled){throw new InvalidDataException("追加した床が選択されませんでした。");}
        Click("AddBoxColliderButton");
        await Task.Yield();
        if(Collider.IsEnabled||Workspace.Read(Game,Scene)!=Before){throw new InvalidDataException("Collider の追加、または保存前の保護に失敗しました。");}
        Click("SaveButton");
        await Task.Yield();
        var After=Workspace.Read(Game,Scene);
        var Floor=SceneEditing.Outline(After).Single(Node=>!Existing.Contains(Node.Id));
        if(SceneEditing.Inspect(After,Floor.Id)["components"]!.AsArray().Count!=3){
            throw new InvalidDataException("床と Collider がシーンに保存されませんでした。");
        }
        Console.WriteLine("Studio で TopDown の起動レベル選択、床・Collider の追加、保存を確認しました。");
    }

    private static void CheckGizmo(){
        const string PreciseAxis="0.000000000123456789123456789";
        var Doc=new Document("Scenes/Gizmo.json",
            """{"root":{"id":"box","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{"Position":{"R":0,"U":""" +
            PreciseAxis + ""","F":3}}}]}}""","baseline");
        var Camera=new RenderPreviewCamera{Position=[0,2,-6],FovYRadians=2*MathF.Atan(.5f),NearZ=.04f};
        foreach(var Mode in new[]{"Position","Rotation","Scale"}){
            var Gizmo=new SceneGizmo(Doc,new DrawingSize(800,600),Camera){Mode=Mode};
            Gizmo.Select("box");
            var Axis=Gizmo.ScreenAxis(0)??throw new InvalidDataException("軸を表示できません。");
            var Mid=(Axis.A+Axis.B)*.5f;
            var Start=new DrawingPoint((int)Mid.X,(int)Mid.Y);
            if(!Gizmo.TryBeginAxis(Start)){throw new InvalidDataException("移動軸が選ばれません。");}
            var Edit=Gizmo.PointerUp(new DrawingPoint(Start.X+24,Start.Y))
                ??throw new InvalidDataException("ドラッグの結果がありません。");
            var Updated=SceneEditing.SetTransform(Doc,Edit.Id,Edit.Member,Edit.Value);
            var Members=SceneEditing.Inspect(Doc with{Text=Updated},"box")["components"]![0]!["members"]!;
            if(Edit.Member!=Mode||Members[Mode]==null||Members["Position"]!["U"]!.ToJsonString()!=PreciseAxis){
                throw new InvalidDataException("Transform の変更と未操作軸の精度を維持できませんでした。");
            }
        }
        Console.WriteLine("ギズモによる移動・回転・拡縮と、未操作の軸の精度維持を確認しました。");
    }
}
