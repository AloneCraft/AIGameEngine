using System.Collections.Concurrent;
using System.Numerics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccBossProjectileSample(Vector2 Position,Vector2 Velocity,float Radius);

public sealed record DccBossFairnessIssue(string PhaseName,string ActionName,string Reason);

/// <param name="Avoidable">走るだけで、当たらずに済むか。</param>
/// <param name="NeededTelegraphSeconds">避けるのに要る予備動作の秒。長くしても避けられないなら null。</param>
/// <param name="StartMeters">一番避けにくい、ボスからの距離。</param>
public sealed record DccBossActionVerdict(string PhaseName,string ActionName,bool Avoidable,float TelegraphSeconds,float? NeededTelegraphSeconds,float StartMeters);

public sealed record DccBossFairnessReport(
    int PhaseCount,
    int ActionCount,
    IReadOnlyList<DccBossFairnessIssue> Issues,
    IReadOnlyList<DccBossActionVerdict> Verdicts,
    bool IsFair,
    string Summary);

/// <summary>
/// 技の当たる所の計算と、避けられるかの判定。当たる所の式は、ゲームに書き出す <see cref="DccBossSource"/> と同じにする。
/// 場所はボスから見た値で、X が右、Y が正面（技の始めに相手がいた向き）。
/// </summary>
public static class DccBossPatternEngine{
    public const float BossRadius=0.5f;
    public const float PlayerRadius=0.35f;
    public const float ShotRadius=0.25f;
    public const float BeamHalfWidth=0.25f;
    /// <summary>うずまきの弾の、1 発ごとの角度（ラジアン）。</summary>
    public const float SpiralStep=0.48f;
    private const float Cell=0.2f;
    private const float LongestTelegraph=3f;
    private const float ShortestOpening=0.35f;

    public static bool HasShots(DccBossAttackAction Action){
        ArgumentNullException.ThrowIfNull(Action);
        return Action.Kind is DccBossAttackKind.RadialBarrage or DccBossAttackKind.SpiralBarrage or DccBossAttackKind.JumpSlam&&Action.ProjectileCount>0&&Action.ProjectileSpeed>0f;
    }

    /// <summary>弾が飛ぶ距離。落ちた所から出る弾は、危ない円の外まで届く。</summary>
    public static float ShotReach(DccBossAttackAction Action){
        ArgumentNullException.ThrowIfNull(Action);
        if(Action.Kind==DccBossAttackKind.JumpSlam){return Action.RangeMeters*2f;}
        return Action.RangeMeters;
    }

    /// <summary>当たる時間の長さ。弾があれば、最後の弾が消えるまで。</summary>
    public static float HitSeconds(DccBossAttackAction Action){
        ArgumentNullException.ThrowIfNull(Action);
        if(!HasShots(Action)){return Action.ActiveSeconds;}
        var Flight=ShotReach(Action)/Action.ProjectileSpeed;
        if(Action.Kind==DccBossAttackKind.SpiralBarrage){return Action.ActiveSeconds*(Action.ProjectileCount-1)/Action.ProjectileCount+Flight;}
        return Math.Max(Action.ActiveSeconds,Flight);
    }

    /// <summary>当たりが始まってから <paramref name="ElapsedSeconds"/> 秒の、飛んでいる弾。</summary>
    /// <param name="Origin">弾の出る所。跳んで落ちる技なら、落ちた所。</param>
    public static IReadOnlyList<DccBossProjectileSample> SampleProjectiles(DccBossAttackAction Action,float ElapsedSeconds,Vector2 Origin=default){
        ArgumentNullException.ThrowIfNull(Action);
        var Shots=new List<DccBossProjectileSample>();
        if(!HasShots(Action)){return Shots;}
        for(var Index=0;Index<Action.ProjectileCount;Index++){
            var Angle=MathF.Tau*Index/Action.ProjectileCount;
            var Flown=ElapsedSeconds;
            if(Action.Kind==DccBossAttackKind.SpiralBarrage){
                Angle=Index*SpiralStep;
                Flown-=Action.ActiveSeconds*Index/Action.ProjectileCount;
            }
            var Distance=Flown*Action.ProjectileSpeed;
            if(Flown<0f||Distance>ShotReach(Action)){continue;}
            var Way=new Vector2(MathF.Sin(Angle),MathF.Cos(Angle));
            Shots.Add(new(Origin+Way*Distance,Way*Action.ProjectileSpeed,ShotRadius));
        }
        return Shots;
    }

