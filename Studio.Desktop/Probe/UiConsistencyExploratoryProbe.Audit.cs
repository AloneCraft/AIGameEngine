using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

/// <summary>世界観、検査と広報、素材の整理、軽量化、バランスの画面を、作った素材で実際に動かす。</summary>
internal sealed partial class UiConsistencyExploratoryProbe{
    private string GameRoot=>Path.Combine(Options.Games,GameName);
    private string StatusText=>this.Find<TextBlock>("Status").Text;

    private static ButtonBase ButtonIn(FrameworkElement Scope,string Name)=>Descendants(Scope).OfType<ButtonBase>().Single(Entry=>AutomationProperties.GetName(Entry)==Name);

    private static bool Shows(FrameworkElement Scope,string Text)=>Descendants(Scope).OfType<TextBlock>().Any(Entry=>Entry.Text.Contains(Text,StringComparison.Ordinal));

    private void Put(string Relative,byte[] Bytes){
        var Full=Path.Combine(this.GameRoot,Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllBytes(Full,Bytes);
    }

    private static byte[] Png(SKColor Left,SKColor Right){
        using var Bitmap=new SKBitmap(64,32);
        for(var Y=0;Y<32;Y++){
            for(var X=0;X<64;X++){Bitmap.SetPixel(X,Y,X<40?Left:Right);}
        }
        using var Data=Bitmap.Encode(SKEncodedImageFormat.Png,100);
        return Data.ToArray();
    }

    private async Task CheckStyle(Action<string> Open){
        this.Put("Assets/Concept/夜の港.png",Png(new(20,40,90),new(230,140,40)));
        this.Put("Assets/Concept/朝の丘.png",Png(new(150,200,140),new(240,220,190)));
        Open("style.director");
        await this.Settle(140);
        await this.Click(ButtonIn(this.ToolPane,"ゲームの絵から"));
        await this.Click(this.InPopup<Button>("Assets/Concept/夜の港.png"));
        await this.Until(()=>this.StatusText.Contains("色を取り出しました",StringComparison.Ordinal),"絵から色を取り出せません。");
        Require(Shows(this.ToolPane,"#14285A"),"取り出した色が、絵の色と違います。");
        await this.Click(ButtonIn(this.ToolPane,"ゲームの絵から"));
        await this.Click(this.InPopup<Button>("Assets/Concept/朝の丘.png"));
        await this.Until(()=>this.StatusText.Contains("朝の丘",StringComparison.Ordinal),"絵を選び直せません。");
        Require(!Shows(this.ToolPane,"#14285A"),"絵を選び直しても、前の絵の色が残っています。");
        await this.Click(ButtonIn(this.ToolPane,"ゲームを測る"));
        await this.Until(()=>this.StatusText.Contains("個を調べました",StringComparison.Ordinal),"ゲームの素材を測れません。");
        Require(Shows(this.ToolPane,"Assets/Concept/夜の港.png"),"基準から外れた絵が、一覧に出ません。");
        this.AuditErgonomics(this.Page,"dcc-style-survey");
        await this.Picture(this.Page,"33-dcc-inspiration");
        await this.Click(ButtonIn(this.ToolPane,"基準と材質を保存"));
        Require(this.StatusText.Contains("Assets/Styles/朝の丘.style.json",StringComparison.Ordinal)&&File.Exists(Path.Combine(this.GameRoot,"Assets/Styles/朝の丘.style.json")),"世界観の基準を保存できません: "+this.StatusText);
    }

    /// <summary>タブが多くて入りきらなくても、手前のタブは見える所にある。</summary>
    private void RequireTabInView(string Title){
        var Tab=Descendants(this.Find<DockHost>("Docks")).OfType<ToggleButton>().Single(Entry=>Entry.IsChecked==true&&AutomationProperties.GetName(Entry)==Title);
        DependencyObject? Up=Tab;
        while(Up is not null and not ScrollViewer){Up=VisualTreeHelper.GetParent(Up);}
        var Strip=(ScrollViewer)Up!;
        var Left=Tab.TransformToVisual(Strip).TransformPoint(new()).X;
        Require(Left>=-1&&Left+Tab.ActualWidth<=Strip.ActualWidth+1,$"手前のタブ「{Title}」が、列の外（{Left:0}～{Left+Tab.ActualWidth:0}、幅 {Strip.ActualWidth:0}）に隠れています。");
        Require(Strip.ExtentWidth<=Strip.ActualWidth+1||Descendants(this.Find<DockHost>("Docks")).OfType<Button>().Any(static Entry=>Entry.Visibility==Visibility.Visible&&AutomationProperties.GetName(Entry)=="タブの一覧"),"隠れたタブを選ぶ一覧がありません。");
    }

    private async Task CheckRelease(Action<string> Open){
        Open("release.package");
        await this.Settle(150);
        Require(Descendants(this.ToolPane).OfType<TextBox>().Any(static Box=>Box.Text==GameName),"題名の初めの値が、開いているゲームの名前ではありません。");
        this.RequireTabInView("公開とバランス");
        await this.Click(ButtonIn(this.ToolPane,"検査する"));
        await this.Until(()=>this.StatusText.Contains("未測定",StringComparison.Ordinal),"検査の結果が出ません。");
        Require(!this.StatusText.Contains("全部合格",StringComparison.Ordinal),"測っていないゲームを、合格にしました。");
        this.AuditErgonomics(this.Page,"dcc-release");
        await this.Picture(this.Page,"37-dcc-release");
        await this.Click(ButtonIn(this.ToolPane,"検査の結果を保存"));
        Require(this.StatusText.Contains("Exports/Release/",StringComparison.Ordinal),"検査の結果を保存できません: "+this.StatusText);
        // この検査用のゲームはビルドできない。代わりの絵を作らずに断ること
        await this.Click(ButtonIn(this.ToolPane,"素材を書き出す"));
        await this.Until(()=>this.StatusText.Contains("書き出せません",StringComparison.Ordinal),"ビルドできないゲームの広報素材を断りません。");
        Require(Directory.GetFiles(Path.Combine(this.GameRoot,"Exports/Release"),"*.png",SearchOption.AllDirectories).Length==0,"描けなかったのに、絵ができています。");
    }

    private async Task CheckDependencies(Action<string> Open){
        this.Put("Assets/Old/使わない絵.png",Png(new(90,90,90),new(120,120,120)));
        Open("optimize.dependencies");
        await this.Until(()=>Shows(this.ToolPane,"未使用"),"素材を調べた結果が出ません。");
        // 粘土の形は、まだ保存していないシーンに置いてある。未使用と間違えないこと
        Require(!Descendants(this.ToolPane).OfType<CheckBox>().Any(static Box=>AutomationProperties.GetName(Box)=="Assets/Models/DccSculpt.glb"),"編集中のシーンが使うモデルを、未使用にしました。");
        this.AuditErgonomics(this.Page,"dcc-dependencies");
        await this.Click(ButtonIn(this.ToolPane,"全部選ぶ"));
        await this.Picture(this.Page,"43-dcc-dependencies");
        await this.Click(ButtonIn(this.ToolPane,"選ぶのをやめる"));
        await this.Press((CheckBox)ButtonIn(this.ToolPane,"Assets/Old/使わない絵.png"));
        await this.Click(ButtonIn(this.ToolPane,"選んだ 1 個を退避へ移す"));
        Require(File.Exists(Path.Combine(this.GameRoot,"Assets/Old/使わない絵.png")),"確かめる前に素材を移しました。");
        await this.Click(this.InPopup<Button>("退避へ移す"));
        Require(!File.Exists(Path.Combine(this.GameRoot,"Assets/Old/使わない絵.png")),"素材を退避へ移せません: "+this.StatusText);
        ButtonBase? Back=null;
        await this.Until(()=>(Back=Descendants(this.ToolPane).OfType<Button>().FirstOrDefault(static Entry=>AutomationProperties.GetName(Entry).StartsWith("1 個を戻す",StringComparison.Ordinal)))!=null,"戻すボタンが出ません。");
        await this.Click(Back!);
        await this.Click(this.InPopup<Button>("戻す"));
        Require(File.Exists(Path.Combine(this.GameRoot,"Assets/Old/使わない絵.png")),"退避から戻せません: "+this.StatusText);
    }

    /// <summary>前に粘土で作って置いたモデルを軽くし、シーンの中で差し替える。</summary>
    private async Task CheckOptimize(Action<string> Open){
        Open("optimize.report");
        await this.Until(()=>Shows(this.ToolPane,"いちばん重いのは"),"ゲームのモデルを調べた結果が出ません。");
        await this.Click(ButtonIn(this.ToolPane,"モデルを選ぶ"));
        await this.Click(VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).Where(static Popup=>Popup.Child!=null).SelectMany(static Popup=>Descendants(Popup.Child)).OfType<Button>().First(static Entry=>AutomationProperties.GetName(Entry).Contains("DccSculpt",StringComparison.Ordinal)));
        await this.Until(()=>Shows(this.ToolPane,"面のずれの見積もり"),"モデルを軽くできません。");
        await this.Settle(200);
        this.AuditErgonomics(this.Page,"dcc-optimize");
        await this.Picture(this.Page,"43b-dcc-optimize");
        await this.Click(ButtonIn(this.ToolPane,"保存＋元と差し替える"));
        Require(this.StatusText.Contains("1 個を差し替えました",StringComparison.Ordinal),"シーンの中のモデルを差し替えられません: "+this.StatusText);
        Require(Directory.GetFiles(Path.Combine(this.GameRoot,"Assets/Models"),"DccSculpt_軽い*.glb").Length==2,"軽くしたモデルと当たり判定のファイルがありません。");
    }

