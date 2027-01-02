using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private (string Path,string Text)? UnsavedText(){
        if(!this.HasChanges){return null;}
        this.FlushInspector();
        return (this.Current!.Path,this.Code.Text);
    }

    /// <summary>素材を移すか、参照を直した後に、画面を今のファイルに合わせる。</summary>
    private void AfterAssetTidy(string Label,IReadOnlyList<string> Changed){
        if(this.Game is {} Name&&this.Current is {} Shown&&Changed.Contains(Shown.Path,StringComparer.OrdinalIgnoreCase)){
            if(File.Exists(Path.Combine(this.CurrentGameDirectory(),Shown.Path))){this.Display(this.Workspace.Read(Name,Shown.Path));}
            else{this.Display(null);}
        }
        this.RefreshFilesIfOpen();
        this.RecordDccHistory("Dependencies",Label,"Author",new Dictionary<string,string>{["Files"]=string.Join("\n",Changed)});
    }
}

/// <param name="SavePending">編集中のファイルを保存する。保存していない参照を、ないことにしないため。</param>
/// <param name="Changed">何をしたかと、変わったファイルを伝える。</param>
/// <param name="Unsaved">編集中のファイルの場所と中身。なければ null。</param>
internal sealed record DccTidyActions(Action SavePending,Func<(string Path,string Text)?> Unsaved,Action<string,IReadOnlyList<string>> Changed);

/// <summary>素材がどこで使われているかを調べ、未使用の物を退避へ移し、切れた参照を直す。移した物は、この画面から戻せる。</summary>
internal sealed class DccDependencyView:UserControl{
    private const int MostRows=200;
    private static string[] Views=>[T("気になる物","Items of concern","A revisar","需关注项","살펴볼 항목"),T("未使用だけ","Unused only","Solo sin usar","仅未使用","미사용만"),T("不明だけ","Unknown only","Solo desconocidos","仅不明","불명만"),T("使用中","In use","En uso","使用中","사용 중"),T("編集用の元データ","Editing source data","Datos de edición","编辑用原始数据","편집용 원본")];
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly DccTidyActions Actions;
    private readonly DccPaneWork Working;
    private readonly StackPanel List=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=DccPaneParts.Note("");
    private readonly TextBox Search=new(){PlaceholderText=T("絞る文字","Filter text","Filtrar","筛选文字","거를 글자"),MinWidth=UiScale.Size(140)};
    private readonly HashSet<string> Chosen=new(StringComparer.OrdinalIgnoreCase);
    private readonly Button MoveButton;
    private DccAssetDependencyReport? Report;
    private int Shown;