    /// <summary>レーザーの今の向き（正面から右回りのラジアン）。</summary>
    public static float BeamAngle(DccBossAttackAction Action,float ElapsedSeconds){
        ArgumentNullException.ThrowIfNull(Action);
        var Part=Math.Clamp(ElapsedSeconds/Math.Max(Action.ActiveSeconds,0.001f),0f,1f);
        return (Part-0.5f)*Action.ArcDegrees*MathF.PI/180f;
    }

    /// <summary>その場所に立つ人に、当たるか。弾は含めない。</summary>
    /// <param name="Aim">技の始めに相手がいた所。</param>
    public static bool Touches(DccBossAttackAction Action,float ElapsedSeconds,Vector2 Place,Vector2 Aim){
        ArgumentNullException.ThrowIfNull(Action);
        if(ElapsedSeconds<0f||ElapsedSeconds>Action.ActiveSeconds){return false;}
        switch(Action.Kind){
            case DccBossAttackKind.MeleeArc:
                return Place.Length()<=Action.RangeMeters+PlayerRadius&&MathF.Abs(MathF.Atan2(Place.X,Place.Y))<=Action.ArcDegrees*MathF.PI/360f;
            case DccBossAttackKind.JumpSlam:
                return Vector2.Distance(Place,Aim)<=Action.RangeMeters+PlayerRadius;
            case DccBossAttackKind.LaserSweep:
                var Angle=BeamAngle(Action,ElapsedSeconds);
                var Way=new Vector2(MathF.Sin(Angle),MathF.Cos(Angle));
                var Along=Vector2.Dot(Place,Way);
                return Along>=0f&&Along<=Action.RangeMeters+PlayerRadius&&MathF.Abs(Place.X*Way.Y-Place.Y*Way.X)<=BeamHalfWidth+PlayerRadius;
            default:
                return false;
        }
    }

