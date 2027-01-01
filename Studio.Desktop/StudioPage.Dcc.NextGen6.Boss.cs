using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using SkiaSharp;

namespace AIGameEngine.Studio;

/// <summary>ボスの画面。体力の段階と技の数値を決め、走って避けられるかを確かめる。</summary>
internal sealed partial class DccNextGenSuitePane{
    private static readonly string[] AttackNames=["剣のなぎ払い","弾を輪に撃つ","弾をうずまきに撃つ","レーザーを振る","跳んで落ちる"];
    private DccBossPatternRecipe BossRecipe=DccBossPatternRecipe.CreatePreset("dragon_knight","ボス");
    private DccBossFairnessReport BossAudit=null!;
    private string BossKept="";
    private int BossPhaseIndex;
    private int BossActionIndex;
    private float BossTime;
    private DccFieldGrid? BossFields;
    private Slider? BossClock;
    private readonly StackPanel BossReport=new(){Spacing=UiScale.Gap};
    private DccRecipeBar? BossBar;

    private void ShowBoss(DccBossPatternRecipe Recipe){
        this.BossRecipe=Recipe;
        this.BossKept=Recipe.ToJson();
        (this.BossPhaseIndex,this.BossActionIndex,this.BossTime)=(0,0,0f);
        this.BossFields=null;
        this.RebuildSideAndRender();
    }

    private void SaveBossRecipe(bool Place){
        this.BossFields?.Commit();
        this.BossBar?.Save(Name=>{
            this.BossRecipe.Name=Name;
            var Text=this.SaveBoss(this.BossRecipe,Place);
            this.BossKept=this.BossRecipe.ToJson();
            this.SayCamera(Text);
        });
    }

    private void BossChanged(bool Rebuild=false){
        this.BossBar?.MarkChanged();
        if(Rebuild){
            this.RebuildSideAndRender();
            return;
        }
        this.CheckBoss();
        this.RenderBoss();
    }

