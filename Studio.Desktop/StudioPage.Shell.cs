using System.Runtime.InteropServices;
using AIGameEngine.Authoring;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>メニュー、重ねて出す画面、「探す」、文字の大きさ、どこでも使えるキー操作。</summary>
public sealed partial class StudioPage{
    /// <param name="Target">この操作で押すボタン。ボタンを押さない操作なら null。</param>
    private sealed record FindEntry(string Icon,string Label,string Note,Action Run,Button? Target=null,string Keywords=""){
        /// <summary>無効なボタンの操作は、黙って飛ばずに断る。</summary>
        public void RequireUsable(){
            if(this.Target is {IsEnabled:false}){throw new InvalidOperationException(T($"「{this.Label}」は、今は使えません。",$"\"{this.Label}\" is not available right now.",$"«{this.Label}» no está disponible ahora.",$"“{this.Label}”现在无法使用。",$"\"{this.Label}\"은(는) 지금 사용할 수 없습니다."));}
        }
    }
    private string TargetTag="Windows";

    private static IEnumerable<Button> MenuButtons(Panel Root){
        foreach(var Child in Root.Children){
            if(Child is Button Btn){yield return Btn;}
            else if(Child is Panel Sub){
                foreach(var Nested in MenuButtons(Sub)){yield return Nested;}
            }
        }
    }

    private static (string Key,string Meaning)[] Keys=>[
        ("F1",T("操作・ファイル・シーンの物を探す","Search actions, files and scene objects","Buscar acciones, archivos y objetos","搜索操作、文件和场景对象","작업·파일·씬 객체 찾기")),
        ("F6 / Shift+F6",T("次の区画、前の区画へ移る","Next / previous area","Zona siguiente / anterior","移到下一个、上一个区域","다음, 이전 구역으로 이동")),
        ("Ctrl+S",T("保存","Save","Guardar","保存","저장")),
        ("Ctrl+Enter",T("AI チャット：指示を送信","AI chat: send instruction","Chat IA: enviar instrucción","AI 聊天：发送指令","AI 채팅: 지시 보내기")),
        ("F5",T("ビルドして実行","Build and run","Compilar y ejecutar","生成并运行","빌드하고 실행")),
        ("Ctrl+L",T("シーン：Ctrl を押したままマウスを動かして、太陽を動かす","Scene: move the sun by moving the mouse while holding Ctrl","Escena: mover el sol con el ratón manteniendo Ctrl","场景：按住 Ctrl 移动鼠标来移动太阳","씬: Ctrl을 누른 채 마우스를 움직여 태양 이동")),
        ("Ctrl+B",T("中央の窓だけを広げる、元の並びに戻す","Maximize the center window / restore layout","Ampliar la ventana central / restaurar","放大中央窗口、还原布局","가운데 창만 넓히기, 원래 배치로")),
        ("Ctrl+Space",T("コンテンツブラウザを出す、隠す（コードの中では補完）","Show / hide content browser (completion in code)","Mostrar u ocultar el explorador (completar en código)","显示或隐藏内容浏览器（代码中为补全）","콘텐츠 브라우저 표시/숨김(코드에서는 자동 완성)")),
        ("Ctrl+＋ / Ctrl+− / Ctrl+0",T("文字を大きく、小さく、100% に戻す","Text larger, smaller, back to 100%","Texto más grande, más pequeño, 100 %","文字放大、缩小、恢复 100%","글자 크게, 작게, 100%로")),
        ("Q / W / E",T("シーン：移動、回転、拡縮","Scene: move, rotate, scale","Escena: mover, rotar, escalar","场景：移动、旋转、缩放","씬: 이동, 회전, 크기")),
        ("F",T("シーン：選択中の物へフォーカス","Scene: focus on selection","Escena: enfocar la selección","场景：聚焦所选对象","씬: 선택한 객체에 초점")),
        (T("Shift+Ctrl（移動・回転）","Shift+Ctrl (move / rotate)","Shift+Ctrl (mover / rotar)","Shift+Ctrl（移动、旋转）","Shift+Ctrl(이동·회전)"),T("シーン：視点基準の移動（左右・上下）／視点奥行軸で回転","Scene: view-relative move (sideways/vertical) / rotate around view depth axis","Escena: mover según la vista (lateral/vertical) / rotar sobre el eje de profundidad","场景：按视角移动（左右、上下）／绕视线轴旋转","씬: 시점 기준 이동(좌우·상하) / 시점 깊이 축 회전")),
        (T("右ドラッグ＋WASD/QE","Right drag + WASD/QE","Arrastrar derecho + WASD/QE","右键拖动＋WASD/QE","오른쪽 드래그+WASD/QE"),T("シーン：視点の移動と見回し（Q 下／E 上、押し続けて加速、Shift でさらに加速）","Scene: fly and look around (Q down / E up, hold to accelerate, Shift for more)","Escena: desplazarse y mirar (Q abajo / E arriba, mantener acelera, Shift más)","场景：移动和环顾视角（Q 下／E 上，按住加速，Shift 更快）","씬: 시점 이동과 둘러보기(Q 아래 / E 위, 누르고 있으면 가속, Shift로 추가 가속)")),
        (T("中ドラッグ / ホイール","Middle drag / wheel","Arrastrar central / rueda","中键拖动 / 滚轮","가운데 드래그 / 휠"),T("シーン：平行に動かす、近づく・離れる","Scene: pan, zoom in/out","Escena: desplazar, acercar y alejar","场景：平移、拉近拉远","씬: 평행 이동, 확대·축소")),
        ("↑ ↓ / ← →",T("一覧：物を選ぶ、子を閉じる・開く","Lists: select, collapse / expand","Listas: seleccionar, plegar / desplegar","列表：选择对象、折叠和展开","목록: 선택, 자식 접기·펼치기")),
        ("F2",T("一覧と詳細：物の名前を変える","Lists and details: rename object","Lista y detalles: renombrar","列表和详细信息：重命名对象","목록과 상세: 이름 바꾸기")),
        ("Tab / Enter",T("一覧：詳細の部品へ跳ぶ","List: jump to components in details","Lista: ir a componentes en detalles","列表：跳到详细信息中的组件","목록: 상세의 컴포넌트로 이동")),
        ("↑ ↓ ← →",T("詳細：行と欄を移る","Details: move between rows and fields","Detalles: moverse entre filas y campos","详细信息：在行和字段间移动","상세: 행과 칸 이동")),
        ("Enter / F2",T("詳細：欄の編集を始める。Enter で決め、Esc で戻す","Details: edit field; Enter confirms, Esc reverts","Detalles: editar campo; Enter confirma, Esc revierte","详细信息：开始编辑字段；Enter 确定，Esc 还原","상세: 칸 편집 시작. Enter로 확정, Esc로 되돌리기")),
        (T("数字 / -","Digits / -","Números / -","数字 / -","숫자 / -"),T("詳細：数値の欄で、そのまま入力を始める","Details: start typing into a numeric field","Detalles: escribir directamente en un campo numérico","详细信息：在数值字段直接开始输入","상세: 숫자 칸에 바로 입력 시작")),
        ("Delete",T("詳細：既定値に戻す","Details: reset to default","Detalles: valor predeterminado","详细信息：恢复默认值","상세: 기본값으로 되돌리기")),
        ("Tab / Shift+Tab",T("詳細：次の部品、前の部品へ跳ぶ","Details: next / previous component","Detalles: componente siguiente / anterior","详细信息：跳到下一个、上一个组件","상세: 다음, 이전 컴포넌트로 이동")),
        ("Esc",T("詳細：一覧へ戻る。メニューや重ねた画面を閉じる","Details: back to list; close menus and overlays","Detalles: volver a la lista; cerrar menús y paneles","详细信息：返回列表；关闭菜单和浮层","상세: 목록으로. 메뉴와 겹친 화면 닫기")),
        ("Ctrl+Space / F12 / F2",T("コード：補完、定義へ移動、名前を変更","Code: completion, go to definition, rename","Código: completar, ir a definición, renombrar","代码：补全、转到定义、重命名","코드: 자동 완성, 정의로 이동, 이름 바꾸기")),
    ];

