using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// クエスト、ボス、動線、カメラワーク、植物、アクセシビリティの画面。上の見出しで切り替える。
/// 中央に絵、右に設定、下に結果を出す。道具ごとの中身は、それぞれのファイルにある。
/// </summary>
internal sealed partial class DccNextGenSuitePane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccQuestGraphRecipe,bool,string> SaveQuest;
    private readonly Func<DccBossPatternRecipe,bool,string> SaveBoss;
    private readonly Func<DccLevelFlowRecipe,DccLevelFlowReport?,string> SaveFlow;
    private readonly Func<DccCinematicCameraRecipe,(DccSavedAssetResult Saved,string Where)> SaveCamera;
    private readonly Func<DccFoliageRecipe,bool,string> SaveFoliage;
    private readonly DccAccessibilityPane A11yPane;

    private readonly ToggleButton[] Tabs=new ToggleButton[6];
    private readonly Image CanvasImage=new(){Stretch=Stretch.Uniform};
    private readonly Border CanvasFrame=new(){Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1)};
    private readonly StackPanel SidePanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private int ActiveMode; // 0=Quest, 1=Boss, 2=NavFlow, 3=Camera, 4=Foliage, 5=A11y

    internal DccNextGenSuitePane(
        Action<string> Notify,
        Func<DccQuestGraphRecipe,bool,string> SaveQuest,
        Func<DccBossPatternRecipe,bool,string> SaveBoss,
        Func<DccLevelFlowRecipe,DccLevelFlowReport?,string> SaveFlow,
        Func<DccCinematicCameraRecipe,(DccSavedAssetResult Saved,string Where)> SaveCamera,
        Func<DccFoliageRecipe,bool,string> SaveFoliage,
        DccAccessibilityPane A11yPane){
        this.Notify=Notify;
        this.SaveQuest=SaveQuest;
        this.SaveBoss=SaveBoss;
        this.SaveFlow=SaveFlow;
        this.SaveCamera=SaveCamera;
        this.SaveFoliage=SaveFoliage;
        this.A11yPane=A11yPane;

        var Meta=new (string Icon,string Label)[]{
            ("flow",T("クエスト","Quest","Misión","任务","퀘스트")),
            ("target",T("ボス","Boss","Jefe","首领","보스")),
            ("floor",T("動線","Flow","Flujo","动线","동선")),
            ("video",T("カメラワーク","Camera work","Cámara","运镜","카메라워크")),
            ("spark",T("植物","Plants","Plantas","植物","식물")),
            ("eye",T("アクセシビリティ","Accessibility","Accesibilidad","无障碍","접근성"))
        };

        var TopBar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        for(var I=0;I<Meta.Length;I++){
            var Idx=I;
            var Btn=new ToggleButton();
            Ui.SetIcon(Btn,Meta[I].Icon);
            Ui.SetLabel(Btn,Meta[I].Label);
            AutomationProperties.SetName(Btn,Meta[I].Label);
            Btn.Click+=(_,_)=>this.SetMode(Idx);
            this.Tabs[I]=Btn;
            TopBar.Children.Add(Btn);
        }
        TopBar.Children.Add(Ui.PrimaryButton("save",T("Assets保存","Save to Assets","Guardar en Assets","保存到 Assets","Assets 저장"),this.SaveCurrent));

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(290)});
        this.CanvasFrame.Child=this.CanvasImage;
        Body.Children.Add(this.CanvasFrame);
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
        // 見やすさの画面は、ゲームのファイルを直す物で、保存する編集データが無い。専用の画面を重ねて出す。
        Grid.SetRow(A11yPane,1);
        Layout.Children.Add(A11yPane);
        var Footer=new Border{Background=Ui.Brush("UiPanel"),Padding=new Thickness(1),Child=this.SummaryText};
        Grid.SetRow(Footer,2);
        Layout.Children.Add(Footer);

        this.Content=Layout;
        this.SetMode(0);
    }

    internal void SetMode(int Mode){
        this.ActiveMode=Math.Clamp(Mode,0,5);
        for(var I=0;I<this.Tabs.Length;I++){this.Tabs[I].IsChecked=I==this.ActiveMode;}
        this.A11yPane.Visibility=this.ActiveMode==5?Visibility.Visible:Visibility.Collapsed;
        this.RebuildSideAndRender();
    }

    private void SaveCurrent(){
        switch(this.ActiveMode){
            case 0: this.SaveQuestRecipe(Place:false); return;
            case 1: this.SaveBossRecipe(Place:false); return;
            case 2: this.SaveFlowRecipe(); return;
            case 3: this.SaveCameraRecipe(); return;
            case 4: this.SaveFoliageRecipe(Place:false); return;
            default:
                this.SummaryText.Text=T("見やすさの検査に、保存する物はありません。「直し方の案を見る」から直すと、ゲームのファイルに書きます。","The accessibility check has nothing to save. Fixing via “See suggested fixes” writes to the game files.","La revisión de accesibilidad no tiene nada que guardar. Al corregir desde las propuestas se escribe en los archivos del juego.","无障碍检查没有要保存的内容。通过“查看修改方案”修改时会写入游戏文件。","보기 편함 검사에는 저장할 것이 없습니다. “고치는 안 보기”에서 고치면 게임 파일에 씁니다.");
                return;
        }
    }

    private void RebuildSideAndRender(){
        this.SidePanel.Children.Clear();
        switch(this.ActiveMode){
            case 0: this.BuildQuestUi(); break;
            case 1: this.BuildBossUi(); break;
            case 2: this.BuildFlowUi(); break;
            case 3: this.BuildCameraUi(); break;
            case 4: this.BuildFoliageUi(); break;
            default: this.SummaryText.Text=T("ゲームの実際の画面と操作を調べます。","Examines the game's actual screens and controls.","Revisa las pantallas y controles reales del juego.","检查游戏的实际画面和操作。","게임의 실제 화면과 조작을 조사합니다."); break;
        }
        this.RenderActive();
    }

    private void AddInfoCard(string Icon,string Title,string Detail){
        var Card=new StackPanel{Background=Ui.Brush("UiCell"),Padding=new Thickness(1),Spacing=UiScale.Gap};
        Card.Children.Add(Ui.Line(Icon,Title));
        Card.Children.Add(new TextBlock{Text=Detail,Foreground=Ui.Brush("UiSub"),FontSize=UiScale.Small,TextWrapping=TextWrapping.Wrap});
        this.SidePanel.Children.Add(Card);
    }

    private static Grid Make2ColButtons((string Label,Action OnClick) A,(string Label,Action OnClick) B){
        var G=new Grid{ColumnSpacing=UiScale.Gap};
        G.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        G.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var Ba=Ui.Button("spark",A.Label,A.OnClick);Ba.HorizontalAlignment=HorizontalAlignment.Stretch;
        var Bb=Ui.Button("spark",B.Label,B.OnClick);Bb.HorizontalAlignment=HorizontalAlignment.Stretch;
        Grid.SetColumn(Bb,1);
        G.Children.Add(Ba);G.Children.Add(Bb);
        return G;
    }
}