    private void BuildBossUi(){
        this.SidePanel.Children.Add(Ui.Line("target","ボス"));
        if(this.BossBar!=null){this.SidePanel.Children.Add(this.BossBar);}
        Button Sample(string Label,string Preset)=>SampleButton(Label,Made=>this.Swap(Made,this.BossRecipe.ToJson()!=this.BossKept,()=>{
            this.BossBar?.MarkChanged();
            this.ShowBoss(DccBossPatternRecipe.CreatePreset(Preset,this.BossRecipe.Name));
        }));
        this.SidePanel.Children.Add(DccPaneParts.Pairs(Sample("見本: 竜騎士","dragon_knight"),Sample("見本: 弾幕の魔女","bullet_witch")));
        this.SidePanel.Children.Add(Card(this.BossReport));
        this.SidePanel.Children.Add(Ui.Button("spark","避けられる値に直す",()=>{
            this.BossFields?.Commit();
            var Count=DccBossPatternEngine.AutoMakeFair(this.BossRecipe);
            if(Count>0){this.BossChanged(Rebuild:true);}
            this.SayCamera($"{Count} か所の値を直しました · {this.BossAudit.Summary}");
        }));

        var Fields=this.BossFields=new();
        this.BossPhaseIndex=Math.Clamp(this.BossPhaseIndex,0,this.BossRecipe.Phases.Count-1);
        var Phase=this.BossRecipe.Phases[this.BossPhaseIndex];
        Fields.Wide(Ui.Line("flow","体力の段階"));
        Fields.Choice("段階",[..this.BossRecipe.Phases.Select(static (Entry,At)=>$"{At+1}. {Entry.Name}")],this.BossPhaseIndex,At=>{
            if(At==this.BossPhaseIndex){return;}
            Fields.Commit();
            (this.BossPhaseIndex,this.BossActionIndex,this.BossTime)=(At,0,0f);
            this.RebuildSideAndRender();
        },"直す段階");
        Fields.Wide(DccPaneParts.Pairs(
            Ui.Button("plus","段階を足す",()=>{
                Fields.Commit();
                this.BossRecipe.Phases.Insert(this.BossPhaseIndex+1,new(){Name=$"段階 {this.BossRecipe.Phases.Count+1}",HpThresholdRatio=Phase.HpThresholdRatio*0.5f,SpeedMultiplier=Phase.SpeedMultiplier,Actions=[NewAttack()]});
                (this.BossPhaseIndex,this.BossActionIndex,this.BossTime)=(this.BossPhaseIndex+1,0,0f);
                this.BossChanged(Rebuild:true);
            }),
            Ui.Button("trash","この段階を消す",()=>{
                if(this.BossRecipe.Phases.Count==1){
                    this.SayCamera("段階は 1 つ以上要ります。");
                    return;
                }
                this.BossRecipe.Phases.RemoveAt(this.BossPhaseIndex);
                (this.BossActionIndex,this.BossTime)=(0,0f);
                this.BossChanged(Rebuild:true);
            })));
        Fields.Text("段階の名前",Phase.Name,Next=>{Phase.Name=Next;this.BossChanged(Rebuild:true);},"この段階の名前");
        Fields.Number("体力の割合",Phase.HpThresholdRatio,0,1,0.05,Next=>{Phase.HpThresholdRatio=Next;this.BossChanged();},"残りの体力の割合がこれ以下になると、この段階に入る。初めの段階は 1");
        Fields.Number("速さ（倍）",Phase.SpeedMultiplier,0.1,10,0.05,Next=>{Phase.SpeedMultiplier=Next;this.BossChanged();},"予備動作と隙の速さ。2 なら半分の時間になる");
        this.BuildBossAttack(Fields,Phase);
        Fields.Wide(Ui.Line("gear","ボス全体"));
        var Shown=this.BossRecipe;
        Fields.Number("体力",Shown.MaxHealth,1,10_000_000,50,Next=>{Shown.MaxHealth=Next;this.BossChanged();},"初めの体力");
        Fields.Number("気づく距離（m）",Shown.SightMeters,0,500,1,Next=>{Shown.SightMeters=Next;this.BossChanged();},"この距離に入った相手と戦い始める");
        Fields.Number("歩く速さ（m/s）",Shown.WalkMetersPerSecond,0,30,0.5,Next=>{Shown.WalkMetersPerSecond=Next;this.BossChanged();},"技が届かないときに近づく速さ。0 なら動かない");
        Fields.Wide(Ui.Line("target","避けられるかを調べる条件"));
        Fields.Number("気づくまで（秒）",Shown.PlayerDodgeWindowSeconds,0,2,0.02,Next=>{Shown.PlayerDodgeWindowSeconds=Next;this.BossChanged();},"遊ぶ人が予備動作に気づいて、走り出すまでの時間");
        Fields.Number("走る速さ（m/s）",Shown.PlayerSpeedMetersPerSecond,0.5,50,0.5,Next=>{Shown.PlayerSpeedMetersPerSecond=Next;this.BossChanged();},"遊ぶ人の速さ。標準のキャラクターは 6");
        this.SidePanel.Children.Add(Fields);
        this.SidePanel.Children.Add(Ui.PrimaryButton("save","保存してシーンに置く",()=>this.SaveBossRecipe(Place:true)));
        this.CheckBoss();
    }

    private static DccBossAttackAction NewAttack()=>new(){Name="新しい技",TelegraphSeconds=0.9f,RangeMeters=3f,ProjectileCount=0,ProjectileSpeed=0f};

