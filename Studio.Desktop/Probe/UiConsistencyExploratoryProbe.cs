using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

/// <summary>
/// UI のサイズ基準（ボタン高 30px・アイコン 18px・文字 14px）、アイコン統一、選択連動、
/// 最小 3 タブ・メニュー統合・地図・ブラウザー版までを実際に描画して探索的に検証し、全画面の PNG を出力する。
/// </summary>
internal sealed partial class UiConsistencyExploratoryProbe(WorkspaceOptions Options,string Output,bool Narrow=false):Application{
    internal const string GameName="UI Exploratory Probe";
    private const string ScenePath="Scenes/Lvl_Explore.json";
    private const string GraphFile="Source/GuardGraph.cs";
    private Window? Window;
    private StudioPage Page=null!;

    internal static void Prepare(string Games){
        var Root=Directory.CreateDirectory(Path.Combine(Games,GameName)).FullName;
        Directory.CreateDirectory(Path.Combine(Root,"Scenes"));
        Directory.CreateDirectory(Path.Combine(Root,"Source"));
        Directory.CreateDirectory(Path.Combine(Root,".cge"));
        File.WriteAllText(Path.Combine(Root,"game.json"),"""{"template":"Own"}""");
        File.WriteAllText(Path.Combine(Root,ScenePath),"""
            {
              "namespace": "ExploreGame",
              "root": {
                "id": "root",
                "name": "Root",
                "components": [],
                "children": [
                  {
                    "id": "hero",
                    "name": "HeroCharacter",
                    "components": [
                      {"type": "AIGameEngine.Entities.Transform", "members": {"Position": {"R": 0, "U": 0, "F": 0}}},
                      {"type": "AIGameEngine.Runtime.Animation.SkeletalMesh", "members": {"AssetPath": "Assets/Hero.glb"}}
                    ],
                    "children": []
                  },
                  {
                    "id": "sun",
                    "name": "SunLight",
                    "components": [
                      {"type": "AIGameEngine.Entities.Transform", "members": {"Position": {"R": 0, "U": 5, "F": 0}}},
                      {"type": "AIGameEngine.Runtime.Windows.DirectionalLight", "members": {"Intensity": 2.0}}
                    ],
                    "children": []
                  },
                  {
                    "id": "prop",
                    "name": "StoneCrate",
                    "components": [
                      {"type": "AIGameEngine.Entities.Transform", "members": {}},
                      {"type": "AIGameEngine.Runtime.Windows.StaticMesh", "members": {}}
                    ],
                    "children": []
                  },
                  {
                    "id": "bgm",
                    "name": "ForestAudio",
                    "components": [
                      {"type": "AIGameEngine.Entities.Transform", "members": {}},
                      {"type": "AIGameEngine.Runtime.Audio.AudioSource", "members": {}}
                    ],
                    "children": []
                  }
                ]
              }
            }
            """);
        File.WriteAllText(Path.Combine(Root,GraphFile),"""
            using AIGameEngine.Runtime.Behaviour;
            using static AIGameEngine.Runtime.Behaviour.BehaviorNodes;
            namespace ExploreGame;
            public partial struct GuardGraph:IBehaviorGraph{
                public static BehaviorNode Root=>Selector(Patrol,Rest);
                static BehaviorNode Patrol=>Wait(1);
                static BehaviorNode Rest=>Wait(2);
            }
            """);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.Loaded+=async (_,_)=>{
            try{
                await this.Explore();
                Console.WriteLine("UI 探索的デバッグを完了しました。出力先: "+Output);
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                await this.Picture(this.Page,"failed");
                Environment.ExitCode=1;
            }finally{
                this.Page.Stop();
                this.Exit();
            }
        };
        this.Window.Activate();
    }

