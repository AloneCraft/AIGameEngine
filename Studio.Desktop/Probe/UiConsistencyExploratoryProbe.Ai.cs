using AIGameEngine.Editor;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

/// <summary>「送信」の横の、AI の接続先、モデル、考える深さ。API キーは保存しない。作者の本物のキーに触れないため。</summary>
internal sealed partial class UiConsistencyExploratoryProbe{
    private async Task CheckAiSettings(){
        var (Send,Service)=(this.Find<Button>("SendPromptButton"),this.Find<Button>("AiServiceButton"));
        var (Model,Effort)=(this.Find<ComboBox>("AiModelChoice"),this.Find<ComboBox>("AiEffortChoice"));
        var Left=Model.TransformToVisual(Service).TransformPoint(default);
        Require(Left.X>=Service.ActualWidth&&Left.Y==0,$"モデルが、接続先の右に並んでいません。 {Left}");
        Require(Model.ActualWidth>=UiScale.Size(60),$"モデルの名前を読める幅がありません。 {Model.ActualWidth}");
        Require(Send.ActualWidth>=UiScale.Size(60),$"「送信」の幅が足りません。 {Send.ActualWidth}");
        var Row=this.Find<Grid>("SendRow");
        var Right=Effort.TransformToVisual(Row).TransformPoint(default).X+Effort.ActualWidth;
        Require(Effort.SelectedItem is string Shown0&&Shown0.StartsWith("エフォート：",StringComparison.Ordinal)&&Right<=Row.ActualWidth+0.5,$"エフォートの欄が、名前付きで窓の中に収まっていません。 {Effort.SelectedItem} {Right}/{Row.ActualWidth}");
        var Before=Ui.GetLabel(Service);
        await this.Click(Service);
        await this.Settle(200);
        foreach(var Item in AiService.All){
            var Popup=VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).Single(static Open=>Open.Child!=null&&Descendants(Open.Child).OfType<ComboBox>().Any());
            var Choice=Descendants(Popup.Child).OfType<ComboBox>().Single(static Box=>AutomationProperties.GetName(Box)=="AI の接続先");
            Choice.SelectedIndex=Array.IndexOf(AiService.All,Item);
            await this.Settle(120);
            Require(Ui.GetLabel(Service)==Item.Title,$"接続先の名前が変わりません。 {Ui.GetLabel(Service)}");
            Require(Descendants(Popup.Child).OfType<PasswordBox>().Any()==(Item.KeyVariable!=null),$"{Item.Title} の API キーの欄が合いません。");
            Require(Effort.IsEnabled==Item.HasEffort,$"{Item.Title} の考える深さの欄が合いません。");
            await this.Picture((FrameworkElement)Popup.Child,"28-ai-settings-"+Item.Id);
        }
        // 接続先ごとに、モデルと深さを覚える。
        var Shown=VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).Single(static Open=>Open.Child!=null&&Descendants(Open.Child).OfType<ComboBox>().Any());
        var Picker=Descendants(Shown.Child).OfType<ComboBox>().Single(static Box=>AutomationProperties.GetName(Box)=="AI の接続先");
        Picker.SelectedIndex=Array.IndexOf(AiService.All,AiService.Claude);
        await this.Settle(150);
        Model.SelectedItem="Haiku";
        await this.Settle(80);
        Effort.SelectedItem="エフォート：低";
        await this.Settle(80);
        Picker.SelectedIndex=Array.IndexOf(AiService.All,AiService.Anthropic);
        await this.Settle(150);
        Require(Model.SelectedIndex==0&&Effort.SelectedIndex==0,"ほかの接続先の設定が混ざりました。");
        Picker.SelectedIndex=Array.IndexOf(AiService.All,AiService.Claude);
        await this.Settle(150);
        Require((string)Model.SelectedItem=="Haiku"&&(string)Effort.SelectedItem=="エフォート：低","選んだモデルと深さを覚えていません。");
        Picker.SelectedIndex=Array.FindIndex(AiService.All,Item=>Item.Title==Before);
        await this.Settle(80);
        Shown.IsOpen=false;
        await this.Settle(150);
    }

    /// <summary>やり方の案内。メニューの場所は画面の側で探し、作者が使ったら次へ進む。</summary>
    private async Task CheckAiGuide(){
        var (Layer,Ring,Title)=(this.Find<Canvas>("GuideLayer"),this.Find<FrameworkElement>("GuideRing"),this.Find<TextBlock>("GuideTitle"));
        await this.Page.DriveStudio(["guide","キーの調べ方","キー操作の一覧","一覧を開く。","","中を読む。","軽い表示","表示を替える。"],true,CancellationToken.None);
        this.Page.StartNextGuide();
        await this.Settle(300);
        var Help=this.Find<Button>("HelpMenuButton");
        RequireRing(Help,"閉じているメニューの、開くボタンを示していません。");
        await this.Picture(this.Page,"29-ai-guide-menu");
        await this.Click(Help);
        await this.Settle(600);
        var Item=Descendants(this.Find<StackPanel>("HelpMenu")).OfType<Button>().Single(static Button=>Ui.GetLabel(Button)=="キー操作の一覧");
        RequireRing(Item,"開いたメニューの項目を示していません。");
        Require(Title.Text.Contains("1 / 3",StringComparison.Ordinal),$"途中のメニューを開いただけで、手順が進みました。 {Title.Text}");
        await this.Picture(this.Page,"29-ai-guide-item");
        await this.Click(Item);
        await this.Settle(600);
        Require(Title.Text.Contains("2 / 3",StringComparison.Ordinal),$"押しても、次の手順へ進みません。 {Title.Text}");
        Require(Ring.Visibility==Visibility.Collapsed,"押す物がない手順で、枠が残っています。");
        await this.Click(this.Find<Button>("GuideBack"));
        Require(Title.Text.Contains("1 / 3",StringComparison.Ordinal),"「戻る」で戻りません。");
        await this.Click(this.Find<Button>("GuideNext"));
        await this.Click(this.Find<Button>("GuideNext"));
        await this.Settle(300);
        RequireRing(this.Find<Button>("FindButton"),"ボタンのない操作で、「探す」を示していません。");
        await this.Click(this.Find<Button>("GuideStop"));
        Require(Layer.Visibility==Visibility.Collapsed,"「やめる」で案内が消えません。");
        void RequireRing(FrameworkElement Target,string Message){
            var At=Target.TransformToVisual(this.Page).TransformPoint(default);
            var Shown=Ring.TransformToVisual(this.Page).TransformPoint(default);
            Require(Ring.Visibility==Visibility.Visible&&Math.Abs(Shown.X-At.X)<=6&&Math.Abs(Shown.Y-At.Y)<=6,$"{Message} 枠 {Shown}、部品 {At}");
        }
    }

    /// <summary>AI の直接の操作。元に戻せない操作は作者に尋ね、自分の確認や接続先には触らせない。</summary>
    private async Task CheckAiHands(){
        var (Layer,Nodes)=(this.Find<Grid>("AiAskLayer"),this.Find<ListView>("Nodes"));
        var Before=Nodes.Items.Count;
        var Listed=await this.Page.DriveStudio(["list",""],false,CancellationToken.None);
        Require(Listed.Contains("保存",StringComparison.Ordinal)&&Listed.Contains("軽い表示",StringComparison.Ordinal),"操作の一覧が足りません。");
        Require(!Listed.Contains("\t送信\t",StringComparison.Ordinal),"AI に、送信のボタンを見せています。");
        await Refused(["click","送信"],false,"AI が、自分の送信のボタンを押せます。");
        Require(!this.Page.AiMayTouch(Ui.Button("run",DccExternalGenPane.ApproveLabel))&&this.Page.AiMayTouch(Ui.Button("run","実行")),"AI が、料金のかかる送信を承認できます。");
        await Refused(["do","軽い表示"],true,"「教える」の間に、AI が操作できます。");
        var Asking=this.Page.DriveStudio(["do","選んだ物を削除"],false,CancellationToken.None);
        await this.Settle(200);
        Require(Layer.Visibility==Visibility.Visible&&!Asking.IsCompleted,"消す前に、作者へ尋ねていません。");
        await this.Click(this.Find<Button>("AiAskRefuse"));
        await this.Settle(200);
        Require(Asking.IsFaulted&&Layer.Visibility==Visibility.Collapsed,"断っても、AI の操作が止まりません。");
        Require(Nodes.Items.Count==Before,"断ったのに、物が消えました。");
        Require(this.Find<Control>("WorkArea").IsEnabled,"AI の操作の後に、画面が使えなくなりました。");
        // 名前の変更は、開いた欄に値を入れて決める。画面を止めている間もできること。
        this.Page.LockWork();
        try{
            await this.Page.DriveStudio(["do","選んだ物の名前を変える"],false,CancellationToken.None);
            await this.Page.DriveStudio(["set","名前","AI が付けた名前"],false,CancellationToken.None);
            await this.Settle(200);
            Require(!this.Find<Control>("WorkArea").IsEnabled,"AI の操作の後に、画面が止まっていません。");
        }finally{this.Page.UnlockWork();}
        Require(this.Find<TextBlock>("EntityTitle").Text=="AI が付けた名前",$"AI が、名前を変えられません。 {this.Find<TextBlock>("EntityTitle").Text}");
        await this.Page.DriveStudio(["do","元に戻す"],false,CancellationToken.None);
        async Task Refused(string[] Args,bool Teach,string Message){
            try{await this.Page.DriveStudio(Args,Teach,CancellationToken.None);}
            catch(InvalidOperationException){return;}
            throw new InvalidOperationException(Message);
        }
    }
}
