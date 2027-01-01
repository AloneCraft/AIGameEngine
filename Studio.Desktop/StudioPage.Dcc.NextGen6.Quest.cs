using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>クエストの画面。図の上で節（出来事）と道を足し、消し、直す。</summary>
internal sealed partial class DccNextGenSuitePane{
    private const float NodeWide=150f;
    private const float NodeHigh=56f;
    /// <summary>道を引き出す丸の半径。押せる範囲は、これより広くとる。</summary>
    private const float Port=6f;
    private DccQuestGraphRecipe QuestRecipe=DccQuestGraphRecipe.CreatePreset("main_quest","クエスト");
    private DccQuestAuditReport QuestAudit=null!;
    private string QuestKept="";
    private string? QuestSelected="start";
    private string? QuestLink;
    private SKPoint QuestLinkEnd;
    private SKPoint QuestPan;
    private float QuestZoom=1f;
    private bool IsQuestFitted;
    private DccFieldGrid? QuestFields;
    private readonly StackPanel QuestReport=new(){Spacing=UiScale.Gap};
    private DccRecipeBar? QuestBar;
    private Func<DccDialogueScript,string>? SaveDialogue;
    private Action<DccDialogueScript,FrameworkElement>? ShowDialogue;

    internal void ConnectDialogue(Func<DccDialogueScript,string> Save,Action<DccDialogueScript,FrameworkElement> Show)=>(this.SaveDialogue,this.ShowDialogue)=(Save,Show);

    private void ConnectBars(){
        if(this.QuestBar!=null){return;}
        string Game()=>this.GameDirectory();
        this.QuestKept=this.QuestRecipe.ToJson();
        this.BossKept=this.BossRecipe.ToJson();
        this.FoliageKept=this.FoliageRecipe.ToJson();
        this.QuestBar=new("クエスト",Game,DccQuestGraphRecipe.Folder,DccQuestGraphRecipe.Suffix,"クエスト",
            Json=>this.ShowQuest(DccQuestGraphRecipe.ReadJson(Json)),()=>this.ShowQuest(DccQuestGraphRecipe.CreateEmpty("新しいクエスト")),this.SayCamera);
        this.BossBar=new("ボス",Game,DccBossPatternRecipe.Folder,DccBossPatternRecipe.Suffix,"ボス",
            Json=>this.ShowBoss(DccBossPatternRecipe.ReadJson(Json)),()=>this.ShowBoss(DccBossPatternRecipe.CreatePreset("dragon_knight","ボス")),this.SayCamera);
        this.FlowBar=new("動線",Game,DccLevelFlowRecipe.Folder,DccLevelFlowRecipe.Suffix,"動線",
            Json=>this.ShowFlow(DccLevelFlowRecipe.ReadJson(Json)),()=>this.ShowFlow(DccLevelFlowRecipe.CreateDefault("動線")),this.SayCamera);
        this.FoliageBar=new("植物",Game,DccFoliageRecipe.Folder,DccFoliageRecipe.Suffix,"植物",
            Json=>this.ShowFoliage(DccFoliageRecipe.ReadJson(Json)),()=>this.ShowFoliage(DccFoliageRecipe.CreatePreset("oak","植物")),this.SayCamera);
    }

    private void ShowQuest(DccQuestGraphRecipe Recipe){
        this.QuestRecipe=Recipe;
        this.QuestKept=Recipe.ToJson();
        this.QuestSelected=Recipe.Nodes.FirstOrDefault()?.Id;
        this.QuestFields=null;
        this.IsQuestFitted=false;
        this.RebuildSideAndRender();
    }

    private void SaveQuestRecipe(bool Place){
        this.QuestFields?.Commit();
        this.QuestBar?.Save(Name=>{
            this.QuestRecipe.Name=Name;
            var Text=this.SaveQuest(this.QuestRecipe,Place);
            this.QuestKept=this.QuestRecipe.ToJson();
            this.SayCamera(Text);
        });
    }

    private void QuestChanged(bool Rebuild=false){
        this.QuestBar?.MarkChanged();
        if(Rebuild){
            this.RebuildSideAndRender();
            return;
        }
        this.CheckQuest();
        this.RenderQuest();
    }

