using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.System;
using Windows.UI.Input.Preview.Injection;

/// <summary>速さを調べる画面。保存した結果を開き、グラフ、帯、表が記録と合うことを確かめる。<paramref name="Runs"/> のときだけ、「測る」を押してゲームを動かす。</summary>
internal sealed class ProfilePaneProbe(WorkspaceOptions Options,string Output,bool Real,bool Runs):Application{
    private const string GameName="Profile Probe";
    private const int FrameCount=60,Skip=20,Heaviest=41;
    private Window? Window;
    private StudioPage Page=null!;

    /// <summary>答えの分かる記録を作る。どのフレームも、4 本で分ける処理 2 ms、1 本の処理 1 ms、待ち 3 ms。1 フレームだけ 1 本の処理が 4 ms。</summary>
    internal static void Prepare(GameWorkspace Workspace){
        Workspace.Create(GameName,"TopDown");
        var Folder=Directory.CreateDirectory(Path.Combine(Workspace.GameDirectory(GameName),".cge","profiles","20260101-000000-probe")).FullName;
        string Write(string Name,int Workers){
            static long Ns(double Milliseconds)=>(long)(Milliseconds*1e6);
            var Lanes=Enumerable.Range(0,Workers).Select(static _=>new List<string>()).ToArray();
            List<string> Frames=[];
            for(var Frame=0;Frame<FrameCount;Frame++){
                var Start=Frame*20.0;
                var Split=8.0/Workers;
                var Serial=Frame==Heaviest?4.0:1.0;
                Frames.Add($"[{Frame},{Ns(Start)},{Ns(Split+Serial+3)},1]");
                if(Workers>1){
                    Lanes[0].Add($"[{Frame},1,0,{Ns(Start)},{Ns(Split)},1000,{Workers},16]");
                    foreach(var Lane in Lanes){Lane.Add($"[{Frame},2,0,{Ns(Start)},{Ns(Split)},0,1,4]");}
                }
                Lanes[0].Add($"[{Frame},0,0,{Ns(Start)},{Ns(Split)},1000,{Workers},16]");
                Lanes[0].Add($"[{Frame},0,1,{Ns(Start+Split)},{Ns(Serial)},500,1,0]");
                Lanes[0].Add($"[{Frame},0,2,{Ns(Start+Split+Serial)},{Ns(3)},0,1,0]");
            }
            var File_=Path.Combine(Folder,Name);
            File.WriteAllText(File_,$$"""
                {"schema":"cge-profile/1","workers":{{Workers}},"logicalProcessors":8,"physicalCores":4,"recordedFrames":{{FrameCount}},
                "sections":[{"id":0,"parent":-1,"group":"FixedSimulation","name":"Probe.MoveSystem(Position)"},
                {"id":1,"parent":-1,"group":"FixedSimulation","name":"Probe.ThinkSystem","serialReason":"'ThinkSystem' runs on one thread because it takes 'ref State', which can change the whole World. Fix."},
                {"id":2,"parent":-1,"group":"Presentation","name":"(画面と GPU を待つ)","waits":true}],
                "frames":[{{string.Join(",",Frames)}}],
                "lanes":[{{string.Join(",",Lanes.Select(static (Lane,Number)=>$$"""{"name":"{{Number}}","records":[{{string.Join(",",Lane)}}]}"""))}}]}
                """);
            return File_;
        }
        var (Many,One)=(Write("parallel-1.json",4),Write("single-1.json",1));
        var Report=ProfileAnalysis.Analyze([Profiling.LoadRecording(Many)],[Profiling.LoadRecording(One)],Skip);
        // 結果の中の場所は、別の PC の場所でも読めること。
        ProfileResult Result=new(ProfileText.Summary(Report),"X:/moved/result.json",["X:/moved/parallel-1.json"],["X:/moved/single-1.json"],Skip,Report);
        File.WriteAllText(Path.Combine(Folder,"result.json"),JsonSerializer.Serialize(new{Result},Profiling.ReportJson));
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.Loaded+=async (_,_)=>{
            try{
                await this.Check();
                Console.WriteLine("速さを調べる画面を確認しました。 "+Output);
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                await this.Picture("profile-failed");
                Environment.ExitCode=1;
            }finally{this.Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private T Find<T>(string Name) where T:FrameworkElement=>(T)this.Page.FindName(Name);
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private async Task Open(){
        ((IInvokeProvider)new ButtonAutomationPeer(this.Find<Button>("ProfileButton"))).Invoke();
        await Task.Delay(1000);
    }

    private async Task Check(){
        this.Find<CheckBox>("Audio").IsChecked=false;
        await Task.Delay(300);
        await this.Open();
        if(Runs){
            var Before=Profiling.Latest(Options.Open(),Path.GetFileName(Directory.GetDirectories(Options.Games).Single()));
            this.Find<NumberBox>("ProfileFrames").Value=60;
            ((IInvokeProvider)new ButtonAutomationPeer(this.Find<Button>("ProfileRun"))).Invoke();
            await Task.Delay(500);
            var Work=this.Find<ContentControl>("WorkArea");
            Require(!Work.IsEnabled&&!this.Find<Button>("ProfileRun").IsEnabled,"測っている間も、ほかの操作ができます。");
            foreach(var Name in new[]{"CloseWindowButton","MapAskCancel","MapAskDiscard","MapAskSave"}){Require(this.Find<Button>(Name).IsEnabled,"測っている間、閉じる操作ができません。 "+Name);}
            for(var Wait=0;Wait<600&&!Work.IsEnabled;Wait++){await Task.Delay(500);}
            var Message=this.Find<TextBlock>("ProfileMessage").Text;
            Require(Message.Contains("の結果。"),Message);
            Require(Profiling.Latest(Options.Open(),Path.GetFileName(Directory.GetDirectories(Options.Games).Single()))!=Before,"新しい結果がありません。");
        }
        await this.Picture("profile");
        var Shown=(UserControl)this.Find<ContentControl>("ProfileContent").Content;
        var Pane=(FrameworkElement)Shown.Content;
        Require(Shown.Visibility==Visibility.Visible,"結果が出ていません。"+this.Find<TextBlock>("ProfileMessage").Text);
        if(Real){return;}
        string FrameText()=>AssetReferenceProbe.Descendants(Pane).OfType<TextBlock>().Single(static Text=>Text.Text.StartsWith("フレーム ",StringComparison.Ordinal)).Text;
        string[] Texts()=>[..AssetReferenceProbe.Descendants(Pane).OfType<TextBlock>().Select(static Text=>Text.Text)];
        foreach(var Text in new[]{"計算 / MoveSystem(Position)","計算 / ThinkSystem","100.0%（推定）"}){
            Require(Texts().Contains(Text)!=Text.Contains("推定"),"表の内容が違います。 "+Text+"\n"+string.Join(" | ",Texts()));
        }
        Require(Texts().Contains("100.0%")&&Texts().Contains("上限なし"),"並列化率か上限がありません。");
        Require(Texts().Any(static Text=>Text.Contains("`ref State`")),"1 本で動く理由がありません。");
        // 最初は、準備を除いた中でいちばん重いフレーム。待ちは CPU に入れない。
        Require(FrameText().StartsWith($"フレーム {Heaviest}　CPU 6.000 ms（1 本 4.000、分けた処理 2.000）　画面と GPU を待つ 3.000 ms",StringComparison.Ordinal),FrameText());
        // 主のスレッドの区間 3 つと、4 本の仕事。
        var Marks=AssetReferenceProbe.Descendants(Pane).OfType<Canvas>().Single(static Item=>AutomationProperties.GetName(Item)=="スレッド別の動き").Children.OfType<Microsoft.UI.Xaml.Shapes.Rectangle>().Count();
        Require(Marks==7,"帯の数が違います。 "+Marks);

        // 矢印キーで隣のフレームへ。端では止まる。
        var Injector=InputInjector.TryCreate()??throw new InvalidOperationException("試験用の入力を作れません。");
        var Chart=AssetReferenceProbe.Descendants(Pane).OfType<ContentControl>().Single(static Item=>AutomationProperties.GetName(Item).StartsWith("フレームごとの時間",StringComparison.Ordinal));
        Chart.Focus(FocusState.Keyboard);
        await Press(VirtualKey.Left);
        Require(FrameText().StartsWith($"フレーム {Heaviest-1}　CPU 3.000 ms",StringComparison.Ordinal),FrameText());
        await Press(VirtualKey.Home);
        await Press(VirtualKey.Left);
        Require(FrameText().StartsWith($"フレーム {Skip}　",StringComparison.Ordinal),"準備のフレームが残っています。"+FrameText());
        await Press(VirtualKey.End);
        await Press(VirtualKey.Right);
        Require(FrameText().StartsWith($"フレーム {FrameCount-2}　",StringComparison.Ordinal),FrameText());

        // Esc で閉じ、結果がないゲームでは、測り方の案内だけを出す。
        await Press(VirtualKey.Escape);
        Require(this.Find<Grid>("ProfileSheet").Visibility==Visibility.Collapsed,"Esc で閉じません。");
        Directory.Move(Path.Combine(Options.Open().GameDirectory(GameName),".cge","profiles"),Path.Combine(Output,"profiles-"+Guid.NewGuid().ToString("N")));
        await this.Open();
        Require(Shown.Visibility==Visibility.Collapsed&&this.Find<TextBlock>("ProfileMessage").Text.StartsWith("まだ測っていません",StringComparison.Ordinal),"案内が出ません。");
        await this.Picture("profile-empty");

        async Task Press(VirtualKey Key){
            Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Key}]);
            Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Key,KeyOptions=InjectedInputKeyOptions.KeyUp}]);
            await Task.Delay(100);
        }
    }

    private async Task Picture(string Name){
        this.Page.UpdateLayout();
        await Task.Delay(100);
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(this.Page);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),
            (await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
    }
}
