using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using AIGameEngine.Authoring;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class BrowserFilesPane:UserControl{
    private Document? Current;
    private string DisplayedText="";
    private bool Initialized;
    private bool Busy;

    public BrowserFilesPane(){
        this.InitializeComponent();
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
            this.Status.Text=T("ブラウザーの作業フォルダーを開きました。","Opened the browser work folder.","Se abrió la carpeta de trabajo del navegador.","已打开浏览器的工作文件夹。","브라우저의 작업 폴더를 열었습니다.");
        });
    }

    private async void CreateFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        await this.SavePending();
        var Path=this.TargetPath.Text.Trim();
        var Text=Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)?"{}\n":"";
        this.Show(await BrowserProjectStorage.Save(Path,Text,null));
        await this.Refresh();
        this.Status.Text=T("作成しました。","Created.","Creado.","已创建。","만들었습니다.");
    });

    private async void ImportFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        // ファイル選択はクリック直後のユーザー操作として実行する。
        if(await BrowserProjectStorage.Pick() is not {} Pick){return;}
        await this.SavePending();
        var Path=this.TargetPath.Text.Trim();
        this.Show(await BrowserProjectStorage.Save(Path.Length==0?Pick.Name:Path,Pick.Text,null));
        await this.Refresh();
        this.Status.Text=T("取り込みました。","Imported.","Importado.","已导入。","가져왔습니다.");
    });

    private async void ImportProjectFolder(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(await BrowserProjectStorage.ImportProjectFolder() is not {} Result){return;}
        this.PreviewModels.Clear();
        await this.Refresh();
        this.Status.Text=T($"取り込み {Result.Added} · 既存 {Result.Existing} · 対象外 {Result.Skipped}",$"Imported {Result.Added} · Already present {Result.Existing} · Skipped {Result.Skipped}",$"Importados {Result.Added} · Ya existentes {Result.Existing} · Excluidos {Result.Skipped}",$"导入 {Result.Added} · 已存在 {Result.Existing} · 不适用 {Result.Skipped}",$"가져옴 {Result.Added} · 기존 {Result.Existing} · 제외 {Result.Skipped}");
    });

    private async void OpenFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Files.SelectedItem is not string Path){
            this.Status.Text=T("一覧からファイルを選択してください。","Select a file from the list.","Seleccione un archivo de la lista.","请从列表中选择文件。","목록에서 파일을 선택하세요.");
            return;
        }
        await this.SavePending();
        this.Show(await BrowserProjectStorage.Read(Path));
        this.Status.Text=T("開きました。","Opened.","Abierto.","已打开。","열었습니다.");
    });

    private async void SaveFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        await this.SavePending();
        this.Status.Text=T("保存しました。","Saved.","Guardado.","已保存。","저장했습니다.");
    });

    private async void ExportProject(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not {} Doc||Doc.Path.IndexOf('/') is not (>0)){return;}
        await this.SavePending();
        var Project=Doc.Path[..Doc.Path.IndexOf('/')];
        if(await BrowserProjectStorage.Export(Project,Percent=>this.Status.Text=T($"ZIP を書き出しています · {Percent}%",$"Writing ZIP · {Percent}%",$"Exportando ZIP · {Percent}%",$"正在导出 ZIP · {Percent}%",$"ZIP 내보내는 중 · {Percent}%"))){
            this.Status.Text=Project+T(".zip を保存しました。",".zip saved.",".zip guardado.",".zip 已保存。",".zip을 저장했습니다.");
        }
    });

    private async void ReloadFile(object Sender,RoutedEventArgs Args)=>await this.Run(async()=>{
        if(this.Current is not {} Doc){return;}
        if(this.Editor.Text!=this.DisplayedText){
            var Dialog=new UiDialog{XamlRoot=this.XamlRoot,Title=T("編集内容を破棄して読み直しますか？","Discard your edits and reload?","¿Descartar los cambios y volver a cargar?","要放弃编辑内容并重新读取吗？","편집 내용을 버리고 다시 읽을까요?"),
                PrimaryButtonText=T("読み直す","Reload","Volver a cargar","重新读取","다시 읽기"),CloseButtonText=T("編集を続ける","Keep editing","Seguir editando","继续编辑","계속 편집")};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
        }
        this.Show(await BrowserProjectStorage.Read(Doc.Path));
        this.PreviewModels.Clear();
        this.Status.Text=T("再読込しました。","Reloaded.","Recargado.","已重新加载。","다시 불러왔습니다.");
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
        if(this.Unsaved){Name+=T(" · 未保存"," · Unsaved"," · Sin guardar"," · 未保存"," · 저장 안 됨");}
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
