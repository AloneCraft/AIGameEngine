using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class BrowserFilesPane{
    private static readonly HttpClient AiClient=new(){Timeout=TimeSpan.FromMinutes(2)};

    private async void AskAboutFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not {} Saved){return;}
        var Before=this.SceneDraft();
        var Prompt=new TextBox{Header=T("選択中のファイルを AI に送る","Send the selected file to AI","Enviar el archivo seleccionado a la IA","将所选文件发送给 AI","선택한 파일을 AI에게 보내기"),PlaceholderText=T("変更したい内容","What to change","Qué quiere cambiar","想要修改的内容","바꾸고 싶은 내용"),AcceptsReturn=true,Height=110,MaxLength=4000,TextWrapping=TextWrapping.Wrap};
        var Request=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title=T("AI チャット · ","AI chat · ","Chat con IA · ","AI 聊天 · ","AI 채팅 · ")+Before.Path,
            Content=Prompt,PrimaryButtonText=T("送信","Send","Enviar","发送","보내기"),CloseButtonText=T("閉じる","Close","Cerrar","关闭","닫기"),IsPrimaryButtonEnabled=false};
        Request.Opened+=(_,_)=>Prompt.Focus(FocusState.Programmatic);
        Prompt.TextChanged+=(_,_)=>Request.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Prompt.Text);
        if(await Request.ShowAsync()!=ContentDialogResult.Primary){return;}
        this.Status.Text=T("AI の応答を待っています…","Waiting for the AI response…","Esperando la respuesta de la IA…","正在等待 AI 的回复…","AI 응답을 기다리는 중…");
        var (Message,Replacement)=await RequestProposal(Before,Prompt.Text.Trim());
        var Answer=new ContentDialog{XamlRoot=this.XamlRoot,RequestedTheme=ElementTheme.Dark,Title=T("AI の応答","AI response","Respuesta de la IA","AI 的回复","AI 응답"),CloseButtonText=T("閉じる","Close","Cerrar","关闭","닫기")};
        var Transcript=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MaxHeight=140,Text=Message};
        if(Replacement==null||Replacement==Before.Text){
            Answer.Content=Transcript;
            await Answer.ShowAsync();
            this.Status.Text=T("AI の応答を確認しました。","AI response reviewed.","Respuesta de la IA revisada.","已查看 AI 的回复。","AI 응답을 확인했습니다.");
            return;
        }
        if(ChangeDescription.IsScene(Before.Path)){
            SceneEditing.ValidateEntityIds(Before with{Text=Replacement});
        }else if(Before.Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            using var Json=JsonDocument.Parse(Replacement);
        }
        var Diff=new TextBox{IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
            Height=250,Text=ChangeDescription.Describe(Before,Replacement)};
        Answer.Content=new StackPanel{Spacing=2,Children={Transcript,Diff}};
        Answer.PrimaryButtonText=T("作業中の内容に反映","Apply to working copy","Aplicar a la copia de trabajo","应用到正在编辑的内容","작업 중인 내용에 반영");
        Answer.CloseButtonText=T("却下","Reject","Rechazar","拒绝","거부");
        Answer.DefaultButton=ContentDialogButton.Close;
        if(await Answer.ShowAsync()!=ContentDialogResult.Primary){
            this.Status.Text=T("提案を却下しました。","Proposal rejected.","Propuesta rechazada.","已拒绝提案。","제안을 거부했습니다.");
            return;
        }
        if(this.SceneDraft()!=Before||(await BrowserProjectStorage.Read(Saved.Path)).Revision!=Saved.Revision){
            throw new IOException(T("作業中のファイルが変わりました。再読込してから提案を作り直してください。","The file being edited has changed. Reload it and create the proposal again.","El archivo en edición ha cambiado. Vuelva a cargarlo y cree de nuevo la propuesta.","正在编辑的文件已更改。请重新加载后再生成提案。","작업 중인 파일이 바뀌었습니다. 다시 불러온 뒤 제안을 새로 만드세요."));
        }
        var Selection=this.SelectedNode?.Id??this.PendingSelection;
        this.Editor.Text=Replacement;
        if(this.SceneMode.IsChecked==true){this.LoadHierarchy(Selection);}
        if(this.IsScene&&this.PreviewedScenePath==Before.Path){
            await this.UpdateScenePreview(this.SceneDraft(),Selection,OpenViewport:false);
        }
        this.Status.Text=T("提案を反映しました。保存で作業フォルダーに書き込みます。","Proposal applied. Save to write it to the work folder.","Propuesta aplicada. Guarde para escribirla en la carpeta de trabajo.","已应用提案。保存后写入工作文件夹。","제안을 반영했습니다. 저장하면 작업 폴더에 기록됩니다.");
    });

    private static async Task<(string Message,string? Replacement)> RequestProposal(Document Before,string Prompt){
        if(!OperatingSystem.IsBrowser()){throw new PlatformNotSupportedException(T("ブラウザー版 Studio で AI チャットを開いてください。","Open AI chat in the browser version of Studio.","Abra el chat con IA en la versión de navegador de Studio.","请在浏览器版 Studio 中打开 AI 聊天。","브라우저 버전 Studio에서 AI 채팅을 여세요."));}
        if(Encoding.UTF8.GetByteCount(Before.Text)>256*1024){throw new IOException(T("AI に送るファイルは 256 KiB 以下にしてください。","Files sent to AI must be 256 KiB or smaller.","Los archivos enviados a la IA deben ocupar 256 KiB como máximo.","发送给 AI 的文件须不超过 256 KiB。","AI에게 보낼 파일은 256 KiB 이하여야 합니다."));}
        using var Page=System.Runtime.InteropServices.JavaScript.JSHost.GlobalThis.GetPropertyAsJSObject("document");
        var BaseUri=new Uri(Page!.GetPropertyAsString("baseURI")!);
        var Payload=new JsonObject{["path"]=Before.Path,["text"]=Before.Text,["prompt"]=Prompt};
        using var Request=new HttpRequestMessage(HttpMethod.Post,new Uri(BaseUri,".aige/studio/proposal")){
            Content=new StringContent(Payload.ToJsonString(),Encoding.UTF8,"application/json")
        };
        Request.Headers.Add("X-Aige-Studio","proposal");
        using var Response=await AiClient.SendAsync(Request);
        if(Response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.ServiceUnavailable){
            throw new IOException(T("この Studio の配信先に AI の接続が設定されていません。","No AI connection is configured on the server hosting this Studio.","El servidor que publica este Studio no tiene configurada la conexión con la IA.","此 Studio 的发布服务器未配置 AI 连接。","이 Studio의 배포처에 AI 연결이 설정되어 있지 않습니다."));
        }
        if(Response.StatusCode==HttpStatusCode.UnprocessableEntity){
            throw new IOException(T("AI の提案を元のファイルに照合できませんでした。変更箇所を指定して再試行してください。","The AI proposal could not be matched to the original file. Specify the place to change and try again.","No se pudo cotejar la propuesta de la IA con el archivo original. Indique el punto a cambiar e inténtelo de nuevo.","无法将 AI 的提案与原文件对应。请指明修改位置后重试。","AI의 제안을 원본 파일과 대조할 수 없습니다. 바꿀 위치를 지정해 다시 시도하세요."));
        }
        if(!Response.IsSuccessStatusCode){throw new IOException(T($"AI の接続に失敗しました（HTTP {(int)Response.StatusCode}）。",$"Could not connect to AI (HTTP {(int)Response.StatusCode}).",$"No se pudo conectar con la IA (HTTP {(int)Response.StatusCode}).",$"连接 AI 失败（HTTP {(int)Response.StatusCode}）。",$"AI 연결에 실패했습니다(HTTP {(int)Response.StatusCode})."));}
        using var Json=JsonDocument.Parse(await Response.Content.ReadAsStringAsync());
        var Value=Json.RootElement;
        return (Value.GetProperty("message").GetString()??"",Value.GetProperty("replacement").GetString());
    }
}
