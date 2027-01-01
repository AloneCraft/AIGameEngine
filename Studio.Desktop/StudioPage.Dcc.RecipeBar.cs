using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>道具の編集データに名前を付け、保存した物を開き直す行。どの道具でも同じ操作にする。</summary>
internal sealed class DccRecipeBar:Grid{
    private readonly Func<string> GameDirectory;
    private readonly string Folder;
    private readonly string Suffix;
    private readonly string DefaultName;
    private readonly Action<string> Load;
    private readonly Action Reset;
    private readonly Action<string> Notify;
    private readonly TextBox NameBox;
    private string? OpenedPath;
    private bool Changed;
    /// <summary>開いたか保存したときの、履歴で戻した回数。増えていたら、その後に履歴で中身が替わっている。</summary>
    private int SeenRestores;

    /// <param name="Folder">ゲームのフォルダーから見た保存先。</param>
    /// <param name="Suffix">「.terrain.json」のような、種類を表す末尾。</param>
    /// <param name="Load">編集データの文字を受け取り、画面に反映する。読めなければ例外を投げる。</param>
    /// <param name="Reset">初めの状態に戻す。</param>
    internal DccRecipeBar(string Label,Func<string> GameDirectory,string Folder,string Suffix,string DefaultName,Action<string> Load,Action Reset,Action<string> Notify){
        this.GameDirectory=GameDirectory;
        this.Folder=Folder;
        this.Suffix=Suffix;
        this.DefaultName=DefaultName;
        this.Load=Load;
        this.Reset=Reset;
        this.Notify=Notify;
        this.NameBox=new TextBox{Text=DefaultName,PlaceholderText=Label+"の名前"};
        AutomationProperties.SetName(this.NameBox,Label+"の名前");
        var Open=Ui.IconButton("folder",Label+"を開く");
        Open.Click+=(_,_)=>Attempt(Notify,()=>this.ShowFiles(Open));
        var New=Ui.IconButton("plus",Label+"を新しく作る");
        New.Click+=(_,_)=>Attempt(Notify,()=>this.StartNew(New));
        this.ColumnSpacing=UiScale.Gap;
        this.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        this.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        this.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        SetColumn(Open,1);
        SetColumn(New,2);
        this.Children.Add(this.NameBox);
        this.Children.Add(Open);
        this.Children.Add(New);
    }

    /// <summary>開いた物か、自分で保存した物の名前。まだなければ null。</summary>
    internal string? OpenedName{
        get{
            if(this.OpenedPath==null){return null;}
            return Path.GetFileName(this.OpenedPath)[..^this.Suffix.Length];
        }
    }
    internal bool IsChanged=>this.Changed;

    internal string AssetName=>this.NameBox.Text.Trim();

    /// <summary>編集したことを覚える。保存せずに別の物を開くとき、確かめるために使う。</summary>
    internal void MarkChanged()=>this.Changed=true;

    /// <summary>今の編集は、保存してある物と同じ。</summary>
    internal void MarkKept()=>this.Changed=false;

    /// <summary>道具が作った物に、新しい名前を付ける。まだ保存していない物として扱う。</summary>
    internal void StartAs(string Name){
        this.NameBox.Text=Name;
        this.OpenedPath=null;
        this.Changed=true;
    }

    /// <summary>帯の外で開いた物を、開いた物として覚える。続けて同じ名前で保存できる。</summary>
    internal void ShowOpened(string Name){
        this.NameBox.Text=Name;
        this.OpenedPath=DccRecipeFiles.Target(this.GameDirectory(),this.Folder,this.Suffix,Name);
        this.SeenRestores=DccHistory.RestoresOf(this.OpenedPath);
        this.Changed=false;
    }

    /// <summary>失敗の理由を画面に出す。道具のボタンの処理は、これで包む。</summary>
    internal static bool Attempt(Action<string> Notify,Action Work){
        try{
            Work();
            return true;
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            Notify(Error.Message);
            return false;
        }
    }

    /// <summary>別のデータを上書きしないことを確かめてから保存する。</summary>
    internal bool Save(Action<string> Write)=>Attempt(this.Notify,()=>{
        var Target=DccRecipeFiles.Target(this.GameDirectory(),this.Folder,this.Suffix,this.AssetName);
        DccRecipeFiles.RequireNotTaken(Target,this.OpenedPath);
        if(this.OpenedPath!=null&&DccHistory.RestoresOf(Target) is var Restores&&Restores!=this.SeenRestores){
            this.SeenRestores=Restores;
            throw new InvalidOperationException($"「{this.AssetName}」は、開いた後に履歴で中身を戻しました。続きから直すなら「開く」で読み直してください。今の編集で上書きするなら、もう一度保存してください。");
        }
        Write(this.AssetName);
        this.OpenedPath=Target;
        this.SeenRestores=DccHistory.RestoresOf(Target);
        this.Changed=false;
    });

    private void ShowFiles(FrameworkElement Anchor){
        var Files=DccRecipeFiles.List(this.GameDirectory(),this.Folder,this.Suffix);
        if(Files.Count==0){throw new InvalidOperationException("保存した物はまだありません。");}
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(new ScrollViewer{Content=Panel,MaxHeight=UiScale.Size(420)});
        if(this.Changed){Panel.Children.Add(Ui.Text("今の編集は保存していません。開くと消えます。",Quiet:true));}
        foreach(var Entry in Files){
            Panel.Children.Add(Ui.Button("file",Entry.Name,()=>{
                Popup.Hide();
                Attempt(this.Notify,()=>{
                    try{
                        this.Load(File.ReadAllText(Entry.FullPath));
                    }catch(Exception Error)when(Error is System.Text.Json.JsonException or InvalidDataException){
                        throw new InvalidOperationException($"「{Path.GetFileName(Entry.FullPath)}」の中身を読めません。{Error.Message}",Error);
                    }
                    this.NameBox.Text=Entry.Name;
                    this.OpenedPath=Entry.FullPath;
                    this.SeenRestores=DccHistory.RestoresOf(Entry.FullPath);
                    this.Changed=false;
                    this.Notify("開きました · "+Entry.Name);
                });
            }));
        }
        Popup.ShowAt(Anchor);
    }

    private void StartNew(FrameworkElement Anchor){
        if(!this.Changed){
            this.ResetToNew();
            return;
        }
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text("今の編集は保存していません。",Quiet:true));
        Panel.Children.Add(Ui.Button("trash","捨てて新しく作る",()=>{
            Popup.Hide();
            Attempt(this.Notify,this.ResetToNew);
        }));
        Popup.ShowAt(Anchor);
    }

    private void ResetToNew(){
        this.Reset();
        this.NameBox.Text=DccRecipeFiles.FreeName(this.GameDirectory(),this.Folder,this.Suffix,this.DefaultName);
        this.OpenedPath=null;
        this.Changed=false;
    }
}