    private async Task CheckBalance(Action<string> Open){
        const string Enemy="Assets/Data/敵.cgeasset";
        this.Put(Enemy,System.Text.Encoding.UTF8.GetBytes("{\n  \"schemaVersion\": 3,\n  \"type\": \"ExploreGame.EnemyData\",\n  \"members\": { \"Hp\": 9000, \"Attack\": 19.5, \"Name\": \"兵\" }\n}\n"));
        Open("release.balance");
        await this.Settle(140);
        Require(Descendants(this.ToolPane).OfType<NumberBox>().Single(static Box=>AutomationProperties.GetName(Box)=="敵の HP").Value==9000,"ゲームのデータの値を読んでいません。");
        await this.Click(ButtonIn(this.ToolPane,"調整の案を出す"));
        Require(Shows(this.ToolPane,"調整の案（まだ使っていません）"),"調整の案が出ません: "+this.StatusText);
        this.AuditErgonomics(this.Page,"dcc-balance");
        await this.Picture(this.Page,"44-dcc-balance");
        await this.Click(ButtonIn(this.ToolPane,"案を使う"));
        Require(File.ReadAllText(Path.Combine(this.GameRoot,Enemy)).Contains("\"Hp\": 9000",StringComparison.Ordinal),"書き戻す前に、ゲームのデータを変えました。");
        await this.Click(ButtonIn(this.ToolPane,"設定を保存"));
        Require(this.StatusText.Contains(".balance.json",StringComparison.Ordinal),"バランスの設定を保存できません: "+this.StatusText);
        await this.Click(ButtonIn(this.ToolPane,"ゲームへ書き戻す"));
        await this.Click(this.InPopup<Button>("書き戻す"));
        var Written=File.ReadAllText(Path.Combine(this.GameRoot,Enemy));
        Require(!Written.Contains("\"Hp\": 9000",StringComparison.Ordinal)&&Written.Contains("\"Name\": \"兵\"",StringComparison.Ordinal),"調整した値を書き戻せません: "+Written);
        await this.Picture(this.Page,"44b-dcc-balance-written");
    }

    private async Task Press(CheckBox Target){
        ((Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)new Microsoft.UI.Xaml.Automation.Peers.CheckBoxAutomationPeer(Target)).Toggle();
        await this.Settle();
    }
}
