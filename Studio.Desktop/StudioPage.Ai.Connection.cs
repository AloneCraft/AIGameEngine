using System.Diagnostics;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>「送信」の横に並べる、AI の接続先、モデル、考える深さ。</summary>
public sealed partial class StudioPage{
    private const string DefaultModelTitle="既定モデル";
    /// <summary>考える深さの欄は、値だけでは何の欄か分からないので、名前を前に付ける。</summary>
    private const string EffortPrefix="エフォート：";
    private AiConnection Ai=new(AiService.Codex);
    private (string Id,string Title,string[] Efforts)[] AiModels=[];
    private string[] AiEfforts=[];
    private bool FillingAi,AiModelsRead;

    private void InitializeAi(){
        this.Ai=StudioSettings.ReadAi(AiService.Find(StudioSettings.AiService));
        this.ShowAi();
        // キーを使う接続先には、作者が一覧を開くまでつながない。
        if(this.Ai.Service.KeyVariable==null){_=this.ReadAiModels();}
    }

    /// <summary>窓が狭いときは、設定を「送信」の下の段へ移す。</summary>
    private void ArrangeSendRow(object Sender,SizeChangedEventArgs Args){
        var Narrow=Args.NewSize.Width<UiScale.Size(340);
        Grid.SetColumnSpan(this.SendPromptButton,Narrow?4:1);
        foreach(var Part in new FrameworkElement[]{this.AiServiceButton,this.AiModelChoice,this.AiEffortChoice}){Grid.SetRow(Part,Narrow?1:0);}
        this.SendRow.ColumnDefinitions[0].MinWidth=Narrow?0:UiScale.Size(64);
        this.SendRow.ColumnDefinitions[0].Width=Narrow?new(0):new(1,GridUnitType.Star);
        var Gap=new Thickness(0,Narrow?UiScale.Gap:0,0,0);
        this.AiServiceButton.Margin=Gap;
        this.AiModelChoice.Margin=Gap;
        this.AiEffortChoice.Margin=Gap;
    }

    private void UseAi(AiConnection Next){
        var Moved=Next.Service!=this.Ai.Service||Next.Root!=this.Ai.Root;
        this.Ai=Next;
        try{StudioSettings.SaveAi(Next);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.ShowError(Error);}
        if(Moved){
            this.AiModels=[];
            this.AiModelsRead=false;
        }
        this.ShowAi();
        if(!this.AiModelsRead){_=this.ReadAiModels();}
    }

    private async Task ReadAiModels(){
        var Asked=this.Ai;
        try{
            var Found=await AiChat.Models(Asked,AiKeyStore.Read(Asked.Service),this.Lifetime.Token);
            if(Asked.Service!=this.Ai.Service||Asked.Root!=this.Ai.Root){return;}
            this.AiModels=Found;
            this.AiModelsRead=true;
            this.ShowAi();
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            // 一覧を読めなくても、既定のモデルか、名前を入れたモデルは使える。
            Trace.WriteLine(Error.Message);
        }
    }

    private void ShowAi(){
        var Chosen=this.AiModels.FirstOrDefault(Item=>Item.Id==this.Ai.Model);
        if(this.Ai.Model.Length>0&&Chosen.Id==null){this.AiModels=[..this.AiModels,Chosen=(this.Ai.Model,this.Ai.Model,["low","medium","high","xhigh","max"])];}
        this.AiEfforts=Chosen.Id==null?["low","medium","high","xhigh","max"]:Chosen.Efforts;
        this.FillingAi=true;
        try{
            Ui.SetLabel(this.AiServiceButton,this.Ai.Service.Title);
            this.AiModelChoice.ItemsSource=this.AiModels.Select(static Item=>Item.Title).Prepend(DefaultModelTitle).ToArray();
            this.AiModelChoice.SelectedIndex=Array.FindIndex(this.AiModels,Item=>Item.Id==this.Ai.Model)+1;
            this.AiEffortChoice.ItemsSource=this.AiEfforts.Select(AiConnection.EffortTitle).Prepend("既定").Select(static Title=>EffortPrefix+Title).ToArray();
            this.AiEffortChoice.SelectedIndex=Array.IndexOf(this.AiEfforts,this.Ai.Effort)+1;
            this.AiEffortChoice.IsEnabled=this.Ai.Service.HasEffort;
            ToolTipService.SetToolTip(this.AiModelChoice,"AI のモデル　"+(this.AiModelChoice.SelectedItem as string));
        }finally{this.FillingAi=false;}
    }
    private void AiModelsOpened(object? Sender,object Args){
        if(!this.AiModelsRead){_=this.ReadAiModels();}
    }
    private void AiModelChanged(object Sender,SelectionChangedEventArgs Args){
        if(this.FillingAi||this.AiModelChoice.SelectedIndex<0){return;}
        var Model="";
        var Effort=this.Ai.Effort;
        if(this.AiModelChoice.SelectedIndex>0){
            var Chosen=this.AiModels[this.AiModelChoice.SelectedIndex-1];
            Model=Chosen.Id;
            if(!Chosen.Efforts.Contains(Effort)){Effort="";}
        }
        this.UseAi(this.Ai with{Model=Model,Effort=Effort});
    }
    private void AiEffortChanged(object Sender,SelectionChangedEventArgs Args){
        if(this.FillingAi||this.AiEffortChoice.SelectedIndex<0){return;}
        this.UseAi(this.Ai with{Effort=this.AiEffortChoice.SelectedIndex==0?"":this.AiEfforts[this.AiEffortChoice.SelectedIndex-1]});
    }

