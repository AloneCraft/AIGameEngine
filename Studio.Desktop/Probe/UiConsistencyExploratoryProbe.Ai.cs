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
        Effort.SelectedItem="低";
        await this.Settle(80);
        Picker.SelectedIndex=Array.IndexOf(AiService.All,AiService.Anthropic);
        await this.Settle(150);
        Require(Model.SelectedIndex==0&&Effort.SelectedIndex==0,"ほかの接続先の設定が混ざりました。");
        Picker.SelectedIndex=Array.IndexOf(AiService.All,AiService.Claude);
        await this.Settle(150);
        Require((string)Model.SelectedItem=="Haiku"&&(string)Effort.SelectedItem=="低","選んだモデルと深さを覚えていません。");
        Picker.SelectedIndex=Array.FindIndex(AiService.All,Item=>Item.Title==Before);
        await this.Settle(80);
        Shown.IsOpen=false;
        await this.Settle(150);
    }
}
