using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Controls.Primitives;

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
    private static readonly string[] Views=["気になる物","未使用だけ","不明だけ","使用中","編集用の元データ"];
    private readonly Action<string> Notify;
    private readonly Func<string> GameDirectory;
    private readonly DccTidyActions Actions;
    private readonly DccPaneWork Working;
    private readonly StackPanel List=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Side=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=DccPaneParts.Note("");
    private readonly TextBox Search=new(){PlaceholderText="絞る文字",MinWidth=UiScale.Size(140)};
    private readonly HashSet<string> Chosen=new(StringComparer.OrdinalIgnoreCase);
    private readonly Button MoveButton;
    private DccAssetDependencyReport? Report;
    private int Shown;

    internal DccDependencyView(Action<string> Notify,Func<string> GameDirectory,DccTidyActions Actions,IEnumerable<ToggleButton> Tabs){
        (this.Notify,this.GameDirectory,this.Actions)=(Notify,GameDirectory,Actions);
        this.Working=new(Notify);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this.Search,"素材を絞る文字");
        this.Search.TextChanged+=(_,_)=>this.ShowList();
        this.MoveButton=Ui.Button("trash","選んだ物を退避へ移す");
        this.MoveButton.Click+=(_,_)=>DccRecipeBar.Attempt(Notify,this.AskMove);
        var Body=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.List};
        this.Content=DccPaneParts.Layout([..Tabs,Ui.PrimaryButton("run","調べ直す",()=>this.Scan()),DccPaneParts.Choice("見る物",Views,0,Index=>{this.Shown=Index;this.ShowList();}),this.Search],Body,this.Side,UiScale.Size(290),this.Summary);
    }

    /// <summary>ゲームを調べる。ファイルは変えない。</summary>
    /// <param name="Lead">調べ終えた後に、結果の前に出す文。</param>
    internal void Scan(string Lead=""){
        if(!DccRecipeBar.Attempt(this.Notify,()=>_=this.GameDirectory())){return;}
        var (Directory,Unsaved)=(this.GameDirectory(),this.Actions.Unsaved());
        this.Summary.Text="調べています…";
        this.Working.Run(()=>(Report:DccAssetDependencyAnalyzer.Scan(Directory,Unsaved),Trash:DccAssetTrash.List(Directory)),Done=>{
            this.Report=Done.Report;
            this.Chosen.IntersectWith(Done.Report.UnusedAssets);
            this.ShowList();
            this.ShowSide(Done.Report,Done.Trash);
            this.Summary.Text=Lead+Done.Report.Summary;
        },()=>this.Summary.Text="調べられませんでした。理由は下の行にあります。");
    }

    private bool Matches(string Text)=>Text.Contains(this.Search.Text.Trim(),StringComparison.OrdinalIgnoreCase);

    private void ShowList(){
        this.List.Children.Clear();
        if(this.Report is not {} Found){return;}
        if(this.Shown==0){
            var Broken=Found.BrokenReferences.Where(Item=>this.Matches(Item.SourceRelativePath)||this.Matches(Item.MissingRelativePath)).ToArray();
            this.Section("error","参照切れ",Broken.Length);
            foreach(var Item in Broken.Take(MostRows)){this.List.Children.Add(Card(Item.SourceRelativePath,BrokenText(Item)));}
            this.More(Broken.Length);
        }
        foreach(var (Use,Icon,Title,View) in new[]{
            (DccAssetUse.Unused,"trash","未使用",1),(DccAssetUse.Unknown,"info","不明（移しません）",2),(DccAssetUse.Used,"ok","使用中",3),(DccAssetUse.EditingSource,"edit","編集用の元データ（移しません）",4)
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
        if(Item.CanRepair){return $"「{Item.MissingRelativePath}」がありません。同じ名前の {Item.SuggestedRepairPath} へつなぎ直せます。";}
        return $"「{Item.MissingRelativePath}」がありません。{Item.Problem}";
    }

    private static StackPanel Card(string Title,string Detail){
        var Made=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
        Made.Children.Add(Ui.Line(null,Title));
        Made.Children.Add(DccPaneParts.Note(Detail));
        return Made;
    }

    private void Section(string Icon,string Title,int Count)=>this.List.Children.Add(Ui.Line(Icon,Title,$"{Count:N0} 件"));

    private void More(int Count){
        if(Count>MostRows){this.List.Children.Add(DccPaneParts.Note($"ほかに {Count-MostRows:N0} 件あります。「絞る文字」で絞ってください。"));}
    }

    private void ShowChosen()=>Ui.SetLabel(this.MoveButton,$"選んだ {this.Chosen.Count} 個を退避へ移す");

    private void ShowSide(DccAssetDependencyReport Found,IReadOnlyList<DccTrashBatch> Trash){
        var Items=this.Side.Children;
        Items.Clear();
        foreach(var (Icon,Title,Use) in new[]{("ok","使用中",DccAssetUse.Used),("edit","編集用の元データ",DccAssetUse.EditingSource),("info","不明",DccAssetUse.Unknown),("trash","未使用",DccAssetUse.Unused)}){
            Items.Add(Ui.Line(Icon,Title,$"{Found.Assets.Count(Item=>Item.Use==Use):N0} 個"));
        }
        Items.Add(Ui.Line("error","参照切れ",$"{Found.BrokenReferences.Count:N0} 件"));
        foreach(var Unread in Found.UnreadFiles.Take(5)){Items.Add(DccPaneParts.Note("読めなかったファイル: "+Unread));}
        if(Found.UnusedAssets.Count>0){
            Items.Add(DccPaneParts.Pairs(Ui.Button("ok","全部選ぶ",()=>{
                foreach(var Item in Found.UnusedAssets.Where(this.Matches).Take(MostRows)){this.Chosen.Add(Item);}
                this.ShowList();
            }),Ui.Button("close","選ぶのをやめる",()=>{
                this.Chosen.Clear();
                this.ShowList();
            })));
            Items.Add(this.MoveButton);
        }
        if(Found.BrokenReferences.Any(static Item=>Item.CanRepair)){
            var Repair=Ui.Button("spark","切れた参照をつなぎ直す");
            Repair.Click+=(_,_)=>DccRecipeBar.Attempt(this.Notify,()=>this.AskRepair(Repair));
            Items.Add(Repair);
        }
        Items.Add(Ui.Line("undo","退避",Trash.Count==0?"ありません":$"{Trash.Count} 回分"));
        Items.Add(DccPaneParts.Note($"移した物は消えず、ゲームのフォルダーの {DccAssetTrash.FolderName} に残ります。"));
        foreach(var Batch in Trash.Take(20)){
            var Back=Ui.Button("undo",$"{Batch.Files.Count} 個を戻す · {(Batch.Time.Length>0?Batch.Time:Batch.Id)}");
            ToolTipService.SetToolTip(Back,Batch.Reason+"\n"+NamesOf(Batch.Files.Select(static Item=>Item.Path)));
            Back.Click+=(_,_)=>DccAsk.Show(Back,$"{Batch.Reason}：{NamesOf(Batch.Files.Select(static Item=>Item.Path))} を、元の場所へ戻しますか？ 同じ場所に別のファイルがあれば、戻さずに残します。","戻す",this.Notify,()=>this.Restore(Batch));
            Items.Add(Back);
        }
        if(Trash.Count>20){Items.Add(DccPaneParts.Note($"ほかに {Trash.Count-20} 回分あります。新しい物を戻すと出ます。"));}
    }

    private static string NamesOf(IEnumerable<string> Paths){
        var Items=Paths.ToArray();
        var Text=string.Join("\n",Items.Take(12));
        if(Items.Length>12){Text+=$"\nほか {Items.Length-12} 個";}
        return Text;
    }

    private void AskMove(){
        string[] Items=[..this.Chosen.Order(StringComparer.Ordinal)];
        if(Items.Length==0){throw new InvalidOperationException("移す素材を、一覧で選んでください。");}
        DccAsk.Show(this.MoveButton,$"次の {Items.Length} 個を退避へ移しますか？ 消しません。この画面から戻せます。\n{NamesOf(Items)}","退避へ移す",this.Notify,()=>{
            this.Actions.SavePending();
            var Batch=DccAssetTrash.MoveUnused(this.GameDirectory(),Items);
            this.Chosen.Clear();
            this.Finish($"{Batch.Files.Count} 個を {DccAssetTrash.FolderName}/{Batch.Id} へ移しました。","未使用の素材を退避へ移した",Batch);
        });
    }

    private void AskRepair(FrameworkElement Anchor){
        var Items=this.Report!.BrokenReferences.Where(static Item=>Item.CanRepair).ToArray();
        DccAsk.Show(Anchor,$"次の {Items.Length} 件の参照を書き換えますか？ 書き換える前のファイルは退避に残します。\n{NamesOf(Items.Select(static Item=>$"{Item.SourceRelativePath}：{Item.MissingRelativePath} → {Item.SuggestedRepairPath}"))}","つなぎ直す",this.Notify,()=>{
            this.Actions.SavePending();
            var Directory=this.GameDirectory();
            // 一覧を見せた後に保存した編集で変わっていることがあるので、同じ物だけを直す
            var Now=DccAssetDependencyAnalyzer.Scan(Directory).BrokenReferences.Where(Item=>Items.Contains(Item)).ToArray();
            var (Count,Batch)=DccAssetTrash.Repair(Directory,Now);
            if(Batch==null){throw new InvalidOperationException("直せる参照はありませんでした。調べ直してください。");}
            this.Finish($"参照を {Count} 件つなぎ直しました。","切れた参照をつなぎ直した",Batch);
        });
    }

    private void Restore(DccTrashBatch Batch){
        this.Actions.SavePending();
        var Result=DccAssetTrash.Restore(this.GameDirectory(),Batch.Id);
        this.Notify(Result.Summary);
        this.Actions.Changed("退避から戻した",Result.Restored);
        this.Scan(Result.Summary);
    }

    private void Finish(string Text,string Label,DccTrashBatch Batch){
        this.Actions.Changed(Label,[..Batch.Files.Select(static Item=>Item.Path)]);
        this.Notify(Text);
        this.Scan(Text);
    }
}
