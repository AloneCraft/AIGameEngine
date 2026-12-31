using System.Numerics;
using System.Text;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccBossAttackKind{
    MeleeArc,
    RadialBarrage,
    SpiralBarrage,
    LaserSweep,
    JumpSlam
}

public sealed class DccBossAttackAction{
    public required string Name{get;set;}
    public DccBossAttackKind Kind{get;set;}
    public float TelegraphSeconds{get;set;}=0.45f;
    public float ActiveSeconds{get;set;}=0.60f;
    public float RecoverySeconds{get;set;}=0.75f;
    public int ProjectileCount{get;set;}=12;
    public float ProjectileSpeed{get;set;}=7.5f;
    public float RangeMeters{get;set;}=6.0f;
    public float Damage{get;set;}=24f;
}

public sealed class DccBossPhase{
    public required string Name{get;set;}
    public float HpThresholdRatio{get;set;}=1.0f; // 1.0 -> 0.5 -> 0.2
    public float SpeedMultiplier{get;set;}=1.0f;
    public List<DccBossAttackAction> Actions{get;set;}=[];
}

/// <summary>
/// #2 ボス・敵 AI 行動パターン・フェーズ遷移＆弾幕デザイナーのレシピ。
/// </summary>
public sealed class DccBossPatternRecipe{
    public required string Name{get;set;}
    public string Archetype{get;set;}="DragonKnight";
    public float PlayerDodgeWindowSeconds{get;set;}=0.28f;
    public List<DccBossPhase> Phases{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccBossPatternRecipe);

    public static DccBossPatternRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccBossPatternRecipe)
            ??throw new InvalidOperationException("ボス行動レシピの読み込みに失敗しました。");
    }

    public static DccBossPatternRecipe CreatePreset(string Preset="dragon_knight",string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        if(Key is "bullet_witch" or "witch" or "弾幕"){
            return new DccBossPatternRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"StarlightWitch":Name,
                Archetype="BulletWitch",
                Phases=[
                    new DccBossPhase{
                        Name="第1形態: 星屑の試練",HpThresholdRatio=1.0f,SpeedMultiplier=1.0f,
                        Actions=[
                            new DccBossAttackAction{Name="星輪弾幕",Kind=DccBossAttackKind.RadialBarrage,TelegraphSeconds=0.48f,ActiveSeconds=0.8f,RecoverySeconds=0.85f,ProjectileCount=12,ProjectileSpeed=6.5f,RangeMeters=9.0f,Damage=18f},
                            new DccBossAttackAction{Name="螺旋レーザー",Kind=DccBossAttackKind.LaserSweep,TelegraphSeconds=0.60f,ActiveSeconds=0.9f,RecoverySeconds=1.0f,ProjectileCount=1,ProjectileSpeed=0f,RangeMeters=11.0f,Damage=30f}
                        ]
                    },
                    new DccBossPhase{
                        Name="第2形態: 銀河覚醒",HpThresholdRatio=0.50f,SpeedMultiplier=1.22f,
                        Actions=[
                            new DccBossAttackAction{Name="二重螺旋弾幕",Kind=DccBossAttackKind.SpiralBarrage,TelegraphSeconds=0.42f,ActiveSeconds=1.2f,RecoverySeconds=0.95f,ProjectileCount=18,ProjectileSpeed=7.8f,RangeMeters=10.5f,Damage=22f},
                            new DccBossAttackAction{Name="星屑インパクト",Kind=DccBossAttackKind.JumpSlam,TelegraphSeconds=0.55f,ActiveSeconds=0.45f,RecoverySeconds=1.1f,ProjectileCount=8,ProjectileSpeed=7.0f,RangeMeters=5.5f,Damage=34f}
                        ]
                    }
                ]
            };
        }
        return new DccBossPatternRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"DragonKnightBoss":Name,
            Archetype="DragonKnight",
            Phases=[
                new DccBossPhase{
                    Name="第1形態: 重装剣技",HpThresholdRatio=1.0f,SpeedMultiplier=1.0f,
                    Actions=[
                        new DccBossAttackAction{Name="大薙ぎ払い",Kind=DccBossAttackKind.MeleeArc,TelegraphSeconds=0.48f,ActiveSeconds=0.35f,RecoverySeconds=0.80f,ProjectileCount=0,ProjectileSpeed=0f,RangeMeters=4.2f,Damage=26f},
                        new DccBossAttackAction{Name="火球放射",Kind=DccBossAttackKind.RadialBarrage,TelegraphSeconds=0.52f,ActiveSeconds=0.70f,RecoverySeconds=0.90f,ProjectileCount=10,ProjectileSpeed=7.2f,RangeMeters=8.5f,Damage=20f}
                    ]
                },
                new DccBossPhase{
                    Name="第2形態: 紅蓮覚醒",HpThresholdRatio=0.45f,SpeedMultiplier=1.25f,
                    Actions=[
                        new DccBossAttackAction{Name="跳躍竜砕き",Kind=DccBossAttackKind.JumpSlam,TelegraphSeconds=0.55f,ActiveSeconds=0.40f,RecoverySeconds=1.05f,ProjectileCount=12,ProjectileSpeed=8.2f,RangeMeters=6.0f,Damage=36f},
                        new DccBossAttackAction{Name="紅蓮渦巻き弾幕",Kind=DccBossAttackKind.SpiralBarrage,TelegraphSeconds=0.44f,ActiveSeconds=1.10f,RecoverySeconds=0.95f,ProjectileCount=16,ProjectileSpeed=7.6f,RangeMeters=9.5f,Damage=24f}
                    ]
                }
            ]
        };
    }
}

public sealed record DccBossProjectileSample(Vector2 Position,Vector2 Velocity,float Radius);

