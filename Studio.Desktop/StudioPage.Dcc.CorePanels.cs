using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// マルチバース分岐履歴ワークスペース（<see cref="DccHistoryTree"/>）。
/// 分岐ツリーの視覚一覧・ワンクリック切替・AI 変更一括取消・2 ブランチ差分比較・チェリーピック統合を扱う。
/// </summary>
internal sealed class DccHistoryPane:UserControl {
    private readonly Action<string> Notify;
    private readonly DccHistoryTree Tree;
    private readonly Action<DccProjectState,string,string>? OnStateRestored;
    private readonly Func<string,string>? OnManualCommit;
    private readonly TextBox CommitLabelBox=new(){PlaceholderText="変更ラベル（例: 夕景ライト案）"};
    private readonly StackPanel NodeList=new(){Spacing=UiScale.Gap};
    private readonly StackPanel DiffList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private string? CompareTargetId;
    private int VariantSeq=1;

    internal DccHistoryPane(
        Action<string> Notify,
        DccHistoryTree? SharedTree=null,
        Action<DccProjectState,string,string>? OnStateRestored=null,
        Func<string,string>? OnManualCommit=null){
        this.Notify=Notify;
        this.OnStateRestored=OnStateRestored;
        this.OnManualCommit=OnManualCommit;
        AutomationProperties.SetName(this.CommitLabelBox,"コミットラベル");

        if(SharedTree!=null){
            this.Tree=SharedTree;
            this.CompareTargetId=this.Tree.Nodes.Keys.FirstOrDefault(Id=>Id!=this.Tree.CurrentNodeId);
        }else{
            var Init=new DccProjectState();
            Init.Sections["Lighting"]=new(StringComparer.Ordinal){["SunIntensity"]="1.2",["SunAngle"]="35",["Mood"]="Day"};
            Init.Sections["Audio"]=new(StringComparer.Ordinal){["BgmTheme"]="Explore",["Reverb"]="0.25"};
            this.Tree=new DccHistoryTree(Init,"初期シーン");

            var DayId=this.Tree.Commit("朝の暖色ライト","Author",S=>{
                S.Sections["Lighting"]["SunIntensity"]="1.45";
                S.Sections["Lighting"]["Mood"]="Morning";
            });
            this.Tree.SwitchTo("node-0");
            var NightId=this.Tree.Commit("AI 夜景テスト案","AI",S=>{
                S.Sections["Lighting"]["SunIntensity"]="0.35";
                S.Sections["Lighting"]["Mood"]="Night";
                S.Sections["Audio"]["Reverb"]="0.62";
            },AiPromptId:"prompt-night-1");
            this.CompareTargetId=DayId;
            this.Tree.SwitchTo(NightId);
        }

        var TopGrid=new Grid{ColumnSpacing=UiScale.Gap};
        TopGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        TopGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        TopGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        TopGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        TopGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        TopGrid.Children.Add(this.CommitLabelBox);

        var CommitBtn=Ui.PrimaryButton("plus","分岐を記録",this.CommitCurrentBranch);
        Grid.SetColumn(CommitBtn,1);
        var UndoBtn=Ui.IconButton("undo","元に戻す",()=>{
            if(this.Tree.Undo()){this.EmitRestore();}
            this.Refresh();
        });
        Grid.SetColumn(UndoBtn,2);
        var RedoBtn=Ui.IconButton("redo","やり直す",()=>{
            if(this.Tree.Redo()){this.EmitRestore();}
            this.Refresh();
        });
        Grid.SetColumn(RedoBtn,3);
        var UndoAiBtn=Ui.Button("ai","AI 案を取消",()=>{
            var Active=this.Tree.Nodes[this.Tree.CurrentNodeId];
            if(Active.AiPromptId is { } Pid&&this.Tree.UndoAiPrompt(Pid)){
                this.Notify($"AI 変更（{Pid}）を取り消しました");
                this.EmitRestore();
            }else{
                this.Notify("現在のノードは AI 変更ではありません");
            }
            this.Refresh();
        });
        Grid.SetColumn(UndoAiBtn,4);
        TopGrid.Children.Add(CommitBtn);
        TopGrid.Children.Add(UndoBtn);
        TopGrid.Children.Add(RedoBtn);
        TopGrid.Children.Add(UndoAiBtn);

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.Children.Add(new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.NodeList});
        var RightScroll=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.DiffList};
        Grid.SetColumn(RightScroll,1);
        Body.Children.Add(RightScroll);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),Child=TopGrid});
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.Refresh();
    }

    internal void RefreshFromHost()=>this.Refresh();

    private void EmitRestore(){
        var Active=this.Tree.Nodes[this.Tree.CurrentNodeId];
        this.OnStateRestored?.Invoke(this.Tree.CurrentState,Active.NodeId,Active.Label);
    }

    private void CommitCurrentBranch(){
        var Label=this.CommitLabelBox.Text.Trim();
        if(Label.Length==0){Label=$"案 {this.VariantSeq}";}
        var Prev=this.Tree.CurrentNodeId;
        var Index=this.VariantSeq++;
        if(this.OnManualCommit!=null){
            this.OnManualCommit(Label);
        }else{
            this.Tree.Commit(Label,"Author",S=>{
                if(!S.Sections.TryGetValue("Lighting",out var Light)){
                    Light=new(StringComparer.Ordinal);
                    S.Sections["Lighting"]=Light;
                }
                Light["SunIntensity"]=$"{0.6+Index*0.2:0.##}";
                Light["Mood"]=$"Custom{Index}";
            });
        }
        this.CompareTargetId=Prev;
        this.CommitLabelBox.Text="";
        this.Notify($"分岐「{Label}」を記録しました");
        this.Refresh();
    }

    private void Refresh(){
        this.NodeList.Children.Clear();
        this.NodeList.Children.Add(Ui.Line("flow",$"マルチバース分岐ツリー（{this.Tree.Nodes.Count} 件）"));
        this.RenderSubtree("node-0",0);

        this.DiffList.Children.Clear();
        var CurrentId=this.Tree.CurrentNodeId;
        var OtherId=this.CompareTargetId is not null&&this.Tree.Nodes.ContainsKey(this.CompareTargetId)&&this.CompareTargetId!=CurrentId
            ?this.CompareTargetId
            :this.Tree.Nodes.Keys.FirstOrDefault(Id=>Id!=CurrentId);

        this.DiffList.Children.Add(Ui.Line("sliders",OtherId is null?"比較対象なし":$"差分比較: {CurrentId} ⇄ {OtherId}"));
        if(OtherId is null){
            this.DiffList.Children.Add(new TextBlock{Text="比較できる別分岐がありません。",Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap});
        }else{
            var Diffs=this.Tree.CompareBranches([CurrentId,OtherId]);
            if(Diffs.Count==0){
                this.DiffList.Children.Add(new TextBlock{Text="差分はありません。",Foreground=Ui.Brush("UiSub")});
            }else{
                foreach(var Diff in Diffs.Take(16)){
                    var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Spacing=2};
                    Card.Children.Add(Ui.Line("key",$"{Diff.Section}.{Diff.Key}"));
                    var A=ShortenValue(Diff.ValuesByNodeId.GetValueOrDefault(CurrentId));
                    var B=ShortenValue(Diff.ValuesByNodeId.GetValueOrDefault(OtherId));
                    Card.Children.Add(new TextBlock{Text=$"現在 ({CurrentId}): {A}  /  比較 ({OtherId}): {B}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap});
                    this.DiffList.Children.Add(Card);
                }
                var MergeSection=Diffs[0].Section;
                var MergeBtn=Ui.PrimaryButton("check",$"{OtherId} の {MergeSection} を統合",()=>{
                    this.Tree.MergeCherryPick(CurrentId,new Dictionary<string,string>{[MergeSection]=OtherId},$"統合: {OtherId} の {MergeSection}");
                    this.EmitRestore();
                    this.Notify($"{OtherId} の {MergeSection} 設定を現在分岐へ統合しました");
                    this.Refresh();
                });
                this.DiffList.Children.Add(MergeBtn);
            }
        }
        var Active=this.Tree.Nodes[CurrentId];
        this.SummaryText.Text=$"現在ノード: {Active.NodeId}（{Active.Label} · {Active.Actor}） / 総分岐 {this.Tree.Nodes.Count} 件";
    }

    private static string ShortenValue(string? Value){
        if(string.IsNullOrEmpty(Value)){return "(なし)";}
        var Single=Value.Replace('\n',' ').Replace('\r',' ');
        return Single.Length>48?Single[..45]+"…":Single;
    }

    private void RenderSubtree(string NodeId,int Depth){
        if(!this.Tree.Nodes.TryGetValue(NodeId,out var Node)){return;}
        var IsActive=NodeId==this.Tree.CurrentNodeId;
        var IsCompare=NodeId==this.CompareTargetId;
        var Row=new Grid{
            Background=Ui.Brush(IsActive?"UiViolet":"UiCell"),
            Padding=new Thickness(8+Depth*14,6,8,6),
            ColumnSpacing=4,
            MinHeight=UiScale.Row
        };
        Row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var Badge=Node.AiPromptId is null?Node.Actor:$"AI:{Node.AiPromptId}";
        Row.Children.Add(Ui.Line(Node.AiPromptId is null?"flow":"ai",Node.Label,Badge));

        var SwitchBtn=Ui.Button(IsActive?"check":"forward",IsActive?"現在":"切替",()=>{
            this.Tree.SwitchTo(NodeId);
            this.EmitRestore();
            this.Notify($"分岐 {NodeId}（{Node.Label}）へ切り替えました");
            this.Refresh();
        });
        SwitchBtn.IsEnabled=!IsActive;
        Grid.SetColumn(SwitchBtn,1);

        var CompareBtn=Ui.IconButton("eye",$"{Node.Label} を比較対象にする",()=>{
            this.CompareTargetId=NodeId;
            this.Refresh();
        });
        if(IsCompare){CompareBtn.BorderBrush=Ui.Brush("UiVioletSoft");CompareBtn.BorderThickness=new Thickness(1);}
        Grid.SetColumn(CompareBtn,2);

        Row.Children.Add(SwitchBtn);
        Row.Children.Add(CompareBtn);
        this.NodeList.Children.Add(Row);

        foreach(var ChildId in Node.Children){
            this.RenderSubtree(ChildId,Depth+1);
        }
    }
}

