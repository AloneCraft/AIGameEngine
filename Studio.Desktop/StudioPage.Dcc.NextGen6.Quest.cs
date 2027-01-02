using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>クエストの画面。図の上で節（出来事）と道を足し、消し、直す。</summary>
internal sealed partial class DccNextGenSuitePane{
    private const float NodeWide=150f;
    private const float NodeHigh=56f;
    /// <summary>道を引き出す丸の半径。押せる範囲は、これより広くとる。</summary>
    private const float Port=6f;
    private DccQuestGraphRecipe QuestRecipe=DccQuestGraphRecipe.CreatePreset("main_quest",T("クエスト","Quest","Misión","任务","퀘스트"));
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
        this.QuestBar=new(T("クエスト","Quest","Misión","任务","퀘스트"),Game,DccQuestGraphRecipe.Folder,DccQuestGraphRecipe.Suffix,T("クエスト","Quest","Misión","任务","퀘스트"),
            Json=>this.ShowQuest(DccQuestGraphRecipe.ReadJson(Json)),()=>this.ShowQuest(DccQuestGraphRecipe.CreateEmpty(T("新しいクエスト","New quest","Nueva misión","新任务","새 퀘스트"))),this.SayCamera);
        this.BossBar=new(T("ボス","Boss","Jefe","首领","보스"),Game,DccBossPatternRecipe.Folder,DccBossPatternRecipe.Suffix,T("ボス","Boss","Jefe","首领","보스"),
            Json=>this.ShowBoss(DccBossPatternRecipe.ReadJson(Json)),()=>this.ShowBoss(DccBossPatternRecipe.CreatePreset("dragon_knight",T("ボス","Boss","Jefe","首领","보스"))),this.SayCamera);
        this.FlowBar=new(T("動線","Flow","Flujo","动线","동선"),Game,DccLevelFlowRecipe.Folder,DccLevelFlowRecipe.Suffix,T("動線","Flow","Flujo","动线","동선"),
            Json=>this.ShowFlow(DccLevelFlowRecipe.ReadJson(Json)),()=>this.ShowFlow(DccLevelFlowRecipe.CreateDefault(T("動線","Flow","Flujo","动线","동선"))),this.SayCamera);
        this.FoliageBar=new(T("植物","Plants","Plantas","植物","식물"),Game,DccFoliageRecipe.Folder,DccFoliageRecipe.Suffix,T("植物","Plants","Plantas","植物","식물"),
            Json=>this.ShowFoliage(DccFoliageRecipe.ReadJson(Json)),()=>this.ShowFoliage(DccFoliageRecipe.CreatePreset("oak",T("植物","Plants","Plantas","植物","식물"))),this.SayCamera);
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
        this.SidePanel.Children.Add(Ui.Line("flow",T("クエスト","Quest","Misión","任务","퀘스트")));
        if(this.QuestBar!=null){this.SidePanel.Children.Add(this.QuestBar);}
        Button Sample(string Label,string Preset)=>SampleButton(Label,Made=>this.Swap(Made,this.QuestRecipe.ToJson()!=this.QuestKept,()=>{
            this.QuestBar?.MarkChanged();
            this.ShowQuest(DccQuestGraphRecipe.CreatePreset(Preset,this.QuestRecipe.Name));
        }));
        this.SidePanel.Children.Add(DccPaneParts.Pairs(Sample(T("見本: 古代神殿","Sample: Ancient temple","Ejemplo: templo antiguo","示例：古代神殿","예시: 고대 신전"),"main_quest"),Sample(T("見本: 聖遺物の謎","Sample: Relic mystery","Ejemplo: misterio de la reliquia","示例：圣遗物之谜","예시: 성유물의 수수께끼"),"branch_mystery")));
        this.SidePanel.Children.Add(Card(this.QuestReport));

