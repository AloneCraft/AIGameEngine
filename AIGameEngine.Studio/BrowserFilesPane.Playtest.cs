using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace AIGameEngine.Studio;
public sealed partial class BrowserFilesPane{
    private async void RunProject(object Sender,RoutedEventArgs Args)=>await this.RunProject(null);
    private async void RunAndroidProject(object Sender,RoutedEventArgs Args)=>await this.RunProject("android");
    private async void RunAndroidVulkanProject(object Sender,RoutedEventArgs Args)=>await this.RunProject("android-vulkan");
    private Task RunProject(string?AndroidTarget)=>this.Run(async()=>{
        if(this.Current is not{}Current){return;}
        int Split=Current.Path.IndexOf('/');
        if(Split<=0){return;}
        if(!OperatingSystem.IsBrowser()){throw new PlatformNotSupportedException("ブラウザー版 Studio を開いてください。");}
        using var Page=JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var BaseUri=new Uri(Page!.GetPropertyAsString("baseURI")!);
        if(BaseUri.Host!="127.0.0.1"){throw new IOException("ゲームの実行にはローカルの Studio ホストを開いてください。");}
        if(AndroidTarget==null){
            this.PlaytestLink.Visibility=Visibility.Collapsed;
            this.PlaytestLink.NavigateUri=null;
        }
        await this.SavePending();
        var Target=AndroidTarget switch{"android"=>"Android","android-vulkan"=>"Android · Vulkan",_=>"WebGPU"};
        var 行き先=".aige/studio/playtest";
        if(AndroidTarget!=null){
            行き先=".aige/studio/playtest?target="+AndroidTarget;
        }
        var Endpoint=new Uri(BaseUri,行き先);
        this.Status.Text="実行用のプロジェクトを準備しています…";
        using var Reply=JsonDocument.Parse(await BrowserProjectStorage.PlaytestProject(Current.Path[..Split],
            Endpoint.AbsoluteUri,Percent=>{
                if(Percent==100){
                    this.Status.Text=$"{Target} 版をビルドしています…";
                }else{
                    this.Status.Text=$"実行用のプロジェクトを準備しています · {Percent}%";
                }
            }));
        var Result=Reply.RootElement;
        if(AndroidTarget!=null&&Result.TryGetProperty("launched",out var Launched)&&Launched.ValueKind==JsonValueKind.True){
            if(AndroidTarget=="android-vulkan"){
                this.Status.Text="Android · Vulkan を端末で起動しました。";
            }else{
                this.Status.Text="Android 端末で起動しました。";
            }
            return;
        }
        if(AndroidTarget==null&&Result.TryGetProperty("url",out var Url)&&Uri.TryCreate(Url.GetString(),UriKind.Absolute,out var Preview)
            &&Preview.Scheme==Uri.UriSchemeHttp&&Preview.Host=="127.0.0.1"&&Preview.Port!=BaseUri.Port){
            this.PlaytestLink.NavigateUri=new UriBuilder(Preview){Query="physics=1"}.Uri;
            this.PlaytestLink.Content=Current.Path[..Split]+" を開く";
            this.PlaytestLink.Visibility=Visibility.Visible;
            this.Status.Text="WebGPU 版をビルドしました。上のリンクで実行できます。";
            return;
        }
        var DefaultError="実行 URL を取得できませんでした。";
        if(AndroidTarget!=null){
            DefaultError="Android SDK とデバッグ接続を確認してください。";
        }
        string?届いた文=null;
        if(Result.TryGetProperty("message",out var Message)){
            届いた文=Message.GetString();
        }
        var BuildLog=届いた文??DefaultError;
        var Errors=BuildLog.Split('\n').Select(Line=>Line.Trim())
            .Where(Line=>Regex.IsMatch(Line,@"(?:^|:\s+)error(?:\s+[A-Z]+\d+)?\s*:",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            .Distinct(StringComparer.Ordinal).Take(3).ToArray();
        var Source=FindBuildErrorSource(Current.Path[..Split],Errors);
        if(Errors.Length>0){BuildLog="ビルドエラー\n"+string.Join('\n',Errors)+"\n\nビルド出力\n"+BuildLog;}
        var Log=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            Height=250,Text=BuildLog};
        this.Status.Text=$"{Target} 版の実行に失敗しました。";
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title=$"{Target} ビルドログ",Content=Log,CloseButtonText="閉じる"};
        if(Source is{}){Dialog.PrimaryButtonText="エラー箇所を開く";}
        if(await Dialog.ShowAsync()==ContentDialogResult.Primary&&Source is{}Location){
            this.Show(await BrowserProjectStorage.Read(Location.Path));
            this.SelectBuildError(Location.Line,Location.Column);
        }
    });
    private(string Path,int Line,int Column)?FindBuildErrorSource(string Project,IEnumerable<string>Errors){
        foreach(var Error in Errors){
            var Match=Regex.Match(Error,@"^(?<path>.+\.cs)\((?<line>\d+),(?<column>\d+)\):\s+error\s+",
                RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!Match.Success||!int.TryParse(Match.Groups["line"].Value,out var Line)||
                !int.TryParse(Match.Groups["column"].Value,out var Column)||Line<1||Column<1){continue;}
            var PathName=Project+"/"+Match.Groups["path"].Value.Replace('\\','/');
            if(this.Paths.Contains(PathName,StringComparer.Ordinal)){return(PathName,Line,Column);}
        }
        return null;
    }
    private void SelectBuildError(int Line,int Column){
        var Text=this.Editor.Text;
        var Start=0;
        for(var Number=1;Number<Line;Number++){
            var NewLine=Text.IndexOf('\n',Start);
            if(NewLine<0){return;}
            Start=NewLine+1;
        }
        var End=Text.IndexOf('\n',Start);
        if(End<0){End=Text.Length;}
        if(End>Start&&Text[End-1]=='\r'){End--;}
        this.Editor.Focus(FocusState.Programmatic);
        this.Editor.Select(Start+Math.Min(Column-1,End-Start),0);
    }
}