/// <summary>
/// 世界観・スタイル自動監査ワークスペース（<see cref="DccStyleDirector"/>）。
/// スタイルガイド切替・全アセット監査・違反一覧・ワンクリック調和（Harmonize）を提供する。
/// </summary>
internal sealed class DccStylePane:UserControl {
    private static readonly DccStyleGuide[] Guides=[
        new("王道ファンタジー",MinSaturation:0.20,MaxSaturation:0.78,MinLuminance:0.15,MaxLuminance:0.88,MinOutlineWidthMm:1.0,MaxOutlineWidthMm:4.0,MaxDetailDensityPerMeter:24.0,MinLoudnessLufs:-22.0,MaxLoudnessLufs:-12.0,MinReverbWet:0.10,MaxReverbWet:0.45),
        new("パステルポップ",MinSaturation:0.15,MaxSaturation:0.65,MinLuminance:0.40,MaxLuminance:0.96,MinOutlineWidthMm:1.5,MaxOutlineWidthMm:5.0,MaxDetailDensityPerMeter:16.0,MinLoudnessLufs:-18.0,MaxLoudnessLufs:-10.0,MinReverbWet:0.05,MaxReverbWet:0.30),
        new("ダークシネマ",MinSaturation:0.05,MaxSaturation:0.48,MinLuminance:0.05,MaxLuminance:0.65,MinOutlineWidthMm:0.0,MaxOutlineWidthMm:2.0,MaxDetailDensityPerMeter:40.0,MinLoudnessLufs:-26.0,MaxLoudnessLufs:-14.0,MinReverbWet:0.20,MaxReverbWet:0.65),
    ];