        this.SidePanel.Children.Add(Ui.Text(T("節を足す","Add node","Añadir nodo","添加节点","노드 추가"),Quiet:true));
        Button Add(DccQuestNodeKind Kind)=>Ui.Button("plus",DccQuestEdits.NameOf(Kind),()=>DccRecipeBar.Attempt(this.SayCamera,()=>this.AddQuestNode(Kind)));
        List<FrameworkElement> Kinds=[Add(DccQuestNodeKind.Dialogue),Add(DccQuestNodeKind.Choice),Add(DccQuestNodeKind.Condition),Add(DccQuestNodeKind.QuestReward),Add(DccQuestNodeKind.Ending)];
        if(this.QuestRecipe.Nodes.All(static Node=>Node.Kind!=DccQuestNodeKind.Start)){Kinds.Add(Add(DccQuestNodeKind.Start));}
        this.SidePanel.Children.Add(DccPaneParts.Pairs([..Kinds]));

        var Fields=this.QuestFields=new();
        if(this.SelectedQuestNode() is {} Node){
            this.SidePanel.Children.Add(Ui.Line("edit",T($"選んだ節 · {DccQuestEdits.NameOf(Node.Kind)}",$"Selected node · {DccQuestEdits.NameOf(Node.Kind)}",$"Nodo elegido · {DccQuestEdits.NameOf(Node.Kind)}",$"所选节点 · {DccQuestEdits.NameOf(Node.Kind)}",$"선택한 노드 · {DccQuestEdits.NameOf(Node.Kind)}")));
            this.BuildQuestNode(Fields,Node);
        }
        this.SidePanel.Children.Add(Fields);
        this.SidePanel.Children.Add(Ui.Line("gear",T("クエスト全体","Whole quest","Toda la misión","整个任务","퀘스트 전체")));
        var Whole=new DccFieldGrid();
        Whole.Text(T("題名","Title","Título","标题","제목"),this.QuestRecipe.QuestTitle,Next=>{this.QuestRecipe.QuestTitle=Next;this.QuestChanged();},T("ゲームの画面に出る題名","Title shown on the game screen","Título que se ve en el juego","显示在游戏画面上的标题","게임 화면에 나오는 제목"));
        Whole.Text(T("外の旗","Outside flags","Marcas externas","外部标志","바깥 플래그"),string.Join(", ",this.QuestRecipe.OutsideFlags),Next=>{
            this.QuestRecipe.OutsideFlags=[..Next.Split([',','、'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)];
            this.QuestChanged();
        },T("鍵を拾ったなど、ゲームの側が立てる旗の名前。「,」で区切る。ここに書くと、図の中で立てなくても、立つことがある旗として調べる","Names of flags the game sets, such as picking up a key. Separate with “,”. Flags listed here are treated as possibly set even if the graph never sets them","Nombres de marcas que activa el juego, como coger una llave. Sepáralas con «,». Las de aquí se consideran activables aunque el grafo no las active","游戏端设置的标志名，例如捡到钥匙。用“,”分隔。写在这里的标志即使图中未设置，也按可能成立检查","열쇠를 주움 등 게임 쪽에서 세우는 플래그 이름입니다. “,”로 구분합니다. 여기에 쓰면 그래프에서 세우지 않아도 세워질 수 있는 플래그로 검사합니다"));
        this.SidePanel.Children.Add(Whole);

        Button WithScript(string Icon,string Label,Action<DccDialogueScript,Button> Work){
            var Made=Ui.Button(Icon,Label);
            Made.Click+=(_,_)=>DccRecipeBar.Attempt(this.SayCamera,()=>{
                this.QuestFields?.Commit();
                if(this.SelectedQuestNode() is not {} From){throw new InvalidOperationException(T("会話を始める節を、図で選んでください。","Select the node in the graph where the conversation starts.","Elige en el grafo el nodo donde empieza la conversación.","请在图中选择对话开始的节点。","대화를 시작할 노드를 그래프에서 고르세요."));}
                Work(DccQuestGraphAnalyzer.ExportToDialogueScript(this.QuestRecipe,From.Id),Made);
            });
            ToolTipService.SetToolTip(Made,T("選んだ節から次の分かれ道までのせりふを使う","Uses the lines from the selected node up to the next branch","Usa los diálogos desde el nodo elegido hasta la siguiente bifurcación","使用从所选节点到下一个分支的台词","선택한 노드부터 다음 갈림길까지의 대사를 씁니다"));
            return Made;
        }
        this.SidePanel.Children.Add(DccPaneParts.Pairs(
            WithScript("save",T("会話の台本にする","Make dialogue script","Crear guion de diálogo","生成对话脚本","대화 대본 만들기"),(Script,_)=>this.SayCamera(this.SaveDialogue!(Script))),
            WithScript("timeline",T("会話を演出にする","Make conversation cutscene","Crear escena del diálogo","将对话做成演出","대화를 연출로 만들기"),(Script,Made)=>this.ShowDialogue!(Script,Made))));
        this.SidePanel.Children.Add(Ui.PrimaryButton("save",T("保存してシーンに置く","Save and place in scene","Guardar y poner en la escena","保存并放入场景","저장하고 씬에 놓기"),()=>this.SaveQuestRecipe(Place:true)));
        this.CheckQuest();
    }

