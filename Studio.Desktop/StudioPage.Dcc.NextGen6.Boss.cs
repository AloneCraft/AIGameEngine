using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using SkiaSharp;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>ボスの画面。体力の段階と技の数値を決め、走って避けられるかを確かめる。</summary>
internal sealed partial class DccNextGenSuitePane{
    private static string[] AttackNames=>[T("剣のなぎ払い","Sword sweep","Barrido de espada","剑横扫","검 휘두르기"),T("弾を輪に撃つ","Ring of bullets","Anillo de balas","环形弹幕","원형 탄막"),T("弾をうずまきに撃つ","Spiral of bullets","Espiral de balas","螺旋弹幕","나선 탄막"),T("レーザーを振る","Laser sweep","Barrido láser","激光扫射","레이저 휘두르기"),T("跳んで落ちる","Leap and slam","Salto y golpe","跳跃砸地","점프 내려찍기")];
    private DccBossPatternRecipe BossRecipe=DccBossPatternRecipe.CreatePreset("dragon_knight",T("ボス","Boss","Jefe","首领","보스"));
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
        this.SidePanel.Children.Add(Ui.Line("target",T("ボス","Boss","Jefe","首领","보스")));
        if(this.BossBar!=null){this.SidePanel.Children.Add(this.BossBar);}
        Button Sample(string Label,string Preset)=>SampleButton(Label,Made=>this.Swap(Made,this.BossRecipe.ToJson()!=this.BossKept,()=>{
            this.BossBar?.MarkChanged();
            this.ShowBoss(DccBossPatternRecipe.CreatePreset(Preset,this.BossRecipe.Name));
        }));
        this.SidePanel.Children.Add(DccPaneParts.Pairs(Sample(T("見本: 竜騎士","Sample: Dragon Knight","Ejemplo: caballero dragón","示例：龙骑士","예시: 용기사"),"dragon_knight"),Sample(T("見本: 弾幕の魔女","Sample: Bullet Witch","Ejemplo: bruja de balas","示例：弹幕魔女","예시: 탄막 마녀"),"bullet_witch")));
        this.SidePanel.Children.Add(Card(this.BossReport));
        this.SidePanel.Children.Add(Ui.Button("spark",T("避けられる値に直す","Make dodgeable","Hacer esquivable","改为可躲避","피할 수 있게 고치기"),()=>{
            this.BossFields?.Commit();
            var Count=DccBossPatternEngine.AutoMakeFair(this.BossRecipe);
            if(Count>0){this.BossChanged(Rebuild:true);}
            this.SayCamera(T($"{Count} か所の値を直しました · {this.BossAudit.Summary}",$"Fixed {Count} values · {this.BossAudit.Summary}",$"Valores corregidos: {Count} · {this.BossAudit.Summary}",$"已修正 {Count} 处数值 · {this.BossAudit.Summary}",$"값 {Count}곳을 고쳤습니다 · {this.BossAudit.Summary}"));
        }));