    private readonly Action<string> Notify;
    private readonly Func<DccInspirationExtractionResult,DccSavedAssetResult>? SaveInspiration;
    private int GuideIndex;
    private DccInspirationExtractionResult? ExtractedInspiration;
    private readonly ComboBox ConceptThemeBox=new(){MinWidth=160};
    private readonly List<DccAssetStyleMetrics> Assets=[
        new("HeroCharacter",DccDomain.RigMotion,Saturation:0.88,Luminance:0.62,OutlineWidthMm:2.5,DetailDensityPerMeter:14.0),
        new("StoneCrate",DccDomain.Geometry3D,Saturation:0.32,Luminance:0.45,OutlineWidthMm:2.0,DetailDensityPerMeter:32.0),
        new("ForestAudio",DccDomain.Audio,LoudnessLufs:-8.5,ReverbWet:0.58),
    ];
    private readonly StackPanel ReportList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    internal DccStylePane(Action<string> Notify,Func<DccInspirationExtractionResult,DccSavedAssetResult>? SaveInspiration=null){
        this.Notify=Notify;
        this.SaveInspiration=SaveInspiration;

        AutomationProperties.SetName(this.ConceptThemeBox,"コンセプト画サンプル");
        this.ConceptThemeBox.Items.Add("幻想の森 (FantasyForest)");
        this.ConceptThemeBox.Items.Add("サイバー夜景 (CyberNeon)");
        this.ConceptThemeBox.Items.Add("夕陽の砂漠 (WarmDesert)");
        this.ConceptThemeBox.Items.Add("月夜の遺跡 (MoonlitRuins)");
        this.ConceptThemeBox.SelectedIndex=0;

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(Ui.Button("palette","スタイル切替",()=>{
            this.ExtractedInspiration=null;
            this.GuideIndex=(this.GuideIndex+1)%Guides.Length;
            this.Refresh();
        }));
        TopBar.Children.Add(Ui.PrimaryButton("ok","全アセットを自動調和",this.HarmonizeAll));
        TopBar.Children.Add(Ui.Button("back","サンプル値を戻す",this.ResetSamples));
        TopBar.Children.Add(this.ConceptThemeBox);
        TopBar.Children.Add(Ui.Button("ai","画像から世界観抽出",this.ExtractFromConceptSample));
        TopBar.Children.Add(Ui.Button("save","抽出セット保存",this.SaveExtractedSet));

        var Body=new ScrollViewer{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.ReportList
        };

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.Refresh();
    }

