using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 道具の履歴の画面。左に分岐の一覧、右に、選んだ記録で変わったファイルと、今との違いを出す。
/// 記録を丸ごと切り替えるほか、ファイルや設定を選んで取り込める。
/// </summary>
internal sealed class DccHistoryPane:UserControl{
    /// <summary>これより深い枝は、同じ字下げにする。</summary>
    private const int MostIndent=6;
    private const int MostRows=60;
    private readonly Func<DccHistory> Source;
    private readonly IDccOpenDocuments Documents;
    private readonly Action<string> Notify;
    private readonly Action<FrameworkElement,DccRestorePlan,string> Restore;
    private readonly Func<string,string> Record;
    private readonly TextBox LabelBox=new(){PlaceholderText=T("記録の名前（例: 夕景の案）","Record name (e.g. dusk draft)","Nombre del registro (p. ej. atardecer)","记录名称（例：黄昏方案）","기록 이름(예: 노을 안)")};
    private readonly StackPanel Nodes=new(){Spacing=UiScale.Gap};
    private readonly StackPanel Detail=new(){Spacing=UiScale.Gap};
    private readonly TextBlock Summary=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    /// <summary>中身を見ると決めた記録。なければ、今の記録の中身を出す。</summary>
    private string? ChosenId;

    /// <param name="Restore">戻す案を、必要なら確かめてから実行する。最初の引数は、確かめる窓を出す場所。</param>
    /// <param name="Record">名前を付けて、今の状態を記録する。</param>
    internal DccHistoryPane(Func<DccHistory> Source,IDccOpenDocuments Documents,Action<string> Notify,Action<FrameworkElement,DccRestorePlan,string> Restore,Func<string,string> Record){
        this.Source=Source;
        this.Documents=Documents;
        this.Notify=Notify;
        this.Restore=Restore;
        this.Record=Record;
        AutomationProperties.SetName(this.LabelBox,T("記録の名前","Record name","Nombre del registro","记录名称","기록 이름"));

        var Top=new Grid{ColumnSpacing=UiScale.Gap};
        void Put(FrameworkElement Item,bool IsWide=false){
            Grid.SetColumn(Item,Top.ColumnDefinitions.Count);
            Top.ColumnDefinitions.Add(new(){Width=IsWide?new GridLength(1,GridUnitType.Star):GridLength.Auto});
            Top.Children.Add(Item);
        }
        Put(this.LabelBox,IsWide:true);
        Put(Ui.PrimaryButton("plus",T("分岐を記録","Record branch","Registrar rama","记录分支","분기 기록"),this.RecordNow));
        Put(this.RestoreButton(Ui.IconButton("undo",T("元に戻す","Undo","Deshacer","撤销","실행 취소")),()=>this.Source().PlanUndo(this.Documents),T("1 つ元に戻しました","Undid one step","Se deshizo un paso","已撤销一步","하나를 실행 취소했습니다"),T("これより前の記録はありません。","There is no earlier record.","No hay registros anteriores.","没有更早的记录。","이보다 이전 기록은 없습니다.")));
        Put(this.RestoreButton(Ui.IconButton("redo",T("やり直す","Redo","Rehacer","重做","다시 실행")),()=>this.Source().PlanRedo(this.Documents),T("1 つやり直しました","Redid one step","Se rehízo un paso","已重做一步","하나를 다시 실행했습니다"),T("やり直せる記録はありません。","There is no record to redo.","No hay registros que rehacer.","没有可重做的记录。","다시 실행할 기록이 없습니다.")));
        Put(this.RestoreButton(Ui.Button("ai",T("AI 案を取消","Undo AI draft","Anular cambio IA","撤销 AI 方案","AI 안 취소")),()=>{
            this.Source().Settle();
            return this.Source().PlanUndoAi(this.Documents);
        },T("AI の変更を取り消しました","AI changes were undone","Se anularon los cambios de la IA","已撤销 AI 的更改","AI의 변경을 취소했습니다"),T("取り消せる AI の変更はありません。","There are no AI changes to undo.","No hay cambios de la IA que anular.","没有可撤销的 AI 更改。","취소할 AI 변경이 없습니다.")));

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.Children.Add(Scroll(this.Nodes));
        var Right=Scroll(this.Detail);
        Grid.SetColumn(Right,1);
        Body.Children.Add(Right);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=Top});
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=this.Summary};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);
        this.Content=Layout;
    }

    private static ScrollViewer Scroll(UIElement Content)=>new(){Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Content};

    private Button RestoreButton(Button Made,Func<DccRestorePlan?> Plan,string What,string Nothing){
        Made.Click+=(_,_)=>this.Attempt(()=>{
            if(Plan() is {} Found){this.Restore(Made,Found,What);}
            else{this.Notify(Nothing);}
            this.ChosenId=null;
            this.Refresh();
        });
        return Made;
    }

    /// <summary>失敗の理由を出し、一覧を今の状態に合わせ直す。</summary>
    private void Attempt(Action Work){
        if(!DccRecipeBar.Attempt(this.Notify,Work)){this.Refresh();}
    }

    internal void RefreshFromHost()=>this.Attempt(this.Refresh);

    private void RecordNow()=>this.Attempt(()=>{
        var Label=this.LabelBox.Text.Trim();
        if(Label.Length==0){Label=T($"案 {this.Source().Tree.NextNumber}",$"Variant {this.Source().Tree.NextNumber}",$"Variante {this.Source().Tree.NextNumber}",$"方案 {this.Source().Tree.NextNumber}",$"안 {this.Source().Tree.NextNumber}");}
        this.Record(Label);
        this.LabelBox.Text="";
        this.ChosenId=null;
        this.Notify(T($"「{Label}」を記録しました",$"Recorded “{Label}”",$"Se registró «{Label}»",$"已记录“{Label}”",$"“{Label}”을(를) 기록했습니다"));
        this.Refresh();
    });

    private void Refresh(){
        var History=this.Source();
        var Tree=History.Tree;
        this.Nodes.Children.Clear();
        this.Nodes.Children.Add(Ui.Line("flow",T($"記録 {Tree.Nodes.Count} 件",$"{Tree.Nodes.Count} records",$"{Tree.Nodes.Count} registros",$"{Tree.Nodes.Count} 条记录",$"기록 {Tree.Nodes.Count}건")));
        var Path_=Tree.PathTo(Tree.CurrentNodeId).Select(static Node=>Node.NodeId).ToHashSet(StringComparer.Ordinal);
        this.AddBranch(Tree,Tree.RootId,0,Path_);
        this.ShowDetail(History);
        var Current=Tree.Nodes[Tree.CurrentNodeId];
        this.Summary.Text=T($"今: {Current.Label}。控えは {SizeText(History.Store.TotalBytes)} です（{History.MaxNodes} 件か {SizeText(History.MaxStoreBytes)} を超えると、古い記録から消します）。書き出した動画など Exports の中は戻しません。",$"Now: {Current.Label}. Backups use {SizeText(History.Store.TotalBytes)} (older records are deleted beyond {History.MaxNodes} records or {SizeText(History.MaxStoreBytes)}). Contents of Exports, such as exported videos, are not restored.",$"Ahora: {Current.Label}. Las copias ocupan {SizeText(History.Store.TotalBytes)} (se borran los registros antiguos al superar {History.MaxNodes} o {SizeText(History.MaxStoreBytes)}). Lo de Exports, como los vídeos exportados, no se restaura.",$"当前：{Current.Label}。备份占用 {SizeText(History.Store.TotalBytes)}（超过 {History.MaxNodes} 条或 {SizeText(History.MaxStoreBytes)} 时删除旧记录）。导出的视频等 Exports 内容不会还原。",$"현재: {Current.Label}. 백업은 {SizeText(History.Store.TotalBytes)}입니다({History.MaxNodes}건 또는 {SizeText(History.MaxStoreBytes)}를 넘으면 오래된 기록부터 지웁니다). 내보낸 동영상 등 Exports 안은 되돌리지 않습니다.");
    }

    private static string SizeText(long Bytes)=>Bytes>=1L<<30?$"{Bytes/(double)(1L<<30):0.#} GB":$"{Bytes/(double)(1L<<20):0.#} MB";

    /// <summary>一本道は同じ深さに並べ、枝分かれした所だけ、脇の枝を 1 段下げる。</summary>
    private void AddBranch(DccHistoryTree Tree,string NodeId,int Depth,HashSet<string> Current){
        for(string? Id=NodeId;Id!=null;){
            var Node=Tree.Nodes[Id];
            this.Nodes.Children.Add(this.NodeRow(Tree,Node,Depth));
            // 今いる所へ続く枝を幹にする。なければ、最後に通った枝。
            var Trunk=Node.Children.FirstOrDefault(Current.Contains)??Node.Children.FirstOrDefault(Child=>Child==Node.LastVisitedChildId)??Node.Children.LastOrDefault();
            foreach(var Child in Node.Children){
                if(Child!=Trunk){this.AddBranch(Tree,Child,Depth+1,Current);}
            }
            Id=Trunk;
        }
    }

    private Grid NodeRow(DccHistoryTree Tree,DccHistoryNode Node,int Depth){
        var IsCurrent=Node.NodeId==Tree.CurrentNodeId;
        var Row=new Grid{
            Background=Ui.Brush(IsCurrent?"UiViolet":Node.NodeId==this.ChosenId?"UiHover":"UiCell"),
            Padding=new Thickness(1+Math.Min(Depth,MostIndent)*UiScale.Size(12),1,1,1),
            ColumnSpacing=2,
            MinHeight=UiScale.Row
        };
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var Note=Node.Changes.Count>0?T($"{Node.Changes.Count} 個",$"{Node.Changes.Count}",$"{Node.Changes.Count}",$"{Node.Changes.Count} 个",$"{Node.Changes.Count}개"):"";
        if(Node.At is {} At){Note+=(Note.Length>0?" · ":"")+At.LocalDateTime.ToString("M/d HH:mm");}
        Row.Children.Add(Ui.Line(Node.AiPromptId==null?"flow":"ai",Node.Label,Note));
        ToolTipService.SetToolTip(Row,Node.Label);

        var Switch=Ui.Button(IsCurrent?"check":"forward",IsCurrent?T("現在","Current","Actual","当前","현재"):T("切替","Switch","Cambiar","切换","전환"));
        Switch.Click+=(_,_)=>this.Attempt(()=>{
            this.Source().Settle();
            this.ChosenId=null;
            this.Restore(Switch,this.Source().PlanSwitch(Node.NodeId,this.Documents),T("切り替えました","Switched","Se cambió","已切换","전환했습니다"));
            this.Refresh();
        });
        Switch.IsEnabled=!IsCurrent;
        Grid.SetColumn(Switch,1);
        var Look=Ui.IconButton("eye",T($"{Node.Label} の中身を見る",$"View contents of {Node.Label}",$"Ver el contenido de {Node.Label}",$"查看 {Node.Label} 的内容",$"{Node.Label}의 내용 보기"),()=>{
            this.ChosenId=Node.NodeId;
            this.RefreshFromHost();
        });
        Grid.SetColumn(Look,2);
        Row.Children.Add(Switch);
        Row.Children.Add(Look);
        return Row;
    }

    private void ShowDetail(DccHistory History){
        var Tree=History.Tree;
        this.Detail.Children.Clear();
        if(this.ChosenId==null||!Tree.Nodes.TryGetValue(this.ChosenId,out var Node)){Node=Tree.Nodes[Tree.CurrentNodeId];}
        this.Detail.Children.Add(Ui.Line("file",T($"「{Node.Label}」で変わった物",$"Changed in “{Node.Label}”",$"Cambios en «{Node.Label}»",$"“{Node.Label}”中的更改",$"“{Node.Label}”에서 바뀐 항목"),Node.Changes.Count>0?T($"{Node.Changes.Count} 個",$"{Node.Changes.Count}",$"{Node.Changes.Count}",$"{Node.Changes.Count} 个",$"{Node.Changes.Count}개"):null));
        if(Node.Changes.Count==0){
            this.Detail.Children.Add(Ui.Text(Node.At==null&&Node.ParentId!=null
                ?T("前の版の記録なので、ファイルの控えがありません。切り替えても、戻るのは演出と天候だけです。","This record is from an older version and has no file backup. Switching restores only the cutscene and weather.","Registro de una versión anterior, sin copia de archivos. Al cambiar solo vuelven la escena animada y el clima.","此记录来自旧版本，没有文件备份。切换时只还原演出和天气。","이전 버전의 기록이라 파일 백업이 없습니다. 전환해도 연출과 날씨만 돌아옵니다.")
                :T("変わったファイルはありません。","No files changed.","No cambió ningún archivo.","没有文件更改。","바뀐 파일이 없습니다."),Quiet:true));
        }
        foreach(var Change in Node.Changes.Take(MostRows)){this.Detail.Children.Add(this.ChangeRow(History,Change.Path,Change.Before,Change.After,""));}
        this.AddRest(Node.Changes.Count);
        if(Node.NodeId!=Tree.CurrentNodeId){this.ShowDifference(History,Node);}
    }

    private void AddRest(int Count){
        if(Count>MostRows){this.Detail.Children.Add(Ui.Text(T($"ほか {Count-MostRows} 個",$"{Count-MostRows} more",$"{Count-MostRows} más",$"另有 {Count-MostRows} 个",$"외 {Count-MostRows}개"),Quiet:true));}
    }

    /// <summary>今と、選んだ記録との違い。印を付けた物だけを、今へ取り込める。</summary>
    private void ShowDifference(DccHistory History,DccHistoryNode Node){
        var Files=History.Compare(Node.NodeId,this.Documents).Where(static Item=>Item.State!=DccRestoreState.Same||Item.Note.Length>0).ToArray();
        var Now=History.Tree.CurrentState;
        var Sections=new[]{("Timeline",T("演出","Cutscene","Secuencia","演出","연출")),("Lookdev",T("天候と光","Weather and light","Clima y luz","天气和光照","날씨와 빛"))}
            .Where(Entry=>!DccHistory.SameEntries(Now.Sections.GetValueOrDefault(Entry.Item1),Node.State.Sections.GetValueOrDefault(Entry.Item1))).ToArray();
        this.Detail.Children.Add(Ui.Line("sliders",T("今との違い（選んで取り込める）","Differences from now (pick to bring in)","Diferencias con ahora (elige qué traer)","与当前的差异（可选择导入）","현재와의 차이(골라서 가져오기)"),T($"{Files.Length+Sections.Length} 個",$"{Files.Length+Sections.Length}",$"{Files.Length+Sections.Length}",$"{Files.Length+Sections.Length} 个",$"{Files.Length+Sections.Length}개")));
        if(Files.Length+Sections.Length==0){
            this.Detail.Children.Add(Ui.Text(T("今と同じです。","Same as now.","Igual que ahora.","与当前相同。","현재와 같습니다."),Quiet:true));
            return;
        }
        var Chosen=new List<(CheckBox Box,string Key,bool IsFile)>();
        foreach(var (Key,Label) in Sections){
            var Box=DccPaneParts.Check(Label,false,static _=>{});
            Chosen.Add((Box,Key,false));
            this.Detail.Children.Add(Box);
        }
        foreach(var Item in Files.Take(MostRows)){
            var Box=new CheckBox{MinWidth=0,IsEnabled=Item.State!=DccRestoreState.NoCopy};
            AutomationProperties.SetName(Box,T($"{Item.Path} を取り込む",$"Import {Item.Path}",$"Importar {Item.Path}",$"导入 {Item.Path}",$"{Item.Path} 가져오기"));
            Chosen.Add((Box,Item.Path,true));
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Row.Children.Add(Box);
            var Line=this.ChangeRow(History,Item.Path,Item.Current,Item.Target,Item.Note);
            Grid.SetColumn(Line,1);
            Row.Children.Add(Line);
            this.Detail.Children.Add(Row);
        }
        this.AddRest(Files.Length);
        var Take=Ui.PrimaryButton("check",T("選んだ物を取り込む","Import selected","Importar elegidos","导入所选","선택 항목 가져오기"));
        Take.Click+=(_,_)=>this.Attempt(()=>{
            HashSet<string> Keys(bool IsFile)=>[..Chosen.Where(Entry=>Entry.IsFile==IsFile&&Entry.Box.IsChecked==true).Select(static Entry=>Entry.Key)];
            var (Paths,Parts)=(Keys(true),Keys(false));
            if(Paths.Count+Parts.Count==0){throw new InvalidOperationException(T("取り込む物に印を付けてください。","Tick the items to import.","Marca lo que quieras importar.","请勾选要导入的项目。","가져올 항목에 표시하세요."));}
            History.Settle();
            this.Restore(Take,History.PlanTake(Node.NodeId,Paths,Parts,this.Documents),T("選んだ物を取り込みました","Imported the selected items","Se importaron los elegidos","已导入所选项目","선택 항목을 가져왔습니다"));
            this.Refresh();
        });
        this.Detail.Children.Add(Take);
    }

    /// <summary>1 つのファイルの、作った・変えた・消したの別と、絵なら前後の絵。</summary>
    private Grid ChangeRow(DccHistory History,string PathName,string? Before,string? After,string Note){
        var Row=new Grid{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),RowSpacing=UiScale.Gap};
        Row.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Row.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var (Icon,Kind)=(Before,After) switch{
            _ when Before==After=>("file",T("そのまま","Unchanged","Sin cambios","不变","그대로")),
            (null,_)=>("plus",T("作る","Created","Creado","新建","생성")),
            (_,null)=>("trash",T("消す","Deleted","Borrado","删除","삭제")),
            _=>("edit",T("変える","Changed","Cambiado","更改","변경")),
        };
        Row.Children.Add(Ui.Line(Icon,PathName,Kind));
        ToolTipService.SetToolTip(Row,PathName);
        var Below=new StackPanel{Spacing=UiScale.Gap};
        Grid.SetRow(Below,1);
        Row.Children.Add(Below);
        if(Note.Length>0){Below.Children.Add(DccPaneParts.Note(Note));}
        if(Path.GetExtension(PathName).Equals(".png",StringComparison.OrdinalIgnoreCase)){
            var Pictures=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
            foreach(var (Stamp,Label) in new[]{(Before,T("前","Before","Antes","前","전")),(After,T("後","After","Después","后","후"))}){
                if(Stamp==null||Stamp==Before&&Label==T("後","After","Después","后","후")){continue;}
                var View=new Image{Width=UiScale.Size(72),Height=UiScale.Size(72),Stretch=Stretch.Uniform};
                AutomationProperties.SetName(View,T($"{PathName} の{Label}の絵",$"{Label} image of {PathName}",$"Imagen de {PathName} ({Label})",$"{PathName} 的{Label}图",$"{PathName}의 {Label} 그림"));
                // 画面に置かれて、画素数が分かってから描く。
                View.Loaded+=(_,_)=>View.Source??=Thumbnail(View,History,Stamp);
                Pictures.Children.Add(View);
            }
            Below.Children.Add(Pictures);
        }
        return Row;
    }

    private static WriteableBitmap? Thumbnail(Image View,DccHistory History,string Stamp){
        try{
            if(History.Store.Read(Stamp) is not {} Bytes){return null;}
            using var Picture=SKBitmap.Decode(Bytes);
            if(Picture==null){return null;}
            // 横長や縦長の絵の脇に空きを作らないよう、枠を絵の形に合わせる。
            const int Side=72;
            var Scale=Side/(float)Math.Max(Picture.Width,Picture.Height);
            var (Width,Height)=(Math.Max(1,(int)MathF.Round(Picture.Width*Scale)),Math.Max(1,(int)MathF.Round(Picture.Height*Scale)));
            (View.Width,View.Height)=(UiScale.Size(Width),UiScale.Size(Height));
            using var Target=DccPreview.Bitmap(View,Width,Height);
            using var Canvas=DccPreview.Canvas(Target,Width);
            Canvas.Clear(SKColors.Transparent);
            using var Source=SKImage.FromBitmap(Picture);
            // 小さいドット絵は、にじませずに拡大する。
            var Sampling=Picture.Width<=Target.Width&&Picture.Height<=Target.Height?new SKSamplingOptions(SKFilterMode.Nearest):new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.Linear);
            Canvas.DrawImage(Source,SKRect.Create(0,0,Width,Height),Sampling);
            Canvas.Flush();
            return StudioPage.ToBitmap(Target);
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidDataException){return null;}
    }
}
