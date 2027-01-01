using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media.Imaging;

/// <summary>クエスト、ボス、動線、植物を、直し、保存し、シーンに置き、開き直す。</summary>
internal sealed partial class UiConsistencyExploratoryProbe{
    private async Task EditPlayDesign(FrameworkElement Sheet,Action<string> Open){
        T Named<T>(string Name)where T:FrameworkElement=>Descendants(Sheet).OfType<T>().FirstOrDefault(Item=>AutomationProperties.GetName(Item)==Name)??throw new InvalidDataException($"画面に「{Name}」がありません。");
        bool Shows(string Part)=>Descendants(Sheet).OfType<TextBlock>().Any(Text=>Text.Text.Contains(Part,StringComparison.Ordinal));
        string Status()=>this.Find<TextBlock>("Status").Text;
        async Task Press(string Name){
            await this.Click(Named<Button>(Name));
            await this.Settle(140);
        }

        // クエスト。節を足すと、つながっていない間違いが出る。つなぐと消える。
        Open("nextgen.quest");
        await this.Settle(200);
        await Press("報酬");
        Require(Shows("直す所 1 件")&&Shows("選んだ節 · 報酬"),"足した節を選べません。");
        await this.Picture(this.Page,"45b-quest-added");
        Named<TextBox>("節の名前").Text="宝物庫";
        await Press("保存してシーンに置く");
        Require(Status().Contains("シーンに置きました",StringComparison.Ordinal),"クエストをシーンに置けません: "+Status());
        await Press("クエストを新しく作る");
        Require(Shows("着ける終わり 1/1 → 問題は見つかりません"),"新しいクエストが、始まりと終わりだけになりません。");
        await Press("クエストを開く");
        await this.Click(this.InPopup<Button>("クエスト"));
        await this.Settle(200);
        Require(Status().Contains("開きました",StringComparison.Ordinal)&&Descendants(Sheet).OfType<Button>().Any(static B=>AutomationProperties.GetName(B).Contains("宝物庫",StringComparison.Ordinal)),"保存したクエストを開き直せません: "+Status());
        await Press("会話を演出にする");

        // ボス。予備動作をなくすと避けられない技になり、直すと避けられる。
        Open("nextgen.boss");
        await this.Settle(200);
        Named<NumberBox>("予備動作（秒）").Value=0;
        await this.Settle(140);
        Require(Shows("走っても避けられません"),"避けられない技が、画面に出ません。");
        await this.Picture(this.Page,"46b-boss-unfair");
        await Press("避けられる値に直す");
        Require(Shows("走って避けられます"),"避けられる値に直りません: "+Status());
        Named<Slider>("絵の時刻（秒）").Value=Named<NumberBox>("予備動作（秒）").Value+0.1;
        await this.Settle(140);
        await this.Picture(this.Page,"46c-boss-hit");
        await Press("保存してシーンに置く");
        Require(Status().Contains("シーンに置きました",StringComparison.Ordinal),"ボスをシーンに置けません: "+Status());

        // 動線。見本は見本と書き、シーンに置かせない。
        Open("nextgen.flow");
        await this.Settle(200);
        await Press("見本の迷路を見る");
        await this.Until(()=>Shows("見本の迷路 ·"),"見本の迷路の結果が出ません。");
        await this.Picture(this.Page,"47b-flow-sample");
        await Press("歩ける範囲を置く");
        Require(Status().Contains("先に",StringComparison.Ordinal),"見本の結果を、シーンに置けます: "+Status());
        // 始点は床の上の物、終点は先ほど置いたボス。
        int At(string Box,string Part)=>Named<ComboBox>(Box).Items.Select(static Item=>Item?.ToString()??"").ToList().FindIndex(Item=>Item.Contains(Part,StringComparison.Ordinal));
        Console.WriteLine("動線の物: "+string.Join(" / ",Named<ComboBox>("始点").Items));
        Named<ComboBox>("始点").SelectedIndex=1;
        Named<ComboBox>("終点").SelectedIndex=At("終点","ボス");
        await Press("開いているシーンを調べる");
        await this.Until(()=>Shows("歩いて着け"),"シーンを調べた結果が出ません: "+Status());
        Require(!Shows("見本の迷路 ·")&&!Shows("古い結果"),"シーンの結果に、見本か古い結果が混ざっています。");
        Console.WriteLine("動線: "+Status());
        await this.Picture(this.Page,"47c-flow-scene");

        // 植物。季節を変えて置くときは、替えてよいかを尋ねる。
        Open("nextgen.foliage");
        await this.Settle(200);
        await Press("保存してシーンに散らす");
        Require(Status().Contains(" 本",StringComparison.Ordinal),"植物をシーンに置けません: "+Status());
        Named<ComboBox>("季節").SelectedIndex=3;
        await this.Settle(140);
        await this.Picture(this.Page,"49b-foliage-winter");
        await Press("保存してシーンに散らす");
        await this.Click(this.InPopup<Button>("替える"));
        await this.Settle(200);
        Require(Status().Contains(" 本",StringComparison.Ordinal),"季節を替えて置けません: "+Status());

        foreach(var ToolId in new[]{"nextgen.quest","nextgen.boss","nextgen.flow","nextgen.foliage"}){
            Open(ToolId);
            await this.Settle(300);
            var View=Descendants(Sheet).OfType<Image>().First(static View=>View.Source is WriteableBitmap);
            var (Drawn,Raster)=((WriteableBitmap)View.Source,this.Page.XamlRoot!.RasterizationScale);
            Require(Drawn.PixelWidth>=View.ActualWidth*Raster-2&&Drawn.PixelHeight>=View.ActualHeight*Raster-2,$"{ToolId} の絵が粗いです: {Drawn.PixelWidth}×{Drawn.PixelHeight} 画素");
        }
    }
}