    private DccStyleGuide ActiveGuide=>this.ExtractedInspiration?.GeneratedStyleGuide??Guides[this.GuideIndex];

    private void ExtractFromConceptSample(){
        var Theme=this.ConceptThemeBox.SelectedIndex switch{
            1=>"CyberNeon",
            2=>"WarmDesert",
            3=>"MoonlitRuins",
            _=>"FantasyForest"
        };
        var (Rgba,W,H)=DccInspirationExtractor.CreateSampleArtworkRgba8(Theme);
        this.ExtractedInspiration=DccInspirationExtractor.ExtractFromRgba8(Theme,Rgba,W,H);
        this.Notify(this.ExtractedInspiration.Summary);
        this.Refresh();
    }

    private void SaveExtractedSet(){
        if(this.ExtractedInspiration==null){this.ExtractFromConceptSample();}
        if(this.ExtractedInspiration!=null&&this.SaveInspiration!=null){
            var Saved=this.SaveInspiration(this.ExtractedInspiration);
            this.SummaryText.Text=$"一貫アセットセット保存完了 · {Saved.RelativePath} + 材質＆シェーダー ({Saved.SidecarRelativePaths.Count} 件)";
            this.Notify($"抽出世界観セットを保存しました · {Saved.RelativePath}");
        }
    }

    private void HarmonizeAll(){
        var Guide=this.ActiveGuide;
        for(var I=0;I<this.Assets.Count;I++){
            this.Assets[I]=DccStyleDirector.Harmonize(Guide,this.Assets[I]);
        }
        this.Notify($"全アセットを「{Guide.Name}」基準へ調和しました");
        this.Refresh();
    }