    private StudioTheme Theme=>this.Resources.MergedDictionaries.OfType<StudioTheme>().Single();

    private void InitializeShell(){
        if(UiScale.Steps.Contains(StudioSettings.TextPercent)){UiScale.Set(StudioSettings.TextPercent);}
        this.ApplyTextScale();
        UiScale.Changed+=this.ApplyTextScale;
        foreach(var Menu in this.Menus){
            foreach(var Item in MenuButtons(Menu).Where(Item=>!this.IsToolGroup(Item)&&Item!=this.PresetsButton)){Item.Click+=(_,_)=>this.CloseMenus();}
        }
        this.PickToolGroup(this.ToolGroupButtons.First(),new RoutedEventArgs());
        foreach(var (Key,Meaning) in Keys){
            var Row=new Grid{ColumnSpacing=UiScale.Gap};
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(2,GridUnitType.Star)});
            Row.ColumnDefinitions.Add(new(){Width=new GridLength(3,GridUnitType.Star)});
            Row.Children.Add(new TextBlock{Text=Key,Foreground=Ui.Brush("UiVioletSoft")});
            var Text=new TextBlock{Text=Meaning,TextWrapping=TextWrapping.Wrap};
            Grid.SetColumn(Text,1);
            Row.Children.Add(Text);
            this.HelpList.Children.Add(Row);
        }
        // 状態の文字を直接変える処理が多いので、変わった時点で失敗の印を外し、全文をポインターの説明に入れる。
        this.Status.RegisterPropertyChangedCallback(TextBlock.TextProperty,(_,_)=>{
            this.ShowStatusIcon();
            ToolTipService.SetToolTip(this.Status,this.Status.Text);
        });
        this.PreviewKeyDown+=this.ShellKeyDown;
        this.AddHandler(KeyDownEvent,new KeyEventHandler(this.ShellKeyFallback),handledEventsToo:true);
        this.Nodes.PreviewKeyDown+=this.NodesKeyDown;
        // 行のダブルクリックは、F と同じ。
        this.Nodes.DoubleTapped+=this.NodesDoubleTapped;
        this.Nodes.Tapped+=this.NodesTapped;
        this.NodeSearch.PreviewKeyDown+=this.NodeSearchKeyDown;
        this.ComponentView.PreviewKeyDown+=this.DetailKeyDown;
        this.ComponentView.GotFocus+=this.DetailGotFocus;
        this.EntityHead.PreviewKeyDown+=(_,Args)=>{
            if(Args.Key==VirtualKey.F2){this.RenameNode(InDetail:true);}
            else if(Args.Key==VirtualKey.Down&&this.ShownLines() is [{} First,..]){this.Land(First,0);}
            else if(Args.Key==VirtualKey.Escape){this.FocusNodes();}
            else{return;}
            Args.Handled=true;
        };
        this.Code.TextChanged+=(_,_)=>this.ShowUnsaved();
        this.SizeChanged+=(_,_)=>this.ApplyWidth();
        this.ClearInspector();
        this.InitializeMotion();
        this.AddHandler(PointerWheelChangedEvent,new PointerEventHandler(this.ShellWheel),true);
    }

    // ---- メニュー ----

    private void ShowMenu(StackPanel Menu,FrameworkElement Anchor,bool Above=false){
        this.CloseMenus();
        var Cover=this.PlaceMenuLayer(Anchor);
        this.PresetPage.Visibility=Visibility.Collapsed;
        Menu.MinWidth=UiScale.Size(248);
        Menu.Visibility=Visibility.Visible;
        this.MenuLayer.Visibility=Visibility.Visible;
        Menu.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var At=Anchor.TransformToVisual(Cover).TransformPoint(default);
        var Left=Math.Clamp(At.X,0,Math.Max(0,Cover.ActualWidth-Menu.DesiredSize.Width));
        var Top=At.Y+Anchor.ActualHeight+UiScale.Gap;
        if(Above){Top=At.Y-Menu.DesiredSize.Height-UiScale.Gap;}
        Menu.Margin=new Thickness(Left,Math.Max(0,Top),0,0);
        this.UpdateWindowAreas();
        UiMotion.Enter(Menu,MenuMs,Above?6:-6);
        (FocusManager.FindFirstFocusableElement(Menu) as Control)?.Focus(FocusState.Keyboard);
    }
    private void CloseMenus(){
        this.MenuLayer.Visibility=Visibility.Collapsed;
        foreach(var Menu in this.Menus){Menu.Visibility=Visibility.Collapsed;}
        foreach(var (Title,_) in this.BarMenus){Title.Background=Ui.Brush("UiVoid");}
        this.UpdateWindowAreas();
    }
    private void OpenTargetMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.TargetMenu,this.TargetButton);
    private void OpenSceneAddMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.SceneAddMenu,this.SceneAddButton);
    private void OpenSceneMoreMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.SceneMoreMenu,this.SceneMoreButton,Above:true);
    private void OpenCodeMenu(object Sender,RoutedEventArgs Args)=>this.ShowMenu(this.CodeMenu,this.CodeMenuButton);
    private void MenuLayerPressed(object Sender,PointerRoutedEventArgs Args){
        if(ReferenceEquals(Args.OriginalSource,this.MenuLayer)){this.CloseMenus();}
    }
    private void MenuKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){
            Args.Handled=true;
            var Back=this.OpenBar>=0?this.BarMenus[this.OpenBar].Title:
                this.ButtonMenus.First(Item=>Item.Menu.Visibility==Visibility.Visible).Opener;
            this.CloseMenus();
            Back.Focus(FocusState.Keyboard);
        }else if(Args.Key is VirtualKey.Down or VirtualKey.Up){
            Args.Handled=true;
            FocusManager.TryMoveFocus(Args.Key==VirtualKey.Down?FocusNavigationDirection.Next:FocusNavigationDirection.Previous,
                new FindNextElementOptions{SearchRoot=this.MenuLayer});
        }else if(Args.Key is VirtualKey.Left or VirtualKey.Right){
            Args.Handled=this.MoveInToolMenu(Args.Key)||this.MoveInPresetMenu(Args.Key)||this.MoveBarMenu(Args.Key==VirtualKey.Right?1:-1);
        }
    }
    private void ChooseTarget(object Sender,RoutedEventArgs Args){
        var Item=(Button)Sender;
        this.TargetTag=(string)Item.Tag;
        Ui.SetIcon(this.TargetButton,Ui.GetIcon(Item));
        // 通常のビルドのときだけ種類を書き、よく使う構成は名前だけにする。
        Ui.SetLabel(this.TargetButton,Ui.GetLabel(Item)+(this.TargetTag is "Android" or "Browser"?T(" 通常"," Normal"," Normal"," 普通"," 일반"):""));
        if(this.TargetTag!="Browser"){this.SolveLogProblem(LogSource.BrowserCheck);}
        // 土台ができていれば、最初の「実行」の前にコンパイラーを温めておく。土台がまだなら、何もしない。
        if(this.TargetTag=="Browser"&&this.Game is {} Name&&OperatingSystem.IsWindows()){this.WarmBrowser(this.BrowserLiveFor(Name));}
    }

    // ---- 重ねて出す画面 ----

    /// <summary>レベルやホームの上に重ねて出している画面。</summary>
    private Grid? OpenSheet=>new[]{this.FindSheet,this.ReviewLayer,this.MapAskLayer}.FirstOrDefault(Sheet=>Sheet.Visibility==Visibility.Visible);
    private bool SheetOpen=>this.OpenSheet!=null;
    private void ShowSheet(Grid Sheet){
        this.CloseMenus();
        this.CloseSheets();
        Sheet.Visibility=Visibility.Visible;
        UiMotion.Enter(Sheet,MenuMs,0);
        this.DispatcherQueue.TryEnqueue(()=>{
            if(Sheet.Visibility==Visibility.Visible){
                (FocusManager.FindFirstFocusableElement(Sheet) as Control)?.Focus(FocusState.Programmatic);
            }
        });
    }
    private void CloseSheets(){
        this.FindSheet.Visibility=Visibility.Collapsed;
    }
    private void OpenStart(object Sender,RoutedEventArgs Args){
        this.CloseSheets();
        this.ShowHome(true);
        this.Home.FocusFirst();
    }
    private void OpenHelp(object Sender,RoutedEventArgs Args)=>this.OpenPane(KeysPane);
    private void ShowGameName(){
        Ui.SetLabel(this.GameButton,this.Game??T("ゲームを開く・作る","Open or create a game","Abrir o crear juego","打开或创建游戏","게임 열기·만들기"));
        this.LevelTab.Visibility=this.Game==null?Visibility.Collapsed:Visibility.Visible;
        var Level=Path.GetFileNameWithoutExtension(this.OpenScenePath)??this.Game??"";
        this.LevelTab.Content=Ui.Enlarge(Ui.Line("level",Level,null,Ui.Tint(ContentType.Level.Color)));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this.LevelTab,T("レベル ","Level ","Nivel ","关卡 ","레벨 ")+Level);
        this.ShowWindowTitle();
    }

    // ---- 探す ----

    private void OpenFind(object Sender,RoutedEventArgs Args){
        this.ShowSheet(this.FindSheet);
        this.FindBox.Text="";
        this.ShowFound();
        this.FindBox.Focus(FocusState.Programmatic);
    }
    private void FindChanged(object Sender,TextChangedEventArgs Args)=>this.ShowFound();
    private IEnumerable<FindEntry> FindEntries(){
        static FindEntry Press(string Icon,string Label,Button Target)=>new(Icon,Label,"操作",()=>new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(Target).Invoke(),Target);
        foreach(var Target in new[]{this.SaveButton,this.RunGameButton,this.AddFloorButton}){
            yield return Press(Ui.GetIcon(Target)!,Ui.GetLabel(Target)!,Target);
        }
        yield return new("cube",T("シーンを表示","Show scene","Mostrar escena","显示场景","씬 표시"),"操作",()=>this.ShowViewport(this.ViewportDock,new RoutedEventArgs()));
        yield return new("timeline",T("タイムラインを表示","Show timeline","Mostrar línea de tiempo","显示时间轴","타임라인 표시"),"操作",()=>this.ShowTimeline(this.TimelineDock,new RoutedEventArgs()));
        yield return new("code",T("コード・グラフを表示","Show code & graph","Mostrar código y grafo","显示代码和图","코드·그래프 표시"),"操作",()=>this.ShowSource(this.SourceDock,new RoutedEventArgs()));
        if(this.GraphTab.Visibility==Visibility.Visible){yield return new("flow",T("行動のグラフを表示","Show behavior graph","Mostrar grafo de comportamiento","显示行为图","행동 그래프 표시"),"操作",()=>this.ShowGraph(this.GraphTab,new RoutedEventArgs()));}
        if(this.CanAnalyze){yield return new("flow",T("行動のグラフを足す","Add behavior graph","Añadir grafo de comportamiento","添加行为图","행동 그래프 추가"),"操作",()=>this.AddGraph(this.SourceDock,new RoutedEventArgs()));}
        if(this.GameHasScreens()){yield return new("panel",T("画面の見た目を直す","Edit screen look","Editar aspecto de pantallas","修改界面外观","화면 모양 고치기"),"操作",()=>this.ShowLook(this.LookTab,new RoutedEventArgs()));}
        yield return new("move",T("移動","Move","Mover","移动","이동"),"操作",()=>this.SelectTool("Position"));
        yield return new("rotate",T("回転","Rotate","Rotar","旋转","회전"),"操作",()=>this.SelectTool("Rotation"));
        yield return new("scale",T("拡縮","Scale","Escalar","缩放","크기"),"操作",()=>this.SelectTool("Scale"));
        yield return new("light",T("太陽を動かす","Move the sun","Mover el sol","移动太阳","태양 움직이기"),"操作",this.ShowSun);
        yield return new("cube",T("軽い表示","Light view","Vista ligera","轻量显示","가벼운 표시"),"操作",()=>this.ChooseView(false));
        if(OperatingSystem.IsWindows()){yield return new("game",T("ゲームと同じ表示","Same view as game","Vista como en el juego","与游戏相同的显示","게임과 같은 표시"),"操作",()=>this.ChooseView(true));}
        yield return new("ai",T("AI に相談","Ask AI","Consultar a la IA","咨询 AI","AI에게 상담"),"操作",()=>this.ShowPane(ChatPane));
        yield return new("log",T("出力ログを開く","Open output log","Abrir registro de salida","打开输出日志","출력 로그 열기"),"操作",()=>this.ShowPane(LogPane));
        yield return new("folder",T("コンテンツブラウザを開く","Open content browser","Abrir explorador de contenido","打开内容浏览器","콘텐츠 브라우저 열기"),"操作",()=>this.ShowPane(ContentPane));
        yield return new("layers",T("アウトライナーを開く","Open Outliner","Abrir Esquema","打开大纲","아웃라이너 열기"),"操作",()=>this.ShowPane(OutlinerPane));
        yield return new("sliders",T("詳細を開く","Open details","Abrir detalles","打开详细信息","상세 열기"),"操作",()=>this.ShowPane(DetailPane));
        yield return new("home",T("ホームを開く","Open home","Abrir inicio","打开主页","홈 열기"),"操作",()=>this.ShowHome(true));
        foreach(var Menu in this.Menus){
            if(Menu==this.CodeMenu&&!this.CanAnalyze){continue;}
            foreach(var Item in MenuButtons(Menu)){
                if(Item.Visibility!=Visibility.Visible||Item==this.ToolFindAllButton||Item==this.PresetsButton||this.IsToolGroup(Item)){continue;}
                //絵だけのボタン（文字を大きく、小さく）は、読み上げの名前を使う。名前がないと、検索がそこで止まる。
                var Label=Ui.GetLabel(Item)??Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Item);
                if(Menu==this.TargetMenu&&Item!=this.BuildButton){Label=T("実行先：","Target: ","Destino: ","运行目标：","실행 대상: ")+Label+" "+Ui.GetNote(Item);}
                if(this.PresetItems.ContainsValue(Item)){Label=T("並び：","Layout: ","Disposición: ","布局：","배치: ")+Label;}
                var Target=Item;
                // 「終了」は、題名の帯の × と同じく、作業中も使えるようにする。
                if(Item==this.ExitButton){Target=this.CloseWindowButton;}
                var Entry=Press(Ui.GetIcon(Item)!,Label,Target);
                //道具は、番号、検索の言葉、分類の名前でも探せる。
                yield return Menu==this.ToolMenu?Entry with{Keywords=(Item.Tag as string??"")+" "+this.ToolGroupName(Item)}:Entry;
            }
        }
        foreach(var Name in this.LibraryFiles){
            yield return new(UiNameRow.FileIcon(Name),Name,"ファイル",()=>this.OpenFile(Name));
        }
        foreach(var Row in this.NodeRows){
            yield return new(Row.Icon,Row.Entry.Name,"シーンの物",()=>{
                this.ShowHome(false);
                this.SelectNode(Row.Entry.Id);
            });
        }
    }
    /// <summary>種類は日本語のまま比べるので、画面に出すときだけ訳す。</summary>
    private static string NoteText(string Note){
        switch(Note){
            case "操作":return T("操作","Action","Acción","操作","작업");
            case "ファイル":return T("ファイル","File","Archivo","文件","파일");
            case "シーンの物":return T("シーンの物","Scene object","Objeto de escena","场景对象","씬 객체");
            default:return Note;
        }
    }
    private void ShowFound(){
        var Words=this.FindBox.Text.Split([' ','　'],StringSplitOptions.RemoveEmptyEntries);
        this.FindResults.Items.Clear();
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Entry in this.FindEntries().Where(Item=>Words.All(Word=>
            Item.Label.Contains(Word,StringComparison.OrdinalIgnoreCase)
            ||NoteText(Item.Note).Contains(Word,StringComparison.OrdinalIgnoreCase)
            ||Item.Keywords.Contains(Word,StringComparison.OrdinalIgnoreCase)))){
            if(!Seen.Add($"{Entry.Note}:{Entry.Label}")){continue;}
            var Row=Ui.Line(Entry.Icon,Entry.Label,NoteText(Entry.Note));
            Row.Tag=Entry;
            this.FindResults.Items.Add(Row);
            if(this.FindResults.Items.Count>=200){break;}
        }
        this.FindResults.SelectedIndex=this.FindResults.Items.Count==0?-1:0;
    }
    private void RunFound(object? Row){
        if((Row as FrameworkElement)?.Tag is not FindEntry Entry){return;}
        this.CloseSheets();
        try{
            Entry.RequireUsable();
            Entry.Run();
            this.GuideActionRun(Entry.Label);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    private void FindClicked(object Sender,ItemClickEventArgs Args)=>this.RunFound(Args.ClickedItem);
    private void FindKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.CloseSheets();return;}
        if(Args.Key==VirtualKey.Enter){Args.Handled=true;this.RunFound(this.FindResults.SelectedItem);return;}
        if(Args.Key is VirtualKey.Down or VirtualKey.Up&&this.FindResults.Items.Count>0){
            Args.Handled=true;
            this.FindResults.SelectedIndex=Math.Clamp(this.FindResults.SelectedIndex+(Args.Key==VirtualKey.Down?1:-1),0,this.FindResults.Items.Count-1);
            this.FindResults.ScrollIntoView(this.FindResults.SelectedItem);
        }
    }

    // ---- 文字の大きさ ----

    private void ShrinkText(object Sender,RoutedEventArgs Args)=>this.ChangeText(()=>UiScale.Move(-1));
    private void GrowText(object Sender,RoutedEventArgs Args)=>this.ChangeText(()=>UiScale.Move(1));
    private void ResetText(object Sender,RoutedEventArgs Args)=>this.ChangeText(()=>UiScale.Set(100));
    private void ChangeText(Func<bool> Change){
        try{
            if(Change()){StudioSettings.SaveTextPercent(UiScale.Percent);}
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.ShowError(Error);}
    }
    private void ApplyTextScale(){
        this.Theme.ApplyScale();
        // ThemeResource で結んだ大きさは、テーマが替わったときに読み直される。
        this.RequestedTheme=ElementTheme.Light;
        this.RequestedTheme=ElementTheme.Dark;
        Ui.SetLabel(this.ScaleButton,UiScale.Percent+"%");
        Ui.SetLabel(this.ZoomStatus,UiScale.Percent+"%");
        this.ScaleButton.MinWidth=UiScale.Size(56);
        this.RunGameButton.MinWidth=UiScale.Size(88);
        this.ApplyTitleScale();
        this.Prompt.MinHeight=UiScale.Row*3+UiScale.Gap;
        this.Docks.Refresh();
        this.Browser.Rebuild();
        this.Home.Rebuild();
        this.ApplyWidth();
        // 一覧の字下げや色見本は、行を作るときの大きさで決まるため作り直す。
        if(this.Current is {} Doc&&IsScenePath(Doc.Path)&&this.NodeRows.Count>0){
            var InDetail=Contains(this.ComponentView,this.FocusedElement());
            var InNodes=Contains(this.Nodes,this.FocusedElement());
            this.EndRename?.Invoke(true);
            this.FlushInspector();
            this.BuildNodeRows(Doc with{Text=this.Code.Text});
            this.RefreshDetail();
            if(InDetail){this.FocusDetail();}
            if(InNodes){this.FocusNodes();}
        }
    }

    /// <summary>幅の狭い画面では、下段の入力欄をしまい、状態の文字を残す。</summary>
    private void ApplyWidth()=>
        this.CommandArea.Visibility=this.ActualWidth>0&&this.ActualWidth<UiScale.Size(1100)?Visibility.Collapsed:Visibility.Visible;

    // ---- キー操作 ----

    private const int VkShift=0x10;
    private const int VkControl=0x11;
    private const int VkMenu=0x12;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int VirtualKey);

    /// <summary>試験用の入力で動かしているとき。実キーには表れないので、画面の部品が持つ状態を読む。</summary>
    private static readonly bool InjectedKeys=AppContext.TryGetSwitch("AIGameEngine.Studio.InjectedKeys",out var On)&&On;

    private static bool KeyHeld(VirtualKey Key){
        if(OperatingSystem.IsWindows()&&!InjectedKeys){
            var Code=Key switch{
                VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift=>VkShift,
                VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl=>VkControl,
                VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu=>VkMenu,
                _=>(int)Key,
            };
            // Uno Skia Desktop は Alt+Tab 復帰後などに GetKeyStateForCurrentThread(Menu) が Down のまま残ることがあるため、Windows では実キー状態を参照する。
            return (GetAsyncKeyState(Code)&0x8000)!=0;
        }
        return (InputKeyboardSource.GetKeyStateForCurrentThread(Key)&CoreVirtualKeyStates.Down)!=0;
    }
    private static bool IsEditableElement(DependencyObject? Element){
        for(;Element!=null;Element=VisualTreeHelper.GetParent(Element)){
            if(Element is TextBox{IsReadOnly:false} or PasswordBox or AutoSuggestBox){return true;}
        }
        return false;
    }

    private void ShellWheel(object Sender,PointerRoutedEventArgs Args){
        // シーンや図の上のホイールは、中身の拡大と視点の移動に使う。
        if(!this.WorkArea.IsEnabled||!KeyHeld(VirtualKey.Control)||OwnWheel.Holds(Args.OriginalSource)||this.PointIn(this.MainViewport,Args)){return;}
        var Delta=Args.GetCurrentPoint(this).Properties.MouseWheelDelta;
        if(Delta==0){return;}
        Args.Handled=true;
        this.ChangeText(()=>UiScale.Move(Math.Sign(Delta)));
    }
    private bool PointIn(FrameworkElement Area,PointerRoutedEventArgs Args){
        if(!this.ViewportVisible||this.SheetOpen){return false;}
        var At=Args.GetCurrentPoint(Area).Position;
        return At.X>=0&&At.Y>=0&&At.X<Area.ActualWidth&&At.Y<Area.ActualHeight;
    }

    private void ShellKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(!this.WorkArea.IsEnabled||this.ReviewLayer.Visibility==Visibility.Visible||this.MapAskLayer.Visibility==Visibility.Visible){return;}
        this.Docks.Touch(Args.OriginalSource is FrameworkElement Item?this.Docks.WindowOf(Item):null);
        var Control=KeyHeld(VirtualKey.Control);
        var Key=Args.Typed();
        if(Key==VirtualKey.F&&IsEditableElement(Args.OriginalSource as DependencyObject)){return;}
        Args.Handled=this.ShellKey(Key,Control,KeyHeld(VirtualKey.Shift),Args.OriginalSource as DependencyObject)||Args.Handled;
    }
    /// <summary>Uno Desktop で一部コントロールが PreviewKeyDown を通さず KeyDown を Handled にしても、F フォーカスを拾う。</summary>
    private void ShellKeyFallback(object Sender,KeyRoutedEventArgs Args){
        var Key=Args.Typed();
        if(Key!=VirtualKey.F||IsEditableElement(Args.OriginalSource as DependencyObject)){return;}
        if(!this.WorkArea.IsEnabled||this.ReviewLayer.Visibility==Visibility.Visible||this.MapAskLayer.Visibility==Visibility.Visible){return;}
        if(this.SheetOpen||!this.WorkspaceGrid.IsHitTestVisible){return;}
        if(KeyHeld(VirtualKey.Control)||KeyHeld(VirtualKey.Shift)||KeyHeld(VirtualKey.Menu)||!this.CanHandleViewportFocusKey(Args.OriginalSource as DependencyObject)){return;}
        Args.Handled=this.FocusSelectedNode()||Args.Handled;
    }
    private bool ShellKey(VirtualKey Key,bool Control,bool Shift,DependencyObject? Source=null){
        // 文字の大きさは、重ねた画面が出ていても変えられる。
        if(Control){
            switch((int)Key){
                case 107 or 187:this.ChangeText(()=>UiScale.Move(1));return true;
                case 109 or 189:this.ChangeText(()=>UiScale.Move(-1));return true;
                case 48 or 96:this.ChangeText(()=>UiScale.Set(100));return true;
            }
        }
        // 入力先が背面に残っていても、重ねて出したものを Esc で閉じられるようにする。
        if(Key==VirtualKey.Escape&&this.SheetOpen){this.CloseSheets();return true;}
        if(this.SheetOpen||!this.WorkspaceGrid.IsHitTestVisible){return false;}
        switch(Key){
            case VirtualKey.F1:this.OpenFind(this.FindButton,new RoutedEventArgs());return true;
            case VirtualKey.F5:this.RunGame(this.RunGameButton,new RoutedEventArgs());return true;
            case VirtualKey.F6:this.MoveArea(Shift?-1:1);return true;
            case VirtualKey.Tab when Control:this.MoveArea(Shift?-1:1);return true;
            // 地図と道具は、自分のキー操作を持つ。
            case VirtualKey.S when Control&&!this.InPane(MapTabPane):this.SaveFile(this.SaveButton,new RoutedEventArgs());return true;
            case VirtualKey.B when Control:this.TogglePanels();return true;
            // コードの中では、補完に使う。
            case VirtualKey.Space when Control&&!Contains(this.Code,this.FocusedElement()):this.ToggleContentByKey();return true;
            case VirtualKey.Z when Control&&this.CanHandleSceneHistoryKey():
                if(Shift){this.RedoSceneEdit();}else{this.UndoSceneEdit();}
                return true;
            case VirtualKey.Y when Control&&this.CanHandleSceneHistoryKey():
                this.RedoSceneEdit();
                return true;
            case VirtualKey.F when !Control&&!Shift&&!KeyHeld(VirtualKey.Menu)&&this.CanHandleViewportFocusKey(Source):
                return this.FocusSelectedNode();
        }
        return false;
    }

    private bool CanHandleViewportFocusKey(DependencyObject? Source=null){
        if(!this.ViewportVisible||this.InToolPane||this.MenuLayer.Visibility==Visibility.Visible||this.EndRename!=null){return false;}
        if(this.ViewportDocument is null||this.NavigationPreview.IsRightLooking){return false;}
        if(IsEditableElement(this.FocusedElement())||IsEditableElement(Source)){return false;}
        return true;
    }

    private void MoveArea(int Direction){
        this.CloseMenus();
        FrameworkElement[] Areas=this.AtHome?[this.TopArea,this.Home,..this.Docks.OutsideRoots,this.StatusArea]:[this.TopArea,this.LevelBar,..this.Docks.ShownContents,..this.Docks.OutsideRoots,this.StatusArea];
        var Focused=this.FocusedElement();
        var Index=Array.FindIndex(Areas,Area=>Contains(Area,Focused));
        // 入力先がどの区画にもないときは、F6 で最初、Shift+F6 で最後の区画から始める。
        if(Index<0&&Direction<0){Index=0;}
        for(var Step=0;Step<Areas.Length;Step++){
            Index=(Index+Direction+Areas.Length)%Areas.Length;
            if(this.Docks.WindowOf(Areas[Index]) is {} Window){Window.BringToFront();}
            else if(Focused is FrameworkElement Was&&this.Docks.WindowOf(Was)!=null){this.HostWindow?.Activate();}
            if(this.FocusArea(Areas[Index])){
                this.FlashArea(Areas[Index]);
                return;
            }
        }
    }
    private DependencyObject? FocusedElement(){
        if(this.DialogRoot is not {} Screen){return null;}
        return FocusManager.GetFocusedElement(Screen) as DependencyObject;
    }
    private static bool Contains(DependencyObject Area,DependencyObject? Item){
        for(;Item!=null;Item=VisualTreeHelper.GetParent(Item)){
            if(Item==Area){return true;}
        }
        return false;
    }
    private bool FocusArea(FrameworkElement Area){
        if(Area==this.TimelineDock){return this.TimelineScrubber.Focus(FocusState.Keyboard);}
        if(Area==this.ViewportDock){return this.NavigationPreview.InputHost.Focus(FocusState.Keyboard);}
        if(Area==this.SourceDock){
            if(this.GraphDock.Visibility==Visibility.Visible){
                this.GraphPane.Select(this.GraphPane.Selected??BehaviorGraphView.RootName,Focus:true);
                return true;
            }
            if(this.CodeEditorHost.Visibility==Visibility.Visible&&this.Code.Focus(FocusState.Keyboard)){return true;}
        }
        if(Area==this.SceneDock){return this.FocusNodes();}
        if(Area==this.ComponentView&&this.FocusDetail()){return true;}
        if(Area==this.ContentDock&&this.Browser.FocusItems()){return true;}
        if(Area is Control Own&&Own.Focus(FocusState.Keyboard)){return true;}
        return (FocusManager.FindFirstFocusableElement(Area) as Control)?.Focus(FocusState.Keyboard)==true;
    }
    /// <summary>移った先の区画の枠を一瞬光らせる。</summary>
    private void FlashArea(FrameworkElement Area){
        if(!UiMotion.Enabled){return;}
        var Cover=this.CoverOf(Area);
        var At=Area.TransformToVisual(Cover).TransformPoint(default);
        var Frame=new Border{BorderBrush=Ui.Brush("UiVioletSoft"),BorderThickness=new Thickness(2),IsHitTestVisible=false,
            Width=Area.ActualWidth,Height=Area.ActualHeight,Margin=new Thickness(At.X,At.Y,0,0),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
        Grid.SetRowSpan(Frame,2);
        Cover.Children.Add(Frame);
        var Fade=new DoubleAnimation{From=1,To=0,Duration=new Duration(TimeSpan.FromMilliseconds(900))};
        Storyboard.SetTarget(Fade,Frame);
        Storyboard.SetTargetProperty(Fade,"Opacity");
        var Story=new Storyboard();
        Story.Children.Add(Fade);
        Story.Completed+=(_,_)=>Cover.Children.Remove(Frame);
        Story.Begin();
    }
}
