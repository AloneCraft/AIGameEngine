using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls.Primitives;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>
/// 次世代 6 大 DCC ワークスペース統合ビュー（1:クエスト分岐 / 2:ボスAI弾幕 / 3:動線NavMesh / 4:シネマカメラ / 5:植生＆風揺れ / 6:アクセシビリティ監査）。
/// 上部の 6 モード切替タブで 1 画面内をシームレスに往復でき、各モード専用の Skia 視覚プレビュー・自動監査・Assets保存を提供する。
/// </summary>
internal sealed class DccNextGenSuitePane:UserControl{
    private readonly Action<string> Notify;
    private readonly Func<DccQuestGraphRecipe,DccSavedAssetResult> SaveQuest;
    private readonly Func<DccBossPatternRecipe,DccSavedAssetResult> SaveBoss;
    private readonly Func<DccLevelFlowRecipe,DccLevelFlowReport,DccSavedAssetResult> SaveFlow;
    private readonly Func<DccCinematicCameraRecipe,DccSavedAssetResult> SaveCamera;
    private readonly Func<DccFoliageRecipe,DccFoliageBuildResult,DccSavedAssetResult> SaveFoliage;
    private readonly Func<DccAccessibilityRecipe,DccAccessibilityReport,DccSavedAssetResult> SaveA11y;

    private readonly ToggleButton[] Tabs=new ToggleButton[6];
    private readonly Image CanvasImage=new(){Stretch=Stretch.Uniform};
    private readonly StackPanel SidePanel=new(){Spacing=UiScale.Gap};
    private readonly TextBlock SummaryText=new(){Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap};

    private int ActiveMode; // 0=Quest, 1=Boss, 2=NavFlow, 3=Camera, 4=Foliage, 5=A11y
    private DccQuestGraphRecipe QuestRecipe=DccQuestGraphRecipe.CreatePreset("main_quest");
    private DccBossPatternRecipe BossRecipe=DccBossPatternRecipe.CreatePreset("dragon_knight");
    private int BossPhaseIndex;
    private DccLevelFlowRecipe FlowRecipe=DccLevelFlowRecipe.CreateDefault("EmeraldStageFlow");
    private DccCinematicCameraRecipe CameraRecipe=DccCinematicCameraRecipe.CreatePreset("orbit");
    private DccFoliageRecipe FoliageRecipe=DccFoliageRecipe.CreatePreset("oak");
    private DccAccessibilityRecipe A11yRecipe=DccAccessibilityRecipe.CreateDefault("GameAccessibilityAudit");
    private DccColorBlindMode SimColorMode=DccColorBlindMode.Protanopia;