    private void ResetSamples(){
        this.Assets.Clear();
        this.Assets.AddRange([
            new("HeroCharacter",DccDomain.RigMotion,Saturation:0.88,Luminance:0.62,OutlineWidthMm:2.5,DetailDensityPerMeter:14.0),
            new("StoneCrate",DccDomain.Geometry3D,Saturation:0.32,Luminance:0.45,OutlineWidthMm:2.0,DetailDensityPerMeter:32.0),
            new("ForestAudio",DccDomain.Audio,LoudnessLufs:-8.5,ReverbWet:0.58),
        ]);
        this.Refresh();
    }

    private void Refresh(){
        var Guide=this.ActiveGuide;
        this.ReportList.Children.Clear();
        this.ReportList.Children.Add(Ui.Line("palette",$"スタイルガイド: {Guide.Name}",$"彩度 {Guide.MinSaturation:0.##}–{Guide.MaxSaturation:0.##} / 音量 {Guide.MinLoudnessLufs:0}〜{Guide.MaxLoudnessLufs:0} LUFS"));
        if(this.ExtractedInspiration is { } Inspired){
            var InspireCard=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Spacing=6};
            InspireCard.Children.Add(Ui.Line("ai",$"インスピレーション抽出: {Inspired.SourceName}",$"推奨 BGM {Inspired.SuggestedBgmMood} ({Inspired.SuggestedBgmBpm} BPM) / 材質 {Inspired.SuggestedMaterial.Name}"));
            var Swatches=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
            foreach(var Swatch in Inspired.Palette){
                var Chip=new Border{
                    Background=new SolidColorBrush(Windows.UI.Color.FromArgb(255,Swatch.R,Swatch.G,Swatch.B)),
                    BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),
                    Padding=new Thickness(8,4),
                    Child=new TextBlock{Text=$"{Swatch.Role} {Swatch.Hex}",Foreground=new SolidColorBrush(Swatch.R+Swatch.G+Swatch.B>360?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White),FontSize=UiScale.Small}
                };
                Swatches.Children.Add(Chip);
            }
            InspireCard.Children.Add(Swatches);
            this.ReportList.Children.Add(InspireCard);
        }

        var TotalViolations=0;
        for(var I=0;I<this.Assets.Count;I++){
            var Index=I;
            var Asset=this.Assets[I];
            var Report=DccStyleDirector.Audit(Guide,Asset);
            TotalViolations+=Report.Violations.Count;

            var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Spacing=4};
            var Head=new Grid{ColumnSpacing=6};
            Head.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Head.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            Head.Children.Add(Ui.Line(Report.Passed?"ok":"error",Asset.AssetId,$"{Asset.Domain} · {(Report.Passed?"合格":$"違反 {Report.Violations.Count} 件")}"));
            if(!Report.Passed){
                var FixBtn=Ui.Button("spark","調和",()=>{
                    this.Assets[Index]=DccStyleDirector.Harmonize(Guide,this.Assets[Index]);
                    this.Notify($"{Asset.AssetId} を調和しました");
                    this.Refresh();
                });
                Grid.SetColumn(FixBtn,1);
                Head.Children.Add(FixBtn);
            }
            Card.Children.Add(Head);
            foreach(var V in Report.Violations){
                Card.Children.Add(new TextBlock{
                    Text=$"• {V.Metric}: 実測 {V.Actual:0.###}（許容 {V.MinAllowed:0.###} 〜 {V.MaxAllowed:0.###}）",
                    Foreground=Ui.Brush("UiWarn"),
                    FontSize=UiScale.Small,
                    TextWrapping=TextWrapping.Wrap
                });
            }
            this.ReportList.Children.Add(Card);
        }
        this.SummaryText.Text=TotalViolations==0
            ?$"世界観監査 合格 · 「{Guide.Name}」基準に全 {this.Assets.Count} アセットが適合しています。"
            :$"世界観監査 要調整 · 「{Guide.Name}」基準で {TotalViolations} 件の違反が見つかりました。";
    }
}

