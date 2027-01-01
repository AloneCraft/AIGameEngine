using System.Globalization;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// 外のサービスに素材を作ってもらう画面。送る内容と金額を見せてから実行し、受け取った素材をゲームに保存する。鍵は環境変数の名前だけを扱う。
/// </summary>
internal sealed class DccExternalGenPane:UserControl{
    /// <summary>料金のかかる送信を、作者が承認するボタン。AI には押させない。</summary>
    internal const string ApproveLabel="この内容で実行";
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly Action Refresh;
    private readonly Func<DccHttpGeneratorConfig,IExternalGenerator> Connect;
    private readonly DccLocalPreviewGenerator LocalGenerator=new("LocalPreviewAI");
    private readonly StackPanel Form=new(){Spacing=UiScale.Gap},HistoryList=new(){Spacing=UiScale.Gap};
    private readonly Image ResultImage=new(){Stretch=Stretch.Uniform};
    private readonly Button RunButton,CancelButton;
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private bool UsesHttp;
    private string Endpoint="https://api.openai.com/v1/images/generations",Model="gpt-image-1",KeyName="AIGE_EXTERNAL_AI_KEY";
    private string AssetName="generated",Prompt="苔むした石畳のファンタジー門",License="",Cost="";
    private CancellationTokenSource? Running;

