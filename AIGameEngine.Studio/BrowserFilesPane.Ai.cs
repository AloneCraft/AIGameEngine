using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace AIGameEngine.Studio;
public sealed partial class BrowserFilesPane{
    private static readonly HttpClient AiClient=new(){Timeout=TimeSpan.FromMinutes(2)};
    private const int AiFileLimit=8,AiFileBytes=256*1024,AiContextBytes=512*1024;
    private string[]AiContextFiles=[];
    private readonly Dictionary<string,(Document Before,string After)[]>AiUndoByProject=new(StringComparer.Ordinal);
    private(Document Saved,string Before,string After)?PendingAiUndo;
    private static string?AiProject(string Path){
        var Separator=Path.IndexOf('/');
        if(Separator>0){
            return Path[..Separator];
        }else{
            return null;
        }
    }
    private string TextBeforeAi(Document Saved){
        if(this.Editor.Text==this.DisplayedText){
            return Saved.Text;
        }else{
            return this.TextForStorage(Saved);
        }
    }
    private void RecordAiUndo(Document[]Updated,IReadOnlyList<string>Originals){
        if(Updated.Length==0||AiProject(Updated[0].Path)is not{}Project){return;}
        this.AiUndoByProject[Project]=Updated.Select((File,Index)=>(File,Originals[Index])).ToArray();
    }
    private async void UndoAiChanges(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not{}Current||AiProject(Current.Path)is not{}Project||
            !this.AiUndoByProject.TryGetValue(Project,out var Changes)){return;}
        if(this.Editor.Text!=this.DisplayedText){throw new IOException("未保存の編集を保存または破棄してから AI の変更を元に戻してください。");}
        var Selection=this.SelectedNode?.Id??this.PendingSelection;
        var Updated=await BrowserProjectStorage.SaveChanges(Changes);
        this.AiUndoByProject.Remove(Project);
        await this.RefreshAiFiles(Updated,Current.Path,Selection);
        this.Status.Text="承認した AI の変更を元に戻しました";
    });
    private static bool IsAiProjectText(string Path)=>Path.IndexOf('/')>0&&
        (Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)||Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
    private bool IsAiCompanion(string Active,string Path)=>IsAiProjectText(Active)&&IsAiProjectText(Path)&&Path!=Active&&
        Path.StartsWith(Active[..(Active.IndexOf('/')+1)],StringComparison.Ordinal);
    private string[]AiCompanions(string Active)=>this.AiContextFiles.Where(Path=>this.IsAiCompanion(Active,Path)&&
        this.Paths.Contains(Path,StringComparer.Ordinal)).ToArray();
    private async void ChooseAiFiles(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not{}Current||!IsAiProjectText(Current.Path)){return;}
        var Paths=this.Paths.Where(Path=>this.IsAiCompanion(Current.Path,Path)).ToArray();
        var Content=new StackPanel{Spacing=2};
        Content.Children.Add(new TextBlock{Text=Current.Path,TextWrapping=TextWrapping.Wrap});
        var Items=new StackPanel{Spacing=2};
        Content.Children.Add(new ScrollViewer{MaxHeight=320,Content=Items});
        var Chosen=this.AiContextFiles.ToHashSet(StringComparer.Ordinal);
        var Rows=Paths.Select(Path=>new CheckBox{Content=Path,Tag=Path,IsChecked=Chosen.Contains(Path)}).ToArray();
        foreach(var Row in Rows){Items.Children.Add(Row);}
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title="AI に送るファイル",
            Content=Content,PrimaryButtonText="対象を決定",CloseButtonText="戻る",DefaultButton=ContentDialogButton.Primary};
        void UpdateSelection(object?Sender,RoutedEventArgs Args)=>Dialog.IsPrimaryButtonEnabled=Rows.Count(Row=>Row.IsChecked==true)<AiFileLimit;
        foreach(var Row in Rows){Row.Checked+=UpdateSelection;Row.Unchecked+=UpdateSelection;}
        if(await Dialog.ShowAsync()==ContentDialogResult.Primary){
            this.AiContextFiles=Rows.Where(Row=>Row.IsChecked==true).Select(Row=>(string)Row.Tag).ToArray();
        }
    });
    private async void AskAboutFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not{}Saved){return;}
        var Prompt=this.AiPrompt.Text.Trim();
        if(Prompt.Length==0){return;}
        var Before=this.SceneDraft();
        string?Selection=null;
        if(this.IsScene){
            Selection=this.SelectedNode?.Id??this.PendingSelection;
        }
        var Companions=this.AiCompanions(Before.Path);
        if(Encoding.UTF8.GetByteCount(Before.Text)>AiFileBytes){throw new IOException("AI に送るファイルは 256 KiB 以下にしてください。");}
        var Endpoint=ProposalEndpoint();
        this.Status.Text="AI の接続設定を確認しています…";
        await CheckProposalAvailability(Endpoint);
        this.Status.Text="AI の応答を待っています…";
        if(Companions.Length>0){
            await this.AskAboutProjectFiles(Endpoint,Saved,Before,Companions,Prompt,Selection);
            return;
        }
        var(Message,Replacement)=await RequestProposal(Endpoint,Before,Prompt,Selection);
        this.AiHistory.Text+=$"{Before.Path}\nあなた　{Prompt}\n\nAI　{Message}\n\n";
        if(this.AiPrompt.Text.Trim()==Prompt){this.AiPrompt.Text="";}
        if(Replacement==null||Replacement==Before.Text){
            this.Status.Text="AI の応答を受信しました。";
            return;
        }
        ValidateAiChange(Before,Replacement);
        var Diff=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            Height=250,Text=ChangeDescription.Describe(Before,Replacement)};
        var Answer=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title="AI の変更を確認",
            Content=Diff,PrimaryButtonText="作業中の内容に反映",CloseButtonText="却下",DefaultButton=ContentDialogButton.Close};
        if(await Answer.ShowAsync()!=ContentDialogResult.Primary){
            this.Status.Text="提案を却下しました。";
            return;
        }
        if(this.SceneDraft()!=Before||(await BrowserProjectStorage.Read(Saved.Path)).Revision!=Saved.Revision){
            throw new IOException("作業中のファイルが変わりました。再読込してから提案を作り直してください。");
        }
        var Original=this.TextBeforeAi(Saved);
        this.Editor.Text=Replacement;
        this.PendingAiUndo=(Saved,Original,this.TextForStorage(Saved));
        if(this.SceneMode.IsChecked==true){this.LoadHierarchy(Selection);}
        if(this.IsScene&&this.PreviewedScenePath==Before.Path){
            await this.UpdateScenePreview(this.SceneDraft(),Selection,OpenViewport:false);
        }
        this.Status.Text="提案を反映しました。保存で作業フォルダーに書き込みます。";
    });
    private async Task AskAboutProjectFiles(Uri Endpoint,Document Saved,Document Before,string[]Companions,string Prompt,string?Selection){
        var Files=new List<Document>{Before};
        foreach(var Path in Companions){Files.Add(await BrowserProjectStorage.Read(Path));}
        if(Files.Count>AiFileLimit||Files.Any(File=>Encoding.UTF8.GetByteCount(File.Text)>AiFileBytes)||
            Files.Sum(File=>Encoding.UTF8.GetByteCount(File.Text))>AiContextBytes){
            throw new IOException("AI に送る対象は 8 ファイル、1 ファイル 256 KiB、合計 512 KiB までです。");
        }
        var ByPath=Files.ToDictionary(File=>File.Path,StringComparer.Ordinal);
        var Input=new JsonArray();
        foreach(var File in Files){
            string?ファイルの選択=null;
            if(File.Path==Before.Path){
                ファイルの選択=Selection;
            }
            Input.Add((JsonNode)ProposalFile(File,ファイルの選択));
        }
        using var Response=await SendProposal(Endpoint,new JsonObject{["files"]=Input,["prompt"]=Prompt});
        var Root=Response.RootElement;
        var Message=Root.GetProperty("message").GetString()??"";
        this.AiHistory.Text+=$"{string.Join("\n",ByPath.Keys)}\nあなた　{Prompt}\n\nAI　{Message}\n\n";
        if(this.AiPrompt.Text.Trim()==Prompt){this.AiPrompt.Text="";}
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        var Changes=new List<(Document Before,string After,CheckBox Choice)>();
        var Choices=new StackPanel{Spacing=2};
        foreach(var Change in Root.GetProperty("changes").EnumerateArray()){
            string?Path=Change.GetProperty("path").GetString(),After=Change.GetProperty("replacement").GetString();
            if(Path is null||After is null||!ByPath.TryGetValue(Path,out var File)||!Seen.Add(Path)||Encoding.UTF8.GetByteCount(After)>AiFileBytes){
                throw new IOException("AI の提案を対象ファイルに照合できませんでした。");
            }
            if(File.Text==After){continue;}
            ValidateAiChange(File,After);
            var Choice=new CheckBox{Content=Path,IsChecked=true};
            Choices.Children.Add(Choice);
            Choices.Children.Add(new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
                Height=120,Text=ChangeDescription.Describe(File,After)});
            Changes.Add((File,After,Choice));
        }
        if(Changes.Count==0){this.Status.Text="AI の応答を受信しました。";return;}
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title="AI の変更を確認",
            Content=new ScrollViewer{MaxHeight=440,Content=Choices},PrimaryButtonText="選択した変更を保存",
            CloseButtonText="却下",DefaultButton=ContentDialogButton.Close};
        foreach(var(_,_,Choice)in Changes){
            Choice.Checked+=(_,_)=>Dialog.IsPrimaryButtonEnabled=true;
            Choice.Unchecked+=(_,_)=>Dialog.IsPrimaryButtonEnabled=Changes.Any(Change=>Change.Choice.IsChecked==true);
        }
        if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){this.Status.Text="提案を却下しました。";return;}
        if(this.SceneDraft()!=Before){
            throw new IOException("作業中のファイルが変わりました。提案を作り直してください。");
        }
        var Writes=Changes.Where(Change=>Change.Choice.IsChecked==true)
            .Select(Change=>{
                if(Change.Before.Path==Before.Path){
                    var 改行="\n";
                    if(Saved.Text.Contains("\r\n",StringComparison.Ordinal)){
                        改行="\r\n";
                    }
                    return(Before:Saved,After:Change.After.ReplaceLineEndings(改行));
                }else{
                    return(Before:Change.Before,After:Change.After);
                }
            }).ToArray();
        var Updated=await BrowserProjectStorage.SaveChanges(Writes);
        this.RecordAiUndo(Updated,Writes.Select(Change=>{
            if(Change.Before.Path==Before.Path){
                return this.TextBeforeAi(Saved);
            }else{
                return Change.Before.Text;
            }
        }).ToArray());
        if(Updated.Any(File=>File.Path==Before.Path)){this.PendingAiUndo=null;}
        await this.RefreshAiFiles(Updated,Before.Path,Selection);
        this.Status.Text=$"{Updated.Length} ファイルに提案を保存しました。";
    }
    private async Task RefreshAiFiles(Document[]Updated,string ActivePath,string?Selection){
        if(Updated.FirstOrDefault(File=>File.Path==ActivePath)is{}CurrentFile){
            this.Current=CurrentFile;
            this.Editor.Text=CurrentFile.Text;
            this.DisplayedText=this.Editor.Text;
            if(this.SceneMode.IsChecked==true){this.LoadHierarchy(Selection);}
        }
        if(Updated.FirstOrDefault(File=>File.Path==this.PreviewedScenePath)is{}Preview){
            string?表示する選択=null;
            if(Preview.Path==ActivePath){
                表示する選択=Selection;
            }
            await this.UpdateScenePreview(Preview,表示する選択,OpenViewport:false);
        }
    }
    private static void ValidateAiChange(Document Before,string Replacement){
        if(ChangeDescription.IsScene(Before.Path)){
            SceneEditing.ValidateEntityIds(Before with{Text=Replacement});
        }else if(Before.Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            using var Json=JsonDocument.Parse(Replacement);
        }
    }
    private static Uri ProposalEndpoint(){
        if(!OperatingSystem.IsBrowser()){throw new PlatformNotSupportedException("ブラウザー版 Studio で AI チャットを開いてください。");}
        using var Page=System.Runtime.InteropServices.JavaScript.JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var BaseUri=new Uri(Page!.GetPropertyAsString("baseURI")!);
        return new Uri(BaseUri,".aige/studio/proposal");
    }
    private static async Task CheckProposalAvailability(Uri Endpoint){
        using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var Request=new HttpRequestMessage(HttpMethod.Head,Endpoint);
        Request.Headers.Add("X-Aige-Studio","proposal");
        using var Response=await AiClient.SendAsync(Request,Timeout.Token);
        if(Response.StatusCode!=HttpStatusCode.NoContent){
            throw new IOException("この Studio の配信先に AI の接続が設定されていません。");
        }
    }
    private static async Task<(string Message,string?Replacement)>RequestProposal(Uri Endpoint,Document Before,string Prompt,string?SelectedEntityId){
        var Payload=ProposalFile(Before,SelectedEntityId);
        Payload["prompt"]=Prompt;
        using var Json=await SendProposal(Endpoint,Payload);
        var Value=Json.RootElement;
        return(Value.GetProperty("message").GetString()??"",Value.GetProperty("replacement").GetString());
    }
    private static JsonObject ProposalFile(Document Before,string?SelectedEntityId){
        var Payload=new JsonObject{["path"]=Before.Path,["text"]=Before.Text};
        if(SelectedEntityId is not null){Payload["selectedEntityId"]=SelectedEntityId;}
        return Payload;
    }
    private static async Task<JsonDocument>SendProposal(Uri Endpoint,JsonObject Payload){
        using var Request=new HttpRequestMessage(HttpMethod.Post,Endpoint){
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
        return JsonDocument.Parse(await Response.Content.ReadAsStringAsync());
    }
}