    public static DccBossFairnessReport AuditFairness(DccBossPatternRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Issues=new List<DccBossFairnessIssue>();
        var Verdicts=new List<DccBossActionVerdict>();
        var First=true;
        var Above=1f;
        foreach(var Phase in Recipe.Phases){
            if(Phase.Actions.Count==0){Issues.Add(new(Phase.Name,"",T("技が 1 つもありません","There are no moves","No hay ningún ataque","一个招式也没有","기술이 하나도 없습니다")));}
            if(!First&&Phase.HpThresholdRatio>=Above){Issues.Add(new(Phase.Name,"",T($"前の段階（体力 {Above*100f:0}%）より低い体力で始めないと、前の段階が出ません",$"Unless it starts at lower health than the previous phase ({Above*100f:0}%), the previous phase never appears",$"Si no empieza con menos vida que la fase anterior ({Above*100f:0} %), la fase anterior no aparecerá",$"若不以低于前一阶段（生命 {Above*100f:0}%）的生命值开始，前一阶段就不会出现",$"이전 단계(체력 {Above*100f:0}%)보다 낮은 체력에서 시작하지 않으면 이전 단계가 나오지 않습니다")));}
            First=false;
            Above=Phase.HpThresholdRatio;
            foreach(var Action in Phase.Actions){
                var Verdict=Judge(Recipe,Phase,Action);
                Verdicts.Add(Verdict);
                if(!Verdict.Avoidable){
                    var Help=T("予備動作を長くしても避けられません。範囲か弾の数を減らしてください","Even a longer windup cannot make it dodgeable. Reduce the range or number of bullets","Ni alargando la preparación se puede esquivar. Reduce el alcance o el número de balas","即使延长预备动作也无法躲开。请缩小范围或减少弹数","예비 동작을 늘려도 피할 수 없습니다. 범위나 탄 수를 줄이세요");
                    if(Verdict.NeededTelegraphSeconds is {} Needed){Help=T($"{Needed:0.00} 秒要ります",$"{Needed:0.00} s is required",$"Se necesitan {Needed:0.00} s",$"需要 {Needed:0.00} 秒",$"{Needed:0.00}초가 필요합니다");}
                    Issues.Add(new(Phase.Name,Action.Name,T($"{Verdict.StartMeters:0.0}m の所から走っても避けられません。今の予備動作は {Verdict.TelegraphSeconds:0.00} 秒で、{Help}",$"Running from {Verdict.StartMeters:0.0}m cannot dodge it. The current windup is {Verdict.TelegraphSeconds:0.00} s. {Help}",$"No se esquiva ni corriendo desde {Verdict.StartMeters:0.0} m. La preparación actual es de {Verdict.TelegraphSeconds:0.00} s. {Help}",$"从 {Verdict.StartMeters:0.0}m 处奔跑也躲不开。当前预备动作为 {Verdict.TelegraphSeconds:0.00} 秒，{Help}",$"{Verdict.StartMeters:0.0}m 거리에서 달려도 피할 수 없습니다. 현재 예비 동작은 {Verdict.TelegraphSeconds:0.00}초입니다. {Help}")));
                }
                var Opening=Action.RecoverySeconds/SpeedOf(Phase);
                if(Opening<ShortestOpening){Issues.Add(new(Phase.Name,Action.Name,T($"技の後の隙が短く（{Opening:0.00} 秒）、反撃できません。{ShortestOpening:0.00} 秒はあけてください",$"The opening after the move is too short ({Opening:0.00} s) to counterattack. Leave at least {ShortestOpening:0.00} s",$"La apertura tras el ataque es muy corta ({Opening:0.00} s) para contraatacar. Deja al menos {ShortestOpening:0.00} s",$"招式后的空当太短（{Opening:0.00} 秒），无法反击。请至少留出 {ShortestOpening:0.00} 秒",$"기술 뒤의 틈이 짧아({Opening:0.00}초) 반격할 수 없습니다. {ShortestOpening:0.00}초 이상 두세요")));}
                if(Action.NearMeters>=Action.FarMeters){Issues.Add(new(Phase.Name,Action.Name,T("間合いの近い方が、遠い方以上です。この技は出ません","The near distance is not less than the far distance. This move never triggers","La distancia mínima no es menor que la máxima. Este ataque no se usará","间距的近端不小于远端。此招式不会出现","거리의 가까운 값이 먼 값 이상입니다. 이 기술은 나오지 않습니다")));}
            }
        }
        var IsFair=Verdicts.Count>0&&Issues.Count==0;
        var Result=T("走って避けられます","Dodgeable by running","Se puede esquivar corriendo","可以通过奔跑躲开","달려서 피할 수 있습니다");
        if(!IsFair){Result=T($"直す所 {Issues.Count} 件",$"{Issues.Count} items to fix",$"{Issues.Count} puntos que corregir",$"需修改 {Issues.Count} 处",$"수정할 곳 {Issues.Count}건");}
        return new(Recipe.Phases.Count,Verdicts.Count,Issues,Verdicts,IsFair,
            T($"ボス「{Recipe.Name}」: 段階 {Recipe.Phases.Count} / 技 {Verdicts.Count} → {Result}（反応 {Recipe.PlayerDodgeWindowSeconds:0.00} 秒、走る速さ {Recipe.PlayerSpeedMetersPerSecond:0.0}m/s。壁は見ていません）",$"Boss “{Recipe.Name}”: phases {Recipe.Phases.Count} / moves {Verdicts.Count} → {Result} (reaction {Recipe.PlayerDodgeWindowSeconds:0.00} s, run speed {Recipe.PlayerSpeedMetersPerSecond:0.0}m/s. Walls are not considered)",$"Jefe “{Recipe.Name}”: fases {Recipe.Phases.Count} / ataques {Verdicts.Count} → {Result} (reacción {Recipe.PlayerDodgeWindowSeconds:0.00} s, velocidad de carrera {Recipe.PlayerSpeedMetersPerSecond:0.0} m/s. No se consideran los muros)",$"首领“{Recipe.Name}”：阶段 {Recipe.Phases.Count} / 招式 {Verdicts.Count} → {Result}（反应 {Recipe.PlayerDodgeWindowSeconds:0.00} 秒，奔跑速度 {Recipe.PlayerSpeedMetersPerSecond:0.0}m/s。未考虑墙壁）",$"보스 '{Recipe.Name}': 단계 {Recipe.Phases.Count} / 기술 {Verdicts.Count} → {Result}(반응 {Recipe.PlayerDodgeWindowSeconds:0.00}초, 달리기 속도 {Recipe.PlayerSpeedMetersPerSecond:0.0}m/s. 벽은 고려하지 않음)"));
    }

