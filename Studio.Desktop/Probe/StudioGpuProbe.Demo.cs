using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using SkiaSharp;

/// <summary>エンジンのデモの試験。ホームの一覧から開き、ゲームと同じ表示と実行まで確かめる。デモのファイルは書き換えない。</summary>
internal sealed partial class StudioGpuProbe{
    private const string DemoName="InstancingProbe";

    private async Task CheckDemo(){
        Require(this.Find<HomePane>("Home").Visibility==Visibility.Visible,"ゲームがないのに、ホームが出ません。");
        Require(this.Find<FrameworkElement>("LevelTab").Visibility==Visibility.Collapsed,"ゲームがないのに、レベルのタブが出ています。");
        await Task.Delay(500);
        using(await this.Capture("demo-start",this.Page)){}
        await this.OpenDemo();
        Require(this.Find<HomePane>("Home").Visibility==Visibility.Collapsed,"デモを開いても、レベルの画面に移りません。");
        Require(this.Find<TextBlock>("FileTitle").Text=="Scenes/Lvl_"+DemoName+".json","デモのレベルが開きません。 "+this.Find<TextBlock>("Status").Text);
        await this.Until(()=>this.Pictured,150,"デモが、ゲームと同じ表示になりません。");
        using(await this.Settled("demo")){}
        using(await this.Capture("demo-page",this.Page)){}
        await this.RunDemo();
    }
    /// <summary>ホームの「サンプルプロジェクト」から、デモを開く。</summary>
    private async Task OpenDemo(){
        void Push(string Label)=>new ButtonAutomationPeer(AssetReferenceProbe.Descendants(this.Find<HomePane>("Home")).OfType<Button>()
            .Single(Item=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Item)==Label)).Invoke();
        Push("サンプルプロジェクト");
        await Task.Delay(500);
        using(await this.Capture("home-samples",this.Page)){}
        Push(Options.Open().Demos().Single(static Item=>Item.Name==DemoName).Title);
    }
    /// <summary>「実行」を押す。ゲームは窓を出さずに 60 フレームで終わり、絵を残す。</summary>
    private async Task RunDemo(){
        this.Press("LightViewButton");
        var Picture=Path.Combine(Output,"demo-run.png");
        Environment.SetEnvironmentVariable("CGE_AUTOMATION_FRAMES","60");
        Environment.SetEnvironmentVariable("CGE_AUTOMATION_CAPTURE",Picture);
        // 先に用意してあるプロセスには、この設定が届いていない。
        typeof(StudioPage).GetMethod("DropPrepared",Hidden)!.Invoke(this.Page,null);
        new ButtonAutomationPeer(this.Find<Button>("RunGameButton")).Invoke();
        await this.Until(()=>File.Exists(Picture)&&new FileInfo(Picture).Length>0,150,"デモを実行しても、絵が出ません。 "+this.Find<TextBlock>("Status").Text);
        await Task.Delay(500);
        using var Shot=SKBitmap.Decode(Picture);
        var Colored=0;
        for(var Y=Shot.Height/3;Y<Shot.Height*2/3;Y+=2){
            for(var X=0;X<Shot.Width;X+=2){
                var At=Shot.GetPixel(X,Y);
                if(Math.Max(At.Red,Math.Max(At.Green,At.Blue))-Math.Min(At.Red,Math.Min(At.Green,At.Blue))>90){Colored++;}
            }
        }
        var Share=Colored/(Shot.Width*(double)Shot.Height/12);
        Console.WriteLine($"実行したデモで、色の付いた箱と人形が占める割合 {Share:0.000}");
        Require(Share>.05,"実行しても、箱と人形が描かれません。");
    }
}
