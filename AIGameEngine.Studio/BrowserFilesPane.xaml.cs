using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class BrowserFilesPane:UserControl{
    private void ContentFontSizeChanged(object Sender,SelectionChangedEventArgs Args){
        if(this.Files!=null&&((ComboBox)Sender).SelectedItem is ComboBoxItem{Tag:string Size}&&int.TryParse(Size,out var Value)){
            this.Files.FontSize=Value;
        }
    }
    private Document?Current;
    private string DisplayedText="";
    private bool Initialized;
    private bool Busy;
    private int CoordinateDigits=StudioNumberFormat.DefaultDigits;
    public BrowserFilesPane(){
        this.InitializeComponent();
        this.CoordinatePrecision.ItemsSource=Enumerable.Range(0,StudioNumberFormat.MaxDigits+1).ToArray();
        this.CoordinatePrecision.SelectedItem=this.CoordinateDigits;
        this.UpdateControls(false);
        this.SizeChanged+=(_,_)=>this.UpdatePanels();
        this.Loaded+=this.LoadFiles;
    }
    private async void LoadFiles(object Sender,RoutedEventArgs Args){
        if(this.Initialized){return;}
        this.Loaded-=this.LoadFiles;
        await this.Run(async()=>{
            await BrowserProjectStorage.Initialize();
            string?PreferenceError=null;
            try{
                int Digits=await BrowserProjectStorage.ReadCoordinateDigits();
                if(Digits is>=0 and<=StudioNumberFormat.MaxDigits){
                    this.CoordinateDigits=Digits;
                    this.CoordinatePrecision.SelectedItem=Digits;
                }
            }catch(Exception Error){PreferenceError="座標の表示設定を読み込めません。 "+Error.Message;}
            await this.Refresh();
            this.Initialized=true;
            this.Status.Text=PreferenceError??"ブラウザーの作業フォルダーを開きました。";
        });
    }
    private async void CoordinatePrecisionChanged(object Sender,SelectionChangedEventArgs Args){
        if(!this.Initialized||((ComboBox)Sender).SelectedItem is not int Digits||this.CoordinateDigits==Digits){return;}
        this.CoordinateDigits=Digits;
        if(this.MemberName is{}Member&&StudioNumberFormat.IsCoordinateMember(Member)&&this.NumericInputs.Count>0){
            this.ShowMember(RetainInput:true);
        }
        try{await BrowserProjectStorage.WriteCoordinateDigits(Digits);}catch(Exception Error){this.Status.Text="座標の表示設定を保存できません。 "+Error.Message;}
    }
    private async void CreateFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        await this.SavePending();
        var Path=this.TargetPath.Text.Trim();
        var Text="";
        if(Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            Text="{}\n";
        }
        this.Show(await BrowserProjectStorage.Save(Path,Text,null));
        await this.Refresh();
        this.Status.Text="作成しました。";
    });
    private async void ImportFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        // ファイル選択はクリック直後のユーザー操作として実行する。
        if(await BrowserProjectStorage.Pick()is not{}Pick){return;}
        await this.SavePending();
        var Path=this.TargetPath.Text.Trim();
        var 保存先=Path;
        if(Path.Length==0){
            保存先=Pick.Name;
        }
        this.Show(await BrowserProjectStorage.Save(保存先,Pick.Text,null));
        await this.Refresh();
        this.Status.Text="取り込みました。";
    });
    private async void ImportProjectFolder(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(await BrowserProjectStorage.ImportProjectFolder()is not{}Result){return;}
        this.PreviewModels.Clear();
        await this.Refresh();
        this.Status.Text=$"取り込み {Result.Added} · 既存 {Result.Existing} · 対象外 {Result.Skipped}";
    });
    private async void ImportProjectZip(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        try{
            if(await BrowserProjectStorage.ImportProjectZip(Percent=>{
                this.WorkspaceSettings.Hide();
                this.CancelZip.Visibility=Visibility.Visible;
                this.Status.Text=$"ZIP を取り込んでいます · {Percent}%";
            })is not{}Result){return;}
            if(Result.Cancelled){this.Status.Text="ZIP の取り込みを中止しました。";return;}
            this.PreviewModels.Clear();
            await this.Refresh();
            this.Status.Text=$"{Result.Project} を取り込みました · {Result.Added} ファイル";
        }finally{this.CancelZip.Visibility=Visibility.Collapsed;}
    });
    private void CancelProjectZipImport(object Sender,RoutedEventArgs Args)=>BrowserProjectStorage.CancelZipImport();
    private async void OpenFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Files.SelectedItem is not string Path){
            this.Status.Text="一覧からファイルを選択してください。";
            return;
        }
        if(IsPreviewAsset(Path)){return;}
        await this.SavePending();
        this.Show(await BrowserProjectStorage.Read(Path));
        await this.RefreshSceneParts();
        this.Status.Text="開きました。";
    });
    private async void SaveFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        await this.SavePending();
        this.Status.Text="保存しました。";
    });
    private async void ExportProject(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not{}Doc||Doc.Path.IndexOf('/')is not(>0)){
            this.Status.Text="ZIP に書き出すプロジェクトのファイルを開いてください。";
            return;
        }
        var Project=Doc.Path[..Doc.Path.IndexOf('/')];
        Document?Draft=null;
        if(this.Editor.Text!=this.DisplayedText){
            Draft=Doc with{Text=this.TextForStorage(Doc)};
        }
        if(await BrowserProjectStorage.Export(Project,Draft,Percent=>this.Status.Text=$"ZIP を書き出しています · {Percent}%")){
            if(Draft is null){
                this.Status.Text=Project+".zip を保存しました。";
            }else{
                this.Status.Text=$"編集中の内容を含む {Project}.zip を保存しました。";
            }
        }
    });
    private async void ReloadFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        this.WorkspaceSettings.Hide();
        if(this.Current is not{}Doc){return;}
        if(this.Editor.Text!=this.DisplayedText){
            var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title="編集内容を破棄して読み直しますか？",
                PrimaryButtonText="読み直す",CloseButtonText="編集を続ける"};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
        }
        this.Show(await BrowserProjectStorage.Read(Doc.Path));
        this.PreviewModels.Clear();
        await this.Refresh();
        this.Status.Text="再読込しました。";
    });
    private async Task SavePending(){
        if(this.Current is not{}Doc||this.Editor.Text==this.DisplayedText){return;}
        var Saved=await BrowserProjectStorage.Save(Doc.Path,this.TextForStorage(Doc),Doc.Revision);
        if(this.PendingAiUndo is{}Pending&&Pending.Saved==Doc&&Pending.After==Saved.Text){
            this.RecordAiUndo([Saved],[Pending.Before]);
        }
        this.PendingAiUndo=null;
        this.Current=Saved;
        this.DisplayedText=this.Editor.Text;
    }
    private string TextForStorage(Document Doc){
        var 改行="\n";
        if(Doc.Text.Contains("\r\n",StringComparison.Ordinal)){
            改行="\r\n";
        }
        return this.Editor.Text.ReplaceLineEndings(改行);
    }
    private void Show(Document Doc){
        this.PendingAiUndo=null;
        this.Current=Doc;
        this.Editor.Text=Doc.Text;
        this.DisplayedText=this.Editor.Text;
        this.SetSceneAvailable();
        if(IsSpecification(Doc.Path)){
            this.SetMode(WorkspaceMode.Specification);
        }else{
            this.SetMode(WorkspaceMode.Files);
        }
    }
    private async Task Refresh(){
        this.Paths=(await BrowserProjectStorage.List()).ToArray();
        foreach(var Row in this.ContentThumbnails.Keys.ToArray()){this.SetThumbnailRow(Row);}
        this.UpdateFileList();
        this.Files.SelectedItem=this.Current?.Path;
        await this.RefreshSceneParts();
    }
    private void UpdateControls(bool Ready){
        this.TargetPath.IsEnabled=Ready;
        this.Create.IsEnabled=Ready;
        this.Import.IsEnabled=Ready;
        this.ImportFolder.IsEnabled=Ready;
        this.Open.IsEnabled=Ready&&this.Files.SelectedItem is string Path&&!IsPreviewAsset(Path);
        this.ImportAsset.IsEnabled=Ready;
        this.UpdatePlaceModelButton(Ready);
        this.Files.IsEnabled=Ready;
        this.Editor.IsReadOnly=!Ready||this.Current==null;
        this.Save.IsEnabled=Ready&&this.Current!=null;
        this.Reload.IsEnabled=Ready&&this.Current!=null;
        this.AskAi.IsEnabled=Ready&&this.Current!=null;
        this.UndoAi.IsEnabled=Ready&&this.Current is{}UndoDoc&&AiProject(UndoDoc.Path)is{}Project&&this.AiUndoByProject.ContainsKey(Project);
        this.AiFilePicker.IsEnabled=Ready&&this.Current is{}AiDoc&&IsAiProjectText(AiDoc.Path);
        if(this.Current is{}CurrentFile){
            this.AiFileCount.Text=$"{1+this.AiCompanions(CurrentFile.Path).Length} ファイル";
        }else{
            this.AiFileCount.Text="";
        }
        this.ExportZip.IsEnabled=Ready&&this.Current?.Path.Contains('/')==true;
        this.RunWebGpu.IsEnabled=Ready&&this.Current?.Path.Contains('/')==true;
        this.RunAndroid.IsEnabled=this.RunWebGpu.IsEnabled;
        this.RunAndroidVulkan.IsEnabled=this.RunWebGpu.IsEnabled;
        this.SceneMode.IsEnabled=Ready&&this.IsScene;
        this.Preview.IsEnabled=Ready&&this.IsScene;
        this.UpdateSceneHistoryControls(Ready);
        this.UpdateScenePartControls(Ready);
    }
    private async Task Run(Func<Task>Work){
        if(this.Busy){return;}
        this.Busy=true;
        this.UpdateControls(false);
        try{await Work();}catch(Exception Error){this.Status.Text=Error.Message;}finally{this.Busy=false;this.UpdateControls(this.Initialized);}
    }
}