    private void BuildQuestUi(){
        this.SidePanel.Children.Add(Ui.Line("flow","クエスト"));
        if(this.QuestBar!=null){this.SidePanel.Children.Add(this.QuestBar);}
        Button Sample(string Label,string Preset)=>SampleButton(Label,Made=>this.Swap(Made,this.QuestRecipe.ToJson()!=this.QuestKept,()=>{
            this.QuestBar?.MarkChanged();
            this.ShowQuest(DccQuestGraphRecipe.CreatePreset(Preset,this.QuestRecipe.Name));
        }));
        this.SidePanel.Children.Add(DccPaneParts.Pairs(Sample("見本: 古代神殿","main_quest"),Sample("見本: 聖遺物の謎","branch_mystery")));
        this.SidePanel.Children.Add(Card(this.QuestReport));

        this.SidePanel.Children.Add(Ui.Text("節を足す",Quiet:true));
        Button Add(DccQuestNodeKind Kind)=>Ui.Button("plus",DccQuestEdits.NameOf(Kind),()=>DccRecipeBar.Attempt(this.SayCamera,()=>this.AddQuestNode(Kind)));
        List<FrameworkElement> Kinds=[Add(DccQuestNodeKind.Dialogue),Add(DccQuestNodeKind.Choice),Add(DccQuestNodeKind.Condition),Add(DccQuestNodeKind.QuestReward),Add(DccQuestNodeKind.Ending)];
        if(this.QuestRecipe.Nodes.All(static Node=>Node.Kind!=DccQuestNodeKind.Start)){Kinds.Add(Add(DccQuestNodeKind.Start));}
        this.SidePanel.Children.Add(DccPaneParts.Pairs([..Kinds]));

        var Fields=this.QuestFields=new();
        if(this.SelectedQuestNode() is {} Node){
            this.SidePanel.Children.Add(Ui.Line("edit",$"選んだ節 · {DccQuestEdits.NameOf(Node.Kind)}"));
            this.BuildQuestNode(Fields,Node);
        }
        this.SidePanel.Children.Add(Fields);
        this.SidePanel.Children.Add(Ui.Line("gear","クエスト全体"));
        var Whole=new DccFieldGrid();
        Whole.Text("題名",this.QuestRecipe.QuestTitle,Next=>{this.QuestRecipe.QuestTitle=Next;this.QuestChanged();},"ゲームの画面に出る題名");
        Whole.Text("外の旗",string.Join(", ",this.QuestRecipe.OutsideFlags),Next=>{
            this.QuestRecipe.OutsideFlags=[..Next.Split([',','、'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)];
            this.QuestChanged();
        },"鍵を拾ったなど、ゲームの側が立てる旗の名前。「,」で区切る。ここに書くと、図の中で立てなくても、立つことがある旗として調べる");
        this.SidePanel.Children.Add(Whole);

        Button WithScript(string Icon,string Label,Action<DccDialogueScript,Button> Work){
            var Made=Ui.Button(Icon,Label);
            Made.Click+=(_,_)=>DccRecipeBar.Attempt(this.SayCamera,()=>{
                this.QuestFields?.Commit();
                if(this.SelectedQuestNode() is not {} From){throw new InvalidOperationException("会話を始める節を、図で選んでください。");}
                Work(DccQuestGraphAnalyzer.ExportToDialogueScript(this.QuestRecipe,From.Id),Made);
            });
            ToolTipService.SetToolTip(Made,"選んだ節から次の分かれ道までのせりふを使う");
            return Made;
        }
        this.SidePanel.Children.Add(DccPaneParts.Pairs(
            WithScript("save","会話の台本にする",(Script,_)=>this.SayCamera(this.SaveDialogue!(Script))),
            WithScript("timeline","会話を演出にする",(Script,Made)=>this.ShowDialogue!(Script,Made))));
        this.SidePanel.Children.Add(Ui.PrimaryButton("save","保存してシーンに置く",()=>this.SaveQuestRecipe(Place:true)));
        this.CheckQuest();
    }

    private void BuildQuestNode(DccFieldGrid Fields,DccQuestNode Node){
        Fields.Text("節の名前",Node.Title,Next=>{Node.Title=Next;this.QuestChanged();},"図と、ゲームの画面に出る名前");
        var Kinds=Enum.GetValues<DccQuestNodeKind>();
        Fields.Choice("種類",[..Kinds.Select(DccQuestEdits.NameOf)],Array.IndexOf(Kinds,Node.Kind),At=>{
            var Next=Kinds[At];
            if(Next==Node.Kind){return;}
            if(!DccRecipeBar.Attempt(this.SayCamera,()=>{
                if(Next==DccQuestNodeKind.Start&&this.QuestRecipe.Nodes.Any(static Other=>Other.Kind==DccQuestNodeKind.Start)){throw new InvalidOperationException("始まりの節は 1 つだけです。");}
                Node.Kind=Next;
            })){
                this.RebuildSideAndRender();
                return;
            }
            this.QuestChanged(Rebuild:true);
        },"「選ぶ」は遊ぶ人が道を選ぶ。「条件で分かれる」は、通れる道のうち一番上へ自動で進む");
        Fields.Text("話す人",Node.Speaker,Next=>{Node.Speaker=Next;this.QuestChanged();},"空なら地の文になる");
        Fields.Text("せりふ",Node.TextJa,Next=>{Node.TextJa=Next;this.QuestChanged();},"空なら、画面に出さずに次へ進む",IsLong:true);
        Fields.Text("要る旗",Node.RequiredFlag,Next=>{Node.RequiredFlag=Next;this.QuestChanged();},"この旗が立っているときだけ、この節へ進める。空ならいつでも進める");
        Fields.Text("立てる旗",Node.SetFlag,Next=>{Node.SetFlag=Next;this.QuestChanged();},"この節に来たときに立てる旗");
        Fields.Text("報酬の物",Node.RewardItem,Next=>{Node.RewardItem=Next;this.QuestChanged();},"この節に来たときに渡す物の名前。ゲームへ合図で知らせる");
        Fields.Number("経験値",Node.RewardExp,0,1_000_000,10,Next=>{Node.RewardExp=(int)Next;this.QuestChanged();},"この節に来たときに渡す経験値");

        foreach(var Edge in this.QuestRecipe.Edges.Where(Edge=>Edge.FromNodeId==Node.Id).ToArray()){this.BuildQuestWay(Fields,Edge);}
        if(Node.Kind!=DccQuestNodeKind.Ending){
            var Targets=this.QuestRecipe.Nodes.Where(Other=>Other.Id!=Node.Id&&Other.Kind!=DccQuestNodeKind.Start&&!this.QuestRecipe.Edges.Any(Edge=>Edge.FromNodeId==Node.Id&&Edge.ToNodeId==Other.Id)).ToArray();
            Fields.Choice("道を足す",["行き先を選ぶ",..Targets.Select(static Other=>Other.Title)],0,At=>{
                if(At>0){this.LinkQuest(Node.Id,Targets[At-1].Id);}
            },"図では、節の右の丸から、行き先の節まで引いてもつながる");
        }
        Fields.Wide(Ui.Button("trash","この節を消す",()=>DccRecipeBar.Attempt(this.SayCamera,()=>{
            DccQuestEdits.RemoveNode(this.QuestRecipe,Node.Id);
            this.QuestSelected=null;
            this.QuestChanged(Rebuild:true);
        })));
    }

    /// <summary>この節から出る道の 1 本。文、順を上げる、消す。</summary>
    private void BuildQuestWay(DccFieldGrid Fields,DccQuestEdge Edge){
        var Goal=this.QuestRecipe.Nodes.FirstOrDefault(Node=>Node.Id==Edge.ToNodeId)?.Title??"（ない節）";
        var Box=Fields.Text("→ "+Goal,Edge.ChoiceLabel,Next=>{
            Edge=DccQuestEdits.Relabel(this.QuestRecipe,Edge,Next);
            this.QuestChanged();
        },"「選ぶ」の節では、選ぶときに出る文になる");
        Button Small(string Icon,string Label,Action Work){
            var Made=Ui.IconButton(Icon,Label);
            Made.Click+=(_,_)=>DccRecipeBar.Attempt(this.SayCamera,()=>{
                Work();
                this.QuestChanged(Rebuild:true);
            });
            return Made;
        }
        var Row=new Grid{ColumnSpacing=UiScale.Gap};
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var At=Grid.GetRow(Box);
        Fields.Children.Remove(Box);
        Row.Children.Add(Box);
        var Up=Small("up",$"「{Goal}」への道の順を上げる",()=>DccQuestEdits.MoveUp(this.QuestRecipe,Edge));
        var Cut=Small("trash",$"「{Goal}」への道を消す",()=>DccQuestEdits.Disconnect(this.QuestRecipe,Edge));
        Grid.SetColumn(Box,0);
        Grid.SetRow(Box,0);
        Grid.SetColumn(Up,1);
        Grid.SetColumn(Cut,2);
        Row.Children.Add(Up);
        Row.Children.Add(Cut);
        Grid.SetRow(Row,At);
        Grid.SetColumn(Row,1);
        Fields.Children.Add(Row);
    }

    private void CheckQuest(){
        this.QuestAudit=DccQuestGraphAnalyzer.Audit(this.QuestRecipe);
        this.SummaryText.Text=this.QuestAudit.Summary;
        this.QuestReport.Children.Clear();
        var Icon="error";
        if(this.QuestAudit.Passed){Icon="ok";}
        this.QuestReport.Children.Add(Ui.Line(Icon,"たどって調べた結果"));
        this.QuestReport.Children.Add(DccPaneParts.Note(this.QuestAudit.Summary));
        foreach(var Problem in this.QuestAudit.Problems){
            if(Problem.NodeId.Length==0){
                this.QuestReport.Children.Add(DccPaneParts.Note(Problem.Text));
                continue;
            }
            var Made=new Button{Content=DccPaneParts.Note(Problem.Text),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
            AutomationProperties.SetName(Made,Problem.Text);
            ToolTipService.SetToolTip(Made,"この節を選ぶ");
            Made.Click+=(_,_)=>this.SelectQuest(Problem.NodeId);
            this.QuestReport.Children.Add(Made);
        }
    }

    private DccQuestNode? SelectedQuestNode()=>this.QuestRecipe.Nodes.FirstOrDefault(Node=>Node.Id==this.QuestSelected);

    private void SelectQuest(string? Id){
        if(Id==this.QuestSelected){return;}
        this.QuestFields?.Commit();
        this.QuestSelected=Id;
        this.RebuildSideAndRender();
    }

    private void AddQuestNode(DccQuestNodeKind Kind){
        this.QuestFields?.Commit();
        // 今見えている所の真ん中から、ほかの節と重ならない場所を探す。
        var Middle=this.ToQuest(new((float)this.CanvasFrame.ActualWidth*0.5f,(float)this.CanvasFrame.ActualHeight*0.5f));
        var (X,Y)=(MathF.Round(Middle.X-NodeWide*0.5f),MathF.Round(Middle.Y-NodeHigh*0.5f));
        while(this.QuestRecipe.Nodes.Any(Node=>MathF.Abs(Node.X-X)<NodeWide+10f&&MathF.Abs(Node.Y-Y)<NodeHigh+10f)){Y+=NodeHigh+20f;}
        this.QuestSelected=DccQuestEdits.AddNode(this.QuestRecipe,Kind,X,Y).Id;
        this.QuestChanged(Rebuild:true);
    }

    private void LinkQuest(string From,string To)=>DccRecipeBar.Attempt(this.SayCamera,()=>{
        this.QuestFields?.Commit();
        DccQuestEdits.Connect(this.QuestRecipe,From,To);
        this.QuestSelected=From;
        this.QuestChanged(Rebuild:true);
    });

    private SKPoint ToQuest(SKPoint At)=>new((At.X-this.QuestPan.X)/this.QuestZoom,(At.Y-this.QuestPan.Y)/this.QuestZoom);
    private DccQuestNode? QuestNodeAt(SKPoint At)=>this.QuestRecipe.Nodes.LastOrDefault(Node=>At.X>=Node.X&&At.X<=Node.X+NodeWide&&At.Y>=Node.Y&&At.Y<=Node.Y+NodeHigh);

    private void PressQuest(SKPoint Screen){
        var At=this.ToQuest(Screen);
        if(this.QuestRecipe.Nodes.LastOrDefault(Node=>Node.Kind!=DccQuestNodeKind.Ending&&SKPoint.Distance(At,new(Node.X+NodeWide,Node.Y+NodeHigh*0.5f))<Port*2f) is {} Source){
            (this.QuestLink,this.QuestLinkEnd)=(Source.Id,At);
            return;
        }
        this.SelectQuest(this.QuestNodeAt(At)?.Id);
    }

    private void DragQuest(SKPoint Screen,SKPoint Move){
        if(this.QuestLink!=null){this.QuestLinkEnd=this.ToQuest(Screen);}
        else if(this.SelectedQuestNode() is {} Node){
            Node.X+=Move.X/this.QuestZoom;
            Node.Y+=Move.Y/this.QuestZoom;
            this.QuestBar?.MarkChanged();
        }else{this.QuestPan+=Move;}
        this.RenderQuest();
    }

    private void ReleaseQuest(SKPoint Screen){
        if(this.QuestLink is not {} From){return;}
        this.QuestLink=null;
        if(this.QuestNodeAt(this.ToQuest(Screen)) is {} Goal&&Goal.Id!=From){this.LinkQuest(From,Goal.Id);}
        else{this.RenderQuest();}
    }

    private void ZoomQuest(SKPoint Screen,int Delta){
        var At=this.ToQuest(Screen);
        this.QuestZoom=Math.Clamp(this.QuestZoom*MathF.Pow(1.1f,Delta/120f),0.25f,2.5f);
        this.QuestPan=new(Screen.X-At.X*this.QuestZoom,Screen.Y-At.Y*this.QuestZoom);
        this.RenderQuest();
    }

    private void FitQuest(int Wide,int High){
        const float Edge=24f;
        if(this.QuestRecipe.Nodes.Count==0){return;}
        var Left=this.QuestRecipe.Nodes.Min(static Node=>Node.X);
        var Top=this.QuestRecipe.Nodes.Min(static Node=>Node.Y);
        var Across=this.QuestRecipe.Nodes.Max(static Node=>Node.X)+NodeWide-Left;
        var Down=this.QuestRecipe.Nodes.Max(static Node=>Node.Y)+NodeHigh-Top;
        this.QuestZoom=Math.Clamp(Math.Min((Wide-Edge*2)/Across,(High-Edge*2)/Down),0.25f,1.4f);
        this.QuestPan=new((Wide-Across*this.QuestZoom)*0.5f-Left*this.QuestZoom,(High-Down*this.QuestZoom)*0.5f-Top*this.QuestZoom);
        this.IsQuestFitted=this.CanvasFrame.ActualWidth>40;
    }

    private void RenderQuest()=>this.Paint((C,Wide,High)=>{
        if(!this.IsQuestFitted){this.FitQuest(Wide,High);}
        using var Font=StudioPage.MakeUiFont(12f);
        using var Small=StudioPage.MakeUiFont(10.5f);
        using var White=new SKPaint{Color=SKColors.White,IsAntialias=true};
        using var Gray=new SKPaint{Color=new SKColor(196,190,220),IsAntialias=true};
        using var Line=new SKPaint{Color=new SKColor(154,108,255,220),StrokeWidth=2f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        using var Fill=new SKPaint{IsAntialias=true};
        C.Save();
        C.Translate(this.QuestPan);
        C.Scale(this.QuestZoom);
        var ById=new Dictionary<string,DccQuestNode>(StringComparer.Ordinal);
        foreach(var Node in this.QuestRecipe.Nodes){ById[Node.Id]=Node;}
        SKPoint Way(SKPoint From,SKPoint To){
            var Bend=Math.Max(40f,MathF.Abs(To.X-From.X)*0.5f);
            using var Builder=new SKPathBuilder();
            Builder.MoveTo(From);
            Builder.CubicTo(From.X+Bend,From.Y,To.X-Bend,To.Y,To.X,To.Y);
            using var Curve=Builder.Detach();
            C.DrawPath(Curve,Line);
            C.DrawLine(To.X-7,To.Y-5,To.X,To.Y,Line);
            C.DrawLine(To.X-7,To.Y+5,To.X,To.Y,Line);
            return new((From.X+To.X)*0.5f,(From.Y+To.Y)*0.5f);
        }
        var Labels=new List<(string Text,SKPoint At)>();
        foreach(var Edge in this.QuestRecipe.Edges){
            if(!ById.TryGetValue(Edge.FromNodeId,out var From)||!ById.TryGetValue(Edge.ToNodeId,out var To)){continue;}
            Line.Color=new(112,92,170);
            if(From.Id==this.QuestSelected){Line.Color=new(190,160,255);}
            var Middle=Way(new(From.X+NodeWide,From.Y+NodeHigh*0.5f),new(To.X,To.Y+NodeHigh*0.5f));
            Labels.Add((Shorten(Edge.ChoiceLabel,Small,NodeWide),Middle));
        }
        if(this.QuestLink is {} Source&&ById.TryGetValue(Source,out var Linked)){
            Line.Color=new(255,212,102);
            Way(new(Linked.X+NodeWide,Linked.Y+NodeHigh*0.5f),this.QuestLinkEnd);
        }
        var Wrong=this.QuestAudit.Problems.Select(static Problem=>Problem.NodeId).ToHashSet(StringComparer.Ordinal);
        foreach(var Node in this.QuestRecipe.Nodes){
            var Box=new SKRect(Node.X,Node.Y,Node.X+NodeWide,Node.Y+NodeHigh);
            Fill.Color=new(36,32,52);
            C.DrawRect(Box,Fill);
            switch(Node.Kind){
                case DccQuestNodeKind.Start: Fill.Color=new(46,128,96); break;
                case DccQuestNodeKind.Choice: Fill.Color=new(148,92,42); break;
                case DccQuestNodeKind.Condition: Fill.Color=new(40,104,148); break;
                case DccQuestNodeKind.Ending: Fill.Color=new(116,56,176); break;
                default: Fill.Color=new(68,54,126); break;
            }
            C.DrawRect(new(Node.X,Node.Y,Node.X+NodeWide,Node.Y+18),Fill);
            var Head=DccQuestEdits.NameOf(Node.Kind);
            Line.Color=new(104,88,160);
            if(Node.Id==this.QuestSelected){Line.Color=SKColors.White;}
            if(Wrong.Contains(Node.Id)){
                Head+=" · 直す所あり";
                if(Node.Id!=this.QuestSelected){Line.Color=new(255,110,110);}
            }
            C.DrawRect(Box,Line);
            C.DrawText(Head,Node.X+6,Node.Y+13,SKTextAlign.Left,Small,White);
            C.DrawText(Shorten(Node.Title,Font,NodeWide-16),Node.X+6,Node.Y+34,SKTextAlign.Left,Font,White);
            var Flags="";
            if(Node.RequiredFlag.Length>0){Flags="要 "+Node.RequiredFlag+"　";}
            if(Node.SetFlag.Length>0){Flags+="立 "+Node.SetFlag;}
            C.DrawText(Shorten(Flags,Small,NodeWide-16),Node.X+6,Node.Y+49,SKTextAlign.Left,Small,Gray);
            if(Node.Kind!=DccQuestNodeKind.Ending){
                Fill.Color=new(190,160,255);
                C.DrawCircle(Box.Right,Box.MidY,Port,Fill);
            }
        }
        // 道の文は、節に隠れないように最後に書く。
        Fill.Color=Back.WithAlpha(200);
        foreach(var (Text,At) in Labels){
            var Half=Small.MeasureText(Text)*0.5f+3f;
            if(Text.Length>0){C.DrawRect(new(At.X-Half,At.Y-17,At.X+Half,At.Y-2),Fill);}
            C.DrawText(Text,At.X,At.Y-5,SKTextAlign.Center,Small,Gray);
        }
        C.Restore();
        C.DrawText("節を引くと動く　右の丸から引くと道ができる　空いた所を引くと見る場所が動く　ホイールで拡大",8,High-8,SKTextAlign.Left,Small,Gray);
    });
}
