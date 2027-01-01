using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccDifficultyPreset{
    Casual,
    Standard,
    Hardcore
}

/// <summary>
/// 模擬の戦いに使う数値。<see cref="Sources"/> で結び付けた値は、ゲームのデータ（<c>.cgeasset</c>）から読み、書き戻せる。
/// </summary>
public sealed class DccBalanceRecipe{
    public const string Folder="Assets/Data";
    public const string Suffix=".balance.json";
    public required string Name{get;set;}
    public DccDifficultyPreset Difficulty{get;set;}=DccDifficultyPreset.Standard;
    public int MaxLevel{get;set;}=20;
    public float PlayerBaseHp{get;set;}=120f;
    public float PlayerHpPerLevel{get;set;}=28f;
    public float PlayerBaseAttack{get;set;}=24f;
    public float PlayerAttackPerLevel{get;set;}=6.5f;
    public float PlayerBaseDefense{get;set;}=8f;
    public float PlayerCritRate{get;set;}=0.15f;
    public float PlayerAttackIntervalSec{get;set;}=1.1f;

    public float EnemyBaseHp{get;set;}=110f;
    public float EnemyHpPerLevel{get;set;}=26f;
    public float EnemyBaseAttack{get;set;}=19f;
    public float EnemyAttackPerLevel{get;set;}=5.4f;
    public float EnemyBaseDefense{get;set;}=6f;
    public float EnemyAttackIntervalSec{get;set;}=1.35f;
    public float RareDropRate{get;set;}=0.18f;
    /// <summary>計算の値の名前と、そのもとになるゲームのデータの場所（<c>Assets/敵.cgeasset#Hp</c>）。ここにない値は、打ち込んだ値。</summary>
    public Dictionary<string,string> Sources{get;set;}=[];

    public DccBalanceRecipe Copy()=>ReadJson(this.ToJson());

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccBalanceRecipe);

    public static DccBalanceRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccBalanceRecipe)
            ??throw new InvalidOperationException("バランスレシピの読み込みに失敗しました。");
    }

    public static DccBalanceRecipe CreatePreset(string Preset,string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "casual" or "easy" or "カジュアル" or "やさしい"=>new DccBalanceRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"CasualBalance":Name,
                Difficulty=DccDifficultyPreset.Casual,
                EnemyBaseHp=85f,EnemyHpPerLevel=20f,EnemyBaseAttack=14f,EnemyAttackPerLevel=4.0f,RareDropRate=0.28f
            },
            "hardcore" or "hard" or "ハード" or "難しい"=>new DccBalanceRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"HardcoreBalance":Name,
                Difficulty=DccDifficultyPreset.Hardcore,
                EnemyBaseHp=145f,EnemyHpPerLevel=34f,EnemyBaseAttack=25f,EnemyAttackPerLevel=6.8f,RareDropRate=0.12f
            },
            "" or "standard" or "normal" or "標準" or "普通"=>new DccBalanceRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"StandardBalance":Name,
                Difficulty=DccDifficultyPreset.Standard
            },
            _=>throw new ArgumentException($"見本の難しさ「{Preset}」はありません。casual（やさしい）、standard（標準）、hardcore（難しい）から選んでください。",nameof(Preset))
        };
    }
}

public sealed record DccLevelCurvePoint(int Level,float PlayerHp,float PlayerAttack,float EnemyHp,float EnemyAttack,int RequiredExp);

public sealed record DccBattleSimulationReport(
    int TestLevel,
    int BattleCount,
    int Wins,
    float WinRate,
    float AverageKillSeconds,
    float AverageRemainingHpRatio,
    float ExpectedRareDropsPer100,
    bool IsBalanced,
    IReadOnlyList<DccLevelCurvePoint> Curves,
    string Summary);

/// <summary>
/// 1 対 1 の戦いを何度も計算して、勝つ割合と時間を見積もる。ゲームそのものは動かさない。
/// </summary>
public static class DccBalanceSimulator{
    /// <summary>計算の前提。結果と一緒に見せる。</summary>
    public const string Assumptions="1 対 1 で、攻撃の間隔ごとに互いに必ず当てる計算です。与える量は「攻撃×0.88～1.12－相手の守り×0.6」（最低 1）、急所は 1.65 倍、120 秒で引き分け。回避、回復、技、移動は入っていません。勝つ割合 60～95%、倒す時間の平均 3～35 秒を「目安の中」とします。";
    public static IReadOnlyList<DccLevelCurvePoint> BuildCurves(DccBalanceRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        DccBalanceValues.Validate(Recipe);
        var Max=Math.Clamp(Recipe.MaxLevel,1,99);
        var List=new List<DccLevelCurvePoint>(Max);
        for(var Lv=1;Lv<=Max;Lv++){
            var Step=Lv-1;
            var PHp=Recipe.PlayerBaseHp+Recipe.PlayerHpPerLevel*Step;
            var PAtk=Recipe.PlayerBaseAttack+Recipe.PlayerAttackPerLevel*Step;
            var EHp=Recipe.EnemyBaseHp+Recipe.EnemyHpPerLevel*Step;
            var EAtk=Recipe.EnemyBaseAttack+Recipe.EnemyAttackPerLevel*Step;
            var Exp=(int)MathF.Round(100f*MathF.Pow(Lv,1.55f));
            List.Add(new(Lv,PHp,PAtk,EHp,EAtk,Exp));
        }
        return List;
    }