    /// <summary>避けられない技の予備動作を延ばし、それでも足りなければ弾の数と範囲を減らす。短い隙も延ばす。</summary>
    /// <returns>変えた値の数。</returns>
    public static int AutoMakeFair(DccBossPatternRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Changed=0;
        foreach(var Phase in Recipe.Phases){
            var Speed=SpeedOf(Phase);
            foreach(var Action in Phase.Actions){
                for(var Try=0;Try<40;Try++){
                    var Verdict=Judge(Recipe,Phase,Action);
                    if(Verdict.Avoidable){break;}
                    if(Verdict.NeededTelegraphSeconds is {} Needed){
                        Action.TelegraphSeconds=MathF.Ceiling(Needed*Speed*100f)/100f;
                        Changed++;
                        break;
                    }
                    if(HasShots(Action)&&Action.ProjectileCount>4){Action.ProjectileCount=Math.Max(4,Action.ProjectileCount*3/4);}
                    else{Action.RangeMeters=MathF.Round(Action.RangeMeters*0.8f,2);}
                    Changed++;
                }
                if(Action.RecoverySeconds/Speed<ShortestOpening){
                    Action.RecoverySeconds=MathF.Ceiling(ShortestOpening*Speed*100f)/100f;
                    Changed++;
                }
            }
        }
        return Changed;
    }

    internal static float SpeedOf(DccBossPhase Phase)=>Math.Clamp(Phase.SpeedMultiplier,0.1f,10f);

    /// <summary>1 つの技の判定に使う値の全部。値を 1 つ直すたびに全部の技を計算し直さないよう、同じ値なら前の答えを使う。</summary>
    private readonly record struct JudgeKey(DccBossAttackKind Kind,float Telegraph,float Active,int Shots,float ShotSpeed,float Range,float Arc,float Near,float Far,float Dodge,float Speed);
    private readonly record struct JudgeAnswer(bool Avoidable,float? Needed,float Start);
    private static readonly ConcurrentDictionary<JudgeKey,JudgeAnswer> Known=new();
    private const int MostKnown=512;

    private static DccBossActionVerdict Judge(DccBossPatternRecipe Recipe,DccBossPhase Phase,DccBossAttackAction Action){
        var Telegraph=Action.TelegraphSeconds/SpeedOf(Phase);
        var Key=new JudgeKey(Action.Kind,Telegraph,Action.ActiveSeconds,Action.ProjectileCount,Action.ProjectileSpeed,Action.RangeMeters,Action.ArcDegrees,Action.NearMeters,Action.FarMeters,Recipe.PlayerDodgeWindowSeconds,Recipe.PlayerSpeedMetersPerSecond);
        if(!Known.TryGetValue(Key,out var Answer)){
            Answer=Compute(Recipe,Action,Telegraph);
            if(Known.Count>=MostKnown){Known.Clear();}
            Known[Key]=Answer;
        }
        return new(Phase.Name,Action.Name,Answer.Avoidable,Telegraph,Answer.Needed,Answer.Start);
    }

