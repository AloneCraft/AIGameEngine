using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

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
    private readonly TextBox LabelBox=new(){PlaceholderText="記録の名前（例: 夕景の案）"};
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
        AutomationProperties.SetName(this.LabelBox,"記録の名前");

        var Top=new Grid{ColumnSpacing=UiScale.Gap};
        void Put(FrameworkElement Item,bool IsWide=false){
            Grid.SetColumn(Item,Top.ColumnDefinitions.Count);
            Top.ColumnDefinitions.Add(new(){Width=IsWide?new GridLength(1,GridUnitType.Star):GridLength.Auto});
            Top.Children.Add(Item);
        }
        Put(this.LabelBox,IsWide:true);
        Put(Ui.PrimaryButton("plus","分岐を記録",this.RecordNow));
        Put(this.RestoreButton(Ui.IconButton("undo","元に戻す"),()=>this.Source().PlanUndo(this.Documents),"1 つ元に戻しました","これより前の記録はありません。"));
        Put(this.RestoreButton(Ui.IconButton("redo","やり直す"),()=>this.Source().PlanRedo(this.Documents),"1 つやり直しました","やり直せる記録はありません。"));
        Put(this.RestoreButton(Ui.Button("ai","AI 案を取消"),()=>{
            this.Source().Settle();
            return this.Source().PlanUndoAi(this.Documents);
        },"AI の変更を取り消しました","取り消せる AI の変更はありません。"));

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
        if(Label.Length==0){Label=$"案 {this.Source().Tree.NextNumber}";}
        this.Record(Label);
        this.LabelBox.Text="";
        this.ChosenId=null;
        this.Notify($"「{Label}」を記録しました");
        this.Refresh();
    });

    private void Refresh(){
        var History=this.Source();
        var Tree=History.Tree;
        this.Nodes.Children.Clear();
        this.Nodes.Children.Add(Ui.Line("flow",$"記録 {Tree.Nodes.Count} 件"));
        var Path_=Tree.PathTo(Tree.CurrentNodeId).Select(static Node=>Node.NodeId).ToHashSet(StringComparer.Ordinal);
        this.AddBranch(Tree,Tree.RootId,0,Path_);
        this.ShowDetail(History);
        var Current=Tree.Nodes[Tree.CurrentNodeId];
        this.Summary.Text=$"今: {Current.Label}。控えは {SizeText(History.Store.TotalBytes)} です（{History.MaxNodes} 件か {SizeText(History.MaxStoreBytes)} を超えると、古い記録から消します）。書き出した動画など Exports の中は戻しません。";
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
        var Note=Node.Changes.Count>0?$"{Node.Changes.Count} 個":"";
        if(Node.At is {} At){Note+=(Note.Length>0?" · ":"")+At.LocalDateTime.ToString("M/d HH:mm");}
        Row.Children.Add(Ui.Line(Node.AiPromptId==null?"flow":"ai",Node.Label,Note));
        ToolTipService.SetToolTip(Row,Node.Label);

        var Switch=Ui.Button(IsCurrent?"check":"forward",IsCurrent?"現在":"切替");
        Switch.Click+=(_,_)=>this.Attempt(()=>{
            this.Source().Settle();
            this.ChosenId=null;
            this.Restore(Switch,this.Source().PlanSwitch(Node.NodeId,this.Documents),"切り替えました");
            this.Refresh();
        });
        Switch.IsEnabled=!IsCurrent;
        Grid.SetColumn(Switch,1);
        var Look=Ui.IconButton("eye",$"{Node.Label} の中身を見る",()=>{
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
        this.Detail.Children.Add(Ui.Line("file",$"「{Node.Label}」で変わった物",Node.Changes.Count>0?$"{Node.Changes.Count} 個":null));
        if(Node.Changes.Count==0){
            this.Detail.Children.Add(Ui.Text(Node.At==null&&Node.ParentId!=null
                ?"前の版の記録なので、ファイルの控えがありません。切り替えても、戻るのは演出と天候だけです。"
                :"変わったファイルはありません。",Quiet:true));
        }
        foreach(var Change in Node.Changes.Take(MostRows)){this.Detail.Children.Add(this.ChangeRow(History,Change.Path,Change.Before,Change.After,""));}
        this.AddRest(Node.Changes.Count);
        if(Node.NodeId!=Tree.CurrentNodeId){this.ShowDifference(History,Node);}
    }

    private void AddRest(int Count){
        if(Count>MostRows){this.Detail.Children.Add(Ui.Text($"ほか {Count-MostRows} 個",Quiet:true));}
    }

    /// <summary>今と、選んだ記録との違い。印を付けた物だけを、今へ取り込める。</summary>
    private void ShowDifference(DccHistory History,DccHistoryNode Node){
        var Files=History.Compare(Node.NodeId,this.Documents).Where(static Item=>Item.State!=DccRestoreState.Same||Item.Note.Length>0).ToArray();
        var Now=History.Tree.CurrentState;
        var Sections=new[]{("Timeline","演出"),("Lookdev","天候と光")}
            .Where(Entry=>!DccHistory.SameEntries(Now.Sections.GetValueOrDefault(Entry.Item1),Node.State.Sections.GetValueOrDefault(Entry.Item1))).ToArray();
        this.Detail.Children.Add(Ui.Line("sliders","今との違い（選んで取り込める）",$"{Files.Length+Sections.Length} 個"));
        if(Files.Length+Sections.Length==0){
            this.Detail.Children.Add(Ui.Text("今と同じです。",Quiet:true));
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
            AutomationProperties.SetName(Box,Item.Path+" を取り込む");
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
        var Take=Ui.PrimaryButton("check","選んだ物を取り込む");
        Take.Click+=(_,_)=>this.Attempt(()=>{
            HashSet<string> Keys(bool IsFile)=>[..Chosen.Where(Entry=>Entry.IsFile==IsFile&&Entry.Box.IsChecked==true).Select(static Entry=>Entry.Key)];
            var (Paths,Parts)=(Keys(true),Keys(false));
            if(Paths.Count+Parts.Count==0){throw new InvalidOperationException("取り込む物に印を付けてください。");}
            History.Settle();
            this.Restore(Take,History.PlanTake(Node.NodeId,Paths,Parts,this.Documents),"選んだ物を取り込みました");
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
            _ when Before==After=>("file","そのまま"),
            (null,_)=>("plus","作る"),
            (_,null)=>("trash","消す"),
            _=>("edit","変える"),
        };
        Row.Children.Add(Ui.Line(Icon,PathName,Kind));
        ToolTipService.SetToolTip(Row,PathName);
        var Below=new StackPanel{Spacing=UiScale.Gap};
        Grid.SetRow(Below,1);
        Row.Children.Add(Below);
        if(Note.Length>0){Below.Children.Add(DccPaneParts.Note(Note));}
        if(Path.GetExtension(PathName).Equals(".png",StringComparison.OrdinalIgnoreCase)){
            var Pictures=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
            foreach(var (Stamp,Label) in new[]{(Before,"前"),(After,"後")}){
                if(Stamp==null||Stamp==Before&&Label=="後"){continue;}
                var View=new Image{Width=UiScale.Size(72),Height=UiScale.Size(72),Stretch=Stretch.Uniform};
                AutomationProperties.SetName(View,$"{PathName} の{Label}の絵");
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