    private void BuildBossAttack(DccFieldGrid Fields,DccBossPhase Phase){
        Fields.Wide(Ui.Line("edit","技（上から順に出す）"));
        void Add(){
            Fields.Commit();
            Phase.Actions.Add(NewAttack());
            (this.BossActionIndex,this.BossTime)=(Phase.Actions.Count-1,0f);
            this.BossChanged(Rebuild:true);
        }
        this.BossActionIndex=Math.Clamp(this.BossActionIndex,0,Math.Max(0,Phase.Actions.Count-1));
        this.BossClock=null;
        if(Phase.Actions.Count==0){
            Fields.Wide(Ui.Button("plus","技を足す",Add));
            return;
        }
        var Shown=Phase.Actions[this.BossActionIndex];
        Fields.Choice("技",[..Phase.Actions.Select(static (Entry,At)=>$"{At+1}. {Entry.Name}")],this.BossActionIndex,At=>{
            if(At==this.BossActionIndex){return;}
            Fields.Commit();
            (this.BossActionIndex,this.BossTime)=(At,0f);
            this.RebuildSideAndRender();
        },"直す技");
        Fields.Wide(DccPaneParts.Pairs(
            Ui.Button("plus","技を足す",Add),
            Ui.Button("trash","この技を消す",()=>{
                Phase.Actions.Remove(Shown);
                this.BossTime=0f;
                this.BossChanged(Rebuild:true);
            }),
            Ui.Button("up","順を上げる",()=>{
                if(this.BossActionIndex==0){return;}
                Fields.Commit();
                Phase.Actions.Reverse(this.BossActionIndex-1,2);
                this.BossActionIndex--;
                this.BossChanged(Rebuild:true);
            })));
        void Number(string Label,float Value,double Least,double Most,double Step,Action<float> Put,string Help)=>Fields.Number(Label,Value,Least,Most,Step,Next=>{Put(Next);this.BossChanged();},Help);
        Fields.Text("技の名前",Shown.Name,Next=>{Shown.Name=Next;this.BossChanged(Rebuild:true);},"合図で知らせるときの名前にもなる");
        Fields.Choice("技の種類",AttackNames,(int)Shown.Kind,At=>{
            if((int)Shown.Kind==At){return;}
            Fields.Commit();
            Shown.Kind=(DccBossAttackKind)At;
            // 弾のない技から替えたとき、何も飛ばない技にしない。
            if(Shown.Kind is DccBossAttackKind.RadialBarrage or DccBossAttackKind.SpiralBarrage){
                if(Shown.ProjectileCount==0){Shown.ProjectileCount=12;}
                if(Shown.ProjectileSpeed<=0f){Shown.ProjectileSpeed=7f;}
            }
            this.BossTime=0f;
            this.BossChanged(Rebuild:true);
        },"当たる所の形");
        Number("予備動作（秒）",Shown.TelegraphSeconds,0,20,0.05,Next=>Shown.TelegraphSeconds=Next,"技を出す前の、構えている時間");
        Number("当たる時間（秒）",Shown.ActiveSeconds,0.02,60,0.05,Next=>Shown.ActiveSeconds=Next,"剣やレーザーが当たる時間。うずまきでは、弾を撃ち続ける時間");
        Number("隙（秒）",Shown.RecoverySeconds,0,60,0.05,Next=>Shown.RecoverySeconds=Next,"技の後、動かない時間");
        Number("威力",Shown.Damage,0,1_000_000,1,Next=>Shown.Damage=Next,"当たったときに、合図で知らせる数");
        Number("届く距離（m）",Shown.RangeMeters,0.1,200,0.5,Next=>Shown.RangeMeters=Next,"跳んで落ちる技では、落ちた所から危ない円の半径");
        if(Shown.Kind is DccBossAttackKind.MeleeArc or DccBossAttackKind.LaserSweep){Number("角度（度）",Shown.ArcDegrees,1,360,5,Next=>Shown.ArcDegrees=Next,"剣やレーザーが通る、正面を真ん中にした角度");}
        if(Shown.Kind is not(DccBossAttackKind.MeleeArc or DccBossAttackKind.LaserSweep)){
            Number("弾の数",Shown.ProjectileCount,0,500,1,Next=>Shown.ProjectileCount=(int)Next,"跳んで落ちる技では、落ちた所から出る弾。0 なら出ない");
            Number("弾の速さ（m/s）",Shown.ProjectileSpeed,0,100,0.5,Next=>Shown.ProjectileSpeed=Next,"弾の飛ぶ速さ");
        }
        Number("間合い 近く（m）",Shown.NearMeters,0,200,0.5,Next=>Shown.NearMeters=Next,"相手がこれより近いときは、この技を出さない");
        Number("間合い 遠く（m）",Shown.FarMeters,0,200,0.5,Next=>Shown.FarMeters=Next,"相手がこれより遠いときは、この技を出さない");
        this.SidePanel.Children.Add(DccPaneParts.Slider("絵の時刻（秒）",0,Math.Max(0.1,TotalSeconds(Phase,Shown)),this.BossTime,Next=>{this.BossTime=(float)Next;this.RenderBoss();},out this.BossClock));
    }