    public static DccBattleSimulationReport SimulateBattles(DccBalanceRecipe Recipe,int TestLevel=5,int BattleCount=100,int Seed=42){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Curves=BuildCurves(Recipe);
        var Lv=Math.Clamp(TestLevel,1,Curves.Count);
        var Point=Curves[Lv-1];
        var Count=Math.Clamp(BattleCount,10,1000);
        var Rng=new Random(Seed);

        var Wins=0;
        var KillSecSum=0f;
        var RemHpSum=0f;
        var RareDrops=0;
        var PInterval=Math.Max(0.25f,Recipe.PlayerAttackIntervalSec);
        var EInterval=Math.Max(0.25f,Recipe.EnemyAttackIntervalSec);

        for(var B=0;B<Count;B++){
            var PHp=Point.PlayerHp;
            var EHp=Point.EnemyHp;
            var NextP=PInterval;
            var NextE=EInterval;
            var Time=0f;
            while(PHp>0f&&EHp>0f&&Time<120f){
                if(NextP<=NextE){
                    Time=NextP;
                    NextP+=PInterval;
                    var Variance=0.88f+(float)Rng.NextDouble()*0.24f;
                    var Crit=Rng.NextDouble()<Recipe.PlayerCritRate?1.65f:1.0f;
                    var Dmg=Math.Max(1f,(Point.PlayerAttack*Variance-Recipe.EnemyBaseDefense*0.6f)*Crit);
                    EHp-=Dmg;
                }else{
                    Time=NextE;
                    NextE+=EInterval;
                    var Variance=0.88f+(float)Rng.NextDouble()*0.24f;
                    var Dmg=Math.Max(1f,Point.EnemyAttack*Variance-Recipe.PlayerBaseDefense*0.6f);
                    PHp-=Dmg;
                }
            }
            if(EHp<=0f&&PHp>0f){
                Wins++;
                KillSecSum+=Time;
                RemHpSum+=PHp/Math.Max(1f,Point.PlayerHp);
                if(Rng.NextDouble()<Recipe.RareDropRate){RareDrops++;}
            }
        }

        var WinRate=Wins/(float)Count;
        var AvgKill=Wins>0?KillSecSum/Wins:0f;
        var AvgRemHp=Wins>0?RemHpSum/Wins:0f;
        var DropsPer100=RareDrops*(100f/Count);
        var IsBalanced=WinRate is >=0.60f and <=0.95f&&AvgKill is >=3.0f and <=35.0f;
        var Summary=$"模擬の戦い Lv.{Lv}（{Count} 戦）: 勝つ割合 {WinRate*100f:0.#}% / 倒すまで平均 {(Wins>0?$"{AvgKill:0.0} 秒":"なし（勝ちが 0 回）")} / 残る HP {AvgRemHp*100f:0.#}% / 珍しい物 100 戦で {DropsPer100:0.#} 個 → {(IsBalanced?"目安の中":"目安の外")}";
        return new DccBattleSimulationReport(Lv,Count,Wins,WinRate,AvgKill,AvgRemHp,DropsPer100,IsBalanced,Curves,Summary);
    }

    /// <summary>目安に入るように、敵の値だけを変える。HP で倒す時間を、攻撃で勝つ割合を合わせる。届かないときは、攻撃を元のままにする。</summary>
    public static DccBattleSimulationReport AutoTune(DccBalanceRecipe Recipe,int TestLevel=5){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Report=SimulateBattles(Recipe,TestLevel);
        if(Report.IsBalanced){return Report;}
        // 1 回も勝てないと倒す時間は測れない。与える量の平均から見積もる
        var Point=Report.Curves[Report.TestLevel-1];
        var Damage=Math.Max(1f,Point.PlayerAttack-Recipe.EnemyBaseDefense*0.6f)*(1f+Recipe.PlayerCritRate*0.65f);
        var Seconds=Point.EnemyHp/Damage*Math.Max(0.25f,Recipe.PlayerAttackIntervalSec);
        var Goal=Math.Clamp(Seconds,5f,28f);
        if(Goal!=Seconds){
            Recipe.EnemyBaseHp*=Goal/Seconds;
            Recipe.EnemyHpPerLevel*=Goal/Seconds;
        }
        var (Attack,PerLevel)=(Recipe.EnemyBaseAttack,Recipe.EnemyAttackPerLevel);
        var (Low,High)=(0f,0f);
        var Scale=1f;
        for(var Iter=0;Iter<40&&Scale is >0.001f and <1000f&&Math.Max(Attack,PerLevel)*Scale<1e6f;Iter++){
            (Recipe.EnemyBaseAttack,Recipe.EnemyAttackPerLevel)=(Attack*Scale,PerLevel*Scale);
            Report=SimulateBattles(Recipe,TestLevel);
            if(Report.IsBalanced){return Report;}
            if(Report.WinRate>0.95f){
                Low=Scale;
            }else if(Report.WinRate<0.60f){
                High=Scale;
            }else{
                break;
            }
            if(High==0f){
                Scale*=1.5f;
            }else if(Low==0f){
                Scale/=1.5f;
            }else{
                Scale=(Low+High)*0.5f;
            }
        }
        (Recipe.EnemyBaseAttack,Recipe.EnemyAttackPerLevel)=(Attack,PerLevel);
        return SimulateBattles(Recipe,TestLevel);
    }
}
