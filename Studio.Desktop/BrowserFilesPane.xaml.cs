using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class BrowserFilesPane:UserControl{
    private Document? Current;
    private string DisplayedText="";
    private bool Initialized;
    private bool Busy;

    public BrowserFilesPane(){
        this.InitializeComponent();
        ScreenText.Apply(this.Content);
        this.UpdateControls(false);
        this.Loaded+=this.LoadFiles;
        this.Editor.TextChanged+=(_,_)=>this.ShowUnsaved();
    }

    private async void LoadFiles(object Sender,RoutedEventArgs Args){
        if(this.Initialized){return;}
        this.Loaded-=this.LoadFiles;
        await this.Run(async()=>{
            await BrowserProjectStorage.Initialize();
            await this.Refresh();
            this.Initialized=true;
            this.Status.Text="ブラウザーの作業フォルダーを開きました。";
        });
    }

    private async void CreateFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        await this.SavePending();
        var Path=this.TargetPath.Text.Trim();
        var Text=Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)?"{}\n":"";
        this.Show(await BrowserProjectStorage.Save(Path,Text,null));
        await this.Refresh();
        this.Status.Text="作成しました。";
    });

    private async void ImportFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        // ファイル選択はクリック直後のユーザー操作として実行する。
        if(await BrowserProjectStorage.Pick() is not {} Pick){return;}
        await this.SavePending();
        var Path=this.TargetPath.Text.Trim();
        this.Show(await BrowserProjectStorage.Save(Path.Length==0?Pick.Name:Path,Pick.Text,null));
        await this.Refresh();
        this.Status.Text="取り込みました。";
    });

    private async void ImportProjectFolder(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(await BrowserProjectStorage.ImportProjectFolder() is not {} Result){return;}
        this.PreviewModels.Clear();
        await this.Refresh();
        this.Status.Text=$"取り込み {Result.Added} · 既存 {Result.Existing} · 対象外 {Result.Skipped}";
    });

    private async void OpenFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Files.SelectedItem is not string Path){
            this.Status.Text="一覧からファイルを選択してください。";
            return;
        }
        await this.SavePending();
        this.Show(await BrowserProjectStorage.Read(Path));
        this.Status.Text="開きました。";
    });

    private async void SaveFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        await this.SavePending();
        this.Status.Text="保存しました。";
    });

    private async void ExportProject(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not {} Doc||Doc.Path.IndexOf('/') is not (>0)){return;}
        await this.SavePending();
        var Project=Doc.Path[..Doc.Path.IndexOf('/')];
        if(await BrowserProjectStorage.Export(Project,Percent=>this.Status.Text=$"ZIP を書き出しています · {Percent}%")){
            this.Status.Text=Project+".zip を保存しました。";
        }
    });

    private async void ReloadFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not {} Doc){return;}
        if(this.Editor.Text!=this.DisplayedText){
            var Dialog=new UiDialog{XamlRoot=this.XamlRoot,Title="編集内容を破棄して読み直しますか？",
                PrimaryButtonText="読み直す",CloseButtonText="編集を続ける"};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
        }
        this.Show(await BrowserProjectStorage.Read(Doc.Path));
        this.PreviewModels.Clear();
        this.Status.Text="再読込しました。";
    });

    /// <summary>開いているファイルのプロジェクト。</summary>
    internal string? CurrentProject{
        get{
            if(this.Current is {} Doc&&Doc.Path.IndexOf('/') is >0 and var End){return Doc.Path[..End];}
            return null;
        }
    }
    /// <summary>実行の前に、編集中のファイルを保存する。ほかの操作の途中か、保存に失敗したときは false。</summary>
    internal async Task<bool> SaveForPlay(){
        if(this.Busy||!this.Initialized){return false;}
        await this.Run(this.SavePending);
        return !this.Unsaved;
    }

    private async Task SavePending(){
        if(this.Current is not {} Doc||this.Editor.Text==this.DisplayedText){return;}
        var Eol=Doc.Text.Contains("\r\n",StringComparison.Ordinal)?"\r\n":"\n";
        var Saved=await BrowserProjectStorage.Save(Doc.Path,this.Editor.Text.ReplaceLineEndings(Eol),Doc.Revision);
        this.Current=Saved;
        this.DisplayedText=this.Editor.Text;
        this.ShowUnsaved();
    }
    private bool Unsaved;
    /// <summary>保存していない編集があることを示す。ある間は、タブを閉じるか読み直す前に、ブラウザーが確かめる。閉じる瞬間の保存は、終わるとは限らない。</summary>
    private void ShowUnsaved(){
        var Now=this.Current!=null&&this.Editor.Text!=this.DisplayedText;
        if(Now==this.Unsaved){return;}
        this.Unsaved=Now;
        this.ShowFileName();
        BrowserProjectStorage.AskBeforeLeaving(Now);
    }
    private void ShowFileName(){
        var Name=this.Current?.Path??"";
        if(this.Unsaved){Name+=" · 未保存";}
        this.FileName.Text=Name;
    }

    private void Show(Document Doc){
        this.Current=Doc;
        this.Editor.Text=Doc.Text;
        this.DisplayedText=this.Editor.Text;
        this.ShowUnsaved();
        this.ShowFileName();
        this.SetSceneAvailable();
    }

    private async Task Refresh(){
        this.Files.ItemsSource=await BrowserProjectStorage.List();
        this.Files.SelectedItem=this.Current?.Path;
    }

    private void UpdateControls(bool Ready){
        this.TargetPath.IsEnabled=Ready;
        this.Create.IsEnabled=Ready;
        this.Import.IsEnabled=Ready;
        this.ImportFolder.IsEnabled=Ready;
        this.Open.IsEnabled=Ready;
        this.Files.IsEnabled=Ready;
        this.Editor.IsReadOnly=!Ready||this.Current==null;
        this.Save.IsEnabled=Ready&&this.Current!=null;
        this.Reload.IsEnabled=Ready&&this.Current!=null;
        this.AskAi.IsEnabled=Ready&&this.Current!=null;
        this.ExportZip.IsEnabled=Ready&&this.Current?.Path.Contains('/')==true;
        this.SceneMode.IsEnabled=Ready&&this.IsScene;
        this.Preview.IsEnabled=Ready&&this.IsScene;
    }

    private async Task Run(Func<Task> Work){
        if(this.Busy){return;}
        this.Busy=true;
        this.UpdateControls(false);
        try{await Work();}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Status.Text=Error.Message;}
        finally{this.Busy=false;this.UpdateControls(this.Initialized);}
    }
}
