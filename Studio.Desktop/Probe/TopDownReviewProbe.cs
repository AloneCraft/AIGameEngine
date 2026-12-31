using System.Reflection;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;

internal sealed class TopDownReviewProbe(WorkspaceOptions Options,bool Live,string? Captured):Application{
    private const string Game="TopDown AI";
    private const string Level="Scenes/Lvl_TopDown.json";
    private const string Character="Scenes/TopDownCharacter.json";
    private const string Code="Gameplay/ClickToMove.cs";
    private Window? Window;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{await Task.Yield();await this.Check(Page);}
            catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private async Task Check(StudioPage Page){
        Console.WriteLine("TopDown レビューの試験を開始しました。");
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        StackPanel ReviewBody()=>(StackPanel)Find<Border>("ReviewContent").Child;
        Task WaitForReview(TimeSpan Timeout)=>WaitUntil(()=>Find<Grid>("ReviewLayer").Visibility==Visibility.Visible,Timeout);
        Find<CheckBox>("Audio").IsChecked=false;
        var Workspace=Options.Open();
        var OriginalLevel=Workspace.Read(Game,Level);
        var (Floor,FloorId)=SceneEditing.AddFloor(OriginalLevel);
        using var Position=JsonDocument.Parse("""{"R":25,"U":-0.1,"F":0}""");
        var Placed=SceneEditing.SetTransform(OriginalLevel with{Text=Floor},FloorId,"Position",Position.RootElement);
        var LevelEdit=SceneEditing.AddBoxCollider(OriginalLevel with{Text=Placed},FloorId);
        Workspace.Save(Game,Level,LevelEdit,OriginalLevel.Revision);
        var SavedLevel=Workspace.Read(Game,Level);
        var Old=Workspace.Read(Game,Character);
        var OldCode=Workspace.Read(Game,Code);
        if(Live){
            ProbeFiles.Select(Find<ListView>("Files"),Character);
            ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("ChatTab"))).Toggle();
            Find<TextBox>("Prompt").Text="TopDown のキャラクターの WalkSpeed を 6 から 7 に変更して。";
            Click(Find<Button>("SendPromptButton"));
            await WaitForReview(TimeSpan.FromMinutes(3));
            CheckDiff(ReviewBody());
            if(Workspace.Read(Game,Character)!=Old){throw new InvalidDataException("承認前にファイルが変更されました。");}
            Click(Find<Button>("ApplyReviewButton"));
            await WaitUntil(()=>Workspace.Read(Game,Character).Revision!=Old.Revision,TimeSpan.FromSeconds(10));
        }else{
            using var Review=new GameChangeReview(Options,Workspace,Game);
            var Stage=Review.Options.Open();
            var Staged=Stage.Read(Game,Character);
            var Player=SceneEditing.Outline(Staged).First(Node=>SceneEditing.Inspect(Staged,Node.Id)["components"]!.AsArray()
                .Any(C=>C?["members"]?["WalkSpeed"]!=null));
            var Component=SceneEditing.Inspect(Staged,Player.Id)["components"]!.AsArray().Single(C=>C?["members"]?["WalkSpeed"]!=null)!;
            if(Captured!=null){
                Stage.Save(Game,Character,File.ReadAllText(Captured),Staged.Revision);
            }else{
                using var Speed=JsonDocument.Parse("7");
                SceneEditing.SetMember(Stage,Game,Character,Staged.Revision,Player.Id,(string)Component["type"]!,"WalkSpeed",Speed.RootElement);
            }
            var Source=Stage.Read(Game,Code);
            Stage.Save(Game,Code,Source.Text+"\n// review probe\n",Source.Revision);
            var Changes=Review.Changes();
            var Method=typeof(StudioPage).GetMethod("ReviewChanges",BindingFlags.NonPublic|BindingFlags.Instance)!;
            Task<(Document Before,string After)[]> Open()=>(Task<(Document Before,string After)[]>)Method.Invoke(Page,[Changes])!;
            var Rejected=Open();
            Console.WriteLine("却下用のレビュー画面を開きました。");
            await WaitForReview(TimeSpan.FromSeconds(10));
            Console.WriteLine("却下ボタンを実行します。");
            Click(Find<Button>("RejectReviewButton"));
            if((await Rejected.WaitAsync(TimeSpan.FromSeconds(10))).Length!=0||Workspace.Read(Game,Character)!=Old){throw new InvalidDataException("却下した提案が残りました。");}

            var Selection=Open();
            await WaitForReview(TimeSpan.FromSeconds(10));
            var Files=ReviewBody().Children.OfType<ListView>().Single();
            var Rows=Files.Items.Cast<CheckBox>().ToArray();
            Rows.Single(Row=>(string)Row.Content==Code).IsChecked=false;
            Files.SelectedItem=Rows.Single(Row=>(string)Row.Content==Character);
            CheckDiff(ReviewBody());
            Click(Find<Button>("ApplyReviewButton"));
            var Approved=await Selection.WaitAsync(TimeSpan.FromSeconds(10));
            if(Approved.Length!=1||Approved[0].Before.Path!=Character){throw new InvalidDataException("選択したファイルだけを承認できませんでした。");}
            Review.Apply(Approved);
        }
        if(!Workspace.Read(Game,Character).Text.Contains("\"WalkSpeed\": 7",StringComparison.Ordinal)
            ||Workspace.Read(Game,Code)!=OldCode||Workspace.Read(Game,Level)!=SavedLevel){
            throw new InvalidDataException("承認した移動速度、保存済みのレベル編集、または対象外の C# ファイルが一致しません。");
        }
        Console.WriteLine(Live?"Studio の実 AI 応答と承認・保存を確認しました。":Captured!=null
            ?"実 AI が保存した提案を Studio に読み込み、却下、選択承認、保存を確認しました。"
            :"Studio で AI 差分の表示、却下、ファイル単位の承認を確認しました。");
        Console.WriteLine("保存済みの床・Collider 編集を保持しました。 "+Workspace.GameDirectory(Game));
    }

    private static void CheckDiff(StackPanel Body){
        var Diff=Body.Children.OfType<TextBox>().Single().Text;
        if(!Diff.Contains("WalkSpeed",StringComparison.Ordinal)||!Diff.Contains("6 → 7",StringComparison.Ordinal)){
            throw new InvalidDataException("レビュー画面に移動速度の変更前後が表示されません。");
        }
    }

    private static async Task WaitUntil(Func<bool> Condition,TimeSpan Timeout){
        var End=DateTime.UtcNow+Timeout;
        while(!Condition()){
            if(DateTime.UtcNow>=End){throw new TimeoutException();}
            await Task.Delay(100);
        }
    }
    private static void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
}
