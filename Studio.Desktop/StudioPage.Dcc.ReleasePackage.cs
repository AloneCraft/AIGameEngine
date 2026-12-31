using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AIGameEngine.Studio;

/// <summary>
/// #6 広報・リリース自動化＋#4 ゲームバランス・難易度カーブ＆100戦模擬バトルワークスペース。
/// </summary>
internal sealed class DccReleasePackagePane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccReleasePackageRecipe,DccReleasePackageResult> GeneratePackage;
    private readonly Func<DccBalanceRecipe,DccBattleSimulationReport,DccSavedAssetResult>? SaveBalance;

    private readonly ToggleButton ReleaseTab=new(),BalanceTab=new();
    private readonly TextBox TitleBox=new(){Text="AIGameEngine Adventure",PlaceholderText="ゲームタイトル"};
    private readonly TextBox TaglineBox=new(){Text="AI と創る次世代アクション RPG",PlaceholderText="キャッチコピー"};
    private readonly StackPanel MainList=new(){Spacing=UiScale.Gap};
    private readonly StackPanel SidePanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private readonly DccReleasePackageRecipe Recipe=DccReleasePackageRecipe.CreateDefault("AIGameEngine Adventure");
    private DccBalanceRecipe BalanceRecipe=DccBalanceRecipe.CreatePreset("standard");
    private DccBattleSimulationReport? LastBalanceReport;
    private int TestLevel=5;
    private bool BalanceMode;

    internal DccReleasePackagePane(
        Action<string> Notify,
        Func<DccReleasePackageRecipe,DccReleasePackageResult> GeneratePackage,
        Func<DccBalanceRecipe,DccBattleSimulationReport,DccSavedAssetResult>? SaveBalance=null){
        this.Notify=Notify;
        this.GeneratePackage=GeneratePackage;
        this.SaveBalance=SaveBalance;
        AutomationProperties.SetName(this.TitleBox,"ゲームタイトル");
        AutomationProperties.SetName(this.TaglineBox,"キャッチコピー");

        Ui.SetIcon(this.ReleaseTab,"export");Ui.SetLabel(this.ReleaseTab,"広報＆監査");
        AutomationProperties.SetName(this.ReleaseTab,"広報＆監査");
        this.ReleaseTab.Click+=(_,_)=>this.SetBalanceMode(false);

        Ui.SetIcon(this.BalanceTab,"sliders");Ui.SetLabel(this.BalanceTab,"バランス＆模擬バトル");
        AutomationProperties.SetName(this.BalanceTab,"バランス＆模擬バトル");
        this.BalanceTab.Click+=(_,_)=>this.SetBalanceMode(true);

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.ReleaseTab);
        TopBar.Children.Add(this.BalanceTab);
        TopBar.Children.Add(this.TitleBox);
        TopBar.Children.Add(this.TaglineBox);
        TopBar.Children.Add(Ui.PrimaryButton("export","広報パッケージ＆監査を一括生成",this.RunPackager));

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(270)});
        var AuditScroll=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.MainList};
        Body.Children.Add(AuditScroll);
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.SidePanel};
        Grid.SetColumn(Side,1);
        Body.Children.Add(Side);

        var Layout=new Grid{RowSpacing=UiScale.Gap,Background=Ui.Brush("UiVoid")};
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Layout.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Layout.Children.Add(new Border{
            Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),
            Child=new ScrollViewer{Content=TopBar,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled}
        });
        Grid.SetRow(Body,1);
        Layout.Children.Add(Body);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SetBalanceMode(false);
    }

    internal void SetBalanceMode(bool Enabled){
        this.BalanceMode=Enabled;
        this.ReleaseTab.IsChecked=!Enabled;
        this.BalanceTab.IsChecked=Enabled;
        this.RebuildSidePanel();
        if(Enabled){
            this.RunBalanceSim(AutoTune:false);
        }else{
            this.SummaryText.Text="「広報パッケージ＆監査を一括生成」を押すとトレイラー・サムネ・監査レポートを出力します。";
        }
    }

    private void RebuildSidePanel(){
        this.SidePanel.Children.Clear();
        if(this.BalanceMode){
            this.SidePanel.Children.Add(Ui.Line("sliders","難易度・模擬バトル設定"));
            var Presets=new Grid{ColumnSpacing=UiScale.Gap};
            Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            Presets.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            void AddDiffBtn(string Label,string Key,int Col){
                var B=Ui.Button("spark",Label,()=>{this.BalanceRecipe=DccBalanceRecipe.CreatePreset(Key);this.RunBalanceSim(false);});
                B.HorizontalAlignment=HorizontalAlignment.Stretch;
                Grid.SetColumn(B,Col);
                Presets.Children.Add(B);
            }
            AddDiffBtn("易","casual",0);
            AddDiffBtn("標準","standard",1);
            AddDiffBtn("高難度","hardcore",2);
            this.SidePanel.Children.Add(Presets);
            this.SidePanel.Children.Add(MakeSlider("検証レベル (Lv)",1,20,this.TestLevel,V=>{this.TestLevel=(int)Math.Round(V);this.RunBalanceSim(false);}));
            this.SidePanel.Children.Add(Ui.Button("run","100戦シミュレート実行",()=>this.RunBalanceSim(false)));
            this.SidePanel.Children.Add(Ui.Button("spark","適正帯へ自動バランス調整",()=>this.RunBalanceSim(true)));
            this.SidePanel.Children.Add(Ui.PrimaryButton("save","バランスDataAsset保存",()=>{
                var Rep=this.LastBalanceReport??DccBalanceSimulator.SimulateBattles(this.BalanceRecipe,this.TestLevel,100,42);
                if(this.SaveBalance is { } Save){
                    var Saved=Save(this.BalanceRecipe,Rep);
                    this.SummaryText.Text=$"バランス設定保存完了 · {Saved.RelativePath}";
                    this.Notify($"ゲームバランスを保存しました · {Saved.RelativePath}");
                }
            }));
            return;
        }
        this.SidePanel.Children.Add(Ui.Line("sliders","リリース品質基準"));
        this.SidePanel.Children.Add(MakeSlider("平均フレーム時間 (ms)",4.0,24.0,this.Recipe.SimulatedAvgFrameMs,V=>this.Recipe.SimulatedAvgFrameMs=(float)V));
        this.SidePanel.Children.Add(MakeSlider("AI 試遊クリア率 (%)",10,95,this.Recipe.DifficultyWinRate*100,V=>this.Recipe.DifficultyWinRate=(float)(V/100.0)));
        this.SidePanel.Children.Add(new TextBlock{
            Text="1クリックでハイライトトレイラー（PNG連番＋ステレオWAV＋マニフェスト）、16:9キービジュアル＆ストアサムネ PNG、性能/難易度/音響/世界観の総合監査 JSON を一括生成します。",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });
    }

    private void RunBalanceSim(bool AutoTune){
        var Report=AutoTune
            ?DccBalanceSimulator.AutoTune(this.BalanceRecipe,this.TestLevel)
            :DccBalanceSimulator.SimulateBattles(this.BalanceRecipe,this.TestLevel,100,42);
        this.LastBalanceReport=Report;
        this.Recipe.DifficultyWinRate=Report.WinRate; // リリース監査へ自動連携

        this.MainList.Children.Clear();
        this.MainList.Children.Add(Ui.Line(Report.IsBalanced?"ok":"error",$"100戦模擬バトル結果（{this.BalanceRecipe.Difficulty} / Lv.{Report.TestLevel}）",Report.IsBalanced?"適正バランス":"要調整"));
        var StatCard=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
        StatCard.Children.Add(Ui.Line("target",$"勝率 {Report.WinRate*100f:0.#}% ({Report.Wins}/{Report.BattleCount}勝)",$"平均討伐 {Report.AverageKillSeconds:0.0}秒"));
        StatCard.Children.Add(new TextBlock{
            Text=$"勝利時平均残HP {Report.AverageRemainingHpRatio*100f:0.#}% · レアドロップ期待値 {Report.ExpectedRareDropsPer100:0.#}/100戦（リリース監査へ自動連動済み）",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });
        this.MainList.Children.Add(StatCard);

        this.MainList.Children.Add(Ui.Line("sliders","成長カーブ抜粋 (Lv.1 / 5 / 10 / 15 / 20)"));
        foreach(var Lv in new[]{1,5,10,15,20}){
            if(Lv>Report.Curves.Count){continue;}
            var C=Report.Curves[Lv-1];
            var Row=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1)};
            Row.Children.Add(Ui.Line("run",$"Lv.{C.Level}",$"自 HP:{C.PlayerHp:0} ATK:{C.PlayerAttack:0} / 敵 HP:{C.EnemyHp:0} ATK:{C.EnemyAttack:0} / EXP:{C.RequiredExp}"));
            this.MainList.Children.Add(Row);
        }
        this.SummaryText.Text=Report.Summary;
        this.Notify(Report.Summary);
    }

    private void RunPackager(){
        this.Recipe.GameTitle=string.IsNullOrWhiteSpace(this.TitleBox.Text)?"AIGameEngineTitle":this.TitleBox.Text.Trim();
        this.Recipe.TaglineJa=this.TaglineBox.Text.Trim();
        var Result=this.GeneratePackage(this.Recipe);

        this.MainList.Children.Clear();
        this.MainList.Children.Add(Ui.Line(Result.OverallReady?"ok":"error",$"総合リリース判定: {(Result.OverallReady?"公開 OK":"要確認あり")}",$"出力先: {Result.OutputDirectory}"));
        foreach(var Finding in Result.Findings){
            var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
            Card.Children.Add(Ui.Line(Finding.Severity=="Ok"?"ok":"error",Finding.Category,Finding.Message));
            this.MainList.Children.Add(Card);
        }
        var FilesCard=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
        FilesCard.Children.Add(Ui.Line("export","生成ファイル一覧",$"{Result.TrailerFrameCount} PNG + WAV + キービジュアル + サムネ + release-audit.json"));
        this.MainList.Children.Add(FilesCard);

        this.SummaryText.Text=Result.Summary;
        this.Notify(Result.Summary);
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=UiScale.Gap};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.#}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var S=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/20.0,Value=Value};
        AutomationProperties.SetName(S,Label);
        S.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.#}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(S);
        return Box;
    }
}