    private static double TotalSeconds(DccBossPhase Phase,DccBossAttackAction Action)=>
        (Action.TelegraphSeconds+Action.RecoverySeconds)/DccBossPatternEngine.SpeedOf(Phase)+DccBossPatternEngine.HitSeconds(Action);

    private void CheckBoss(){
        this.BossAudit=DccBossPatternEngine.AuditFairness(this.BossRecipe);
        this.SummaryText.Text=this.BossAudit.Summary;
        this.BossReport.Children.Clear();
        var Icon="error";
        if(this.BossAudit.IsFair){Icon="ok";}
        this.BossReport.Children.Add(Ui.Line(Icon,"避けられるかの計算"));
        this.BossReport.Children.Add(DccPaneParts.Note(this.BossAudit.Summary));
        foreach(var Issue in this.BossAudit.Issues){
            var Where=Issue.PhaseName;
            if(Issue.ActionName.Length>0){Where+=" / "+Issue.ActionName;}
            this.BossReport.Children.Add(DccPaneParts.Note($"{Where}: {Issue.Reason}"));
        }
        var Phase=this.BossRecipe.Phases[this.BossPhaseIndex];
        if(this.BossClock!=null&&this.BossActionIndex<Phase.Actions.Count){this.BossClock.Maximum=Math.Max(0.1,TotalSeconds(Phase,Phase.Actions[this.BossActionIndex]));}
    }

