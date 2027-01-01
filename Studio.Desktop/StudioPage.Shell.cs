using System.Runtime.InteropServices;
using AIGameEngine.Authoring;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace AIGameEngine.Studio;

/// <summary>メニュー、重ねて出す画面、「探す」、文字の大きさ、どこでも使えるキー操作。</summary>
public sealed partial class StudioPage{
    /// <param name="Target">この操作で押すボタン。ボタンを押さない操作なら null。</param>
    private sealed record FindEntry(string Icon,string Label,string Note,Action Run,Button? Target=null,string Keywords=""){
        /// <summary>無効なボタンの操作は、黙って飛ばずに断る。</summary>
        public void RequireUsable(){
            if(this.Target is {IsEnabled:false}){throw new InvalidOperationException($"「{this.Label}」は、今は使えません。");}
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

    private static readonly (string Key,string Meaning)[] Keys=[
        ("F1","操作・ファイル・シーンの物を探す"),
        ("F6 / Shift+F6","次の区画、前の区画へ移る"),
        ("Ctrl+S","保存"),
        ("Ctrl+Enter","AI チャット：指示を送信"),
        ("F5","ビルドして実行"),
        ("Ctrl+L","シーン：Ctrl を押したままマウスを動かして、太陽を動かす"),
        ("Ctrl+B","中央の窓だけを広げる、元の並びに戻す"),
        ("Ctrl+Space","コンテンツブラウザを出す、隠す（コードの中では補完）"),
        ("Ctrl+＋ / Ctrl+− / Ctrl+0","文字を大きく、小さく、100% に戻す"),
        ("Q / W / E","シーン：移動、回転、拡縮"),
        ("F","シーン：選択中の物へフォーカス"),
        ("Shift+Ctrl（移動・回転）","シーン：視点基準の移動（左右・上下）／視点奥行軸で回転"),
        ("右ドラッグ＋WASD/QE","シーン：視点の移動と見回し（Q 下／E 上、押し続けて加速、Shift でさらに加速）"),
        ("中ドラッグ / ホイール","シーン：平行に動かす、近づく・離れる"),
        ("↑ ↓ / ← →","一覧：物を選ぶ、子を閉じる・開く"),
        ("F2","一覧と詳細：物の名前を変える"),
        ("Tab / Enter","一覧：詳細の部品へ跳ぶ"),
        ("↑ ↓ ← →","詳細：行と欄を移る"),
        ("Enter / F2","詳細：欄の編集を始める。Enter で決め、Esc で戻す"),
        ("数字 / -","詳細：数値の欄で、そのまま入力を始める"),
        ("Delete","詳細：既定値に戻す"),
        ("Tab / Shift+Tab","詳細：次の部品、前の部品へ跳ぶ"),
        ("Esc","詳細：一覧へ戻る。メニューや重ねた画面を閉じる"),
        ("Ctrl+Space / F12 / F2","コード：補完、定義へ移動、名前を変更"),
    ];

    private StudioTheme Theme=>this.Resources.MergedDictionaries.OfType<StudioTheme>().Single();

    private void InitializeShell(){
        if(UiScale.Steps.Contains(StudioSettings.TextPercent)){UiScale.Set(StudioSettings.TextPercent);}
        this.ApplyTextScale();
        UiScale.Changed+=this.ApplyTextScale;
        foreach(var Menu in this.Menus){
            foreach(var Item in MenuButtons(Menu)){Item.Click+=(_,_)=>this.CloseMenus();}
        }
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
        Menu.MinWidth=UiScale.Size(248);
        Menu.Visibility=Visibility.Visible;
        this.MenuLayer.Visibility=Visibility.Visible;
        Menu.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var At=Anchor.TransformToVisual(this.Root).TransformPoint(default);
        var Left=Math.Clamp(At.X,0,Math.Max(0,this.Root.ActualWidth-Menu.DesiredSize.Width));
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
            Args.Handled=this.MoveBarMenu(Args.Key==VirtualKey.Right?1:-1);
        }
    }
    private void ChooseTarget(object Sender,RoutedEventArgs Args){
        var Item=(Button)Sender;
        this.TargetTag=(string)Item.Tag;
        Ui.SetIcon(this.TargetButton,Ui.GetIcon(Item));
        // 通常のビルドのときだけ種類を書き、よく使う構成は名前だけにする。
        Ui.SetLabel(this.TargetButton,Ui.GetLabel(Item)+(this.TargetTag is "Android" or "Browser"?" 通常":""));
        if(this.TargetTag!="Browser"){this.SolveLogProblem(LogSource.BrowserCheck);}
        // 土台ができていれば、最初の「実行」の前にコンパイラーを温めておく。土台がまだなら、何もしない。
        if(this.TargetTag=="Browser"&&this.Game is {} Name&&OperatingSystem.IsWindows()){this.WarmBrowser(this.BrowserLiveFor(Name));}
    }