    internal DccDependencyView(Action<string> Notify,Func<string> GameDirectory,DccTidyActions Actions,IEnumerable<ToggleButton> Tabs){
        (this.Notify,this.GameDirectory,this.Actions)=(Notify,GameDirectory,Actions);
        this.Working=new(Notify);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this.Search,T("素材を絞る文字","Asset filter text","Texto para filtrar recursos","素材筛选文字","에셋 거를 글자"));
        this.Search.TextChanged+=(_,_)=>this.ShowList();
        this.MoveButton=Ui.Button("trash",T("選んだ物を退避へ移す","Move selected to holding","Mover elegidos a retirados","将所选移到暂存","선택 항목을 보관함으로"));
        this.MoveButton.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,this.AskMove);
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.List};
        this.Content=DccPaneParts.Layout([..Tabs,Ui.PrimaryButton("run",T("調べ直す","Scan again","Analizar de nuevo","重新检查","다시 조사"),()=>this.Scan()),DccPaneParts.Choice(T("見る物","Show","Ver","显示","보기"),Views,0,Index=>{this.Shown=Index;this.ShowList();}),this.Search],Body,this.Side,UiScale.Size(290),this.Summary);
    }

    /// <summary>ゲームを調べる。ファイルは変えない。</summary>
    /// <param name="Lead">調べ終えた後に、結果の前に出す文。</param>
    internal void Scan(string Lead=""){
        if(!DccRecipeBar.Attempt(this.Notify,()=>_=this.GameDirectory())){return;}
        var (Directory,Unsaved)=(this.GameDirectory(),this.Actions.Unsaved());
        this.Summary.Text=T("調べています…","Scanning…","Analizando…","正在检查…","조사 중…");
        this.Working.Run(()=>(Report:DccAssetDependencyAnalyzer.Scan(Directory,Unsaved),Trash:DccAssetTrash.List(Directory)),Done=>{
            this.Report=Done.Report;
            this.Chosen.IntersectWith(Done.Report.UnusedAssets);
            this.ShowList();
            this.ShowSide(Done.Report,Done.Trash);
            this.Summary.Text=Lead+Done.Report.Summary;
        },()=>this.Summary.Text=T("調べられませんでした。理由は下の行にあります。","Scan failed. See the line below for the reason.","No se pudo analizar. El motivo está en la línea de abajo.","检查失败。原因见下方。","조사하지 못했습니다. 이유는 아래 줄에 있습니다."));
    }

    private bool Matches(string Text)=>Text.Contains(this.Search.Text.Trim(),StringComparison.OrdinalIgnoreCase);

    private void ShowList(){
        this.List.Children.Clear();
        if(this.Report is not {} Found){return;}
        if(this.Shown==0){
            var Broken=Found.BrokenReferences.Where(Item=>this.Matches(Item.SourceRelativePath)||this.Matches(Item.MissingRelativePath)).ToArray();
            this.Section("error",T("参照切れ","Broken references","Referencias rotas","引用缺失","끊긴 참조"),Broken.Length);
            foreach(var Item in Broken.Take(MostRows)){this.List.Children.Add(Card(Item.SourceRelativePath,BrokenText(Item)));}
            this.More(Broken.Length);
        }
        foreach(var (Use,Icon,Title,View) in new[]{
            (DccAssetUse.Unused,"trash",T("未使用","Unused","Sin usar","未使用","미사용"),1),(DccAssetUse.Unknown,"info",T("不明（移しません）","Unknown (not moved)","Desconocido (no se mueve)","不明（不移动）","불명(옮기지 않음)"),2),(DccAssetUse.Used,"ok",T("使用中","In use","En uso","使用中","사용 중"),3),(DccAssetUse.EditingSource,"edit",T("編集用の元データ（移しません）","Editing source data (not moved)","Datos de edición (no se mueven)","编辑用原始数据（不移动）","편집용 원본(옮기지 않음)"),4)
        }){
            if(this.Shown!=View&&!(this.Shown==0&&View<3)){continue;}
            var Items=Found.Assets.Where(Item=>Item.Use==Use&&this.Matches(Item.RelativePath)).ToArray();
            this.Section(Icon,Title,Items.Length);
            foreach(var Item in Items.Take(MostRows)){
                if(Use!=DccAssetUse.Unused){
                    this.List.Children.Add(Card(Item.RelativePath,Item.Reason));
                    continue;
                }
                var Box=DccPaneParts.Check(Item.RelativePath,this.Chosen.Contains(Item.RelativePath),Value=>{
                    if(Value){this.Chosen.Add(Item.RelativePath);}
                    else{this.Chosen.Remove(Item.RelativePath);}
                    this.ShowChosen();
                });
                ToolTipService.SetToolTip(Box,Item.Reason);
                this.List.Children.Add(Box);
            }
            this.More(Items.Length);
        }
        this.ShowChosen();
    }

    private static string BrokenText(DccBrokenReference Item){
        if(Item.CanRepair){return T($"「{Item.MissingRelativePath}」がありません。同じ名前の {Item.SuggestedRepairPath} へつなぎ直せます。",$"“{Item.MissingRelativePath}” is missing. It can be relinked to {Item.SuggestedRepairPath}, which has the same name.",$"Falta «{Item.MissingRelativePath}». Se puede volver a enlazar con {Item.SuggestedRepairPath}, del mismo nombre.",$"缺少“{Item.MissingRelativePath}”。可重新连接到同名的 {Item.SuggestedRepairPath}。",$"“{Item.MissingRelativePath}”이(가) 없습니다. 같은 이름의 {Item.SuggestedRepairPath}(으)로 다시 이을 수 있습니다.");}
        return T($"「{Item.MissingRelativePath}」がありません。{Item.Problem}",$"“{Item.MissingRelativePath}” is missing. {Item.Problem}",$"Falta «{Item.MissingRelativePath}». {Item.Problem}",$"缺少“{Item.MissingRelativePath}”。{Item.Problem}",$"“{Item.MissingRelativePath}”이(가) 없습니다. {Item.Problem}");
    }

    private static StackPanel Card(string Title,string Detail){
        var Made=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
        Made.Children.Add(Ui.Line(null,Title));
        Made.Children.Add(DccPaneParts.Note(Detail));
        return Made;
    }

    private void Section(string Icon,string Title,int Count)=>this.List.Children.Add(Ui.Line(Icon,Title,T($"{Count:N0} 件",$"{Count:N0} items",$"{Count:N0} elementos",$"{Count:N0} 项",$"{Count:N0}건")));

    private void More(int Count){
        if(Count>MostRows){this.List.Children.Add(DccPaneParts.Note(T($"ほかに {Count-MostRows:N0} 件あります。「絞る文字」で絞ってください。",$"{Count-MostRows:N0} more. Narrow the list with “Filter text”.",$"Hay {Count-MostRows:N0} más. Acota con «Filtrar».",$"还有 {Count-MostRows:N0} 项。请用“筛选文字”缩小范围。",$"{Count-MostRows:N0}건이 더 있습니다. “거를 글자”로 좁히세요.")));}
    }

    private void ShowChosen()=>Ui.SetLabel(this.MoveButton,T($"選んだ {this.Chosen.Count} 個を退避へ移す",$"Move {this.Chosen.Count} selected to holding",$"Mover {this.Chosen.Count} elegidos a retirados",$"将所选 {this.Chosen.Count} 个移到暂存",$"선택한 {this.Chosen.Count}개를 보관함으로"));

    private void ShowSide(DccAssetDependencyReport Found,IReadOnlyList<DccTrashBatch> Trash){
        var Items=this.Side.Children;
        Items.Clear();
        foreach(var (Icon,Title,Use) in new[]{("ok",T("使用中","In use","En uso","使用中","사용 중"),DccAssetUse.Used),("edit",T("編集用の元データ","Editing source data","Datos de edición","编辑用原始数据","편집용 원본"),DccAssetUse.EditingSource),("info",T("不明","Unknown","Desconocido","不明","불명"),DccAssetUse.Unknown),("trash",T("未使用","Unused","Sin usar","未使用","미사용"),DccAssetUse.Unused)}){
            Items.Add(Ui.Line(Icon,Title,T($"{Found.Assets.Count(Item=>Item.Use==Use):N0} 個",$"{Found.Assets.Count(Item=>Item.Use==Use):N0}",$"{Found.Assets.Count(Item=>Item.Use==Use):N0}",$"{Found.Assets.Count(Item=>Item.Use==Use):N0} 个",$"{Found.Assets.Count(Item=>Item.Use==Use):N0}개")));
        }
        Items.Add(Ui.Line("error",T("参照切れ","Broken references","Referencias rotas","引用缺失","끊긴 참조"),T($"{Found.BrokenReferences.Count:N0} 件",$"{Found.BrokenReferences.Count:N0}",$"{Found.BrokenReferences.Count:N0}",$"{Found.BrokenReferences.Count:N0} 项",$"{Found.BrokenReferences.Count:N0}건")));
        foreach(var Unread in Found.UnreadFiles.Take(5)){Items.Add(DccPaneParts.Note(T("読めなかったファイル: ","Unreadable file: ","Archivo ilegible: ","无法读取的文件：","읽지 못한 파일: ")+Unread));}
        if(Found.UnusedAssets.Count>0){
            Items.Add(DccPaneParts.Pairs(Ui.Button("ok",T("全部選ぶ","Select all","Elegir todo","全选","모두 선택"),()=>{
                foreach(var Item in Found.UnusedAssets.Where(this.Matches).Take(MostRows)){this.Chosen.Add(Item);}
                this.ShowList();
            }),Ui.Button("close",T("選ぶのをやめる","Clear selection","Quitar selección","取消选择","선택 해제"),()=>{
                this.Chosen.Clear();
                this.ShowList();
            })));
            Items.Add(this.MoveButton);
        }
        if(Found.BrokenReferences.Any(static Item=>Item.CanRepair)){
            var Repair=Ui.Button("spark",T("切れた参照をつなぎ直す","Relink broken references","Reparar referencias rotas","重新连接缺失引用","끊긴 참조 다시 잇기"));
            Repair.Click+=(_,_)=>DccRecipeBar.Attempt(this.Notify,()=>this.AskRepair(Repair));
            Items.Add(Repair);
        }
        Items.Add(Ui.Line("undo",T("退避","Holding","Retirados","暂存","보관함"),Trash.Count==0?T("ありません","Empty","Vacío","无","없음"):T($"{Trash.Count} 回分",$"{Trash.Count} batches",$"{Trash.Count} lotes",$"{Trash.Count} 批",$"{Trash.Count}회분")));
        Items.Add(DccPaneParts.Note(T($"移した物は消えず、ゲームのフォルダーの {DccAssetTrash.FolderName} に残ります。",$"Moved items are not deleted; they stay in {DccAssetTrash.FolderName} in the game folder.",$"Lo movido no se borra; queda en {DccAssetTrash.FolderName} dentro de la carpeta del juego.",$"移动的内容不会删除，保留在游戏文件夹的 {DccAssetTrash.FolderName} 中。",$"옮긴 파일은 삭제되지 않고 게임 폴더의 {DccAssetTrash.FolderName}에 남습니다.")));
        foreach(var Batch in Trash.Take(20)){
            var Back=Ui.Button("undo",T($"{Batch.Files.Count} 個を戻す · {(Batch.Time.Length>0?Batch.Time:Batch.Id)}",$"Restore {Batch.Files.Count} · {(Batch.Time.Length>0?Batch.Time:Batch.Id)}",$"Devolver {Batch.Files.Count} · {(Batch.Time.Length>0?Batch.Time:Batch.Id)}",$"还原 {Batch.Files.Count} 个 · {(Batch.Time.Length>0?Batch.Time:Batch.Id)}",$"{Batch.Files.Count}개 되돌리기 · {(Batch.Time.Length>0?Batch.Time:Batch.Id)}"));
            ToolTipService.SetToolTip(Back,Batch.Reason+"\n"+NamesOf(Batch.Files.Select(static Item=>Item.Path)));
            Back.Click+=(_,_)=>DccAsk.Show(Back,T($"{Batch.Reason}：{NamesOf(Batch.Files.Select(static Item=>Item.Path))} を、元の場所へ戻しますか？ 同じ場所に別のファイルがあれば、戻さずに残します。",$"{Batch.Reason}: return {NamesOf(Batch.Files.Select(static Item=>Item.Path))} to the original place? If another file is already there, it is left where it is.",$"{Batch.Reason}: ¿devolver {NamesOf(Batch.Files.Select(static Item=>Item.Path))} a su sitio? Si allí hay otro archivo, no se devuelve.",$"{Batch.Reason}：要将 {NamesOf(Batch.Files.Select(static Item=>Item.Path))} 还原到原位置吗？若同一位置有其他文件，则不还原。",$"{Batch.Reason}: {NamesOf(Batch.Files.Select(static Item=>Item.Path))}을(를) 원래 위치로 되돌릴까요? 같은 위치에 다른 파일이 있으면 되돌리지 않고 남깁니다."),T("戻す","Restore","Devolver","还原","되돌리기"),this.Notify,()=>this.Restore(Batch));
            Items.Add(Back);
        }
        if(Trash.Count>20){Items.Add(DccPaneParts.Note(T($"ほかに {Trash.Count-20} 回分あります。新しい物を戻すと出ます。",$"{Trash.Count-20} more batches. They appear as you restore newer ones.",$"Hay {Trash.Count-20} lotes más. Aparecen al devolver los recientes.",$"还有 {Trash.Count-20} 批。还原较新的后会显示。",$"{Trash.Count-20}회분이 더 있습니다. 최근 것을 되돌리면 나옵니다.")));}
    }

    private static string NamesOf(IEnumerable<string> Paths){
        var Items=Paths.ToArray();
        var Text=string.Join("\n",Items.Take(12));
        if(Items.Length>12){Text+=T($"\nほか {Items.Length-12} 個",$"\n{Items.Length-12} more",$"\n{Items.Length-12} más",$"\n另有 {Items.Length-12} 个",$"\n외 {Items.Length-12}개");}
        return Text;
    }

    private void AskMove(){
        string[] Items=[..this.Chosen.Order(StringComparer.Ordinal)];
        if(Items.Length==0){throw new InvalidOperationException(T("移す素材を、一覧で選んでください。","Select assets in the list to move.","Elige en la lista los recursos que mover.","请在列表中选择要移动的素材。","옮길 에셋을 목록에서 고르세요."));}
        DccAsk.Show(this.MoveButton,T($"次の {Items.Length} 個を退避へ移しますか？ 消しません。この画面から戻せます。\n{NamesOf(Items)}",$"Move these {Items.Length} to holding? Nothing is deleted; you can restore them from this screen.\n{NamesOf(Items)}",$"¿Mover estos {Items.Length} a retirados? No se borran; puedes devolverlos desde esta pantalla.\n{NamesOf(Items)}",$"要将以下 {Items.Length} 个移到暂存吗？不会删除，可在此画面还原。\n{NamesOf(Items)}",$"다음 {Items.Length}개를 보관함으로 옮길까요? 삭제하지 않으며 이 화면에서 되돌릴 수 있습니다.\n{NamesOf(Items)}"),T("退避へ移す","Move to holding","Mover a retirados","移到暂存","보관함으로 옮기기"),this.Notify,()=>{
            this.Actions.SavePending();
            var Batch=DccAssetTrash.MoveUnused(this.GameDirectory(),Items);
            this.Chosen.Clear();
            this.Finish(T($"{Batch.Files.Count} 個を {DccAssetTrash.FolderName}/{Batch.Id} へ移しました。",$"Moved {Batch.Files.Count} to {DccAssetTrash.FolderName}/{Batch.Id}.",$"Se movieron {Batch.Files.Count} a {DccAssetTrash.FolderName}/{Batch.Id}.",$"已将 {Batch.Files.Count} 个移到 {DccAssetTrash.FolderName}/{Batch.Id}。",$"{Batch.Files.Count}개를 {DccAssetTrash.FolderName}/{Batch.Id}(으)로 옮겼습니다."),T("未使用の素材を退避へ移した","Moved unused assets to the holding folder","Recursos sin usar movidos a la carpeta de retirados","已将未使用素材移到退避文件夹","사용하지 않는 에셋을 보관 폴더로 옮김"),Batch);
        });
    }

    private void AskRepair(FrameworkElement Anchor){
        var Items=this.Report!.BrokenReferences.Where(static Item=>Item.CanRepair).ToArray();
        DccAsk.Show(Anchor,T($"次の {Items.Length} 件の参照を書き換えますか？ 書き換える前のファイルは退避に残します。\n{NamesOf(Items.Select(static Item=>T($"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}")))}",$"Rewrite these {Items.Length} references? The previous files are kept in holding.\n{NamesOf(Items.Select(static Item=>T($"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}")))}",$"¿Reescribir estas {Items.Length} referencias? Los archivos anteriores quedan en retirados.\n{NamesOf(Items.Select(static Item=>T($"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}")))}",$"要改写以下 {Items.Length} 处引用吗？改写前的文件保留在暂存中。\n{NamesOf(Items.Select(static Item=>T($"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}")))}",$"다음 {Items.Length}건의 참조를 고쳐 쓸까요? 고치기 전 파일은 보관함에 남습니다.\n{NamesOf(Items.Select(static Item=>T($"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}",$"{Item.SourceRelativePath}: {Item.MissingRelativePath} → {Item.SuggestedRepairPath}")))}"),T("つなぎ直す","Relink","Reenlazar","重新连接","다시 잇기"),this.Notify,()=>{
            this.Actions.SavePending();
            var Directory=this.GameDirectory();
            // 一覧を見せた後に保存した編集で変わっていることがあるので、同じ物だけを直す
            var Now=DccAssetDependencyAnalyzer.Scan(Directory).BrokenReferences.Where(Item=>Items.Contains(Item)).ToArray();
            var (Count,Batch)=DccAssetTrash.Repair(Directory,Now);
            if(Batch==null){throw new InvalidOperationException(T("直せる参照はありませんでした。調べ直してください。","There were no fixable references. Scan again.","No había referencias reparables. Analiza de nuevo.","没有可修复的引用。请重新检查。","고칠 수 있는 참조가 없었습니다. 다시 조사하세요."));}
            this.Finish(T($"参照を {Count} 件つなぎ直しました。",$"Relinked {Count} references.",$"Se reenlazaron {Count} referencias.",$"已重新连接 {Count} 处引用。",$"참조 {Count}건을 다시 이었습니다."),T("切れた参照をつなぎ直した","Relinked broken references","Referencias rotas reenlazadas","重新连接了断开的引用","끊어진 참조를 다시 연결함"),Batch);
        });
    }

    private void Restore(DccTrashBatch Batch){
        this.Actions.SavePending();
        var Result=DccAssetTrash.Restore(this.GameDirectory(),Batch.Id);
        this.Notify(Result.Summary);
        this.Actions.Changed(T("退避から戻した","Restored from the holding folder","Restaurado desde la carpeta de retirados","从退避文件夹还原","보관 폴더에서 되돌림"),Result.Restored);
        this.Scan(Result.Summary);
    }

    private void Finish(string Text,string Label,DccTrashBatch Batch){
        this.Actions.Changed(Label,[..Batch.Files.Select(static Item=>Item.Path)]);
        this.Notify(Text);
        this.Scan(Text);
    }
}