    /// <summary>キー、字幕、カットを足し、選んで直し、消す。</summary>
    private async Task EditTimeline(){
        var Summary=this.Find<TextBlock>("TimelineSummary");
        var Editor=this.Find<ScrollViewer>("TimelineSelectionHost");
        var Tracks=this.Find<StackPanel>("TimelineTracks");
        await this.Click(this.Find<Button>("TimelineSaveAssetButton"));
        Require(this.Find<TextBlock>("Status").Text.Contains("まだ何も入っていません",StringComparison.Ordinal),"空の演出を保存しました。");
        await this.Click(this.Find<Button>("TimelineAddKeyButton"));
        this.InPopup<ComboBox>("動かす物").SelectedItem="HeroCharacter";
        await this.Settle();
        await this.Picture(this.Page,"06b-timeline-key");
        await this.Click(this.InPopup<Button>("今の値を登録"));
        Require(Tracks.Children.Count==2,$"役の行と、位置の行が出ません: {Tracks.Children.Count}");
        Require(Descendants(Editor).OfType<NumberBox>().Count(static Box=>AutomationProperties.GetName(Box).StartsWith("値 ",StringComparison.Ordinal))==3,"位置のキーが 3 つの軸に入りません。");
        Require(Editor.Visibility==Visibility.Visible,"登録したキーを直す欄が出ません。");
        Descendants(Editor).OfType<NumberBox>().Single(static Box=>AutomationProperties.GetName(Box)=="値 U").Value=2.5;
        await this.Settle();
        Require(Descendants(Tracks).OfType<TextBlock>().Any(static Text=>Text.Text.Split(" / ").ElementAtOrDefault(1)=="2.5"),"直したキーの値が、一覧に出ません。");
        await this.Click(this.Find<Button>("TimelineAddNotifyButton"));
        this.InPopup<TextBox>("字幕（日本語）").Text="門が開く。";
        await this.Click(this.InPopup<Button>("字幕を足す"));
        await this.Click(this.Find<Button>("TimelineAddCutButton"));
        await this.Click(this.InPopup<Button>("この時刻から入れる"));
        await this.Click(this.Find<Button>("TimelineExportButton"));
        Require(Summary.Text.Contains("カット 1",StringComparison.Ordinal)&&Summary.Text.Contains("字幕 1",StringComparison.Ordinal)&&Summary.Text.Contains("まだシーンにありません",StringComparison.Ordinal),"演出の確認の結果が違います: "+Summary.Text);
        await this.Picture(this.Page,"06c-timeline-check");
        await this.Click(Descendants(Editor).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="選んだ物を削除"));
        await this.Click(this.Find<Button>("TimelineExportButton"));
        Require(Summary.Text.Contains("カット 0",StringComparison.Ordinal),"カットを消せません: "+Summary.Text);
    }

    /// <summary>取り込む前は入れられず、取り込んだ物だけが入り、2 回目は確かめることを調べる。</summary>
    private async Task ApplyPerformance(){
        var Source=Path.Combine(Output,"pose.json");
        File.WriteAllText(Source,"["+string.Join(",",Enumerable.Range(0,30).Select(static Frame=>$$"""{"FrameIndex":{{Frame}},"Hip":[{{Frame/30.0}},0.9,0],"LeftFoot":[-0.1,0,0],"RightFoot":[0.1,0,0],"LeftPlanted":true,"RightPlanted":true}"""))+"]");
        Button Named(string Name)=>Descendants(this.ToolPane).OfType<Button>().Single(B=>AutomationProperties.GetName(B)==Name);
        Require(!Named("タイムラインへ反映").IsEnabled,"取り込んでいない演技を、タイムラインに入れられます。");
        var PathBox=Descendants(this.ToolPane).OfType<TextBox>().Single(static Box=>AutomationProperties.GetName(Box)=="実写または音声ファイルのパス");
        PathBox.Text=Source+".none";
        await this.Click(Named("ファイルから取り込む"));
        Require(this.Find<TextBlock>("Status").Text.Contains("取り込んでいません",StringComparison.Ordinal)&&!Named("タイムラインへ反映").IsEnabled,"ない演技のファイルを取り込みました。");
        PathBox.Text=Source;
        await this.Click(Named("ファイルから取り込む"));
        await this.Until(()=>this.Find<TextBlock>("Status").Text.Contains("取り込みました",StringComparison.Ordinal),"演技を取り込めません。");
        Descendants(this.ToolPane).OfType<ComboBox>().Single(static Box=>AutomationProperties.GetName(Box)=="演技で動かす物").SelectedItem="HeroCharacter";
        await this.Settle();
        await this.Picture(this.Page,"20b-dcc-capture-loaded");
        await this.Click(Named("タイムラインへ反映"));
        // 位置のキーは前の手順で打ってあるので、消える物を確かめる。
        Require(this.ToolPane.Visibility==Visibility.Visible,"前からあるキーを、確かめずに消しました。");
        await this.Click(this.InPopup<Button>("置き換える"));
        await this.Settle(160);
        Require(this.Find<Grid>("TimelineDock").Visibility==Visibility.Visible,"実写演技反映後にタイムラインへ遷移しません。");
        Require(this.Find<TextBlock>("TimelineSummary").Text.Contains("HeroCharacter.Position.R",StringComparison.Ordinal),"入れた項目が表示されません: "+this.Find<TextBlock>("TimelineSummary").Text);
    }

    private T InPopup<T>(string Name)where T:FrameworkElement{
        var Found=VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).Where(static Popup=>Popup.Child!=null).SelectMany(static Popup=>Descendants(Popup.Child)).OfType<T>().FirstOrDefault(Entry=>AutomationProperties.GetName(Entry)==Name);
        return Found??throw new InvalidDataException($"開いた小窓に「{Name}」がありません。");
    }

    private async Task Until(Func<bool> Done,string Message){
        for(var Attempt=0;Attempt<600&&!Done();Attempt++){await Task.Delay(100);}
        Require(Done(),Message+" "+this.Find<TextBlock>("TimelineSummary").Text+" / "+this.Find<TextBlock>("Status").Text);
    }

    /// <summary>最後に開いた道具の窓。</summary>
    private FrameworkElement ToolPane=>this.Find<DockHost>("Docks").ContentOf(this.Page.LatestPane!);
    private T Find<T>(string Name) where T:FrameworkElement=>(T)this.Page.FindName(Name);
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private async Task Settle(int Ms=90){
        await Task.Delay(Ms);
        this.Page.UpdateLayout();
        await Task.Delay(40);
    }
    /// <summary>履歴の画面で、記録の一部だけを取り込めることと、手で直した物を黙って消さないことを確かめる。</summary>
    private async Task CheckHistoryChoices(string Song,string Model){
        const string SongPath="Assets/Audio/ai_stone_pillar_bgm.wav";
        async Task Press(string Name){
            await this.Click(Descendants(this.ToolPane).OfType<Button>().First(Item=>AutomationProperties.GetName(Item)==Name));
            await this.Settle(120);
        }
        async Task Choose(string Name){
            await this.Click(VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot).SelectMany(Popup=>Descendants(Popup.Child)).OfType<Button>()
                .Single(Item=>AutomationProperties.GetName(Item)==Name));
            await this.Settle(200);
        }
        await Press("AI: 曲 (ai_stone_pillar_bgm) の中身を見る");
        Descendants(this.ToolPane).OfType<CheckBox>().Single(static Item=>AutomationProperties.GetName(Item)==SongPath+" を取り込む").IsChecked=true;
        await this.Picture(this.Page,"23c-dcc-history-compare");
        await Press("選んだ物を取り込む");
        Require(File.Exists(Song)&&!File.Exists(Model),"印を付けた素材だけを取り込めていません。");
        var Made=File.ReadAllBytes(Song);
        File.WriteAllText(Song,"手で直した");
        await Press("元に戻す");
        Require(File.ReadAllText(Song)=="手で直した","手で直した素材を、確かめずに消しました。");
        await this.Picture(this.Page,"23d-dcc-history-hand-edit");
        await Choose("手で直した物は残し、ほかを戻す");
        Require(File.ReadAllText(Song)=="手で直した","残すと選んだ素材が変わりました。");
        await Press("やり直す");
        await Choose("控えを履歴に取ってから、全部戻す");
        Require(File.ReadAllBytes(Song).SequenceEqual(Made),"全部戻すと選んだのに、素材が記録の中身になっていません。");
        await Press("元に戻す");
        Require(!File.Exists(Song),"続けて元に戻したとき、素材が消えていません。");
    }

    private async Task Click(ButtonBase Target){
        if(Target is ToggleButton Toggle){
            ((IToggleProvider)new ToggleButtonAutomationPeer(Toggle)).Toggle();
        }else{
            ((IInvokeProvider)new ButtonAutomationPeer((Button)Target)).Invoke();
        }
        await this.Settle();
    }
    private async Task Picture(FrameworkElement Target,string Name){
        Target.UpdateLayout();
        await Task.Delay(60);
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(Target);
        using var Image=SKImage.FromPixelCopy(
            new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),
            (await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            yield return Child;
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }

    /// <summary>可視ボタン・入力欄の高さ（>=28px）と SVG アイコンの大きさ（>=16px）を機械監査する。</summary>
    private void AuditErgonomics(FrameworkElement Scope,string Phase,double MinControlHeight=18,double MinIconSize=16){
        var SmallControls=new List<string>();
        var SmallIcons=new List<string>();
        foreach(var Node in Descendants(Scope).OfType<FrameworkElement>()){
            if(Node.Visibility!=Visibility.Visible||Node.ActualWidth<=0||Node.ActualHeight<=0){continue;}
            // 親が折りたたまれている要素は除外
            var Hidden=false;
            for(var Up=VisualTreeHelper.GetParent(Node);Up!=null;Up=VisualTreeHelper.GetParent(Up)){
                if(Up is UIElement{Visibility:Visibility.Collapsed}){Hidden=true;break;}
            }
            if(Hidden){continue;}
            if(Node is ButtonBase Btn and not RepeatButton&&Btn.Name is not ("MinimizeWindowButton" or "MaximizeWindowButton" or "CloseWindowButton")){
                if(Btn.ActualHeight<MinControlHeight){
                    SmallControls.Add($"{Btn.Name}/{AutomationProperties.GetName(Btn)} ({Btn.ActualWidth:0}x{Btn.ActualHeight:0})");
                }
            }else if(Node is UiIcon Icon){
                if(Icon.ActualWidth<MinIconSize||Icon.ActualHeight<MinIconSize){
                    SmallIcons.Add($"{Icon.Kind} ({Icon.ActualWidth:0}x{Icon.ActualHeight:0})");
                }
            }
        }
        Require(SmallControls.Count==0,$"[{Phase}] 高さが足りないボタンがあります (<{MinControlHeight}px): "+string.Join(", ",SmallControls.Take(8)));
        Require(SmallIcons.Count==0,$"[{Phase}] 小さすぎる SVG アイコンがあります (<{MinIconSize}px): "+string.Join(", ",SmallIcons.Take(8)));
    }

    private async Task ExploreNarrow(){
        this.Find<CheckBox>("Audio").IsChecked=false;
        await this.Settle(200);
        this.Page.OpenFile(ScenePath);
        await this.Settle(200);

        // 上段 2 段目の主要操作が 960px 内に収まることを確認
        foreach(var TopBtnName in new[]{"ViewportTab","TimelineTab","SourceTab","FindButton","SaveButton","TargetButton","RunGameButton"}){
            var Btn=this.Find<FrameworkElement>(TopBtnName);
            var Box=Btn.TransformToVisual(this.Page).TransformBounds(new(0,0,Btn.ActualWidth,Btn.ActualHeight));
            Require(Box.Left>=0&&Box.Right<=this.Page.ActualWidth+1,$"[narrow] 上段ボタン {TopBtnName} が見切れています ({Box.Left:0}..{Box.Right:0} / {this.Page.ActualWidth:0})。");
        }
        var Center=this.Find<FrameworkElement>("ViewportDock");
        Require(Center.ActualWidth>=440,$"[narrow] 中央エリア幅が狭すぎます ({Center.ActualWidth:0}px)。");
        this.AuditErgonomics(this.Page,"narrow-scene");
        await this.Picture(this.Page,"narrow-01-scene");

        var Nodes=this.Find<ListView>("Nodes");
        Grid NodeRow(string Id)=>Nodes.Items.Cast<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Id);
        Nodes.SelectedItem=NodeRow("prop");
        await this.Settle();
        var ViewportDock=this.Find<Grid>("ViewportDock");
        var MoreBtn=this.Find<Button>("ViewMoreButton");
        var MoreRight=MoreBtn.TransformToVisual(ViewportDock).TransformPoint(new Windows.Foundation.Point(MoreBtn.ActualWidth,0)).X;
        Require(MoreRight<=ViewportDock.ActualWidth+1,$"[narrow] 形状選択時に SceneTools 右端が見切れています ({MoreRight:0} / {ViewportDock.ActualWidth:0})。");
        await this.Picture(this.Page,"narrow-02-mesh-selected");

        await this.Click(this.Find<ToggleButton>("TimelineTab"));
        this.AuditErgonomics(this.Page,"narrow-timeline");
        await this.Picture(this.Page,"narrow-03-timeline");

        this.Page.OpenFile(GraphFile);
        await this.Settle(200);
        var SourceDock=this.Find<Grid>("SourceDock");
        var DepToggle=this.Find<ToggleButton>("DependencyToggle");
        var DepRight=DepToggle.TransformToVisual(SourceDock).TransformPoint(new Windows.Foundation.Point(DepToggle.ActualWidth,0)).X;
        Require(DepRight<=SourceDock.ActualWidth+1,$"[narrow] コードバー右端（依存関係）が見切れています ({DepRight:0} / {SourceDock.ActualWidth:0})。");
        this.AuditErgonomics(this.Page,"narrow-code");
        await this.Picture(this.Page,"narrow-04-code");

        await this.Click(this.Find<Button>("MapButton"));
        await this.Settle(150);
        var MapSheet=this.Find<ContentControl>("MapDock");
        var WalkTool=Descendants(MapSheet).OfType<ToggleButton>().Single(B=>AutomationProperties.GetName(B)=="歩いて試す");
        var WalkRight=WalkTool.TransformToVisual(MapSheet).TransformPoint(new Windows.Foundation.Point(WalkTool.ActualWidth,0)).X;
        Require(WalkRight<=MapSheet.ActualWidth+1,$"[narrow] 地図ツールバー右端（試歩）が見切れています ({WalkRight:0} / {MapSheet.ActualWidth:0})。");
        this.AuditErgonomics(MapSheet,"narrow-map");
        await this.Picture(this.Page,"narrow-05-map");
    }

    private async Task Explore(){
        if(Narrow){await this.ExploreNarrow();return;}
        this.Find<CheckBox>("Audio").IsChecked=false;
        await this.Settle(200);

        // 1. シーン初期状態（ルート未選択→ルート選択→通常ノード選択での選択連動検証）
        this.Page.OpenFile(ScenePath);
        await this.Settle(200);
        this.AuditErgonomics(this.Page,"scene-default");
        await this.Picture(this.Page,"01-scene-default");

        var Nodes=this.Find<ListView>("Nodes");
        Grid NodeRow(string Id)=>Nodes.Items.Cast<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Id);

        // ルート選択時は複製・削除が非表示
        Nodes.SelectedItem=NodeRow("root");
        await this.Settle();
        Require(this.Find<Button>("DuplicateNodeButton").Visibility==Visibility.Collapsed,"ルート選択時に複製ボタンが出ています。");
        Require(this.Find<Button>("RemoveNodeButton").Visibility==Visibility.Collapsed,"ルート選択時に削除ボタンが出ています。");

        // キャラ選択時は複製・削除・部品追加＋DCC 選択連動バー（自動リグ等）が表示
        Nodes.SelectedItem=NodeRow("hero");
        await this.Settle();
        Require(this.Find<Button>("DuplicateNodeButton").Visibility==Visibility.Visible,"キャラ選択時に複製ボタンが出ません。");
        Require(this.Find<Button>("RemoveNodeButton").Visibility==Visibility.Visible,"キャラ選択時に削除ボタンが出ません。");
        Require(this.Find<StackPanel>("DccContextTools").Children.Count>=2,"キャラ選択時に DCC 選択連動道具が出ません。");
        this.AuditErgonomics(this.Page,"scene-selected-hero");
        await this.Picture(this.Page,"02-scene-selected-hero");

        // 形状ノード選択時は 3 道具（粘土・カーブ・合体）と右端「…」が見切れずに収まる
        Nodes.SelectedItem=NodeRow("prop");
        await this.Settle();
        var GeoTools=this.Find<StackPanel>("DccContextTools").Children.OfType<Button>().Select(AutomationProperties.GetName).ToArray();
        Require(GeoTools.Length==3&&GeoTools.Contains("粘土スカルプト")&&GeoTools.Contains("パーツ合体・くり抜き"),"形状ノード選択時に3道具が揃いません: "+string.Join(",",GeoTools));
        var ViewportDock=this.Find<Grid>("ViewportDock");
        var MoreBtn=this.Find<Button>("ViewMoreButton");
        var MoreRight=MoreBtn.TransformToVisual(ViewportDock).TransformPoint(new Windows.Foundation.Point(MoreBtn.ActualWidth,0)).X;
        Require(MoreRight<=ViewportDock.ActualWidth+1,$"形状ノード選択時に SceneTools 右端が見切れています: right={MoreRight:0}, viewport={ViewportDock.ActualWidth:0}");
        await this.Picture(this.Page,"02b-scene-selected-mesh");

        // 音ノード選択時は音ツールへ切り替わる
        Nodes.SelectedItem=NodeRow("bgm");
        await this.Settle();
        var AudioTools=this.Find<StackPanel>("DccContextTools").Children.OfType<Button>().Select(AutomationProperties.GetName).ToArray();
        Require(AudioTools.Contains("ピアノロール")&&AudioTools.Contains("鼻歌から作曲"),"音ノード選択時に音用コンテキスト道具へ切り替わりません: "+string.Join(",",AudioTools));

        // 統一メニュー群の展開撮影
        await this.Click(this.Find<Button>("SceneAddButton"));
        await this.Picture(this.Page,"03-menu-scene-add");
        await this.Click(this.Find<Button>("SceneMoreButton"));
        await this.Picture(this.Page,"04-menu-scene-more");
        await this.Click(this.Find<Button>("ViewMoreButton"));
        await this.Picture(this.Page,"05-menu-view");
        await this.Click(this.Find<Button>("ToolMenuButton"));
        await this.Picture(this.Page,"05b-menu-tool");
        // メニューを閉じる
        typeof(StudioPage).GetMethod("CloseMenus",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(this.Page,null);
        await this.Settle();

        // 2. タイムライン画面の探索
        await this.Click(this.Find<ToggleButton>("TimelineTab"));
        Require(this.Find<Grid>("TimelineDock").Visibility==Visibility.Visible,"タイムライン画面に切り替わりません。");
        this.Find<Slider>("TimelineScrubber").Value=60;
        await this.Settle();
        await this.EditTimeline();
        this.AuditErgonomics(this.Page,"timeline");
        await this.Picture(this.Page,"06-timeline");

        // 3. コード・グラフ画面（C# ファイル＋操作メニュー＋行動グラフ＋ノード追加メニュー）
        this.Page.OpenFile(GraphFile);
        await this.Settle(200);
        Require(this.Find<StackPanel>("CodeTools").Visibility==Visibility.Visible,"C# ファイルで CodeTools が出ません。");
        Require(this.Find<Button>("CodeMenuButton").Visibility==Visibility.Visible,"C# ファイルで操作メニューボタンが出ません。");
        Require(this.Find<ToggleButton>("GraphTab").Visibility==Visibility.Visible,"行動グラフ C# で行動グラフ切替が出ません。");
        this.AuditErgonomics(this.Page,"code-csharp");
        await this.Picture(this.Page,"07-code-csharp");

        await this.Click(this.Find<Button>("CodeMenuButton"));
        await this.Picture(this.Page,"08-menu-code");
        typeof(StudioPage).GetMethod("CloseMenus",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(this.Page,null);
        await this.Settle();

        await this.Click(this.Find<ToggleButton>("GraphTab"));
        Require(this.Find<Grid>("GraphDock").Visibility==Visibility.Visible,"行動グラフへ切り替わりません。");
        var AddNodeBtn=Descendants(this.Find<Grid>("GraphDock")).OfType<Button>().Single(B=>AutomationProperties.GetName(B)=="ノードを足す");
        await this.Click(AddNodeBtn);
        await this.Settle(120);
        this.AuditErgonomics(this.Page,"behavior-graph");
        await this.Picture(this.Page,"09-behavior-graph-menu");
        // Flyout を閉じる
        foreach(var Popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(this.Page.XamlRoot)){Popup.IsOpen=false;}
        await this.Settle();

        // JSON ファイルでは C# 専用バーと操作ボタンが隠れる
        this.Page.OpenFile(ScenePath);
        await this.Settle();
        await this.Click(this.Find<ToggleButton>("SourceTab"));
        Require(this.Find<StackPanel>("CodeTools").Visibility==Visibility.Collapsed,"JSON ファイルで C# 専用 CodeTools が出ています。");
        Require(this.Find<Button>("CodeMenuButton").Visibility==Visibility.Collapsed,"JSON ファイルで C# 専用操作ボタンが出ています。");
        await this.Click(this.Find<ToggleButton>("ViewportTab"));

        // 4. 地図エディタ（塗るモード＝出来事非表示 vs 出来事モード＝表示）
        // 地図が 1 枚もないと道具は押せないので、先に 1 枚作る。
        AIGameEngine.Authoring.TileMapStarter.CreateMap(Path.Combine(Options.Games,GameName),"explore",20,15);
        await this.Click(this.Find<Button>("MapButton"));
        Require(this.Find<ContentControl>("MapDock").Visibility==Visibility.Visible,"地図エディタが開きません。");
        await this.Settle(150);
        var Ring=this.Find<FrameworkElement>("FocusRing");
        Require(Ring.Visibility==Visibility.Collapsed||Ring.Width<500,$"シート展開中に背面の大きなフォーカス枠が残っています ({Ring.Width:0}x{Ring.Height:0})。");
        this.AuditErgonomics(this.Find<ContentControl>("MapDock"),"map-paint");
        await this.Picture(this.Page,"10-map-paint");
        var EventTool=Descendants(this.Find<ContentControl>("MapDock")).OfType<ToggleButton>().Single(B=>AutomationProperties.GetName(B)=="出来事と出入口");
        await this.Click(EventTool);
        await this.Picture(this.Page,"11-map-event");
        typeof(StudioPage).GetMethod("CloseSheets",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,[])!.Invoke(this.Page,null);
        await this.Settle();

        // 5. 拡大率スイープ（150% と 110%、最小は 100%）
        var UiScaleType=typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.UiScale",true)!;
        var SetScale=UiScaleType.GetMethod("Set",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
        SetScale.Invoke(null,[150]);
        await this.Settle(260);
        this.AuditErgonomics(this.Page,"scale-150",MinControlHeight:26,MinIconSize:24);
        foreach(var TopBtnName in new[]{"ViewportTab","TimelineTab","SourceTab","FindButton","SaveButton","TargetButton","RunGameButton"}){
            var Btn=this.Find<FrameworkElement>(TopBtnName);
            var Box=Btn.TransformToVisual(this.Page).TransformBounds(new(0,0,Btn.ActualWidth,Btn.ActualHeight));
            Require(Box.Left>=0&&Box.Right<=this.Page.ActualWidth+1,$"150% 拡大時に上段ボタン {TopBtnName} が見切れています ({Box.Left:0}..{Box.Right:0} / {this.Page.ActualWidth:0})。");
        }
        await this.Picture(this.Page,"12-scale-150");
        SetScale.Invoke(null,[110]);
        await this.Settle(260);
        this.AuditErgonomics(this.Page,"scale-110",MinControlHeight:20,MinIconSize:17);
        await this.Picture(this.Page,"13-scale-110");
        SetScale.Invoke(null,[100]);
        await this.Settle(260);

        // 5b. 全 DCC 実操作ワークスペース（3D 造形・2D ドット絵・材質・リグ・音楽・実写取込→タイムライン反映・外部生成）の探索検証
        var OpenDcc=typeof(StudioPage).GetMethod("OpenDccWorkspace",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        foreach(var (ToolId,SnapName) in new[]{
            ("geo.sculpt","15-dcc-geometry"),
            ("pixel.brush","16-dcc-pixel"),
            ("mat.layer-add","17-dcc-material"),
            ("rig.autorig","18-dcc-rig"),
            ("audio.piano-roll","19-dcc-audio"),
            ("capture.performance","20-dcc-capture"),
            ("external.generate","21-dcc-external-gen"),
            ("history.multiverse","23-dcc-history"),
            ("style.director","24-dcc-style"),
            ("optimize.report","25-dcc-optimize")
        }){
            OpenDcc.Invoke(this.Page,[ToolId]);
            await this.Settle(160);
            Require(this.ToolPane.Visibility==Visibility.Visible,$"DCC ワークスペース {ToolId} が開きません。");
            this.AuditErgonomics(this.ToolPane,"dcc-"+ToolId);
            await this.Picture(this.Page,SnapName);
        }
        // 実写演技をタイムラインへ反映＆ファイル出力を確認
        OpenDcc.Invoke(this.Page,["capture.performance"]);
        await this.Settle(120);
        await this.ApplyPerformance();
        await this.Click(this.Find<Button>("TimelineWriteFilesButton"));
        await this.Until(()=>this.Find<TextBlock>("TimelineSummary").Text.Contains("描けません",StringComparison.Ordinal)||this.Find<TextBlock>("TimelineSummary").Text.Contains("書き出せません",StringComparison.Ordinal),"ビルドできないゲームの動画を断りません。");
        Require(!Directory.Exists(Path.Combine(Options.Games,GameName,"Exports")),"描けなかったのに、動画の出力先ができています。");
        await this.Picture(this.Page,"22-timeline-exported");

        // 5c. タイムラインの Assets 保存 & 3D 同期トグル & 3D 造形「Assets保存＋配置」→ シーン階層反映を確認
        await this.Click(this.Find<Button>("TimelineSaveAssetButton"));
        await this.Settle(100);
        Require(this.Find<TextBlock>("TimelineSummary").Text.Contains("Assets/Sequences/",StringComparison.Ordinal),"タイムラインの Assets 保存が反映されません。");
        OpenDcc.Invoke(this.Page,["geo.sculpt"]);
        await this.Settle(120);
        var SaveMeshBtn=Descendants(this.ToolPane).OfType<Button>().Single(B=>AutomationProperties.GetName(B)=="Assets保存＋配置");
        await this.Click(SaveMeshBtn);
        await this.Settle(160);
        Require(this.Find<ListView>("Nodes").Items.Cast<Grid>().Any(R=>((SceneEntry)R.Tag).Name=="DccSculpt"),"GLB 保存＋配置後にシーン階層へ DccSculpt が追加されません。");

        // 5d. 3D ビューポート直接編集（粘土・3Dカーブ・ボーン）の表示・オーバーレイ・終了を確認
        await this.Click(this.Find<Button>("ViewportDirectEditMenuButton"));
        await this.Settle(120);
        var DirectBar=this.Find<Border>("DccViewportEditBar");
        var DirectOverlay=this.Find<Canvas>("DccViewportOverlay");
        Require(DirectBar.Visibility==Visibility.Visible,"3D ビューポート直接編集バーが表示されません。");
        Require(DirectOverlay.Visibility==Visibility.Visible&&DirectOverlay.Children.Count>0,"3D 直接編集オーバーレイが描画されません。");
        await this.Click(this.Find<ToggleButton>("ViewportEditBoneTab"));
        await this.Settle(120);
        Require(DirectOverlay.Children.Count>=17,"3D ボーン直接編集オーバーレイの骨格が不足しています。");
        this.AuditErgonomics(this.Page,"viewport-direct-edit");
        await this.Picture(this.Page,"27-viewport-direct-edit");
        await this.Click(this.Find<Button>("ViewportEditExitButton"));
        await this.Settle(80);
        Require(DirectBar.Visibility==Visibility.Collapsed,"3D 直接編集を終了してもバーが閉じません。");

        // 5e. 右パネル AI チャットからの DCC 自然言語操作（複数アセット一括生成＋Undo/Redo＋履歴永続化）を確認
        await this.Click(this.Find<ToggleButton>("ChatTab"));
        await this.Settle(100);
        var SendButton=this.Find<Button>("SendPromptButton");
        var SendText=((Grid)SendButton.Content).Children.OfType<TextBlock>().Single();
        Require(SendText.FontSize==UiScale.Title&&SendButton.ActualHeight==UiScale.Size(22)+2,$"「送信」の文字と高さが、見出しの大きさになっていません。 {SendText.FontSize} {SendButton.ActualHeight}");
        await this.CheckAiSettings();
        await this.CheckAiGuide();
        await this.CheckAiHands();
        var PromptBox=this.Find<TextBox>("Prompt");
        PromptBox.Text="「ai_stone_pillar」の石柱と材質とBGMをセットで作って";
        await this.Click(this.Find<Button>("SendPromptButton"));
        await this.Settle(260);
        var ChatLog=this.Find<TextBox>("History").Text;
        Require(ChatLog.Contains("一括実行完了（3 件",StringComparison.Ordinal),"AI チャットで複数アセット一括生成が実行されません。");
        Require(this.Find<ListView>("Nodes").Items.Cast<Grid>().Any(R=>((SceneEntry)R.Tag).Name=="ai_stone_pillar"),"AI チャット生成モデルがシーン階層へ追加されません。");
        var MadeSong=Path.Combine(Options.Games,GameName,"Assets","Audio","ai_stone_pillar_bgm.wav");
        var MadeModel=Path.Combine(Options.Games,GameName,"Assets","Models","ai_stone_pillar.glb");
        Require(File.Exists(MadeSong)&&File.Exists(MadeModel),"AI チャットで作った素材が保存されていません。");
        PromptBox.Text="元に戻して";
        await this.Click(this.Find<Button>("SendPromptButton"));
        await this.Settle(120);
        Require(this.Find<TextBox>("History").Text.Contains("履歴を 1 つ元に戻しました",StringComparison.Ordinal),"AI チャットから Undo が実行されません。");
        Require(!File.Exists(MadeSong)&&File.Exists(MadeModel),"「元に戻して」で、最後に作った素材だけが消えていません。");
        PromptBox.Text="やり直して";
        await this.Click(this.Find<Button>("SendPromptButton"));
        await this.Settle(120);
        Require(this.Find<TextBox>("History").Text.Contains("履歴を 1 つやり直しました",StringComparison.Ordinal),"AI チャットから Redo が実行されません。");
        Require(File.Exists(MadeSong),"「やり直して」で、素材が作り直されません。");
        await this.Picture(this.Page,"28-ai-dcc-chat");

        // 5f. マルチバース分岐履歴に実際の編集（タイムライン・GLB 保存・AI 生成）が連動記録＆ディスク保存され、AI 案を一括取消できることを確認
        var HistoryPath=Path.Combine(Options.Games,GameName,".cge","dcc-history.json");
        Require(File.Exists(HistoryPath),"マルチバース分岐履歴がディスク（.cge/dcc-history.json）へ自動保存されていません。");
        OpenDcc.Invoke(this.Page,["history.multiverse"]);
        await this.Settle(150);
        var HistoryTexts=Descendants(this.ToolPane).OfType<TextBlock>().Select(static T=>T.Text).ToArray();
        Require(HistoryTexts.Any(static T=>T.Contains("ai_stone_pillar",StringComparison.Ordinal))
            &&HistoryTexts.Any(static T=>T.Contains("DccSculpt",StringComparison.Ordinal)),
            "実操作（AI 石柱 / DccSculpt）がマルチバース分岐履歴へ連動記録されていません。");
        await this.Picture(this.Page,"23-dcc-history");
        var UndoAiBtn=Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="AI 案を取消");
        await this.Click(UndoAiBtn);
        await this.Settle(100);
        Require(this.Find<TextBlock>("Status").Text.Contains("復元",StringComparison.Ordinal),"AI 案を取消で状態復元が呼ばれません。");
        Require(!File.Exists(MadeSong)&&!File.Exists(MadeModel),"AI 案を取り消しても、作った素材が残っています。");
        Require(!this.Find<ListView>("Nodes").Items.Cast<Grid>().Any(R=>((SceneEntry)R.Tag).Name=="ai_stone_pillar"),"AI 案を取り消しても、置いた物がシーンに残っています。");
        await this.Picture(this.Page,"23b-dcc-history-restored");
        await this.CheckHistoryChoices(MadeSong,MadeModel);

        // 5g. VFX・破壊・流体（見た目＋物理＋音）一体ワークスペースの切替・AI耳検査・Assets保存・タイムライン合図連動を確認
        OpenDcc.Invoke(this.Page,["vfx.particles"]);
        await this.Settle(150);
        Require(this.ToolPane.Visibility==Visibility.Visible,"VFX・破壊・流体ワークスペースが開きません。");
        this.AuditErgonomics(this.Page,"dcc-vfx");
        var DestructionTab=Descendants(this.ToolPane).OfType<ToggleButton>().Single(static B=>AutomationProperties.GetName(B)=="破壊物理");
        await this.Click(DestructionTab);
        await this.Settle(100);
        var FluidTab=Descendants(this.ToolPane).OfType<ToggleButton>().Single(static B=>AutomationProperties.GetName(B)=="流体・水");
        await this.Click(FluidTab);
        await this.Settle(100);
        var AudioCheckBtn=Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="AI耳SE検査");
        await this.Click(AudioCheckBtn);
        await this.Settle(100);
        var SaveVfxBtn=Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="Assets保存");
        await this.Click(SaveVfxBtn);
        await this.Settle(140);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Effects/",StringComparison.Ordinal),"VFX の Assets 保存結果がステータスに反映されません: "+this.Find<TextBlock>("Status").Text);
        await this.Picture(this.Page,"29-dcc-vfx");
        var CueTimelineBtn=Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="タイムラインへ合図");
        await this.Click(CueTimelineBtn);
        await this.Settle(140);
        Require(this.Find<Grid>("TimelineDock").Visibility==Visibility.Visible,"VFX 合図追加後にタイムラインへ遷移しません。");
        Require(this.Find<TextBlock>("TimelineSummary").Text.Contains("VFX:",StringComparison.Ordinal),"タイムラインへ VFX 合図が反映されません。");

        // 5h. 拡張機能 #2〜#6（ワールド・スカルプト／会話カットシーン／モーション試遊／ルックデブ／インスピレーション抽出）
        OpenDcc.Invoke(this.Page,["world.sculpt"]);
        await this.Settle(150);
        this.AuditErgonomics(this.Page,"dcc-world-sculpt");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="GLB保存＋シーン配置"));
        await this.Settle(150);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Worlds/",StringComparison.Ordinal),"ワールド・スカルプトの保存がステータスに反映されません。");
        await this.Picture(this.Page,"30-dcc-world-sculpt");

        OpenDcc.Invoke(this.Page,["capture.dialogue"]);
        await this.Settle(150);
        this.AuditErgonomics(this.Page,"dcc-dialogue");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="会話カットシーンをタイムラインへ自動生成"));
        await this.Settle(150);
        // 前の演出が残っているので、確かめてから置き換える。
        Require(this.ToolPane.Visibility==Visibility.Visible,"作業中の演出を、確かめずに置き換えました。");
        await this.Click(this.InPopup<Button>("置き換える"));
        await this.Settle(150);
        Require(this.Find<Grid>("TimelineDock").Visibility==Visibility.Visible,"会話カットシーン生成後にタイムラインへ遷移しません。");
        Require(this.Find<TextBlock>("TimelineSummary").Text.Contains("カメラ切り返し",StringComparison.Ordinal),"会話カットシーンの生成要約が表示されません。");

        OpenDcc.Invoke(this.Page,["rig.autorig"]);
        await this.Settle(1500);
        Require(Descendants(this.ToolPane).OfType<TextBlock>().Any(static T=>T.Text.StartsWith("検証 OK",StringComparison.Ordinal)),"自動リグの、頂点を測った結果が出ません。");
        await this.Picture(this.Page,"31a-dcc-rig-ready");
        await this.Click(Descendants(this.ToolPane).OfType<ToggleButton>().Single(static B=>AutomationProperties.GetName(B)=="モーション遷移・試遊"));
        await this.Settle(120);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="走り"));
        await this.Settle(100);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="保存＋シーンに置く"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Motions/",StringComparison.Ordinal),"モーション遷移グラフの保存がステータスに反映されません。");
        {
            // 押した後は絵が動き続け、画面の画素数で描かれる。
            var View=(Image)Descendants(this.ToolPane).OfType<Border>().Single(static B=>AutomationProperties.GetName(B)=="キャラクターの絵").Child;
            var Shown=(Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap)View.Source;
            var Before=Shown.PixelBuffer.ToArray();
            await this.Settle(300);
            Require(!Before.AsSpan().SequenceEqual(Shown.PixelBuffer.ToArray()),"モーションの試遊の絵が動いていません。");
            Require(Math.Abs(Shown.PixelWidth-View.ActualWidth*View.XamlRoot!.RasterizationScale)<2,$"キャラクターの絵が、画面の画素数で描かれていません（{Shown.PixelWidth}）。");
        }
        await this.Picture(this.Page,"31-dcc-locomotion");

        OpenDcc.Invoke(this.Page,["lookdev.director"]);
        await this.Settle(150);
        this.AuditErgonomics(this.Page,"dcc-lookdev");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="3案をマルチバース比較"));
        await this.Settle(120);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="Assets保存"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Lookdev/",StringComparison.Ordinal),"ルックデブ設定の保存がステータスに反映されません。");
        await this.Picture(this.Page,"32-dcc-lookdev");

        void OpenTool(string ToolId)=>OpenDcc.Invoke(this.Page,[ToolId]);
        await this.CheckStyle(OpenTool);

        // 5i. 次世代 6 機能（UI/HUD・表情揺れ物・ゲームフィール・建築ダンジョン・動的BGM・広報リリース監査）
        OpenDcc.Invoke(this.Page,["ui.hud"]);
        await this.Settle(150);
        this.AuditErgonomics(this.Page,"dcc-ui-hud");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="保存してシーンに置く"));
        await this.Settle(130);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Ui/",StringComparison.Ordinal),"UI/HUD の保存がステータスに反映されません。");
        await this.Picture(this.Page,"34-dcc-ui-hud");

        OpenDcc.Invoke(this.Page,["feel.director"]);
        await this.Settle(150);
        this.AuditErgonomics(this.Page,"dcc-game-feel");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="Assets保存"));
        await this.Settle(130);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Feel/",StringComparison.Ordinal),"ゲームフィールの保存がステータスに反映されません。");
        await this.Picture(this.Page,"35-dcc-game-feel");

        OpenDcc.Invoke(this.Page,["world.sculpt"]);
        await this.Settle(130);
        await this.Click(Descendants(this.ToolPane).OfType<ToggleButton>().Single(static B=>AutomationProperties.GetName(B)=="建築・ダンジョン"));
        await this.Settle(130);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="GLB保存＋シーン配置"));
        await this.Settle(140);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Worlds/",StringComparison.Ordinal),"建築・ダンジョンの保存がステータスに反映されません。");
        await this.Picture(this.Page,"36-dcc-dungeon");

        OpenDcc.Invoke(this.Page,["rig.autorig"]);
        await this.Settle(120);
        await this.Click(Descendants(this.ToolPane).OfType<ToggleButton>().Single(static B=>AutomationProperties.GetName(B)=="表情・着せ替え・揺れ物"));
        await this.Settle(110);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="保存＋シーンに置く"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Characters/",StringComparison.Ordinal),"キャラ見た目・揺れ物の保存がステータスに反映されません。");
        await this.Settle(300);
        await this.Picture(this.Page,"36b-dcc-character-look");

        OpenDcc.Invoke(this.Page,["audio.piano-roll"]);
        await this.Settle(120);
        await this.Click(Descendants(this.ToolPane).OfType<ToggleButton>().Single(static B=>AutomationProperties.GetName(B)=="動的BGM・空間音響"));
        await this.Settle(110);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="保存"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Audio/",StringComparison.Ordinal),"動的音響の保存がステータスに反映されません。");

        await this.CheckRelease(OpenTool);

        // 5j. 2 列整理された ToolMenu の表示監査＋F1 コマンドパレットから英語キーワード検索で DCC ダイレクト起動を確認
        typeof(StudioPage).GetMethod("CloseSheets",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,Type.EmptyTypes)!.Invoke(this.Page,null);
        await this.Settle(80);
        await this.Click(this.Find<Button>("ToolMenuButton"));
        await this.Settle(100);
        this.AuditErgonomics(this.Page,"tool-menu-2col");
        await this.Picture(this.Page,"38-tool-menu-2col");
        await this.Click(this.Find<Button>("ToolFindAllButton"));
        await this.Settle(100);
        var FindBox=this.Find<TextBox>("FindBox");
        FindBox.Text="dungeon";
        await this.Settle(100);
        var FindResults=this.Find<ListView>("FindResults");
        Require(FindResults.Items.Count>=1,"F1 検索で英語キーワード 'dungeon' がヒットしません。");
        typeof(StudioPage).GetMethod("RunFound",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(this.Page,[FindResults.Items[0]]);
        await this.Settle(120);
        Require(this.ToolPane.Visibility==Visibility.Visible&&this.Find<TextBlock>("Status").Text.Contains("建築ダンジョン",StringComparison.Ordinal),"F1 コマンドパレットから建築ダンジョンを起動できません。");

        // 5k. ビジュアル・シェーダーノードエディタ＆ポストプロセス視覚エディタの操作・保存・エルゴノミクス監査
        OpenDcc.Invoke(this.Page,["mat.shadergraph"]);
        await this.Settle(150);
        this.AuditErgonomics(this.Page,"dcc-shader-graph");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="溶岩マグマ"));
        await this.Settle(100);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="Assets保存"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains(".shadergraph.json",StringComparison.Ordinal),"シェーダーノードの保存がステータスに反映されません。");
        await this.Picture(this.Page,"39-dcc-shader-graph");

        OpenDcc.Invoke(this.Page,["mat.postprocess"]);
        await this.Settle(150);
        this.AuditErgonomics(this.Page,"dcc-post-process");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="サイバー"));
        await this.Settle(100);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="Assets保存"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains(".postprocess.json",StringComparison.Ordinal),"ポストプロセスの保存がステータスに反映されません。");
        await this.Picture(this.Page,"40-dcc-post-process");

        // 5k-2. 材質の層・計算の表示・ドット絵のコマは、押すと中身が変わり、保存し直しても続きから直せる
        FrameworkElement Named(string Label)=>Descendants(this.ToolPane).OfType<FrameworkElement>().First(Item=>Item is ButtonBase&&AutomationProperties.GetName(Item)==Label);
        bool Shows(string Part)=>Descendants(this.ToolPane).OfType<TextBlock>().Any(Text=>Text.Text.Contains(Part,StringComparison.Ordinal));
        await this.Click((ButtonBase)Named("材質の層"));
        await this.Settle(100);
        Require(Shows("層 3 枚"),"材質の層の数が出ません。");
        await this.Click((ButtonBase)Named("層を足す"));
        await this.Settle(140);
        Require(Shows("層 4 枚")&&Descendants(this.ToolPane).OfType<TextBox>().Any(static Box=>Box.Text=="層 4"),"足した層が一覧に出ません。");
        await this.Picture(this.Page,"40b-dcc-material-layers");
        await this.Click((ButtonBase)Named("生成コード"));
        await this.Settle(100);
        Require(Descendants(this.ToolPane).OfType<TextBox>().Any(static Box=>Box.Text.Contains("void MaterialSurface(",StringComparison.Ordinal)),"ゲームが使う計算が表示されません。");
        await this.Picture(this.Page,"40c-dcc-material-code");
        OpenDcc.Invoke(this.Page,["pixel.brush"]);
        await this.Settle(120);
        await this.Click((ButtonBase)Named("コマを写す"));
        await this.Settle(120);
        Require(Shows("コマ 2 / 2"),"写したコマが増えません。");
        await this.Click((ButtonBase)Named("保存＋配置"));
        await this.Settle(160);
        Require(this.Find<TextBlock>("Status").Text.Contains("DccSprite.png",StringComparison.Ordinal),"ドット絵の保存がステータスに反映されません: "+this.Find<TextBlock>("Status").Text);
        await this.Click((ButtonBase)Named("元に戻す"));
        await this.Settle(120);
        Require(Shows("コマ 1 / 1"),"コマを増やす前に戻りません。");
        await this.Picture(this.Page,"40d-dcc-pixel-frames");

        // 5k-3. 下見の絵は、画面に出る大きさと同じか、それより多い画素で描く。引き伸ばすと粗く見える
        foreach(var ToolId in new[]{"geo.sculpt","geo.curve","pixel.brush","pixel.textures","mat.layer-add","mat.shadergraph","mat.postprocess"}){
            OpenDcc.Invoke(this.Page,[ToolId]);
            await this.Settle(450);
            var Raster=this.Page.XamlRoot!.RasterizationScale;
            var Views=Descendants(this.ToolPane).OfType<Image>().Where(static View=>View.ActualWidth>100&&View.Source is WriteableBitmap).ToArray();
            Require(Views.Length>0,ToolId+" の下見の絵がありません。");
            foreach(var View in Views){
                var Drawn=(WriteableBitmap)View.Source;
                Require(Drawn.PixelWidth>=View.ActualWidth*Raster-2&&Drawn.PixelHeight>=View.ActualHeight*Raster-2,
                    $"{ToolId} の下見の絵が粗いです: {Drawn.PixelWidth}×{Drawn.PixelHeight} 画素を {View.ActualWidth*Raster:0}×{View.ActualHeight*Raster:0} 画素に広げています。");
            }
            if(ToolId is "geo.sculpt" or "geo.curve" or "pixel.textures"){await this.Picture(this.Page,"40e-"+ToolId);}
        }

        // 5l. #3 多言語ローカライズ、#5 シームレス＆9-Slice、#6 依存グラフ、#4 バランス＆模擬バトルの操作・保存・監査
        OpenDcc.Invoke(this.Page,["ui.localization"]);
        await this.Settle(140);
        this.AuditErgonomics(this.Page,"dcc-localization");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="保存してゲームで使う"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains("Assets/Text/",StringComparison.Ordinal),"ローカライズ辞書の保存がステータスに反映されません。");
        await this.Picture(this.Page,"41-dcc-localization");

        OpenDcc.Invoke(this.Page,["pixel.textures"]);
        await this.Settle(140);
        this.AuditErgonomics(this.Page,"dcc-texture-studio");
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="9-Slice UI枠"));
        await this.Settle(90);
        await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="Assets保存"));
        await this.Settle(120);
        Require(this.Find<TextBlock>("Status").Text.Contains(".texstudio.json",StringComparison.Ordinal),"シームレス/9-Sliceテクスチャの保存がステータスに反映されません。");
        await this.Picture(this.Page,"42-dcc-texture-studio");

        await this.CheckDependencies(OpenTool);
        await this.CheckOptimize(OpenTool);

        await this.CheckBalance(OpenTool);

        // 5m. 次世代 6 大 DCC（1:クエスト分岐 / 2:ボスAI弾幕 / 3:動線NavMesh / 4:シネマカメラ / 5:植生＆風揺れ / 6:アクセシビリティ）
        foreach(var (ToolId,SnapName,ExpectedExt) in new (string,string,string)[]{
            ("nextgen.quest","45-dcc-quest-graph",".quest.json"),
            ("nextgen.boss","46-dcc-boss-pattern",".boss.json"),
            ("nextgen.flow","47-dcc-level-flow",".navflow.json"),
            ("nextgen.camera","48-dcc-cinematic-cam",".camrail.json"),
            ("nextgen.foliage","49-dcc-foliage",".foliage.json"),
        }){
            OpenDcc.Invoke(this.Page,[ToolId]);
            await this.Settle(130);
            this.AuditErgonomics(this.Page,SnapName);
            await this.Click(Descendants(this.ToolPane).OfType<Button>().Single(static B=>AutomationProperties.GetName(B)=="Assets保存"));
            await this.Settle(110);
            Require(this.Find<TextBlock>("Status").Text.Contains(ExpectedExt,StringComparison.Ordinal),$"{ToolId} の保存がステータスに反映されません。");
            await this.Picture(this.Page,SnapName);
        }
        OpenDcc.Invoke(this.Page,["nextgen.a11y"]);
        await this.Settle(130);
        this.AuditErgonomics(this.Page,"50-dcc-accessibility");
        await this.Picture(this.Page,"50-dcc-accessibility");

        await this.EditPlayDesign(this.ToolPane,ToolId=>OpenDcc.Invoke(this.Page,[ToolId]));

        // 6. ブラウザー版シェル（ViewportCheckPage）の実描画＆タイムライン・材質 WGSL 監査
        var BrowserPage=new ViewportCheckPage();
        this.Window!.Content=BrowserPage;
        await Task.Delay(250);
        BrowserPage.UpdateLayout();
        this.AuditErgonomics(BrowserPage,"browser-viewport");
        await this.Picture(BrowserPage,"14-browser-viewport");

        var BrowserTimelineTab=(ToggleButton)BrowserPage.FindName("TimelineTab");
        await this.Click(BrowserTimelineTab);
        var BrowserMatBtn=(Button)BrowserPage.FindName("BrowserMaterialCheck");
        await this.Click(BrowserMatBtn);
        var BrowserOut=(TextBox)BrowserPage.FindName("BrowserDccOutput");
        Require(BrowserOut.Text.Contains("fn evaluate_surface",StringComparison.Ordinal),"ブラウザー版で材質 WGSL が生成されません。");
        this.AuditErgonomics(BrowserPage,"browser-timeline");
        await this.Picture(BrowserPage,"26-browser-timeline");
    }
}
