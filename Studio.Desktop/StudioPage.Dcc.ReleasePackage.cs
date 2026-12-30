using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>
/// #6 AI 試遊連動「広報・リリース自動化」（トレイラー動画・ストアキービジュアル/サムネ・総合監査レポート）ワークスペース。
/// </summary>
internal sealed class DccReleasePackagePane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccReleasePackageRecipe,DccReleasePackageResult> GeneratePackage;

    private readonly TextBox TitleBox=new(){Text="AIGameEngine Adventure",PlaceholderText="ゲームタイトル"};
    private readonly TextBox TaglineBox=new(){Text="AI と創る次世代アクション RPG",PlaceholderText="キャッチコピー"};
    private readonly StackPanel AuditList=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private readonly DccReleasePackageRecipe Recipe=DccReleasePackageRecipe.CreateDefault("AIGameEngine Adventure");

    internal DccReleasePackagePane(
        Action<string> Notify,
        Func<DccReleasePackageRecipe,DccReleasePackageResult> GeneratePackage){
        this.Notify=Notify;
        this.GeneratePackage=GeneratePackage;
        AutomationProperties.SetName(this.TitleBox,"ゲームタイトル");
        AutomationProperties.SetName(this.TaglineBox,"キャッチコピー");

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        TopBar.Children.Add(this.TitleBox);
        TopBar.Children.Add(this.TaglineBox);
        TopBar.Children.Add(Ui.PrimaryButton("export","広報パッケージ＆監査を一括生成",this.RunPackager));

        var Controls=new StackPanel{Spacing=UiScale.Gap};
        Controls.Children.Add(Ui.Line("sliders","リリース品質基準"));
        Controls.Children.Add(MakeSlider("平均フレーム時間 (ms)",4.0,24.0,this.Recipe.SimulatedAvgFrameMs,V=>this.Recipe.SimulatedAvgFrameMs=(float)V));
        Controls.Children.Add(MakeSlider("AI 試遊クリア率 (%)",10,95,this.Recipe.DifficultyWinRate*100,V=>this.Recipe.DifficultyWinRate=(float)(V/100.0)));
        Controls.Children.Add(new TextBlock{
            Text="1クリックでハイライトトレイラー（PNG連番＋ステレオWAV＋マニフェスト）、16:9キービジュアル＆ストアサムネ PNG、性能/難易度/音響/世界観の総合監査 JSON を一括生成します。",
            Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap
        });

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(250)});
        var AuditScroll=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=this.AuditList};
        Body.Children.Add(AuditScroll);
        var Side=new ScrollViewer{Background=Ui.Brush("UiPanel"),Padding=new Thickness(8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Controls};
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
        this.SummaryText.Text="「広報パッケージ＆監査を一括生成」を押すとトレイラー・サムネ・監査レポートを出力します。";
    }

    private void RunPackager(){
        this.Recipe.GameTitle=string.IsNullOrWhiteSpace(this.TitleBox.Text)?"AIGameEngineTitle":this.TitleBox.Text.Trim();
        this.Recipe.TaglineJa=this.TaglineBox.Text.Trim();
        var Result=this.GeneratePackage(this.Recipe);

        this.AuditList.Children.Clear();
        this.AuditList.Children.Add(Ui.Line(Result.OverallReady?"ok":"error",$"総合リリース判定: {(Result.OverallReady?"公開 OK":"要確認あり")}",$"出力先: {Result.OutputDirectory}"));
        foreach(var Finding in Result.Findings){
            var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Spacing=2};
            Card.Children.Add(Ui.Line(Finding.Severity=="Ok"?"ok":"error",Finding.Category,Finding.Message));
            this.AuditList.Children.Add(Card);
        }
        var FilesCard=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(8,6),Spacing=2};
        FilesCard.Children.Add(Ui.Line("export","生成ファイル一覧",$"{Result.TrailerFrameCount} PNG + WAV + キービジュアル + サムネ + release-audit.json"));
        this.AuditList.Children.Add(FilesCard);

        this.SummaryText.Text=Result.Summary;
        this.Notify(Result.Summary);
    }

    private static StackPanel MakeSlider(string Label,double Min,double Max,double Value,Action<double> Changed){
        var Box=new StackPanel{Spacing=2};
        var Text=new TextBlock{Text=$"{Label}: {Value:0.#}",Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small};
        var S=new Slider{Minimum=Min,Maximum=Max,StepFrequency=(Max-Min)/20.0,Value=Value};
        AutomationProperties.SetName(S,Label);
        S.ValueChanged+=(_,A)=>{Text.Text=$"{Label}: {A.NewValue:0.#}";Changed(A.NewValue);};
        Box.Children.Add(Text);
        Box.Children.Add(S);
        return Box;
    }
}