public sealed record DccBossFairnessIssue(string PhaseName,string ActionName,string Reason);

public sealed record DccBossFairnessReport(
    int PhaseCount,
    int ActionCount,
    IReadOnlyList<DccBossFairnessIssue> Issues,
    bool IsFair,
    string Summary);

/// <summary>
/// ボス行動パターンの理不尽判定（回避不能・予兆不足・反撃窓不足）、弾幕軌道サンプル、
/// エンジン向け C# 行動定義生成を行うエンジン。
/// </summary>
public static class DccBossPatternEngine{
    public static DccBossFairnessReport AuditFairness(DccBossPatternRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Issues=new List<DccBossFairnessIssue>();
        var Actions=0;
        var MinTelegraph=Math.Max(0.28f,Recipe.PlayerDodgeWindowSeconds);

        foreach(var Phase in Recipe.Phases){
            var SpeedMul=Math.Max(0.5f,Phase.SpeedMultiplier);
            foreach(var Act in Phase.Actions){
                Actions++;
                var EffectiveTelegraph=Act.TelegraphSeconds/SpeedMul;
                if(EffectiveTelegraph<MinTelegraph){
                    Issues.Add(new(Phase.Name,Act.Name,$"予兆時間が短すぎます ({EffectiveTelegraph:0.00}s < {MinTelegraph:0.00}s)"));
                }
                if(Act.RecoverySeconds<0.35f){
                    Issues.Add(new(Phase.Name,Act.Name,$"攻撃後の硬直（反撃チャンス）が不足しています ({Act.RecoverySeconds:0.00}s < 0.35s)"));
                }
                if(Act.Kind is DccBossAttackKind.RadialBarrage or DccBossAttackKind.SpiralBarrage&&Act.ProjectileCount>36){
                    Issues.Add(new(Phase.Name,Act.Name,$"弾数過密 ({Act.ProjectileCount}発 > 36発) で回避隙間が潰れる恐れがあります"));
                }
            }
        }

        var IsFair=Actions>0&&Issues.Count==0;
        var Summary=$"ボス公平性監査「{Recipe.Name}」: {Recipe.Phases.Count}フェーズ / {Actions}技 / 理不尽警告 {Issues.Count}件 → {(IsFair?"フェア（回避可能）":"要調整")}";
        return new DccBossFairnessReport(Recipe.Phases.Count,Actions,Issues,IsFair,Summary);
    }

    public static int AutoMakeFair(DccBossPatternRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Fixed=0;
        var MinTelegraph=Math.Max(0.30f,Recipe.PlayerDodgeWindowSeconds+0.04f);
        foreach(var Phase in Recipe.Phases){
            var SpeedMul=Math.Max(0.5f,Phase.SpeedMultiplier);
            foreach(var Act in Phase.Actions){
                if(Act.TelegraphSeconds/SpeedMul<MinTelegraph){
                    Act.TelegraphSeconds=MinTelegraph*SpeedMul;
                    Fixed++;
                }
                if(Act.RecoverySeconds<0.45f){
                    Act.RecoverySeconds=0.45f;
                    Fixed++;
                }
                if(Act.Kind is DccBossAttackKind.RadialBarrage or DccBossAttackKind.SpiralBarrage&&Act.ProjectileCount>32){
                    Act.ProjectileCount=24;
                    Fixed++;
                }
            }
        }
        return Fixed;
    }

    public static IReadOnlyList<DccBossProjectileSample> SampleProjectiles(DccBossAttackAction Action,float ElapsedSeconds){
        ArgumentNullException.ThrowIfNull(Action);
        var List=new List<DccBossProjectileSample>();
        var T=Math.Clamp(ElapsedSeconds,0.05f,2.0f);
        var Count=Math.Max(1,Action.ProjectileCount);
        var Speed=Math.Max(1.0f,Action.ProjectileSpeed);

        if(Action.Kind==DccBossAttackKind.RadialBarrage||Action.Kind==DccBossAttackKind.JumpSlam){
            for(var I=0;I<Count;I++){
                var Ang=MathF.Tau*I/Count;
                var Dir=new Vector2(MathF.Cos(Ang),MathF.Sin(Ang));
                List.Add(new(Dir*Speed*T,Dir*Speed,0.22f));
            }
        }else if(Action.Kind==DccBossAttackKind.SpiralBarrage){
            for(var I=0;I<Count;I++){
                var WaveT=Math.Max(0.08f,T-I*0.04f);
                var Ang=I*0.48f+T*1.6f;
                var Dir=new Vector2(MathF.Cos(Ang),MathF.Sin(Ang));
                List.Add(new(Dir*Speed*WaveT,Dir*Speed,0.20f));
            }
        }else{
            var Dir=new Vector2(MathF.Cos(T*1.2f),MathF.Sin(T*1.2f));
            List.Add(new(Dir*Action.RangeMeters*0.6f,Dir*Speed,0.45f));
        }
        return List;
    }

    public static string GenerateBehaviorSummaryCode(DccBossPatternRecipe Recipe){
        var Sb=new StringBuilder();
        Sb.AppendLine($"// Auto-generated Boss AI Pattern: {Recipe.Name} ({Recipe.Archetype})");
        foreach(var P in Recipe.Phases){
            Sb.AppendLine($"// Phase: {P.Name} (HP <= {P.HpThresholdRatio*100f:0}%, Speed x{P.SpeedMultiplier:0.00})");
            foreach(var A in P.Actions){
                Sb.AppendLine($"//   - {A.Name} [{A.Kind}] telegraph={A.TelegraphSeconds:0.00}s recovery={A.RecoverySeconds:0.00}s dmg={A.Damage:0}");
            }
        }
        return Sb.ToString();
    }
}