    /// <summary>送れる状態か確かめる。足りない物があれば、何をすればよいかを投げる。</summary>
    private async Task<AiConnection> ReadyConnection(CancellationToken Token){
        var Service=this.Ai.Service;
        if(Service.KeyVariable is {} Variable&&AiKeyStore.Read(Service)==null){
            throw new InvalidOperationException($"{Service.Title} の API キーがありません。「送信」の横の「{Service.Title}」を押して、キーを入れてください。環境変数 {Variable} でも渡せます。");
        }
        if(Service!=AiService.LmStudio||this.Ai.Model.Length>0){return this.Ai;}
        try{
            var Found=await AiChat.Models(this.Ai,null,Token);
            if(Found.Length>0){return this.Ai with{Model=Found[0].Id};}
        }catch(HttpRequestException Error){
            throw new InvalidOperationException($"LM Studio（{this.Ai.Root}）につながりません。LM Studio を開いて、サーバーを動かしてください。",Error);
        }
        throw new InvalidOperationException("LM Studio にモデルがありません。LM Studio でモデルを読み込んでください。");
    }

    private void OpenAiSettings(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var Panel=new StackPanel{Spacing=UiScale.Gap,Width=UiScale.Size(300)};
        var Popup=Ui.Flyout(Panel);
        var Choice=new ComboBox{ItemsSource=AiService.All.Select(static Item=>Item.Title).ToArray(),Style=Ui.Style("UiChoice")};
        AutomationProperties.SetName(Choice,"AI の接続先");
        var Body=new StackPanel{Spacing=UiScale.Gap};
        Choice.SelectionChanged+=(_,_)=>{
            var Picked=AiService.All[Math.Max(0,Choice.SelectedIndex)];
            if(Picked!=this.Ai.Service){this.UseAi(StudioSettings.ReadAi(Picked));}
            this.ShowAiFields(Body,Popup);
        };
        Panel.Children.Add(Ui.Line("ai","AI の接続先"));
        Panel.Children.Add(Choice);
        Panel.Children.Add(Body);
        Choice.SelectedIndex=Array.IndexOf(AiService.All,this.Ai.Service);
        Popup.ShowAt((FrameworkElement)Sender);
    });

    private void ShowAiFields(StackPanel Body,Flyout Popup){
        var Service=this.Ai.Service;
        Body.Children.Clear();
        Body.Children.Add(Ui.Text(Service.Detail+"。",Quiet:true));
        PasswordBox? Key=null;
        if(Service.KeyVariable is {} Variable){
            var Saved=AiKeyStore.ReadSaved(Service.Id)!=null;
            Key=new PasswordBox{PlaceholderText=Saved?"保存済み（替えるときだけ入れる）":"API キー",MinHeight=UiScale.Row,Padding=new Thickness(1),BorderThickness=new Thickness(0),CornerRadius=new CornerRadius(0),Background=Ui.Brush("UiCell")};
            AutomationProperties.SetName(Key,Service.Title+" の API キー");
            Body.Children.Add(Key);
            Body.Children.Add(Ui.Text($"キーは Windows の資格情報マネージャーに保存します。保存しなければ、環境変数 {Variable} を使います。",Quiet:true));
            if(Saved){
                Body.Children.Add(Ui.Button("trash","保存したキーを消す",()=>this.Command(Body,()=>{
                    AiKeyStore.Delete(Service.Id);
                    this.ShowAiFields(Body,Popup);
                    this.Status.Text=Service.Title+" の API キーを消しました";
                })));
            }
        }
        TextBox? Address=null;
        if(Service.Address!=null){
            Address=new TextBox{Header="つなぐ先",Text=this.Ai.Root,Style=Ui.Style("UiInput")};
            Body.Children.Add(Address);
        }
        if(Service==AiService.LmStudio){Body.Children.Add(Ui.Text("LM Studio でモデルを読み込み、サーバーを動かしてから使います。この接続先には Claude Code が要ります。",Quiet:true));}
        var Model=new TextBox{Header="モデルの名前（一覧にない物を使うとき）",Text=this.Ai.Model,PlaceholderText=DefaultModelTitle,Style=Ui.Style("UiInput")};
        Body.Children.Add(Model);
        Body.Children.Add(Ui.PrimaryButton("check","この設定にする",()=>this.Command(Body,()=>{
            var Root=Address?.Text.Trim().TrimEnd('/')??"";
            if(Address!=null){AiConnection.CheckAddress(Root,Service.KeyVariable!=null);}
            if(Root==Service.Address){Root="";}
            if(Key?.Password.Trim() is {Length:>0} Typed){AiKeyStore.Save(Service.Id,Typed);}
            this.AiModelsRead=false;
            this.UseAi(this.Ai with{Model=Model.Text.Trim(),Address=Root});
            Popup.Hide();
            this.Status.Text="AI の接続先を "+Service.Title+" にしました";
        })));
    }
}
