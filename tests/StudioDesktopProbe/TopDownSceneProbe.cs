using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Studio;
using CSharpGameEngine.Contracts;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using DrawingPoint=AIGameEngine.Editor.ViewportPoint;
using DrawingSize=AIGameEngine.Editor.ViewportSize;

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

    /// <summary>親も物も回っているときに、つかんだ場所がポインターに付いてくること。回転は、見えている輪の軸で回ること。</summary>
    private static void CheckTurned(){
        static string Turn(double R,double U,double F)=>FormattableString.Invariant($$$"""{"EulerRuf":{"R":{{{R}}},"U":{{{U}}},"F":{{{F}}}}}""");
        static string Node(string Id,string Position,string Rotation,string Scale,string Children)=>
            $$$"""{"id":"{{{Id}}}","components":[{"type":"CSharpGameEngine.Entities.Transform","members":{"Position":{{{Position}}},"Rotation":{{{Rotation}}},"Scale":{{{Scale}}}}}],"children":[{{{Children}}}]}""";
        var Inner=Node("box","""{"R":1,"U":0,"F":0}""",Turn(.05,.1,.02),"""{"R":2,"U":1,"F":1}""","");
        var Doc=new Document("Scenes/Turned.json","{\"root\":"+Node("base","""{"R":0,"U":0,"F":2}""",Turn(0,.2,0),"""{"R":2,"U":2,"F":2}""",Inner)+"}","baseline");
        var Camera=new RenderPreviewCamera{Position=[0,3,-8],FovYRadians=2*MathF.Atan(.5f),NearZ=.04f};
        foreach(var Mode in new[]{"Position","Rotation"}){
            for(var Axis=0;Axis<3;Axis++){
                var Gizmo=new SceneGizmo(Doc,new DrawingSize(1600,1200),Camera){Mode=Mode};
                Gizmo.Select("box");
                var Grab=Gizmo.GrabPoint(Axis)!.Value;
                var Start=new DrawingPoint((int)MathF.Round(Grab.X),(int)MathF.Round(Grab.Y));
                if(!Gizmo.TryBeginAxis(Start)||Gizmo.Active!=Axis){throw new InvalidDataException($"{Mode} の軸 {Axis} をつかめません。");}
                var Line=Gizmo.ScreenAxis(Axis)!.Value;
                var Along=System.Numerics.Vector2.Normalize(Line.B-Line.A)*60;
                if(Mode=="Rotation"){Along=new(25,-35);}
                var End=new DrawingPoint(Start.X+(int)Along.X,Start.Y+(int)Along.Y);
                Gizmo.PointerMove(End);
                var Moved=Gizmo.Moved()??throw new InvalidDataException("ドラッグ中の見た目がありません。");
                var Turned=Gizmo.Turned;
                var Direction=Gizmo.Direction(Axis);
                var Origin=Gizmo.Origin;
                var Edit=Gizmo.PointerUp(End)!.Value;
                var Next=new SceneGizmo(Doc with{Text=SceneEditing.SetTransform(Doc,Edit.Id,Edit.Member,Edit.Value)},new DrawingSize(1600,1200),Camera){Mode=Mode};
                Next.Select("box");
                // 見た目に掛けた変換と、保存した値から求めた場所が一致すること。
                if(System.Numerics.Vector3.Distance(System.Numerics.Vector3.Transform(Origin,Moved),Next.Origin)>.001f){
                    throw new InvalidDataException($"{Mode} の軸 {Axis} で、見た目と保存した場所が違います。");
                }
                if(Mode=="Position"){
                    var Shown=Next.ScreenAxis(Axis)!.Value.A-Line.A;
                    var Wanted=new System.Numerics.Vector2(End.X-Start.X,End.Y-Start.Y);
                    if(System.Numerics.Vector2.Distance(Shown,Wanted)>8){throw new InvalidDataException($"軸 {Axis} の移動がポインターに付いてきません。 {Shown} / {Wanted}");}
                }else{
                    var Side=(Axis+1)%3;
                    var Expected=System.Numerics.Vector3.Transform(Side switch{0=>Gizmo.Direction(0),1=>Gizmo.Direction(1),_=>Gizmo.Direction(2)},
                        System.Numerics.Quaternion.CreateFromAxisAngle(Direction,Turned));
                    if(MathF.Abs(Turned)<.05f||System.Numerics.Vector3.Distance(Expected,Next.Direction(Side))>.002f){
                        throw new InvalidDataException($"軸 {Axis} の回転が、見えている輪の軸と合いません。 {Turned} {Expected} / {Next.Direction(Side)}");
                    }
                }
            }
        }
        // 親が回っていても、太陽は世界の軸で動く。真上では止まる。
        var Light=new SceneGizmo(Doc,new DrawingSize(1600,1200),Camera);
        Light.Select("box");
        var Before=Light.Facing;
        var Sun=Light.TurnLight("box",.3f,.2f)!.Value;
        var After=new SceneGizmo(Doc with{Text=SceneEditing.SetTransform(Doc,"box","Rotation",Sun.Value)},new DrawingSize(1600,1200),Camera);
        After.Select("box");
        var Heading=MathF.IEEERemainder(MathF.Atan2(After.Facing.X,After.Facing.Z)-MathF.Atan2(Before.X,Before.Z),MathF.Tau);
        var Rise=MathF.Asin(After.Facing.Y)-MathF.Asin(Before.Y);
        if(MathF.Abs(Heading-.3f)>.002f||MathF.Abs(Rise-.2f)>.002f||System.Numerics.Vector3.Distance(After.Facing,Sun.Forward)>.002f){
            throw new InvalidDataException($"太陽の向き {Heading} と高さ {Rise} が、動かした量と合いません。");
        }
        if(MathF.Abs(MathF.Asin(Light.TurnLight("box",0,9)!.Value.Forward.Y)*180/MathF.PI-89.5f)>.1f){throw new InvalidDataException("太陽が真上で止まりません。");}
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
            var Mid=Gizmo.GrabPoint(0)??throw new InvalidDataException("軸を表示できません。");
            var Start=new DrawingPoint((int)Mid.X,(int)Mid.Y);
            if(!Gizmo.TryBeginAxis(Start)){throw new InvalidDataException(Mode+" の軸をつかめません。");}
            var Edit=Gizmo.PointerUp(new DrawingPoint(Start.X+24,Start.Y))
                ??throw new InvalidDataException(Mode+" のドラッグの結果がありません。");
            var Updated=SceneEditing.SetTransform(Doc,Edit.Id,Edit.Member,Edit.Value);
            var Members=SceneEditing.Inspect(Doc with{Text=Updated},"box")["components"]![0]!["members"]!;
            if(Edit.Member!=Mode||Members[Mode]==null||Members["Position"]!["U"]!.ToJsonString()!=PreciseAxis){
                throw new InvalidDataException("Transform の変更と未操作軸の精度を維持できませんでした。");
            }
        }
        CheckTurned();
        Console.WriteLine("ギズモによる移動・回転・拡縮と、未操作の軸の精度維持を確認しました。");
    }
}