    /// <param name="Refresh">素材が増えた後に呼ぶ。</param>
    /// <param name="Connect">送り先を作る。試験では、手元の偽の応答に替える。</param>
    internal DccExternalGenPane(Action<string> Notify,Func<string> GameDirectory,Action Refresh,Func<DccHttpGeneratorConfig,IExternalGenerator>? Connect=null){
        this.Notify=Notify;
        this.GameDirectory=GameDirectory;
        this.Refresh=Refresh;
        this.Connect=Connect??(static Config=>new DccHttpExternalGenerator(Config));
        this.RunButton=Ui.PrimaryButton("run","内容と金額を確かめる");
        this.RunButton.Click+=(_,_)=>DccRecipeBar.Attempt(this.Tell,this.ShowConfirmation);
        this.CancelButton=Ui.Button("stop","待つのをやめる",()=>this.Running?.Cancel());
        this.CancelButton.IsEnabled=false;
        var Top=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Top.Children.Add(this.RunButton);
        Top.Children.Add(this.CancelButton);
        var Main=new Grid{RowSpacing=UiScale.Gap};
        Main.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Main.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        AutomationProperties.SetName(this.ResultImage,"受け取った絵");
        Main.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.ResultImage});
        var History=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.HistoryList};
        Grid.SetRow(History,1);
        Main.Children.Add(History);
        this.Content=DccFields.Layout(Top,Main,this.Form,this.SummaryText,SideWidth:360);
        this.FillForm();
        this.FillHistory();
    }

    private void Tell(string Message){
        this.SummaryText.Text=Message;
        this.Notify(Message);
    }

    private void FillForm(){
        this.Form.Children.Clear();
        var Put=this.Form.Children;
        Put.Add(Ui.Line("ai","頼む内容"));
        Put.Add(DccFields.Choice("送り先",[("local","送らずに流れだけ確かめる"),("http","外のサービス（OpenAI と同じ形式）")],this.UsesHttp?"http":"local",Value=>{
            this.UsesHttp=Value=="http";
            this.FillForm();
        }));
        Put.Add(DccFields.Text("素材の名前",this.AssetName,Value=>this.AssetName=Value.Trim()));
        Put.Add(DccFields.Text("作る物の指示",this.Prompt,Value=>this.Prompt=Value,HasLines:true));
        Put.Add(DccFields.Text("使う条件の控え",this.License,Value=>this.License=Value.Trim(),"そのサービスの規約での扱い"));
        if(!this.UsesHttp){
            Put.Add(DccFields.Note("確認用です。どこにも送らず、素材も作りません。記録だけが残ります。"));
            return;
        }
        Put.Add(DccFields.Text("URL",this.Endpoint,Value=>this.Endpoint=Value.Trim(),"https://"));
        Put.Add(DccFields.Text("モデル",this.Model,Value=>this.Model=Value.Trim()));
        Put.Add(DccFields.Text("およその金額（ドル）",this.Cost,Value=>this.Cost=Value.Trim(),"1 回分。サービスの料金表で確かめる"));
        Put.Add(DccFields.Text("鍵の環境変数の名前",this.KeyName,Value=>this.KeyName=Value.Trim()));
        Put.Add(DccFields.Note("鍵そのものは、ここに書かないでください。Windows の環境変数に入れておくと、送るときだけ読みます。保存も表示もしません。送るのは、モデルの名前と指示だけです。"));
    }

    private void ShowConfirmation(){
        if(this.Prompt.Trim().Length==0){throw new InvalidOperationException("作る物の指示を書いてください。");}
        if(this.AssetName.Length==0){throw new InvalidOperationException("素材の名前を書いてください。");}
        IExternalGenerator Generator=this.LocalGenerator;
        var (Model,Price,Where)=("preview-v1",0m,"どこにも送りません（確認用）");
        if(this.UsesHttp){
            if(!decimal.TryParse(this.Cost,NumberStyles.Number,CultureInfo.InvariantCulture,out Price)||Price<0m){throw new InvalidOperationException("1 回分のおよその金額を、ドルの数で書いてください。分からないときは、サービスの料金表で確かめてください。");}
            if(this.Model.Length==0){throw new InvalidOperationException("モデルの名前を書いてください。");}
            Generator=this.Connect(new DccHttpGeneratorConfig("HttpExternalAI",this.Endpoint,this.Model,this.KeyName));
            (Model,Where)=(this.Model,this.Endpoint);
        }
        var Request=new DccExternalGenerationRequest(Generator.ProviderName,Model,this.Prompt.Trim(),this.License,Price,AuthorApproved:true);
        var Name=this.AssetName;
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(420)};
        var Popup=Ui.Flyout(Panel);
        foreach(var Line in new[]{"送り先："+Where,"モデル："+Model,"指示："+Request.Prompt,$"およその金額：{Price.ToString("0.####",CultureInfo.InvariantCulture)} ドル"}){Panel.Children.Add(Ui.Text(Line));}
        Panel.Children.Add(Ui.PrimaryButton("run",ApproveLabel,()=>{
            Popup.Hide();
            _=this.Generate(Generator,Request,Name);
        }));
        Popup.ShowAt(this.RunButton);
    }

    internal async Task Generate(IExternalGenerator Generator,DccExternalGenerationRequest Request,string Name){
        if(this.Running!=null){return;}
        using var Cancel=new CancellationTokenSource();
        this.Running=Cancel;
        this.RunButton.IsEnabled=false;
        this.CancelButton.IsEnabled=true;
        this.SummaryText.Text="返事を待っています…（ほかの作業を続けられます）";
        try{
            // 待つ間にゲームを切り替えても、頼んだゲームに保存する。
            var Game=this.GameDirectory();
            var IsPreview=ReferenceEquals(Generator,this.LocalGenerator);
            var Result=await DccExternalGeneratorGateway.RunAsync(Generator,Request,DateTimeOffset.UtcNow,Cancel.Token);
            var Entry=DccAssetBridge.SaveGeneratedMedia(Game,Name,Request,Result,IsPreview);
            if(IsPreview){
                this.Tell("確認用：素材は作っていません。記録だけを残しました。");
            }else{
                this.Tell("保存しました · "+string.Join("、",Entry.Files));
                this.ShowPicture(Game,Entry);
                this.Refresh();
            }
            this.FillHistory();
        }catch(OperationCanceledException)when(Cancel.IsCancellationRequested){
            this.Tell("待つのをやめました。相手にはもう届いていて、料金がかかることがあります。");
        }catch(OperationCanceledException){
            this.Tell("5 分待っても返事がないので、やめました。料金がかかっていることがあります。");
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.Tell("作れませんでした。"+Error.Message);
        }finally{
            this.Running=null;
            this.RunButton.IsEnabled=true;
            this.CancelButton.IsEnabled=false;
        }
    }

    private void ShowPicture(string Game,DccGenerationEntry Entry){
        this.ResultImage.Source=null;
        if(Entry.Files.FirstOrDefault(static File=>Path.GetExtension(File) is ".png" or ".jpg") is not {} Found){return;}
        using var Read=SKBitmap.Decode(Path.Combine(Game,Found));
        if(Read==null){return;}
        using var Shown=Read.Copy(SKColorType.Bgra8888);
        this.ResultImage.Source=StudioPage.ToBitmap(Shown);
    }

    private void FillHistory()=>DccRecipeBar.Attempt(this.Tell,()=>{
        var Game=this.GameDirectory();
        var Entries=DccAssetBridge.ReadGenerationLog(Game);
        this.HistoryList.Children.Clear();
        this.HistoryList.Children.Add(Ui.Line("log","このゲームの記録",Entries.Count+" 件"));
        if(Entries.Count==0){this.HistoryList.Children.Add(DccFields.Note("まだ記録はありません。"));}
        foreach(var Entry in Entries){
            var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
            Card.Children.Add(Ui.Line(Entry.IsPreview?"help":"ok",Entry.IsPreview?"確認用（素材は作っていません）":string.Join("、",Entry.Files),Entry.GeneratedAtUtc.ToLocalTime().ToString("yyyy/MM/dd HH:mm",CultureInfo.InvariantCulture)));
            Card.Children.Add(DccFields.Note($"{Entry.ModelName} · およそ {Entry.EstimatedCostUsd.ToString("0.####",CultureInfo.InvariantCulture)} ドル · 指示：{Entry.Prompt}"+(Entry.LicenseTerms.Length>0?" · 条件："+Entry.LicenseTerms:"")));
            if(Entry.Files.Count>0){Card.Children.Add(Ui.Button("eye","絵を見る",()=>DccRecipeBar.Attempt(this.Tell,()=>this.ShowPicture(Game,Entry))));}
            this.HistoryList.Children.Add(Card);
        }
    });
}