        var Fields=this.BossFields=new();
        this.BossPhaseIndex=Math.Clamp(this.BossPhaseIndex,0,this.BossRecipe.Phases.Count-1);
        var Phase=this.BossRecipe.Phases[this.BossPhaseIndex];
        Fields.Wide(Ui.Line("flow",T("体力の段階","HP phases","Fases de vida","体力阶段","체력 단계")));
        Fields.Choice(T("段階","Phase","Fase","阶段","단계"),[..this.BossRecipe.Phases.Select(static (Entry,At)=>$"{At+1}. {Entry.Name}")],this.BossPhaseIndex,At=>{
            if(At==this.BossPhaseIndex){return;}
            Fields.Commit();
            (this.BossPhaseIndex,this.BossActionIndex,this.BossTime)=(At,0,0f);
            this.RebuildSideAndRender();
        },T("直す段階","Phase to edit","Fase a editar","要编辑的阶段","편집할 단계"));
        Fields.Wide(DccPaneParts.Pairs(
            Ui.Button("plus",T("段階を足す","Add phase","Añadir fase","添加阶段","단계 추가"),()=>{
                Fields.Commit();
                this.BossRecipe.Phases.Insert(this.BossPhaseIndex+1,new(){Name=T($"段階 {this.BossRecipe.Phases.Count+1}",$"Phase {this.BossRecipe.Phases.Count+1}",$"Fase {this.BossRecipe.Phases.Count+1}",$"阶段 {this.BossRecipe.Phases.Count+1}",$"페이즈 {this.BossRecipe.Phases.Count+1}"),HpThresholdRatio=Phase.HpThresholdRatio*0.5f,SpeedMultiplier=Phase.SpeedMultiplier,Actions=[NewAttack()]});
                (this.BossPhaseIndex,this.BossActionIndex,this.BossTime)=(this.BossPhaseIndex+1,0,0f);
                this.BossChanged(Rebuild:true);
            }),
            Ui.Button("trash",T("この段階を消す","Delete phase","Borrar fase","删除阶段","단계 삭제"),()=>{
                if(this.BossRecipe.Phases.Count==1){
                    this.SayCamera(T("段階は 1 つ以上要ります。","At least one phase is required.","Se necesita al menos una fase.","至少需要一个阶段。","단계는 하나 이상 필요합니다."));
                    return;
                }
                this.BossRecipe.Phases.RemoveAt(this.BossPhaseIndex);
                (this.BossActionIndex,this.BossTime)=(0,0f);
                this.BossChanged(Rebuild:true);
            })));
        Fields.Text(T("段階の名前","Phase name","Nombre de fase","阶段名称","단계 이름"),Phase.Name,Next=>{Phase.Name=Next;this.BossChanged(Rebuild:true);},T("この段階の名前","Name of this phase","Nombre de esta fase","此阶段的名称","이 단계의 이름"));
        Fields.Number(T("体力の割合","HP ratio","Proporción de vida","体力比例","체력 비율"),Phase.HpThresholdRatio,0,1,0.05,Next=>{Phase.HpThresholdRatio=Next;this.BossChanged();},T("残りの体力の割合がこれ以下になると、この段階に入る。初めの段階は 1","Enters this phase when remaining HP ratio is at or below this. The first phase is 1","Entra en esta fase cuando la vida restante es igual o menor. La primera es 1","剩余体力比例不高于此值时进入该阶段。第一阶段为 1","남은 체력 비율이 이 값 이하가 되면 이 단계에 들어갑니다. 첫 단계는 1"));
        Fields.Number(T("速さ（倍）","Speed (×)","Velocidad (×)","速度（倍）","속도(배)"),Phase.SpeedMultiplier,0.1,10,0.05,Next=>{Phase.SpeedMultiplier=Next;this.BossChanged();},T("予備動作と隙の速さ。2 なら半分の時間になる","Speed of windup and recovery. 2 halves the time","Velocidad de preparación y recuperación. Con 2 tarda la mitad","前摇和硬直的速度。2 表示时间减半","예비 동작과 빈틈의 속도. 2면 시간이 절반"));
        this.BuildBossAttack(Fields,Phase);
        Fields.Wide(Ui.Line("gear",T("ボス全体","Whole boss","Jefe completo","首领整体","보스 전체")));
        var Shown=this.BossRecipe;
        Fields.Number(T("体力","HP","Vida","体力","체력"),Shown.MaxHealth,1,10_000_000,50,Next=>{Shown.MaxHealth=Next;this.BossChanged();},T("初めの体力","Starting HP","Vida inicial","初始体力","처음 체력"));
        Fields.Number(T("気づく距離（m）","Sight range (m)","Alcance de visión (m)","发现距离（m）","감지 거리(m)"),Shown.SightMeters,0,500,1,Next=>{Shown.SightMeters=Next;this.BossChanged();},T("この距離に入った相手と戦い始める","Starts fighting targets that come within this distance","Empieza a luchar cuando alguien entra en esta distancia","对进入此距离的对手开战","이 거리에 들어온 상대와 싸우기 시작"));
        Fields.Number(T("歩く速さ（m/s）","Walk speed (m/s)","Velocidad al andar (m/s)","步行速度（m/s）","걷는 속도(m/s)"),Shown.WalkMetersPerSecond,0,30,0.5,Next=>{Shown.WalkMetersPerSecond=Next;this.BossChanged();},T("技が届かないときに近づく速さ。0 なら動かない","Approach speed when attacks can't reach. 0 means it stays put","Velocidad para acercarse si no alcanza. Con 0 no se mueve","招式够不到时接近的速度。0 表示不移动","기술이 닿지 않을 때 다가가는 속도. 0이면 움직이지 않음"));
        Fields.Wide(Ui.Line("target",T("避けられるかを調べる条件","Dodge check conditions","Condiciones de esquiva","躲避判定条件","회피 판정 조건")));
        Fields.Number(T("気づくまで（秒）","Reaction time (s)","Tiempo de reacción (s)","察觉时间（秒）","알아채기까지(초)"),Shown.PlayerDodgeWindowSeconds,0,2,0.02,Next=>{Shown.PlayerDodgeWindowSeconds=Next;this.BossChanged();},T("遊ぶ人が予備動作に気づいて、走り出すまでの時間","Time for the player to notice the windup and start running","Tiempo que tarda el jugador en ver la preparación y correr","玩家察觉前摇并开始跑的时间","플레이어가 예비 동작을 알아채고 뛰기까지의 시간"));
        Fields.Number(T("走る速さ（m/s）","Run speed (m/s)","Velocidad al correr (m/s)","奔跑速度（m/s）","달리는 속도(m/s)"),Shown.PlayerSpeedMetersPerSecond,0.5,50,0.5,Next=>{Shown.PlayerSpeedMetersPerSecond=Next;this.BossChanged();},T("遊ぶ人の速さ。標準のキャラクターは 6","Player speed. The standard character is 6","Velocidad del jugador. El personaje estándar es 6","玩家速度。标准角色为 6","플레이어 속도. 표준 캐릭터는 6"));
        this.SidePanel.Children.Add(Fields);
        this.SidePanel.Children.Add(Ui.PrimaryButton("save",T("保存してシーンに置く","Save and place in scene","Guardar y colocar en escena","保存并放入场景","저장하고 씬에 배치"),()=>this.SaveBossRecipe(Place:true)));
        this.CheckBoss();
    }

    private static DccBossAttackAction NewAttack()=>new(){Name=T("新しい技","New move","Nueva técnica","新招式","새 기술"),TelegraphSeconds=0.9f,RangeMeters=3f,ProjectileCount=0,ProjectileSpeed=0f};

    private void BuildBossAttack(DccFieldGrid Fields,DccBossPhase Phase){
        Fields.Wide(Ui.Line("edit",T("技（上から順に出す）","Attacks (used from top)","Ataques (de arriba abajo)","招式（从上到下使出）","기술(위부터 차례로)")));
        void Add(){
            Fields.Commit();
            Phase.Actions.Add(NewAttack());
            (this.BossActionIndex,this.BossTime)=(Phase.Actions.Count-1,0f);
            this.BossChanged(Rebuild:true);
        }
        this.BossActionIndex=Math.Clamp(this.BossActionIndex,0,Math.Max(0,Phase.Actions.Count-1));
        this.BossClock=null;
        if(Phase.Actions.Count==0){
            Fields.Wide(Ui.Button("plus",T("技を足す","Add attack","Añadir ataque","添加招式","기술 추가"),Add));
            return;
        }
        var Shown=Phase.Actions[this.BossActionIndex];
        Fields.Choice(T("技","Attack","Ataque","招式","기술"),[..Phase.Actions.Select(static (Entry,At)=>$"{At+1}. {Entry.Name}")],this.BossActionIndex,At=>{
            if(At==this.BossActionIndex){return;}
            Fields.Commit();
            (this.BossActionIndex,this.BossTime)=(At,0f);
            this.RebuildSideAndRender();
        },T("直す技","Attack to edit","Ataque a editar","要编辑的招式","편집할 기술"));
        Fields.Wide(DccPaneParts.Pairs(
            Ui.Button("plus",T("技を足す","Add attack","Añadir ataque","添加招式","기술 추가"),Add),
            Ui.Button("trash",T("この技を消す","Delete attack","Borrar ataque","删除招式","기술 삭제"),()=>{
                Phase.Actions.Remove(Shown);
                this.BossTime=0f;
                this.BossChanged(Rebuild:true);
            }),
            Ui.Button("up",T("順を上げる","Move up","Subir","上移","위로"),()=>{
                if(this.BossActionIndex==0){return;}
                Fields.Commit();
                Phase.Actions.Reverse(this.BossActionIndex-1,2);
                this.BossActionIndex--;
                this.BossChanged(Rebuild:true);
            })));
        void Number(string Label,float Value,double Least,double Most,double Step,Action<float> Put,string Help)=>Fields.Number(Label,Value,Least,Most,Step,Next=>{Put(Next);this.BossChanged();},Help);
        Fields.Text(T("技の名前","Attack name","Nombre del ataque","招式名称","기술 이름"),Shown.Name,Next=>{Shown.Name=Next;this.BossChanged(Rebuild:true);},T("合図で知らせるときの名前にもなる","Also the name used when signaling","También es el nombre de la señal","也是发送信号时的名称","신호를 보낼 때의 이름이기도 함"));
        Fields.Choice(T("技の種類","Attack type","Tipo de ataque","招式类型","기술 종류"),AttackNames,(int)Shown.Kind,At=>{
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
        },T("当たる所の形","Hit area shape","Forma de la zona de impacto","命中区域形状","맞는 범위 모양"));
        Number(T("予備動作（秒）","Windup (s)","Preparación (s)","前摇（秒）","예비 동작(초)"),Shown.TelegraphSeconds,0,20,0.05,Next=>Shown.TelegraphSeconds=Next,T("技を出す前の、構えている時間","Time spent readying before the attack","Tiempo de preparación antes del ataque","出招前蓄势的时间","기술을 내기 전 자세를 잡는 시간"));
        Number(T("当たる時間（秒）","Active time (s)","Tiempo activo (s)","命中时间（秒）","타격 시간(초)"),Shown.ActiveSeconds,0.02,60,0.05,Next=>Shown.ActiveSeconds=Next,T("剣やレーザーが当たる時間。うずまきでは、弾を撃ち続ける時間","How long a sword or laser hits. For spirals, how long it keeps shooting","Tiempo en que golpea la espada o el láser. En espiral, tiempo disparando","剑或激光的命中时间。螺旋时为持续射击时间","검이나 레이저가 맞는 시간. 나선은 탄을 계속 쏘는 시간"));
        Number(T("隙（秒）","Recovery (s)","Recuperación (s)","硬直（秒）","빈틈(초)"),Shown.RecoverySeconds,0,60,0.05,Next=>Shown.RecoverySeconds=Next,T("技の後、動かない時間","Time it stays still after the attack","Tiempo inmóvil tras el ataque","出招后不动的时间","기술 후 움직이지 않는 시간"));
        Number(T("威力","Damage","Daño","威力","위력"),Shown.Damage,0,1_000_000,1,Next=>Shown.Damage=Next,T("当たったときに、合図で知らせる数","Number sent with the signal on hit","Número enviado con la señal al golpear","命中时随信号发送的数值","맞았을 때 신호로 알리는 수"));
        Number(T("届く距離（m）","Reach (m)","Alcance (m)","攻击距离（m）","닿는 거리(m)"),Shown.RangeMeters,0.1,200,0.5,Next=>Shown.RangeMeters=Next,T("跳んで落ちる技では、落ちた所から危ない円の半径","For leap attacks, radius of the danger circle at landing","En saltos, radio del círculo peligroso al caer","跳跃砸地时，落点危险圆的半径","점프 기술은 착지점 위험 원의 반지름"));
        if(Shown.Kind is DccBossAttackKind.MeleeArc or DccBossAttackKind.LaserSweep){Number(T("角度（度）","Angle (deg)","Ángulo (°)","角度（度）","각도(도)"),Shown.ArcDegrees,1,360,5,Next=>Shown.ArcDegrees=Next,T("剣やレーザーが通る、正面を真ん中にした角度","Angle swept by sword or laser, centered on the front","Ángulo que recorre la espada o el láser, centrado al frente","剑或激光扫过的角度，以正面为中心","검이나 레이저가 지나는 각도(정면 중심)"));}
        if(Shown.Kind is not(DccBossAttackKind.MeleeArc or DccBossAttackKind.LaserSweep)){
            Number(T("弾の数","Bullets","Balas","弹数","탄 수"),Shown.ProjectileCount,0,500,1,Next=>Shown.ProjectileCount=(int)Next,T("跳んで落ちる技では、落ちた所から出る弾。0 なら出ない","For leap attacks, bullets from the landing point. 0 for none","En saltos, balas desde el punto de caída. 0 = ninguna","跳跃砸地时从落点射出的子弹。0 表示没有","점프 기술은 착지점에서 나오는 탄. 0이면 없음"));
            Number(T("弾の速さ（m/s）","Bullet speed (m/s)","Velocidad de bala (m/s)","子弹速度（m/s）","탄 속도(m/s)"),Shown.ProjectileSpeed,0,100,0.5,Next=>Shown.ProjectileSpeed=Next,T("弾の飛ぶ速さ","How fast bullets fly","Velocidad de vuelo de las balas","子弹飞行速度","탄이 날아가는 속도"));
        }
        Number(T("間合い 近く（m）","Min range (m)","Distancia mínima (m)","最近距离（m）","최소 거리(m)"),Shown.NearMeters,0,200,0.5,Next=>Shown.NearMeters=Next,T("相手がこれより近いときは、この技を出さない","Not used when the target is closer than this","No se usa si el objetivo está más cerca","对手近于此距离时不使用","상대가 이보다 가까우면 쓰지 않음"));
        Number(T("間合い 遠く（m）","Max range (m)","Distancia máxima (m)","最远距离（m）","최대 거리(m)"),Shown.FarMeters,0,200,0.5,Next=>Shown.FarMeters=Next,T("相手がこれより遠いときは、この技を出さない","Not used when the target is farther than this","No se usa si el objetivo está más lejos","对手远于此距离时不使用","상대가 이보다 멀면 쓰지 않음"));
        this.SidePanel.Children.Add(DccPaneParts.Slider(T("絵の時刻（秒）","Preview time (s)","Instante de la vista (s)","画面时刻（秒）","그림 시각(초)"),0,Math.Max(0.1,TotalSeconds(Phase,Shown)),this.BossTime,Next=>{this.BossTime=(float)Next;this.RenderBoss();},out this.BossClock));
    }

    private static double TotalSeconds(DccBossPhase Phase,DccBossAttackAction Action)=>
        (Action.TelegraphSeconds+Action.RecoverySeconds)/DccBossPatternEngine.SpeedOf(Phase)+DccBossPatternEngine.HitSeconds(Action);

    private void CheckBoss(){
        this.BossAudit=DccBossPatternEngine.AuditFairness(this.BossRecipe);
        this.SummaryText.Text=this.BossAudit.Summary;
        this.BossReport.Children.Clear();
        var Icon="error";
        if(this.BossAudit.IsFair){Icon="ok";}
        this.BossReport.Children.Add(Ui.Line(Icon,T("避けられるかの計算","Dodge calculation","Cálculo de esquiva","躲避计算","회피 계산")));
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
            C.DrawText(T("この段階には技がありません","This phase has no attacks","Esta fase no tiene ataques","此阶段没有招式","이 단계에는 기술이 없습니다"),12,22,SKTextAlign.Left,Font,White);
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
        C.DrawText(T("ボス","Boss","Jefe","首领","보스"),At(Boss).X-DccBossPatternEngine.BossRadius*Scale-4,At(Boss).Y+5,SKTextAlign.Right,Font,White);
        Fill.Color=new(112,214,255);
        C.DrawCircle(At(Aim),DccBossPatternEngine.PlayerRadius*Scale,Fill);
        C.DrawText(T("相手（技の始めの場所）","Target (attack start position)","Objetivo (posición al inicio)","对手（招式开始位置）","상대(기술 시작 위치)"),At(Aim).X+DccBossPatternEngine.PlayerRadius*Scale+4,At(Aim).Y+5,SKTextAlign.Left,Font,White);

        var Answer=T("走って避けられます","Dodgeable by running","Se esquiva corriendo","跑动可躲避","달려서 피할 수 있음");
        if(!Verdict.Avoidable){Answer=T("走っても避けられません","Not dodgeable even by running","No se esquiva ni corriendo","跑动也躲不开","달려도 피할 수 없음");}
        C.DrawText($"{Phase.Name} / {Action.Name} · {Answer}",12,20,SKTextAlign.Left,Font,White);
        var Total=Math.Max(0.01f,Ready+Hit+Rest);
        var Left=12f;
        void Part(float Seconds,string Label,SKColor Color){
            var Width=(Wide-24f)*Seconds/Total;
            Fill.Color=Color;
            C.DrawRect(Left,High-40,Math.Max(0,Width-1),20,Fill);
            C.DrawText(Shorten(T($"{Label} {Seconds:0.00}秒",$"{Label} {Seconds:0.00}s",$"{Label} {Seconds:0.00} s",$"{Label} {Seconds:0.00}秒",$"{Label} {Seconds:0.00}초"),Font,Width-6),Left+3,High-26,SKTextAlign.Left,Font,White);
            Left+=Width;
        }
        Part(Ready,T("予備動作","Windup","Preparación","前摇","예비 동작"),new(150,110,40));
        Part(Hit,T("当たり","Hit","Impacto","命中","타격"),new(170,50,60));
        Part(Rest,T("隙","Recovery","Recuperación","硬直","빈틈"),new(50,110,90));
        var Now=12f+(Wide-24f)*Math.Clamp(this.BossTime/Total,0f,1f);
        C.DrawLine(Now,High-46,Now,High-14,White);
    });
}
