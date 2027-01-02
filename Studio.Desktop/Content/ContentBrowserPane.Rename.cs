using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>タイルの名前の所に入力欄を重ねて、名前を変える。F2 か、選んである物をもう一度押して少し待つと始まる。</summary>
public sealed partial class ContentBrowserPane{
    private const string NameBlock="ContentTileName";
    /// <summary>2 回押し（500 ミリ秒以内）と区別できる長さ。</summary>
    private static readonly TimeSpan SlowClickWait=TimeSpan.FromMilliseconds(600);

    private Action<bool>? EndRename;
    private DispatcherTimer? SlowClick;
    private ContentLibrary? Waiting;

    private void StartSlowClick(ContentItem Item){
        if(!this.CanRename(Item)){return;}
        var Timer=new DispatcherTimer{Interval=SlowClickWait};
        Timer.Tick+=(_,_)=>{
            this.CancelSlowClick();
            if(this.Chosen.Count==1&&this.Chosen.Contains(Item.Path)){this.BeginRename(Item);}
        };
        this.SlowClick=Timer;
        Timer.Start();
    }
    private void CancelSlowClick(){
        this.SlowClick?.Stop();
        this.SlowClick=null;
    }

    internal void BeginRename(ContentItem Item){
        this.CancelSlowClick();
        if(this.EndRename!=null||!this.CanRename(Item)){return;}
        var Index=Array.FindIndex(this.Items,Found=>Found.Path==Item.Path);
        if(Index<0||!this.Shown.TryGetValue(Index,out var Tile)||Tile.Content is not Grid Look){return;}
        var Texts=Look.Children.OfType<StackPanel>().First();
        var Label=Texts.Children.OfType<TextBlock>().First(static Text=>Text.Name==NameBlock);
        var FileName=Item.Path[(Item.Path.LastIndexOf('/')+1)..];
        var Stem=FileName[..^AIGameEngine.Authoring.GameWorkspace.NameSuffix(FileName).Length];
        var Input=new TextBox{Text=Stem,FontSize=UiScale.Small,Background=Ui.Brush("UiVioletDim")};
        AutomationProperties.SetName(Input,T("名前","Name","Nombre","名称","이름"));
        var Place=Texts.Children.IndexOf(Label);
        Label.Visibility=Visibility.Collapsed;
        Texts.Children.Insert(Place,Input);
        this.EndRename=Keep=>{
            this.EndRename=null;
            var Name=Input.Text.Trim();
            Texts.Children.Remove(Input);
            Label.Visibility=Visibility.Visible;
            if(this.Waiting is {} Next){
                this.Waiting=null;
                this.ShowLibrary(Next);
            }
            if(Keep&&Name.Length>0&&Name!=Stem){this.RenameWanted(Item,Name);}
        };
        // 入力欄の中の操作が、下のタイルを押したことにならないようにする。
        Input.Tapped+=static(_,Args)=>Args.Handled=true;
        Input.DoubleTapped+=static(_,Args)=>Args.Handled=true;
        Input.PreviewKeyDown+=(_,Args)=>{
            if(Args.Key is not (VirtualKey.Enter or VirtualKey.Escape or VirtualKey.F2)){return;}
            Args.Handled=true;
            this.FinishRename(Keep:Args.Key!=VirtualKey.Escape);
            this.FocusItems();
        };
        Input.LostFocus+=(_,_)=>{
            if(Input.Parent!=null){this.FinishRename(Keep:true);}
        };
        Input.Loaded+=(_,_)=>{
            Input.Focus(FocusState.Programmatic);
            Input.SelectAll();
        };
    }
    internal void FinishRename(bool Keep)=>this.EndRename?.Invoke(Keep);
}
