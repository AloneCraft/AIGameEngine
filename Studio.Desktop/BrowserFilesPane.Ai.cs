using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AIGameEngine.Studio;

public sealed partial class BrowserFilesPane {
    private static readonly HttpClient AiClient=new(){Timeout=TimeSpan.FromMinutes(2)};

    private async void AskAboutFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not { } Saved){return;}
        var Before=this.SceneDraft();
        var Prompt=new TextBox{Header="選択中のファイルを AI に送る",PlaceholderText="変更したい内容",AcceptsReturn=true,Height=110,MaxLength=4000,TextWrapping=TextWrapping.Wrap};
        var Request=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title="AI チャット · "+Before.Path,
            Content=Prompt,PrimaryButtonText="送信",CloseButtonText="閉じる",IsPrimaryButtonEnabled=false};
        Request.Opened+=(_,_)=>Prompt.Focus(FocusState.Programmatic);
        Prompt.TextChanged+=(_,_)=>Request.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Prompt.Text);
        if(await Request.ShowAsync()!=ContentDialogResult.Primary){return;}
        this.Status.Text="AI の応答を待っています…";
        var (Message,Replacement)=await RequestProposal(Before,Prompt.Text.Trim());
        var Answer=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title="AI の応答",CloseButtonText="閉じる"};
        var Transcript=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxHeight=140,Text=Message};
        if(Replacement==null||Replacement==Before.Text){
            Answer.Content=Transcript;
            await Answer.ShowAsync();
            this.Status.Text="AI の応答を確認しました。";
            return;
        }
        if(ChangeDescription.IsScene(Before.Path)){
            SceneEditing.ValidateEntityIds(Before with{Text=Replacement});
        }else if(Before.Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            using var Json=JsonDocument.Parse(Replacement);
        }
        var Diff=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            Height=250,Text=ChangeDescription.Describe(Before,Replacement)};
        Answer.Content=new StackPanel{Spacing=8,Children={Transcript,Diff}};
        Answer.PrimaryButtonText="作業中の内容に反映";
        Answer.CloseButtonText="却下";
        Answer.DefaultButton=ContentDialogButton.Close;
        if(await Answer.ShowAsync()!=ContentDialogResult.Primary){
            this.Status.Text="提案を却下しました。";
            return;
        }
        if(this.SceneDraft()!=Before||(await BrowserProjectStorage.Read(Saved.Path)).Revision!=Saved.Revision){
            throw new IOException("作業中のファイルが変わりました。再読込してから提案を作り直してください。");
        }
        var Selection=this.SelectedNode?.Id??this.PendingSelection;
        this.Editor.Text=Replacement;
        if(this.SceneMode.IsChecked==true){this.LoadHierarchy(Selection);}
        if(this.IsScene&&this.PreviewedScenePath==Before.Path){
            await this.UpdateScenePreview(this.SceneDraft(),Selection,OpenViewport:false);
        }
        this.Status.Text="提案を反映しました。保存で作業フォルダーに書き込みます。";
    });

    private static async Task<(string Message,string? Replacement)> RequestProposal(Document Before,string Prompt){
        if(!OperatingSystem.IsBrowser()){throw new PlatformNotSupportedException("ブラウザー版 Studio で AI チャットを開いてください。");}
        if(Encoding.UTF8.GetByteCount(Before.Text)>256*1024){throw new IOException("AI に送るファイルは 256 KiB 以下にしてください。");}
        using var Page=System.Runtime.InteropServices.JavaScript.JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var BaseUri=new Uri(Page!.GetPropertyAsString("baseURI")!);
        var Payload=new JsonObject{["path"]=Before.Path,["text"]=Before.Text,["prompt"]=Prompt};
        using var Request=new HttpRequestMessage(HttpMethod.Post,new Uri(BaseUri,".aige/studio/proposal")) {
            Content=new StringContent(Payload.ToJsonString(),Encoding.UTF8,"application/json")
        };
        Request.Headers.Add("X-Aige-Studio","proposal");
        using var Response=await AiClient.SendAsync(Request);
        if(Response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.ServiceUnavailable){
            throw new IOException("この Studio の配信先に AI の接続が設定されていません。");
        }
        if(Response.StatusCode==HttpStatusCode.UnprocessableEntity){
            throw new IOException("AI の提案を元のファイルに照合できませんでした。変更箇所を指定して再試行してください。");
        }
        if(!Response.IsSuccessStatusCode){throw new IOException($"AI の接続に失敗しました（HTTP {(int)Response.StatusCode}）。");}
        using var Json=JsonDocument.Parse(await Response.Content.ReadAsStringAsync());
        var Value=Json.RootElement;
        return (Value.GetProperty("message").GetString()??"",Value.GetProperty("replacement").GetString());
    }
}