    internal DccNextGenSuitePane(
        Action<string> Notify,
        Func<DccQuestGraphRecipe,DccSavedAssetResult> SaveQuest,
        Func<DccBossPatternRecipe,DccSavedAssetResult> SaveBoss,
        Func<DccLevelFlowRecipe,DccLevelFlowReport,DccSavedAssetResult> SaveFlow,
        Func<DccCinematicCameraRecipe,DccSavedAssetResult> SaveCamera,
        Func<DccFoliageRecipe,DccFoliageBuildResult,DccSavedAssetResult> SaveFoliage,
        Func<DccAccessibilityRecipe,DccAccessibilityReport,DccSavedAssetResult> SaveA11y){
        this.Notify=Notify;
        this.SaveQuest=SaveQuest;
        this.SaveBoss=SaveBoss;
        this.SaveFlow=SaveFlow;
        this.SaveCamera=SaveCamera;
        this.SaveFoliage=SaveFoliage;
        this.SaveA11y=SaveA11y;

        var Meta=new (string Icon,string Label)[]{
            ("flow","1.クエスト分岐"),
            ("target","2.ボスAI弾幕"),
            ("floor","3.動線NavMesh"),
            ("video","4.シネマカメラ"),
            ("spark","5.植生＆風揺れ"),
            ("eye","6.アクセシビリティ")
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
        TopBar.Children.Add(Ui.PrimaryButton("save","Assets保存",this.SaveCurrent));

        var Body=new Grid{ColumnSpacing=UiScale.Gap};
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Body.ColumnDefinitions.Add(new(){Width=new GridLength(290)});
        Body.Children.Add(new Border{Background=Ui.Brush("UiVoid"),BorderBrush=Ui.Brush("UiHover"),BorderThickness=new Thickness(1),Child=this.CanvasImage});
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
        this.SetMode(0);
    }

    internal void SetMode(int Mode){
        this.ActiveMode=Math.Clamp(Mode,0,5);
        for(var I=0;I<this.Tabs.Length;I++){this.Tabs[I].IsChecked=I==this.ActiveMode;}
        this.RebuildSideAndRender();
    }

    private void SaveCurrent(){
        DccSavedAssetResult Saved=this.ActiveMode switch{
            0=>this.SaveQuest(this.QuestRecipe),
            1=>this.SaveBoss(this.BossRecipe),
            2=>this.SaveFlow(this.FlowRecipe,DccLevelFlowAnalyzer.Analyze(this.FlowRecipe)),
            3=>this.SaveCamera(this.CameraRecipe),
            4=>this.SaveFoliage(this.FoliageRecipe,DccFoliageGenerator.Generate(this.FoliageRecipe)),
            _=>this.SaveA11y(this.A11yRecipe,DccAccessibilityAuditor.Audit(this.A11yRecipe))
        };
        this.SummaryText.Text=$"保存完了 · {Saved.RelativePath}";
        this.Notify($"アセットを保存しました · {Saved.RelativePath}");
    }

    private void RebuildSideAndRender(){
        this.SidePanel.Children.Clear();
        switch(this.ActiveMode){
            case 0: this.BuildQuestUi(); this.RenderQuest(); break;
            case 1: this.BuildBossUi(); this.RenderBoss(); break;
            case 2: this.BuildFlowUi(); this.RenderFlow(); break;
            case 3: this.BuildCameraUi(); this.RenderCamera(); break;
            case 4: this.BuildFoliageUi(); this.RenderFoliage(); break;
            default: this.BuildA11yUi(); this.RenderA11y(); break;
        }
    }

    // ---- 1. クエスト分岐シナリオ ----
    private void BuildQuestUi(){
        this.SidePanel.Children.Add(Ui.Line("flow","クエスト・分岐シナリオ"));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("古代神殿",()=>{this.QuestRecipe=DccQuestGraphRecipe.CreatePreset("main_quest");this.RebuildSideAndRender();}),
            ("聖遺物の謎",()=>{this.QuestRecipe=DccQuestGraphRecipe.CreatePreset("branch_mystery");this.RebuildSideAndRender();})));
        var Audit=DccQuestGraphAnalyzer.Audit(this.QuestRecipe);
        this.AddInfoCard(Audit.Passed?"ok":"error","到達性・詰み・フラグ監査",Audit.Summary);
        foreach(var N in this.QuestRecipe.Nodes){
            var FlagInfo=string.IsNullOrWhiteSpace(N.SetFlag)?(string.IsNullOrWhiteSpace(N.RequiredFlag)?"":$"要:{N.RequiredFlag}"):$"設定:{N.SetFlag}";
            this.AddInfoCard("flow",N.Title,$"{N.Kind} {FlagInfo}");
        }
    }

    private void RenderQuest(){
        const int W=760,H=340;
        using var Bmp=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var C=new SKCanvas(Bmp);
        C.Clear(new SKColor(18,16,26));
        DrawGrid(C,W,H);

        var ById=this.QuestRecipe.Nodes.ToDictionary(static N=>N.Id,StringComparer.Ordinal);
        using var Wire=new SKPaint{Color=new SKColor(154,108,255,220),StrokeWidth=2.4f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        foreach(var E in this.QuestRecipe.Edges){
            if(!ById.TryGetValue(E.FromNodeId,out var A)||!ById.TryGetValue(E.ToNodeId,out var B)){continue;}
            using var Pb=new SKPathBuilder();
            var P0=new SKPoint(A.X+132,A.Y+30);
            var P1=new SKPoint(B.X,B.Y+30);
            var Mx=(P0.X+P1.X)*0.5f;
            Pb.MoveTo(P0);Pb.CubicTo(Mx,P0.Y,Mx,P1.Y,P1.X,P1.Y);
            using var Path=Pb.Detach();
            C.DrawPath(Path,Wire);
        }

        using var Font=StudioPage.MakeUiFont(12.5f);
        using var SubFont=StudioPage.MakeUiFont(10.5f);
        using var TextP=new SKPaint{Color=SKColors.White,IsAntialias=true};
        using var SubP=new SKPaint{Color=new SKColor(196,190,220),IsAntialias=true};
        using var CardP=new SKPaint{Color=new SKColor(32,28,46),IsAntialias=true};
        using var BorderP=new SKPaint{Color=new SKColor(138,104,238),StrokeWidth=1.5f,IsAntialias=true,Style=SKPaintStyle.Stroke};
        foreach(var N in this.QuestRecipe.Nodes){
            var HeadColor=N.Kind switch{
                DccQuestNodeKind.Start=>new SKColor(46,128,96),
                DccQuestNodeKind.Choice=>new SKColor(148,92,42),
                DccQuestNodeKind.Ending=>new SKColor(116,56,176),
                _=>new SKColor(68,54,126)
            };
            using var HeadP=new SKPaint{Color=HeadColor,IsAntialias=true};
            var Rect=new SKRect(N.X,N.Y,N.X+132,N.Y+60);
            C.DrawRoundRect(Rect,7,7,CardP);
            C.DrawRoundRect(new SKRect(N.X,N.Y,N.X+132,N.Y+22),7,7,HeadP);
            C.DrawRoundRect(Rect,7,7,BorderP);
            C.DrawText(N.Title,N.X+8,N.Y+15,SKTextAlign.Left,Font,TextP);
            C.DrawText(N.Kind.ToString(),N.X+8,N.Y+42,SKTextAlign.Left,SubFont,SubP);
        }
        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
        this.SummaryText.Text=DccQuestGraphAnalyzer.Audit(this.QuestRecipe).Summary;
    }

    // ---- 2. ボス・敵AI行動パターン＆弾幕 ----
    private void BuildBossUi(){
        this.SidePanel.Children.Add(Ui.Line("target","ボスAI・フェーズ＆弾幕"));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("竜騎士ボス",()=>{this.BossRecipe=DccBossPatternRecipe.CreatePreset("dragon_knight");this.BossPhaseIndex=0;this.RebuildSideAndRender();}),
            ("星屑弾幕魔女",()=>{this.BossRecipe=DccBossPatternRecipe.CreatePreset("bullet_witch");this.BossPhaseIndex=0;this.RebuildSideAndRender();})));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("フェーズ切替",()=>{this.BossPhaseIndex=(this.BossPhaseIndex+1)%Math.Max(1,this.BossRecipe.Phases.Count);this.RebuildSideAndRender();}),
            ("理不尽を自動補正",()=>{DccBossPatternEngine.AutoMakeFair(this.BossRecipe);this.RebuildSideAndRender();this.Notify("回避可能な予兆・硬直へ自動調整しました");})));
        var Audit=DccBossPatternEngine.AuditFairness(this.BossRecipe);
        this.AddInfoCard(Audit.IsFair?"ok":"error","公平性監査",Audit.Summary);
        if(this.BossRecipe.Phases.Count>0){
            var Phase=this.BossRecipe.Phases[this.BossPhaseIndex%this.BossRecipe.Phases.Count];
            foreach(var A in Phase.Actions){
                this.AddInfoCard("target",A.Name,$"{A.Kind} · 予兆 {A.TelegraphSeconds:0.00}s / 硬直 {A.RecoverySeconds:0.00}s / {A.ProjectileCount}発");
            }
        }
    }

    private void RenderBoss(){
        const int W=480,H=340;
        using var Bmp=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var C=new SKCanvas(Bmp);
        C.Clear(new SKColor(18,16,26));
        DrawGrid(C,W,H);

        var Cx=W*0.5f;var Cy=H*0.5f;
        using var RingP=new SKPaint{Color=new SKColor(80,68,116,120),StrokeWidth=1.2f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        C.DrawCircle(Cx,Cy,60,RingP);C.DrawCircle(Cx,Cy,120,RingP);
        using var BossP=new SKPaint{Color=new SKColor(236,86,112),IsAntialias=true};
        C.DrawCircle(Cx,Cy,14,BossP);

        if(this.BossRecipe.Phases.Count>0){
            var Phase=this.BossRecipe.Phases[this.BossPhaseIndex%this.BossRecipe.Phases.Count];
            var Act=Phase.Actions.LastOrDefault();
            if(Act!=null){
                using var BulletP=new SKPaint{Color=new SKColor(255,196,74),IsAntialias=true};
                foreach(var T in new[]{0.35f,0.75f,1.15f}){
                    foreach(var S in DccBossPatternEngine.SampleProjectiles(Act,T)){
                        C.DrawCircle(Cx+S.Position.X*14f,Cy+S.Position.Y*14f,5f,BulletP);
                    }
                }
            }
        }
        using var Font=StudioPage.MakeUiFont(12f);
        using var TextP=new SKPaint{Color=SKColors.White,IsAntialias=true};
        C.DrawText($"{this.BossRecipe.Name} · Phase {this.BossPhaseIndex+1}",12,22,SKTextAlign.Left,Font,TextP);
        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
        this.SummaryText.Text=DccBossPatternEngine.AuditFairness(this.BossRecipe).Summary;
    }

    // ---- 3. 動線(NavMesh)＆ヒートマップ ----
    private void BuildFlowUi(){
        this.SidePanel.Children.Add(Ui.Line("floor","動線(NavMesh)＆ヒートマップ"));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("シード変更",()=>{this.FlowRecipe.Seed+=17;this.RebuildSideAndRender();}),
            ("解像度 16/22",()=>{this.FlowRecipe.GridSize=this.FlowRecipe.GridSize==16?22:16;this.FlowRecipe.GoalX=this.FlowRecipe.GridSize-2;this.FlowRecipe.GoalZ=this.FlowRecipe.GridSize-2;this.RebuildSideAndRender();})));
        var Rep=DccLevelFlowAnalyzer.Analyze(this.FlowRecipe);
        this.AddInfoCard(Rep.GoalReachable?"ok":"error","NavMesh 解析結果",Rep.Summary);
        this.AddInfoCard("floor","固定小数点ウェイポイント",$"自動配置 {Rep.WaypointsMm.Count} 点 / リスポーン {Rep.RespawnPointsMm.Count} 点（mm 精度）");
    }

    private void RenderFlow(){
        var Rep=DccLevelFlowAnalyzer.Analyze(this.FlowRecipe);
        const int Size=340;
        var Cell=Size/(float)Rep.GridSize;
        using var Bmp=new SKBitmap(new SKImageInfo(Size,Size,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var C=new SKCanvas(Bmp);
        C.Clear(new SKColor(18,16,26));

        for(var Z=0;Z<Rep.GridSize;Z++){
            for(var X=0;X<Rep.GridSize;X++){
                var Idx=Z*Rep.GridSize+X;
                SKColor Col;
                if(!Rep.WalkableGrid[Idx]){
                    Col=new SKColor(42,36,56);
                }else{
                    var H=Rep.HeatmapGrid[Idx];
                    Col=new SKColor((byte)(38+H*210),(byte)(62+(1f-MathF.Abs(H-0.5f)*2f)*150),(byte)(110+(1f-H)*100));
                }
                using var P=new SKPaint{Color=Col};
                C.DrawRect(X*Cell,Z*Cell,Cell-1,Cell-1,P);
            }
        }
        using var PathP=new SKPaint{Color=SKColors.White,StrokeWidth=2.5f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        if(Rep.ShortestPath.Count>=2){
            using var Pb=new SKPathBuilder();
            Pb.MoveTo((Rep.ShortestPath[0].X+0.5f)*Cell,(Rep.ShortestPath[0].Z+0.5f)*Cell);
            for(var I=1;I<Rep.ShortestPath.Count;I++){
                Pb.LineTo((Rep.ShortestPath[I].X+0.5f)*Cell,(Rep.ShortestPath[I].Z+0.5f)*Cell);
            }
            using var Path=Pb.Detach();
            C.DrawPath(Path,PathP);
        }
        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
        this.SummaryText.Text=Rep.Summary;
    }

    // ---- 4. シネマティック・カメラ＆構図 ----
    private void BuildCameraUi(){
        this.SidePanel.Children.Add(Ui.Line("video","シネマカメラ＆三分割構図"));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("オービット",()=>{this.CameraRecipe=DccCinematicCameraRecipe.CreatePreset("orbit");this.RebuildSideAndRender();}),
            ("ボス仰角クレーン",()=>{this.CameraRecipe=DccCinematicCameraRecipe.CreatePreset("crane");this.RebuildSideAndRender();})));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("肩越し会話",()=>{this.CameraRecipe=DccCinematicCameraRecipe.CreatePreset("dialogue");this.RebuildSideAndRender();}),
            ("パノラマドリー",()=>{this.CameraRecipe=DccCinematicCameraRecipe.CreatePreset("dolly");this.RebuildSideAndRender();})));
        var Eval=DccCinematicCameraEngine.Evaluate(this.CameraRecipe);
        this.AddInfoCard(Eval.FramingPassed?"ok":"error","レンズ＆構図評価",Eval.Summary);
    }

    private void RenderCamera(){
        var Eval=DccCinematicCameraEngine.Evaluate(this.CameraRecipe);
        const int W=480,H=270;
        using var Bmp=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var C=new SKCanvas(Bmp);
        C.Clear(new SKColor(22,20,34));

        // 三分割構図ガイドライン
        using var GuideP=new SKPaint{Color=new SKColor(154,108,255,150),StrokeWidth=1.2f};
        C.DrawLine(W/3f,0,W/3f,H,GuideP);C.DrawLine(W*2f/3f,0,W*2f/3f,H,GuideP);
        C.DrawLine(0,H/3f,W,H/3f,GuideP);C.DrawLine(0,H*2f/3f,W,H*2f/3f,GuideP);

        // 被写体シルエット＆ボケ表現
        var Sx=this.CameraRecipe.SubjectScreenX*W;
        var Sy=this.CameraRecipe.SubjectScreenY*H;
        using var BokehP=new SKPaint{Color=new SKColor(96,214,255,(byte)(60+Eval.BokehBlurStrength*120)),IsAntialias=true};
        C.DrawCircle(W*0.18f,H*0.24f,12+Eval.BokehBlurStrength*22,BokehP);
        C.DrawCircle(W*0.82f,H*0.68f,10+Eval.BokehBlurStrength*18,BokehP);
        using var SubjP=new SKPaint{Color=new SKColor(255,212,102),IsAntialias=true};
        C.DrawCircle(Sx,Sy,18,SubjP);
        using var Font=StudioPage.MakeUiFont(12f);
        using var TextP=new SKPaint{Color=SKColors.White,IsAntialias=true};
        C.DrawText($"{this.CameraRecipe.FocalLengthMm:0}mm · F{this.CameraRecipe.ApertureFStop:0.0} · FOV {Eval.VerticalFovDegrees:0.0}°",12,22,SKTextAlign.Left,Font,TextP);

        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
        this.SummaryText.Text=Eval.Summary;
    }

    // ---- 5. プロシージャル植生・季節＆風揺れ ----
    private void BuildFoliageUi(){
        this.SidePanel.Children.Add(Ui.Line("spark","プロシージャル植生＆風揺れ"));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("オーク樹",()=>{this.FoliageRecipe=DccFoliageRecipe.CreatePreset("oak");this.RebuildSideAndRender();}),
            ("桜（春）",()=>{this.FoliageRecipe=DccFoliageRecipe.CreatePreset("sakura");this.RebuildSideAndRender();})));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("針葉樹（冬）",()=>{this.FoliageRecipe=DccFoliageRecipe.CreatePreset("pine");this.RebuildSideAndRender();}),
            ("季節切替",()=>{this.FoliageRecipe.Season=(DccSeasonKind)(((int)this.FoliageRecipe.Season+1)%4);this.RebuildSideAndRender();})));
        var Built=DccFoliageGenerator.Generate(this.FoliageRecipe);
        this.AddInfoCard("spark","植生生成レポート",Built.Summary);
    }

    private void RenderFoliage(){
        var Built=DccFoliageGenerator.Generate(this.FoliageRecipe);
        const int W=420,H=320;
        using var Bmp=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var C=new SKCanvas(Bmp);
        C.Clear(new SKColor(18,22,32));
        DrawGrid(C,W,H);

        var (Lr,Lg,Lb)=DccAiCommandService.ParseHexColor(Built.LeafColorHex);
        var (Tr,Tg,Tb)=DccAiCommandService.ParseHexColor(Built.TrunkColorHex);
        using var TrunkP=new SKPaint{Color=new SKColor(Tr,Tg,Tb),IsAntialias=true};
        using var LeafP=new SKPaint{Color=new SKColor(Lr,Lg,Lb,235),IsAntialias=true};
        var SwayPx=Built.MaxWindSwayMeters*38f;
        C.DrawRect(W*0.5f-14,H*0.48f,28,H*0.36f,TrunkP);
        for(var I=0;I<this.FoliageRecipe.BranchCount;I++){
            var Ang=MathF.Tau*I/Math.Max(1,this.FoliageRecipe.BranchCount);
            var Cx=W*0.5f+MathF.Cos(Ang)*48f+SwayPx;
            var Cy=H*0.42f+MathF.Sin(Ang)*28f;
            C.DrawCircle(Cx,Cy,36f,LeafP);
        }
        using var Font=StudioPage.MakeUiFont(12f);
        using var TextP=new SKPaint{Color=SKColors.White,IsAntialias=true};
        C.DrawText($"{this.FoliageRecipe.Kind} ({this.FoliageRecipe.Season}) · 風速 {this.FoliageRecipe.WindSpeedMps:0.0}m/s",12,22,SKTextAlign.Left,Font,TextP);

        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
        this.SummaryText.Text=Built.Summary;
    }

    // ---- 6. アクセシビリティ・色覚多様性＆光過敏監査 ----
    private void BuildA11yUi(){
        this.SidePanel.Children.Add(Ui.Line("eye","アクセシビリティ＆色覚監査"));
        this.SidePanel.Children.Add(Make2ColButtons(
            ("P/D/T型切替",()=>{this.SimColorMode=(DccColorBlindMode)(((int)this.SimColorMode+1)%4);this.RebuildSideAndRender();}),
            ("自動安全補正",()=>{DccAccessibilityAuditor.AutoRemediate(this.A11yRecipe);this.RebuildSideAndRender();this.Notify("WCAG AAA・色覚対応・点滅安全値へ自動補正しました");})));
        var Rep=DccAccessibilityAuditor.Audit(this.A11yRecipe);
        this.AddInfoCard(Rep.OverallPassed?"ok":"error","総合アクセシビリティ判定",Rep.Summary);
        foreach(var F in Rep.Findings){
            this.AddInfoCard(F.Severity=="Ok"?"ok":"error",F.Category,F.Message);
        }
    }

    private void RenderA11y(){
        var Rep=DccAccessibilityAuditor.Audit(this.A11yRecipe);
        const int W=480,H=270;
        using var Bmp=new SKBitmap(new SKImageInfo(W,H,SKColorType.Bgra8888,SKAlphaType.Premul));
        using var C=new SKCanvas(Bmp);
        var (Br,Bg,Bb)=DccAiCommandService.ParseHexColor(this.A11yRecipe.BackgroundHex);
        var (Fr,Fg,Fb)=DccAiCommandService.ParseHexColor(this.A11yRecipe.ForegroundTextHex);
        var (Ar,Ag,Ab)=DccAiCommandService.ParseHexColor(this.A11yRecipe.AllyIndicatorHex);
        var (Er,Eg,Eb)=DccAiCommandService.ParseHexColor(this.A11yRecipe.EnemyIndicatorHex);

        static SKColor SimColor(byte R,byte G,byte B,DccColorBlindMode M){
            var V=DccAccessibilityAuditor.SimulateColorBlind(new Vector3(R/255f,G/255f,B/255f),M);
            return new SKColor((byte)(V.X*255f),(byte)(V.Y*255f),(byte)(V.Z*255f));
        }

        C.Clear(SimColor(Br,Bg,Bb,this.SimColorMode));
        using var AllyP=new SKPaint{Color=SimColor(Ar,Ag,Ab,this.SimColorMode),IsAntialias=true};
        using var EnemyP=new SKPaint{Color=SimColor(Er,Eg,Eb,this.SimColorMode),IsAntialias=true};
        using var TextP=new SKPaint{Color=SimColor(Fr,Fg,Fb,this.SimColorMode),IsAntialias=true};
        using var Font=StudioPage.MakeUiFont(15f);

        C.DrawRoundRect(new SKRect(36,70,220,170),10,10,AllyP);
        C.DrawRoundRect(new SKRect(260,70,444,170),10,10,EnemyP);
        C.DrawText($"色覚シミュレーション: {this.SimColorMode}",24,36,SKTextAlign.Left,Font,TextP);
        C.DrawText("味方インジケータ",64,126,SKTextAlign.Left,Font,TextP);
        C.DrawText("敵インジケータ",296,126,SKTextAlign.Left,Font,TextP);
        C.DrawText($"WCAG コントラスト {Rep.TextContrastRatio:0.0}:1 / 点滅 {this.A11yRecipe.MaxFlashFrequencyHz:0.0}Hz",24,225,SKTextAlign.Left,Font,TextP);

        this.CanvasImage.Source=StudioPage.ToBitmap(Bmp);
        this.SummaryText.Text=Rep.Summary;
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

    private static void DrawGrid(SKCanvas C,int W,int H){
        using var P=new SKPaint{Color=new SKColor(34,31,46),StrokeWidth=1};
        for(var X=0;X<W;X+=28){C.DrawLine(X,0,X,H,P);}
        for(var Y=0;Y<H;Y+=28){C.DrawLine(0,Y,W,Y,P);}
    }
}
