using System.Numerics;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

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
    /// <summary>届く距離。跳んで落ちる技では、落ちた所から危ない円の半径。</summary>
    public float RangeMeters{get;set;}=6.0f;
    public float Damage{get;set;}=24f;
    /// <summary>剣やレーザーが通る、正面を真ん中にした角度。</summary>
    public float ArcDegrees{get;set;}=120f;
    /// <summary>相手がこの距離の間にいるときだけ、この技を出す。跳んで落ちる技のほかは、届かない距離では出さない。</summary>
    public float NearMeters{get;set;}
    public float FarMeters{get;set;}=12f;
}

public sealed class DccBossPhase{
    public required string Name{get;set;}
    /// <summary>残りの体力の割合がこれ以下になると、この段階に入る。初めの段階は 1。</summary>
    public float HpThresholdRatio{get;set;}=1.0f;
    /// <summary>予備動作と隙の速さ。2 なら半分の時間になる。</summary>
    public float SpeedMultiplier{get;set;}=1.0f;
    public List<DccBossAttackAction> Actions{get;set;}=[];
}

/// <summary>ボスの技と体力の段階。避けられるかを調べるための、遊ぶ人の動きの目安も持つ。</summary>
public sealed class DccBossPatternRecipe{
    public const string Folder="Assets/Ai";
    public const string Suffix=".boss.json";

    public required string Name{get;set;}
    public string Archetype{get;set;}="DragonKnight";
    public float MaxHealth{get;set;}=500f;
    /// <summary>相手に気づく距離。</summary>
    public float SightMeters{get;set;}=20f;
    /// <summary>技が届かないときに、相手へ歩く速さ。0 なら動かない。</summary>
    public float WalkMetersPerSecond{get;set;}=2.5f;
    /// <summary>遊ぶ人が予備動作に気づいて、動き始めるまでの秒。</summary>
    public float PlayerDodgeWindowSeconds{get;set;}=0.28f;
    /// <summary>遊ぶ人の走る速さ（m/s）。標準のキャラクターは 6。</summary>
    public float PlayerSpeedMetersPerSecond{get;set;}=6f;
    public List<DccBossPhase> Phases{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccBossPatternRecipe);

    public static DccBossPatternRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccBossPatternRecipe);
        if(Recipe?.Phases is not {Count:>0}||Recipe.Phases.Any(static Phase=>Phase.Actions==null)){throw new InvalidDataException(T("ボスの編集データではありません。","This is not boss edit data.","No son datos de edición de un jefe.","不是首领的编辑数据。","보스 편집 데이터가 아닙니다."));}
        return Recipe;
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
                            new DccBossAttackAction{Name="星屑インパクト",Kind=DccBossAttackKind.JumpSlam,TelegraphSeconds=1.20f,ActiveSeconds=0.45f,RecoverySeconds=1.1f,ProjectileCount=8,ProjectileSpeed=7.0f,RangeMeters=4.0f,Damage=34f}
                        ]
                    }
                ]
            };
        }
        if(Key is not("dragon_knight" or "dragon" or "")){
            throw new ArgumentException(T($"ボスの見本「{Preset}」はありません。dragon_knight か bullet_witch を指定してください。",$"There is no boss sample “{Preset}”. Specify dragon_knight or bullet_witch.",$"No existe la muestra de jefe “{Preset}”. Indica dragon_knight o bullet_witch.",$"没有首领示例“{Preset}”。请指定 dragon_knight 或 bullet_witch。",$"보스 견본 '{Preset}'은(는) 없습니다. dragon_knight 또는 bullet_witch를 지정하세요."),nameof(Preset));
        }
        return new DccBossPatternRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"DragonKnightBoss":Name,
            Archetype="DragonKnight",
            Phases=[
                new DccBossPhase{
                    Name="第1形態: 重装剣技",HpThresholdRatio=1.0f,SpeedMultiplier=1.0f,
                    Actions=[
                        new DccBossAttackAction{Name="大薙ぎ払い",Kind=DccBossAttackKind.MeleeArc,TelegraphSeconds=0.60f,ActiveSeconds=0.35f,RecoverySeconds=0.80f,ProjectileCount=0,ProjectileSpeed=0f,RangeMeters=4.2f,Damage=26f},
                        new DccBossAttackAction{Name="火球放射",Kind=DccBossAttackKind.RadialBarrage,TelegraphSeconds=0.52f,ActiveSeconds=0.70f,RecoverySeconds=0.90f,ProjectileCount=10,ProjectileSpeed=7.2f,RangeMeters=8.5f,Damage=20f}
                    ]
                },
                new DccBossPhase{
                    Name="第2形態: 紅蓮覚醒",HpThresholdRatio=0.45f,SpeedMultiplier=1.25f,
                    Actions=[
                        new DccBossAttackAction{Name="跳躍竜砕き",Kind=DccBossAttackKind.JumpSlam,TelegraphSeconds=1.20f,ActiveSeconds=0.40f,RecoverySeconds=1.05f,ProjectileCount=12,ProjectileSpeed=8.2f,RangeMeters=4.0f,Damage=36f},
                        new DccBossAttackAction{Name="紅蓮渦巻き弾幕",Kind=DccBossAttackKind.SpiralBarrage,TelegraphSeconds=0.44f,ActiveSeconds=1.10f,RecoverySeconds=0.95f,ProjectileCount=16,ProjectileSpeed=7.6f,RangeMeters=9.5f,Damage=24f}
                    ]
                }
            ]
        };
    }
}
