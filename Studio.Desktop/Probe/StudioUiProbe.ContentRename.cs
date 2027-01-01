using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;

internal sealed partial class StudioUiProbe{
    /// <summary>コンテンツブラウザで、JSON の後ろの部分を出さず、名前の入力欄からファイル名を変えられる。</summary>
    private async Task CheckContentRename(){
        var Browser=this.Find<ContentBrowserPane>("Browser");
        var Status=this.Find<TextBlock>("Status");
        await ContentProbe.Choose(Browser,"Game/"+ScenePath);
        var Before=Browser.Selected!;
        Require(Before.Name=="ProbeUi","JSON の後ろの部分が出ています。 "+Before.Name);
        async Task<TextBox> Begin(){
            await Task.Delay(300);
            Browser.BeginRename(Browser.Selected!);
            await Task.Delay(100);
            return AssetReferenceProbe.Descendants(Browser).OfType<TextBox>().Single(static Box=>AutomationProperties.GetName(Box)=="名前");
        }
        var Input=await Begin();
        Require(Input.Text=="ProbeUi","入力欄の名前が違います。 "+Input.Text);
        Input.Text="ProbeRenamed";
        Browser.FinishRename(Keep:true);
        await ContentProbe.Choose(Browser,"Game/Scenes/ProbeRenamed.json");
        Require(Browser.Selected!.Name=="ProbeRenamed","名前が変わりません。 "+Status.Text);
        await this.Picture("content-renamed");
        // ほかの確認のために、元の名前へ戻す。
        Input=await Begin();
        Input.Text="ProbeUi";
        Browser.FinishRename(Keep:true);
        await ContentProbe.Choose(Browser,"Game/"+ScenePath);
    }
}