    private void BuildQuestNode(DccFieldGrid Fields,DccQuestNode Node){
        Fields.Text(T("節の名前","Node name","Nombre del nodo","节点名称","노드 이름"),Node.Title,Next=>{Node.Title=Next;this.QuestChanged();},T("図と、ゲームの画面に出る名前","Name shown in the graph and on the game screen","Nombre que se ve en el grafo y en el juego","显示在图和游戏画面上的名称","그래프와 게임 화면에 나오는 이름"));
        var Kinds=Enum.GetValues<DccQuestNodeKind>();
        Fields.Choice(T("種類","Type","Tipo","种类","종류"),[..Kinds.Select(DccQuestEdits.NameOf)],Array.IndexOf(Kinds,Node.Kind),At=>{
            var Next=Kinds[At];
            if(Next==Node.Kind){return;}
            if(!DccRecipeBar.Attempt(this.SayCamera,()=>{
                if(Next==DccQuestNodeKind.Start&&this.QuestRecipe.Nodes.Any(static Other=>Other.Kind==DccQuestNodeKind.Start)){throw new InvalidOperationException(T("始まりの節は 1 つだけです。","There can be only one start node.","Solo puede haber un nodo inicial.","起始节点只能有 1 个。","시작 노드는 1개뿐입니다."));}
                Node.Kind=Next;
            })){
                this.RebuildSideAndRender();
                return;
            }
            this.QuestChanged(Rebuild:true);
        },T("「選ぶ」は遊ぶ人が道を選ぶ。「条件で分かれる」は、通れる道のうち一番上へ自動で進む","“Choice” lets the player pick a path. “Condition branch” automatically takes the topmost open path","En «Elegir» el jugador escoge el camino. En «Bifurcar por condición» avanza solo por el primer camino abierto","“选择”由玩家选路。“按条件分支”自动走可通行道路中最上面的一条","“선택”은 플레이어가 길을 고릅니다. “조건 분기”는 지날 수 있는 길 중 맨 위로 자동 진행합니다"));
        Fields.Text(T("話す人","Speaker","Quién habla","说话人","말하는 사람"),Node.Speaker,Next=>{Node.Speaker=Next;this.QuestChanged();},T("空なら地の文になる","Empty makes it narration","Vacío: texto narrativo","留空则为旁白","비우면 지문이 됩니다"));
        Fields.Text(T("せりふ","Line","Diálogo","台词","대사"),Node.TextJa,Next=>{Node.TextJa=Next;this.QuestChanged();},T("空なら、画面に出さずに次へ進む","Empty skips ahead without showing anything","Vacío: sigue sin mostrar nada","留空则不显示直接继续","비우면 화면에 내지 않고 넘어갑니다"),IsLong:true);
        Fields.Text(T("要る旗","Required flag","Marca necesaria","所需标志","필요한 플래그"),Node.RequiredFlag,Next=>{Node.RequiredFlag=Next;this.QuestChanged();},T("この旗が立っているときだけ、この節へ進める。空ならいつでも進める","The node is reachable only while this flag is set. Empty means always","Solo se puede llegar si esta marca está activa. Vacío: siempre","仅当此标志成立时可进入此节点。留空则随时可进入","이 플래그가 서 있을 때만 이 노드로 갈 수 있습니다. 비우면 언제나 갈 수 있습니다"));
        Fields.Text(T("立てる旗","Flag to set","Marca que activa","设置标志","세울 플래그"),Node.SetFlag,Next=>{Node.SetFlag=Next;this.QuestChanged();},T("この節に来たときに立てる旗","Flag set on reaching this node","Marca que se activa al llegar a este nodo","到达此节点时设置的标志","이 노드에 오면 세우는 플래그"));
        Fields.Text(T("報酬の物","Reward item","Objeto de premio","奖励物品","보상 아이템"),Node.RewardItem,Next=>{Node.RewardItem=Next;this.QuestChanged();},T("この節に来たときに渡す物の名前。ゲームへ合図で知らせる","Name of the item given on reaching this node. Sent to the game as a signal","Nombre del objeto que se entrega al llegar. Se avisa al juego con una señal","到达此节点时给予的物品名。以信号通知游戏","이 노드에 오면 주는 아이템 이름입니다. 게임에는 신호로 알립니다"));
        Fields.Number(T("経験値","Experience","Experiencia","经验值","경험치"),Node.RewardExp,0,1_000_000,10,Next=>{Node.RewardExp=(int)Next;this.QuestChanged();},T("この節に来たときに渡す経験値","Experience given on reaching this node","Experiencia que se da al llegar a este nodo","到达此节点时给予的经验值","이 노드에 오면 주는 경험치"));

        foreach(var Edge in this.QuestRecipe.Edges.Where(Edge=>Edge.FromNodeId==Node.Id).ToArray()){this.BuildQuestWay(Fields,Edge);}
        if(Node.Kind!=DccQuestNodeKind.Ending){
            var Targets=this.QuestRecipe.Nodes.Where(Other=>Other.Id!=Node.Id&&Other.Kind!=DccQuestNodeKind.Start&&!this.QuestRecipe.Edges.Any(Edge=>Edge.FromNodeId==Node.Id&&Edge.ToNodeId==Other.Id)).ToArray();
            Fields.Choice(T("道を足す","Add path","Añadir camino","添加道路","길 추가"),[T("行き先を選ぶ","Choose destination","Elige destino","选择目标","도착지 선택"),..Targets.Select(static Other=>Other.Title)],0,At=>{
                if(At>0){this.LinkQuest(Node.Id,Targets[At-1].Id);}
            },T("図では、節の右の丸から、行き先の節まで引いてもつながる","You can also connect by dragging from the circle on a node's right to the destination node","En el grafo también puedes conectar arrastrando desde el círculo derecho del nodo hasta el destino","也可在图中从节点右侧圆点拖到目标节点来连接","그래프에서 노드 오른쪽의 원을 도착 노드까지 끌어도 이어집니다"));
        }
        Fields.Wide(Ui.Button("trash",T("この節を消す","Delete node","Borrar nodo","删除此节点","노드 지우기"),()=>DccRecipeBar.Attempt(this.SayCamera,()=>{
            DccQuestEdits.RemoveNode(this.QuestRecipe,Node.Id);
            this.QuestSelected=null;
            this.QuestChanged(Rebuild:true);
        })));
    }