    // ---- 重ねて出す画面 ----

    /// <summary>レベルやホームの上に重ねて出している画面。</summary>
    private Grid? OpenSheet=>new[]{this.FindSheet,this.HelpSheet,this.ProfileSheet,this.MapSheet,this.DccSheet,this.ReviewLayer,this.MapAskLayer}.FirstOrDefault(Sheet=>Sheet.Visibility==Visibility.Visible);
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
        foreach(var Sheet in new[]{this.FindSheet,this.HelpSheet,this.ProfileSheet,this.MapSheet,this.DccSheet}){Sheet.Visibility=Visibility.Collapsed;}
    }
    private void CloseSheets(object Sender,RoutedEventArgs Args)=>this.CloseSheets();
    private void SheetKeyDown(object Sender,KeyRoutedEventArgs Args){
        if(Args.Key==VirtualKey.Escape){Args.Handled=true;this.CloseSheets();}
    }
    private void OpenStart(object Sender,RoutedEventArgs Args){
        this.CloseSheets();
        this.ShowHome(true);
        this.Home.FocusFirst();
    }
    private void OpenHelp(object Sender,RoutedEventArgs Args){
        this.ShowSheet(this.HelpSheet);
        this.HelpClose.Focus(FocusState.Programmatic);
    }
    private void ShowGameName(){
        Ui.SetLabel(this.GameButton,this.Game??"ゲームを開く・作る");
        this.LevelTab.Visibility=this.Game==null?Visibility.Collapsed:Visibility.Visible;
        var Level=Path.GetFileNameWithoutExtension(this.OpenScenePath)??this.Game??"";
        this.LevelTab.Content=Ui.Enlarge(Ui.Line("level",Level,null,Ui.Tint(ContentType.Level.Color)));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this.LevelTab,"レベル "+Level);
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
        yield return new("cube","シーンを表示","操作",()=>this.ShowViewport(this.ViewportDock,new RoutedEventArgs()));
        yield return new("timeline","タイムラインを表示","操作",()=>this.ShowTimeline(this.TimelineDock,new RoutedEventArgs()));
        yield return new("code","コード・グラフを表示","操作",()=>this.ShowSource(this.SourceDock,new RoutedEventArgs()));
        if(this.GraphTab.Visibility==Visibility.Visible){yield return new("flow","行動のグラフを表示","操作",()=>this.ShowGraph(this.GraphTab,new RoutedEventArgs()));}
        if(this.CanAnalyze){yield return new("flow","行動のグラフを足す","操作",()=>this.AddGraph(this.SourceDock,new RoutedEventArgs()));}
        if(this.GameHasScreens()){yield return new("panel","画面の見た目を直す","操作",()=>this.ShowLook(this.LookTab,new RoutedEventArgs()));}
        yield return new("move","移動","操作",()=>this.SelectTool("Position"));
        yield return new("rotate","回転","操作",()=>this.SelectTool("Rotation"));
        yield return new("scale","拡縮","操作",()=>this.SelectTool("Scale"));
        yield return new("light","太陽を動かす","操作",this.ShowSun);
        yield return new("cube","軽い表示","操作",()=>this.ChooseView(false));
        if(OperatingSystem.IsWindows()){yield return new("game","ゲームと同じ表示","操作",()=>this.ChooseView(true));}
        if(OperatingSystem.IsWindows()){yield return new("log","速さを調べる","操作",()=>this.OpenProfile(this.ProfileButton,new RoutedEventArgs()));}
        yield return new("ai","AI に相談","操作",()=>this.ShowPane(ChatPane));
        yield return new("log","出力ログを開く","操作",()=>this.ShowPane(LogPane));
        yield return new("folder","コンテンツブラウザを開く","操作",()=>this.ShowPane(ContentPane));
        yield return new("layers","アウトライナーを開く","操作",()=>this.ShowPane(OutlinerPane));
        yield return new("sliders","詳細を開く","操作",()=>this.ShowPane(DetailPane));
        yield return new("home","ホームを開く","操作",()=>this.ShowHome(true));
        foreach(var Tool in this.DccShell.GetVisibleTools()){
            if(Tool.Id.StartsWith("scene.",StringComparison.Ordinal)){continue;}
            yield return new(DccToolIcon(Tool.Id),Tool.Label,"DCC",()=>this.RunDccCommand(Tool));
        }
        yield return new("brush","3D 造形（スカルプト・カーブ・合体）","DCC",()=>this.OpenDccWorkspace("geo.sculpt"),Keywords:"geo sculpt curve csg 3d model glb");
        yield return new("brush","3D ビューポート直接編集（粘土・カーブ・ボーン）","DCC",()=>this.SelectViewportEditSculpt(this.ViewportDirectEditMenuButton,new RoutedEventArgs()),Keywords:"viewport direct edit sculpt bone curve");
        yield return new("floor","ワールド・スカルプト（地形ペイント・道・川・自動散布）","DCC",()=>this.OpenDccWorkspace("world.sculpt"),Keywords:"world terrain sculpt road river scatter");
        yield return new("cube","プロシージャル建築・ダンジョン（部屋・扉ヒンジ・BFS）","DCC",()=>this.OpenDccWorkspace("world.dungeon"),Keywords:"dungeon architecture building room door bfs");
        yield return new("palette","2D ドット絵エディタ","DCC",()=>this.OpenDccWorkspace("pixel.brush"),Keywords:"pixel sprite 2d art png");
        yield return new("layers","シームレス背景テクスチャ・法線マップ＆9-Slice UI枠","DCC",()=>this.OpenDccWorkspace("pixel.textures"),Keywords:"seamless texture tile normal map roughness 9-slice nineslice ui frame");
        yield return new("layers","材質レイヤー＆シェーダー（WGSL/HLSL/GLSL）","DCC",()=>this.OpenDccWorkspace("mat.layer-add"),Keywords:"material shader wgsl hlsl glsl");
        yield return new("flow","ビジュアル・シェーダーノードエディタ（ノイズ・フレネル・時間スクロール）","DCC",()=>this.OpenDccWorkspace("mat.shadergraph"),Keywords:"shader node graph wgsl hlsl glsl hologram lava water fresnel");
        yield return new("spark","ポストプロセス視覚エディタ（ブルーム・ビネット・色収差・スキャンライン）","DCC",()=>this.OpenDccWorkspace("mat.postprocess"),Keywords:"post process postprocess bloom vignette chromatic aberration scanline lut aces");
        yield return new("motion","VFX・破壊・流体（パーティクル・破片・Q32.32浅水）","DCC",()=>this.OpenDccWorkspace("vfx.particles"),Keywords:"vfx particle destruction fluid water effect");
        yield return new("rig","自動リグ＆物理プレビュー（17ボーン・足接地IK）","DCC",()=>this.OpenDccWorkspace("rig.autorig"),Keywords:"rig bone skeleton ik weight");
        yield return new("run","モーション遷移・ゲームプレイ試遊（待機・歩き・走り・攻撃）","DCC",()=>this.OpenDccWorkspace("rig.locomotion"),Keywords:"motion locomotion idle walk run attack footstep");
        yield return new("palette","キャラクター表情モーフ・着せ替え・揺れ物物理","DCC",()=>this.OpenDccWorkspace("rig.look"),Keywords:"character look expression morph outfit spring hair cape");
        yield return new("sound","音楽・ピアノロール・鼻歌作曲（AI耳検査）","DCC",()=>this.OpenDccWorkspace("audio.piano-roll"),Keywords:"music audio piano roll humming bgm wav");
        yield return new("layers","動的 BGM・空間音響（探索/戦闘/ピンチ・洞窟リバーブ）","DCC",()=>this.OpenDccWorkspace("audio.adaptive"),Keywords:"adaptive bgm dynamic audio spatial reverb cave cathedral");
        yield return new("panel","UI / HUD デザイナー（.cgeui / .cgeuitheme / セーフエリア）","DCC",()=>this.OpenDccWorkspace("ui.hud"),Keywords:"ui hud cgeui theme title menu inventory safearea");
        yield return new("chat","多言語ローカライズ辞書＆UI文字あふれ自動検査（CSV/JSON）","DCC",()=>this.OpenDccWorkspace("ui.localization"),Keywords:"localization i18n l10n csv translation overflow subtitle");
        yield return new("sky","ルックデブ・時間帯＆天候ディレクター（朝/昼/夕景/雨夜）","DCC",()=>this.OpenDccWorkspace("lookdev.director"),Keywords:"lookdev sky weather sun fog cloud bloom hdr sunset");
        yield return new("target","ゲームフィール演出（ヒットストップ・画面シェイク・スロー）","DCC",()=>this.OpenDccWorkspace("feel.director"),Keywords:"gamefeel hitstop shake slow flash camera");
        yield return new("video","実写演技・音声演出を取り込む（カメラ/マイク/姿勢推定）","DCC",()=>this.OpenDccWorkspace("capture.performance"),Keywords:"capture performance mocap pose camera mic");
        yield return new("chat","会話・カットシーン自動演出（台本→リップシンク・切り返し・字幕）","DCC",()=>this.OpenDccWorkspace("capture.dialogue"),Keywords:"dialogue cutscene script lipsync subtitle ducking");
        yield return new("export","広報・リリース監査（トレイラー・サムネ・総合監査）","DCC",()=>this.OpenDccWorkspace("release.package"),Keywords:"release promo trailer thumbnail audit store");
        yield return new("sliders","ゲームバランス・難易度カーブ＆100戦模擬バトル","DCC",()=>this.OpenDccWorkspace("release.balance"),Keywords:"balance difficulty curve battle simulator winrate ttk drop");
        yield return new("flow","マルチバース分岐履歴（比較・部分統合・AI案取消）","DCC",()=>this.OpenDccWorkspace("history.multiverse"),Keywords:"history multiverse branch diff undo ai");
        yield return new("palette","世界観チェッカー＆コンセプト画像抽出（インスピレーション）","DCC",()=>this.OpenDccWorkspace("style.director"),Keywords:"style guide audit harmonize inspiration concept palette");
        yield return new("flow","アセット依存グラフ・参照切れ自動修復＆未使用素材クリーナー","DCC",()=>this.OpenDccWorkspace("optimize.dependencies"),Keywords:"dependency graph broken reference repair unused asset cleaner");
        yield return new("flow","クエスト・分岐シナリオ＆フラグ整合性エディタ","DCC",()=>this.OpenDccWorkspace("nextgen.quest"),Keywords:"quest narrative story branch flag ending deadlock");
        yield return new("target","ボス・敵 AI 行動パターン＆弾幕デザイナー","DCC",()=>this.OpenDccWorkspace("nextgen.boss"),Keywords:"boss enemy ai pattern phase barrage telegraph fairness");
        yield return new("floor","レベルデザイン・動線(NavMesh)＆ヒートマップ解析","DCC",()=>this.OpenDccWorkspace("nextgen.flow"),Keywords:"level flow navmesh heatmap bottleneck waypoint respawn");
        yield return new("video","シネマティック・カメラワーク＆三分割構図ディレクター","DCC",()=>this.OpenDccWorkspace("nextgen.camera"),Keywords:"cinematic camera rail orbit crane dolly dof bokeh framing");
        yield return new("spark","プロシージャル植生・季節変化＆風揺れスタジオ","DCC",()=>this.OpenDccWorkspace("nextgen.foliage"),Keywords:"foliage tree oak pine sakura bush season wind glb");
        yield return new("eye","アクセシビリティ・色覚多様性＆光過敏リスク監査","DCC",()=>this.OpenDccWorkspace("nextgen.a11y"),Keywords:"accessibility a11y wcag contrast colorblind protanopia photosensitivity");
        yield return new("cube","自動最適化レポート（UV・VirtualGeo・固定小数点コライダー）","DCC",()=>this.OpenDccWorkspace("optimize.report"),Keywords:"optimize uv virtual geometry sdf collider");
        yield return new("ai","外部生成・履歴（Provenance・承認ゲート）","DCC",()=>this.OpenDccWorkspace("external.generate"),Keywords:"external generate provenance ai api");
        foreach(var Menu in this.Menus){
            if(Menu==this.CodeMenu&&!this.CanAnalyze){continue;}
            foreach(var Item in MenuButtons(Menu)){
                if(Item.Visibility!=Visibility.Visible||Item==this.ToolFindAllButton){continue;}
                var Label=Ui.GetLabel(Item)!;
                if(Menu==this.TargetMenu&&Item!=this.BuildButton){Label="実行先："+Label+" "+Ui.GetNote(Item);}
                var Target=Item;
                // 「終了」は、題名の帯の × と同じく、作業中も使えるようにする。
                if(Item==this.ExitButton){Target=this.CloseWindowButton;}
                yield return Press(Ui.GetIcon(Item)!,Label,Target);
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
    private void ShowFound(){
        var Words=this.FindBox.Text.Split([' ','　'],StringSplitOptions.RemoveEmptyEntries);
        this.FindResults.Items.Clear();
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Entry in this.FindEntries().Where(Item=>Words.All(Word=>
            Item.Label.Contains(Word,StringComparison.OrdinalIgnoreCase)
            ||Item.Note.Contains(Word,StringComparison.OrdinalIgnoreCase)
            ||Item.Keywords.Contains(Word,StringComparison.OrdinalIgnoreCase)))){
            if(!Seen.Add($"{Entry.Note}:{Entry.Label}")){continue;}
            var Row=Ui.Line(Entry.Icon,Entry.Label,Entry.Note);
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
        // シーンの上のホイールは視点の移動に使う。
        if(!this.WorkArea.IsEnabled||!KeyHeld(VirtualKey.Control)||this.PointIn(this.MainViewport,Args)){return;}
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
            case VirtualKey.S when Control:this.SaveFile(this.SaveButton,new RoutedEventArgs());return true;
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
        if(!this.ViewportVisible||this.MenuLayer.Visibility==Visibility.Visible||this.EndRename!=null){return false;}
        if(this.ViewportDocument is null||this.NavigationPreview.IsRightLooking){return false;}
        if(IsEditableElement(this.FocusedElement())||IsEditableElement(Source)){return false;}
        return true;
    }

    private void MoveArea(int Direction){
        this.CloseMenus();
        FrameworkElement[] Areas=this.AtHome?[this.TopArea,this.Home,this.StatusArea]:[this.TopArea,this.LevelBar,..this.Docks.ShownContents,this.StatusArea];
        var Focused=this.FocusedElement();
        var Index=Array.FindIndex(Areas,Area=>Contains(Area,Focused));
        // 入力先がどの区画にもないときは、F6 で最初、Shift+F6 で最後の区画から始める。
        if(Index<0&&Direction<0){Index=0;}
        for(var Step=0;Step<Areas.Length;Step++){
            Index=(Index+Direction+Areas.Length)%Areas.Length;
            if(this.FocusArea(Areas[Index])){
                this.FlashArea(Areas[Index]);
                return;
            }
        }
    }
    private DependencyObject? FocusedElement(){
        if(this.XamlRoot==null){return null;}
        return FocusManager.GetFocusedElement(this.XamlRoot) as DependencyObject;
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
        var At=Area.TransformToVisual(this.Root).TransformPoint(default);
        var Frame=new Border{BorderBrush=Ui.Brush("UiVioletSoft"),BorderThickness=new Thickness(2),IsHitTestVisible=false,
            Width=Area.ActualWidth,Height=Area.ActualHeight,Margin=new Thickness(At.X,At.Y,0,0),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
        this.Root.Children.Add(Frame);
        var Fade=new DoubleAnimation{From=1,To=0,Duration=new Duration(TimeSpan.FromMilliseconds(900))};
        Storyboard.SetTarget(Fade,Frame);
        Storyboard.SetTargetProperty(Fade,"Opacity");
        var Story=new Storyboard();
        Story.Children.Add(Fade);
        Story.Completed+=(_,_)=>this.Root.Children.Remove(Frame);
        Story.Begin();
    }
}