    /// <summary>上から見た図。上がボスの正面で、予備動作、当たり、隙のうち、選んだ時刻の様子を描く。</summary>
    private void RenderBoss()=>this.Paint((C,Wide,High)=>{
        using var Font=StudioPage.MakeUiFont(12f);
        using var White=new SKPaint{Color=SKColors.White,IsAntialias=true};
        using var Ring=new SKPaint{Color=new SKColor(80,70,110),StrokeWidth=1f,Style=SKPaintStyle.Stroke,IsAntialias=true};
        using var Fill=new SKPaint{IsAntialias=true};
        var Phase=this.BossRecipe.Phases[this.BossPhaseIndex];
        if(this.BossActionIndex>=Phase.Actions.Count){
            C.DrawText("この段階には技がありません",12,22,SKTextAlign.Left,Font,White);
            return;
        }
        var Action=Phase.Actions[this.BossActionIndex];
        var Verdict=this.BossAudit.Verdicts[this.BossRecipe.Phases.Take(this.BossPhaseIndex).Sum(static Entry=>Entry.Actions.Count)+this.BossActionIndex];
        var Aim=new Vector2(0f,Verdict.StartMeters);
        var Origin=DccBossPatternEngine.OriginOf(Action,Aim);
        var Reach=Math.Max(DccBossPatternEngine.HasShots(Action)?DccBossPatternEngine.ShotReach(Action):0f,Action.RangeMeters);
        const float Bottom=58f;
        var View=Math.Max(Origin.Length()+Reach,Aim.Length())+1.5f;
        var Scale=Math.Min(Wide*0.5f,(High-Bottom)*0.5f)/View;
        SKPoint At(Vector2 Place)=>new(Wide*0.5f+Place.X*Scale,(High-Bottom)*0.5f-Place.Y*Scale);
        for(var Meters=5f;Meters<View;Meters+=5f){
            C.DrawCircle(At(default),Meters*Scale,Ring);
            C.DrawText($"{Meters:0}m",At(new(0,-Meters)).X+3,At(new(0,-Meters)).Y-3,SKTextAlign.Left,Font,Ring);
        }

        var Speed=DccBossPatternEngine.SpeedOf(Phase);
        var (Ready,Hit,Rest)=(Action.TelegraphSeconds/Speed,DccBossPatternEngine.HitSeconds(Action),Action.RecoverySeconds/Speed);
        var Since=this.BossTime-Ready;
        var IsHitting=Since>=0f&&Since<=Hit;
        // 予備動作の間は危ない範囲を薄く、当たる間は今当たる所を濃く塗る。
        Fill.Color=new(255,120,90,50);
        if(IsHitting&&Since<=Action.ActiveSeconds){Fill.Color=new(255,90,80,150);}
        if(Since<=Action.ActiveSeconds){
            switch(Action.Kind){
                case DccBossAttackKind.JumpSlam: C.DrawCircle(At(Aim),Action.RangeMeters*Scale,Fill); break;
                case DccBossAttackKind.LaserSweep when IsHitting:{
                    var Angle=DccBossPatternEngine.BeamAngle(Action,Since);
                    using var Beam=new SKPaint{Color=Fill.Color,StrokeWidth=DccBossPatternEngine.BeamHalfWidth*2f*Scale,IsAntialias=true};
                    C.DrawLine(At(default),At(new Vector2(MathF.Sin(Angle),MathF.Cos(Angle))*Action.RangeMeters),Beam);
                    break;
                }
                case DccBossAttackKind.MeleeArc or DccBossAttackKind.LaserSweep:{
                    var Middle=At(default);
                    var Far=Action.RangeMeters*Scale;
                    C.DrawArc(new(Middle.X-Far,Middle.Y-Far,Middle.X+Far,Middle.Y+Far),-90f-Action.ArcDegrees*0.5f,Action.ArcDegrees,true,Fill);
                    break;
                }
                default: break;
            }
        }
        Fill.Color=new(255,196,74);
        foreach(var Shot in DccBossPatternEngine.SampleProjectiles(Action,Since,Origin)){C.DrawCircle(At(Shot.Position),Shot.Radius*Scale,Fill);}
        Fill.Color=new(236,86,112);
        var Boss=default(Vector2);
        if(Action.Kind==DccBossAttackKind.JumpSlam&&Since>=0f){Boss=Aim;}
        C.DrawCircle(At(Boss),DccBossPatternEngine.BossRadius*Scale,Fill);
        // 近いと重なるので、ボスの名前は左、相手の名前は右に書く。
        C.DrawText("ボス",At(Boss).X-DccBossPatternEngine.BossRadius*Scale-4,At(Boss).Y+5,SKTextAlign.Right,Font,White);
        Fill.Color=new(112,214,255);
        C.DrawCircle(At(Aim),DccBossPatternEngine.PlayerRadius*Scale,Fill);
        C.DrawText("相手（技の始めの場所）",At(Aim).X+DccBossPatternEngine.PlayerRadius*Scale+4,At(Aim).Y+5,SKTextAlign.Left,Font,White);

        var Answer="走って避けられます";
        if(!Verdict.Avoidable){Answer="走っても避けられません";}
        C.DrawText($"{Phase.Name} / {Action.Name} · {Answer}",12,20,SKTextAlign.Left,Font,White);
        var Total=Math.Max(0.01f,Ready+Hit+Rest);
        var Left=12f;
        void Part(float Seconds,string Label,SKColor Color){
            var Width=(Wide-24f)*Seconds/Total;
            Fill.Color=Color;
            C.DrawRect(Left,High-40,Math.Max(0,Width-1),20,Fill);
            C.DrawText(Shorten($"{Label} {Seconds:0.00}秒",Font,Width-6),Left+3,High-26,SKTextAlign.Left,Font,White);
            Left+=Width;
        }
        Part(Ready,"予備動作",new(150,110,40));
        Part(Hit,"当たり",new(170,50,60));
        Part(Rest,"隙",new(50,110,90));
        var Now=12f+(Wide-24f)*Math.Clamp(this.BossTime/Total,0f,1f);
        C.DrawLine(Now,High-46,Now,High-14,White);
    });
}