/// <summary>
/// 自動最適化レポート（<see cref="DccAutoOptimizePipeline"/>）＋
/// #6 アセット依存グラフ・参照切れ自動修復＆未使用素材クリーナー統合ワークスペース。
/// </summary>
internal sealed class DccOptimizePane:UserControl {
    private readonly Action<string> Notify;
    private readonly Func<string>? GetGameDirectory;
    private readonly Func<DccHistoryTree>? GetHistoryTree;
    private readonly ToggleButton OptTab=new(),DepTab=new();
    private readonly Image Preview=new(){Stretch=Stretch.Uniform};
    private readonly ScrollViewer DepListScroll=new(){Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Visibility=Visibility.Collapsed};
    private readonly StackPanel DepList=new(){Spacing=UiScale.Gap};
    private readonly StackPanel MetricsPanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};
    private int ShapeKind; // 0=SmoothUnion, 1=Subtract, 2=Capsule
    private int FieldRes=10;
    private bool DependencyMode;
    private DccAssetDependencyReport? LastDepReport;

    internal DccOptimizePane(
        Action<string> Notify,
        Func<string>? GetGameDirectory=null,
        Func<DccHistoryTree>? GetHistoryTree=null){
        this.Notify=Notify;
        this.GetGameDirectory=GetGameDirectory;
        this.GetHistoryTree=GetHistoryTree;

        Ui.SetIcon(this.OptTab,"cube");Ui.SetLabel(this.OptTab,"自動最適化");
        AutomationProperties.SetName(this.OptTab,"自動最適化");
        this.OptTab.Click+=(_,_)=>this.SetDependencyMode(false);

        Ui.SetIcon(this.DepTab,"flow");Ui.SetLabel(this.DepTab,"依存グラフ・整理");
        AutomationProperties.SetName(this.DepTab,"依存グラフ・整理");
        this.DepTab.Click+=(_,_)=>this.SetDependencyMode(true);

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.OptTab);
        TopBar.Children.Add(this.DepTab);
        TopBar.Children.Add(Ui.Button("cube","形状切替",()=>{this.ShapeKind=(this.ShapeKind+1)%3;this.RunPipeline();}));
        TopBar.Children.Add(Ui.Button("sliders","解像度 10 / 14",()=>{this.FieldRes=this.FieldRes==10?14:10;this.RunPipeline();}));
        TopBar.Children.Add(Ui.PrimaryButton("run","自動最適化を再実行",()=>{
            if(this.DependencyMode){this.ScanDependencies();}
            else{this.RunPipeline();}
        }));

        this.DepListScroll.Content=this.DepList;
        var MainHost=new Grid();
        MainHost.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.Preview});
        MainHost.Children.Add(this.DepListScroll);

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(280)});
        Body.Children.Add(MainHost);
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.MetricsPanel};
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(6,4),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8,6),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SetDependencyMode(false);
    }

    internal void SetDependencyMode(bool Enabled){
        this.DependencyMode=Enabled;
        this.OptTab.IsChecked=!Enabled;
        this.DepTab.IsChecked=Enabled;
        this.Preview.Visibility=Enabled?Visibility.Collapsed:Visibility.Visible;
        this.DepListScroll.Visibility=Enabled?Visibility.Visible:Visibility.Collapsed;
        if(Enabled){this.ScanDependencies();}
        else{this.RunPipeline();}
    }

    private void ScanDependencies(){
        var Dir=this.GetGameDirectory?.Invoke()??"";
        var Report=string.IsNullOrWhiteSpace(Dir)
            ?new DccAssetDependencyReport(0,0,[],[],[],"ゲームが開かれていません。")
            :DccAssetDependencyAnalyzer.Scan(Dir);
        this.LastDepReport=Report;

        this.DepList.Children.Clear();
        this.DepList.Children.Add(Ui.Line(Report.BrokenReferences.Count==0?"ok":"error","アセット依存グラフ監査",Report.Summary));
        if(Report.BrokenReferences.Count>0){
            this.DepList.Children.Add(Ui.Line("error",$"参照切れ ({Report.BrokenReferences.Count}件)"));
            foreach(var B in Report.BrokenReferences.Take(12)){
                AddCard(this.DepList,"error",B.SourceRelativePath,$"欠損: {B.MissingRelativePath} → 修復案: {B.SuggestedRepairPath??"(なし)"}");
            }
        }
        if(Report.UnusedAssets.Count>0){
            this.DepList.Children.Add(Ui.Line("sliders",$"未使用素材候補 ({Report.UnusedAssets.Count}件)"));
            foreach(var U in Report.UnusedAssets.Take(16)){
                AddCard(this.DepList,"asset",U,"どのシーン・レシピからも未参照");
            }
        }
        if(Report.Edges.Count>0){
            this.DepList.Children.Add(Ui.Line("flow",$"依存エッジ抜粋 ({Report.Edges.Count}本)"));
            foreach(var E in Report.Edges.Take(12)){
                AddCard(this.DepList,E.TargetExists?"ok":"error",E.SourceRelativePath,$"→ {E.TargetRelativePath}");
            }
        }

        this.MetricsPanel.Children.Clear();
        this.MetricsPanel.Children.Add(Ui.Line("flow","依存グラフ＆クリーンアップ"));
        AddCard(this.MetricsPanel,"asset","スキャン結果",$"全素材 {Report.TotalAssets} / エッジ {Report.TotalEdges} / 参照切れ {Report.BrokenReferences.Count} / 未使用 {Report.UnusedAssets.Count}");
        this.MetricsPanel.Children.Add(Ui.Button("run","依存グラフを再スキャン",this.ScanDependencies));
        this.MetricsPanel.Children.Add(Ui.Button("spark","参照切れを自動修復",()=>{
            if(string.IsNullOrWhiteSpace(Dir)||this.LastDepReport==null){return;}
            var Res=DccAssetDependencyAnalyzer.RepairAndClean(Dir,this.LastDepReport,RepairBroken:true,QuarantineUnused:false,this.GetHistoryTree?.Invoke());
            this.Notify(Res.Summary);
            this.ScanDependencies();
        }));
        this.MetricsPanel.Children.Add(Ui.PrimaryButton("trash","未使用素材を履歴保存＋安全隔離",()=>{
            if(string.IsNullOrWhiteSpace(Dir)||this.LastDepReport==null){return;}
            var Res=DccAssetDependencyAnalyzer.RepairAndClean(Dir,this.LastDepReport,RepairBroken:true,QuarantineUnused:true,this.GetHistoryTree?.Invoke());
            this.Notify(Res.Summary);
            this.ScanDependencies();
        }));
        this.SummaryText.Text=Report.Summary;
    }

    private void RunPipeline(){
        var BoundsMin=new Vector3(-1.2f,-1.2f,-1.2f);
        var BoundsMax=new Vector3(1.2f,1.2f,1.2f);
        DccSdfNode Sdf=this.ShapeKind switch{
            1=>DccSdfNode.Subtract(DccSdfNode.Box(Vector3.Zero,new Vector3(0.65f)),DccSdfNode.Sphere(new Vector3(0.32f,0.2f,0f),0.46f)),
            2=>DccSdfNode.Capsule(new Vector3(-0.5f,-0.35f,0f),new Vector3(0.5f,0.35f,0f),0.36f),
            _=>DccSdfNode.SmoothUnion(DccSdfNode.Box(new Vector3(-0.22f,0f,0f),new Vector3(0.45f)),DccSdfNode.Sphere(new Vector3(0.32f,0.1f,0f),0.42f),0.18f),
        };
        var Output=DccAutoOptimizePipeline.Run(
            Sdf,BoundsMin,BoundsMax,
            MeshResolution:12,FieldResolution:this.FieldRes,
            JointHints:[new DccJointAxisHint("DoorHinge",new(-0.5f,0f,0f),Vector3.UnitY,-90f,90f)]);

        this.MetricsPanel.Children.Clear();
        this.MetricsPanel.Children.Add(Ui.Line("cube","自動最適化レポート"));
        AddCard(this.MetricsPanel,"cube","自動 UV メッシュ",$"頂点 {Output.MeshWithAutoUv.Positions.Length:N0} / 三角形 {Output.MeshWithAutoUv.TriangleCount:N0}");
        AddCard(this.MetricsPanel,"layers","仮想ジオメトリ",$"クラスタ {Output.VirtualGeometry.Clusters.Count} 個 / プロキシ {Output.VirtualGeometry.ProxyIndices.Length/3:N0} 三角形");
        AddCard(this.MetricsPanel,"target","距離場（SDF）",$"解像度 {Output.DistanceField.Resolution}³ / 原点距離 {Output.DistanceField.Sample(Vector3.Zero):0.###} m");
        AddCard(this.MetricsPanel,"floor","固定小数点コライダー",$"ボックス {Output.Colliders.Count} 個（mm 精度）");
        AddCard(this.MetricsPanel,"sliders","固定小数点ジョイント",$"ヒンジ {Output.Joints.Count} 個（mdeg 精度）");

        this.RenderFieldSlice(Output,BoundsMin,BoundsMax);
        var ShapeName=this.ShapeKind switch{1=>"くり抜き",2=>"カプセル",_=>"滑らか合体"};
        this.SummaryText.Text=$"自動最適化完了 · 形状「{ShapeName}」/ 解像度 {this.FieldRes} / コライダー {Output.Colliders.Count} 個・クラスタ {Output.VirtualGeometry.Clusters.Count} 個";
        this.Notify(this.SummaryText.Text);
    }

    private static void AddCard(StackPanel Target,string Icon,string Title,string Detail){
        var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Spacing=2};
        Card.Children.Add(Ui.Line(Icon,Title));
        Card.Children.Add(new TextBlock{Text=Detail,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap});
        Target.Children.Add(Card);
    }

    private void RenderFieldSlice(DccAutoOptimizeOutput Output,Vector3 BoundsMin,Vector3 BoundsMax){
        const int Size=320;
        using var Bitmap=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var Canvas=new SKCanvas(Bitmap);
        var Pixels=Bitmap.GetPixelSpan();
        var Span=BoundsMax-BoundsMin;
        for(var Py=0;Py<Size;Py+=2){
            var Wy=BoundsMax.Y-(Py/(float)Size)*Span.Y;
            for(var Px=0;Px<Size;Px+=2){
                var Wx=BoundsMin.X+(Px/(float)Size)*Span.X;
                var D=Output.DistanceField.Sample(new Vector3(Wx,Wy,0f));
                byte R,G,B;
                if(D<=0f){
                    R=136;G=96;B=226;
                }else{
                    var Band=(byte)Math.Clamp(220-(int)(D*150f),20,120);
                    R=(byte)(Band/3);G=(byte)(Band/3+6);B=(byte)(Band/2+12);
                }
                for(var Dy=0;Dy<2&&Py+Dy<Size;Dy++){
                    for(var Dx=0;Dx<2&&Px+Dx<Size;Dx++){
                        var Off=((Py+Dy)*Size+(Px+Dx))*4;
                        Pixels[Off]=B;Pixels[Off+1]=G;Pixels[Off+2]=R;Pixels[Off+3]=255;
                    }
                }
            }
        }
        using var BoxPaint=new SKPaint{Color=new SKColor(112,232,162,150),StrokeWidth=1,Style=SKPaintStyle.Stroke};
        foreach(var Col in Output.Colliders.Take(64)){
            var MinX=Col.Min.X/1000f;
            var MaxX=Col.Max.X/1000f;
            var MinY=Col.Min.Y/1000f;
            var MaxY=Col.Max.Y/1000f;
            var X1=(MinX-BoundsMin.X)/Span.X*Size;
            var X2=(MaxX-BoundsMin.X)/Span.X*Size;
            var Y1=(BoundsMax.Y-MaxY)/Span.Y*Size;
            var Y2=(BoundsMax.Y-MinY)/Span.Y*Size;
            Canvas.DrawRect(X1,Y1,Math.Max(1,X2-X1),Math.Max(1,Y2-Y1),BoxPaint);
        }
        this.Preview.Source=StudioPage.ToBitmap(Bitmap);
    }
}
