using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

/// <summary>コンテンツブラウザを、画面に出ている名前だけで動かす。</summary>
internal static class ContentProbe{
    private const string CrumbEnd=" へ移動";

    /// <summary>ファイルの一覧は裏で集めるので、出るまで待ってから選ぶ。</summary>
    internal static async Task Choose(ContentBrowserPane Browser,string Path){
        for(var Attempt=0;Attempt<200;Attempt++){
            Browser.Follow(Path);
            if(Browser.Selected?.Path==Path){return;}
            await Task.Delay(50);
        }
        throw new InvalidDataException("コンテンツブラウザに「"+Path+"」がありません。");
    }
    /// <summary>場所の並びのうち、いま見ているフォルダーの名前。</summary>
    internal static string? Here(ContentBrowserPane Browser)=>(string?)Crumbs(Browser).LastOrDefault()?.Content;
    internal static async Task GoTop(ContentBrowserPane Browser,string Name){
        ((IInvokeProvider)new ButtonAutomationPeer(Crumbs(Browser).Single(Item=>(string?)Item.Content==Name))).Invoke();
        await Task.Yield();
    }
    internal static TextBox Search(ContentBrowserPane Browser)=>AssetReferenceProbe.Descendants(Browser).OfType<TextBox>()
        .Single(static Item=>AutomationProperties.GetName(Item).StartsWith("検索 ",StringComparison.Ordinal));
    private static IEnumerable<Button> Crumbs(ContentBrowserPane Browser)=>AssetReferenceProbe.Descendants(Browser).OfType<Button>()
        .Where(static Item=>AutomationProperties.GetName(Item).EndsWith(CrumbEnd,StringComparison.Ordinal));
}