    /// <summary>この節から出る道の 1 本。文、順を上げる、消す。</summary>
    private void BuildQuestWay(DccFieldGrid Fields,DccQuestEdge Edge){
        var Goal=this.QuestRecipe.Nodes.FirstOrDefault(Node=>Node.Id==Edge.ToNodeId)?.Title??T("（ない節）","(missing node)","(nodo inexistente)","（不存在的节点）","(없는 노드)");
        var Box=Fields.Text("→ "+Goal,Edge.ChoiceLabel,Next=>{
            Edge=DccQuestEdits.Relabel(this.QuestRecipe,Edge,Next);
            this.QuestChanged();
        },T("「選ぶ」の節では、選ぶときに出る文になる","On a “Choice” node, this is the text offered to the player","En un nodo «Elegir», es el texto que se muestra al escoger","在“选择”节点中，这是选择时显示的文字","“선택” 노드에서는 고를 때 나오는 문장이 됩니다"));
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
        var Up=Small("up",T($"「{Goal}」への道の順を上げる",$"Move the path to “{Goal}” up",$"Subir el camino a «{Goal}»",$"将通往“{Goal}”的道路上移",$"“{Goal}”(으)로 가는 길의 순서 올리기"),()=>DccQuestEdits.MoveUp(this.QuestRecipe,Edge));
        var Cut=Small("trash",T($"「{Goal}」への道を消す",$"Delete the path to “{Goal}”",$"Borrar el camino a «{Goal}»",$"删除通往“{Goal}”的道路",$"“{Goal}”(으)로 가는 길 지우기"),()=>DccQuestEdits.Disconnect(this.QuestRecipe,Edge));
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
        this.QuestReport.Children.Add(Ui.Line(Icon,T("たどって調べた結果","Walkthrough results","Resultado del recorrido","遍历检查结果","따라가 본 결과")));
        this.QuestReport.Children.Add(DccPaneParts.Note(this.QuestAudit.Summary));
        foreach(var Problem in this.QuestAudit.Problems){
            if(Problem.NodeId.Length==0){
                this.QuestReport.Children.Add(DccPaneParts.Note(Problem.Text));
                continue;
            }
            var Made=new Button{Content=DccPaneParts.Note(Problem.Text),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left};
            AutomationProperties.SetName(Made,Problem.Text);
            ToolTipService.SetToolTip(Made,T("この節を選ぶ","Select this node","Seleccionar este nodo","选择此节点","이 노드 선택"));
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
                Head+=T(" · 直す所あり"," · needs fixing"," · hay que corregir"," · 有待修正"," · 고칠 곳 있음");
                if(Node.Id!=this.QuestSelected){Line.Color=new(255,110,110);}
            }
            C.DrawRect(Box,Line);
            C.DrawText(Head,Node.X+6,Node.Y+13,SKTextAlign.Left,Small,White);
            C.DrawText(Shorten(Node.Title,Font,NodeWide-16),Node.X+6,Node.Y+34,SKTextAlign.Left,Font,White);
            var Flags="";
            if(Node.RequiredFlag.Length>0){Flags=T("要 ","Req ","Req. ","需 ","필요 ")+Node.RequiredFlag+T("　"," ","  ","　"," ");}
            if(Node.SetFlag.Length>0){Flags+=T("立 ","Set ","Activa ","设 ","설정 ")+Node.SetFlag;}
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
        C.DrawText(T("節を引くと動く　右の丸から引くと道ができる　空いた所を引くと見る場所が動く　ホイールで拡大","Drag a node to move it   drag from the right circle to make a path   drag empty space to pan   wheel to zoom","Arrastra un nodo para moverlo   desde el círculo derecho creas un camino   arrastra el fondo para desplazar   rueda para zoom","拖动节点可移动　从右侧圆点拖出可连道路　拖动空白处可平移　滚轮缩放","노드를 끌면 이동　오른쪽 원에서 끌면 길 생성　빈 곳을 끌면 화면 이동　휠로 확대"),8,High-8,SKTextAlign.Left,Small,Gray);
    });
}