    private static JudgeAnswer Compute(DccBossPatternRecipe Recipe,DccBossAttackAction Action,float Telegraph){
        var Nearest=Math.Max(Action.NearMeters,BossRadius+PlayerRadius);
        var Farthest=Math.Max(Nearest,Action.FarMeters);
        if(Action.Kind!=DccBossAttackKind.JumpSlam){Farthest=Math.Max(Nearest,Math.Min(Action.RangeMeters,Farthest));}
        foreach(var Start in new[]{Nearest,(Nearest+Farthest)*0.5f,Farthest}){
            if(CanAvoid(Recipe,Action,Telegraph,Start)){continue;}
            float? Needed=null;
            var (Short,Long)=(Telegraph,Math.Max(LongestTelegraph,Telegraph));
            if(CanAvoid(Recipe,Action,Long,Start)){
                while(Long-Short>0.02f){
                    var Middle=(Short+Long)*0.5f;
                    if(CanAvoid(Recipe,Action,Middle,Start)){Long=Middle;}else{Short=Middle;}
                }
                // ほかの距離からも避けられる長さにする。
                foreach(var Other in new[]{Nearest,(Nearest+Farthest)*0.5f,Farthest}){
                    while(Long<LongestTelegraph&&!CanAvoid(Recipe,Action,Long,Other)){Long+=0.05f;}
                }
                Needed=Long;
            }
            return new(false,Needed,Start);
        }
        return new(true,Telegraph,Nearest);
    }

    /// <summary>
    /// 走って行ける所を少しずつ広げ、当たる所を除いていく。技が終わるまで、立てる所が残れば避けられる。
    /// </summary>
    private static bool CanAvoid(DccBossPatternRecipe Recipe,DccBossAttackAction Action,float Telegraph,float StartMeters){
        var Speed=Math.Max(Recipe.PlayerSpeedMetersPerSecond,0.1f);
        var Aim=new Vector2(0f,StartMeters);
        var Total=Telegraph+HitSeconds(Action);
        var Reach=Math.Min(Speed*Math.Max(0f,Total-Recipe.PlayerDodgeWindowSeconds),ShotReach(Action)*2f+2f)+Cell;
        var Half=Math.Clamp((int)MathF.Ceiling(Reach/Cell),1,90);
        var Side=Half*2+1;
        var Free=new bool[Side*Side];
        var Next=new bool[Side*Side];
        Free[Half*Side+Half]=true;
        // 1 こまで 1 ます進む。斜めは 2 こまに 1 度だけにして、丸く広がるようにする。
        var Step=Cell/Speed;
        var Count=0;
        for(var Time=0f;Time<=Total;Time+=Step,Count++){
            var Moves=Time>=Recipe.PlayerDodgeWindowSeconds;
            var Since=Time-Telegraph;
            var Shots=SampleProjectiles(Action,Since,OriginOf(Action,Aim));
            var Any=false;
            for(var Row=0;Row<Side;Row++){
                for(var Column=0;Column<Side;Column++){
                    var At=Row*Side+Column;
                    var Here=Free[At];
                    if(!Here&&Moves){
                        Here=Column>0&&Free[At-1]||Column<Side-1&&Free[At+1]||Row>0&&Free[At-Side]||Row<Side-1&&Free[At+Side];
                        if(!Here&&(Count&1)==0){
                            Here=Row>0&&(Column>0&&Free[At-Side-1]||Column<Side-1&&Free[At-Side+1])||Row<Side-1&&(Column>0&&Free[At+Side-1]||Column<Side-1&&Free[At+Side+1]);
                        }
                    }
                    if(Here){
                        var Place=Aim+new Vector2((Column-Half)*Cell,(Row-Half)*Cell);
                        // 体が重なる所には立てない。
                        Here=Place.Length()>=BossRadius+PlayerRadius-0.01f&&!Touches(Action,Since,Place,Aim);
                        foreach(var Shot in Shots){
                            if(!Here){break;}
                            Here=Vector2.DistanceSquared(Shot.Position,Place)>(ShotRadius+PlayerRadius)*(ShotRadius+PlayerRadius);
                        }
                    }
                    Next[At]=Here;
                    Any|=Here;
                }
            }
            if(!Any){return false;}
            (Free,Next)=(Next,Free);
        }
        return true;
    }

    internal static Vector2 OriginOf(DccBossAttackAction Action,Vector2 Aim){
        if(Action.Kind==DccBossAttackKind.JumpSlam){return Aim;}
        return default;
    }
}
