using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using SkiaSharp;

/// <summary>エンジンのデモの試験。開始画面の一覧から開き、ゲームと同じ表示と実行まで確かめる。デモのファイルは書き換えない。</summary>
internal sealed partial class StudioGpuProbe {
    private const string DemoName="InstancingProbe";

    private async Task CheckDemo(){
        var Demos=this.Find<ListView>("DemosBox");
        Require(this.Find<Grid>("StartSheet").Visibility==Visibility.Visible,"ゲームがないのに、開始画面が出ません。");
        Require(Demos.Visibility==Visibility.Visible,"開始画面に、デモの一覧がありません。");
        await Task.Delay(500);
        using(await this.Capture("demo-start",this.Page)){}
        var Row=Demos.Items.OfType<ListViewItem>().Single(Item=>(string)Item.Tag==DemoName);
        Demos.SelectedItem=Row;
        typeof(StudioPage).GetMethod("CloseSheets",Hidden,[])!.Invoke(this.Page,null);
        Require(Demos.SelectedItem==Row&&this.Find<ListView>("GamesBox").SelectedItem==null,"開いたデモに印が付きません。");
        Require(this.Find<TextBlock>("FileTitle").Text=="Scenes/Lvl_"+DemoName+".json","デモのレベルが開きません。 "+this.Find<TextBlock>("Status").Text);
        await this.Until(()=>this.Pictured,150,"デモが、ゲームと同じ表示になりません。");
        using(await this.Settled("demo")){}
        using(await this.Capture("demo-page",this.Page)){}
        await this.RunDemo();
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
