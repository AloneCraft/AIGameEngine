using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccDifficultyPreset{
    Casual,
    Standard,
    Hardcore
}

/// <summary>
/// ゲームバランス・成長カーブ・ドロップ率・模擬バトル用レシピ（DataAssets 互換 JSON 出力対応）。
/// </summary>
public sealed class DccBalanceRecipe{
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

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccBalanceRecipe);

    public static DccBalanceRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccBalanceRecipe)
            ??throw new InvalidOperationException("バランスレシピの読み込みに失敗しました。");
    }

    public static DccBalanceRecipe CreatePreset(string Preset,string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "casual" or "easy" or "カジュアル"=>new DccBalanceRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"CasualBalance":Name,
                Difficulty=DccDifficultyPreset.Casual,
                EnemyBaseHp=85f,EnemyHpPerLevel=20f,EnemyBaseAttack=14f,EnemyAttackPerLevel=4.0f,RareDropRate=0.28f
            },
            "hardcore" or "hard" or "ハード"=>new DccBalanceRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"HardcoreBalance":Name,
                Difficulty=DccDifficultyPreset.Hardcore,
                EnemyBaseHp=145f,EnemyHpPerLevel=34f,EnemyBaseAttack=25f,EnemyAttackPerLevel=6.8f,RareDropRate=0.12f
            },
            _=>new DccBalanceRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"StandardBalance":Name,
                Difficulty=DccDifficultyPreset.Standard
            }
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
/// 決定的 100 戦模擬バトルシミュレーター＆難易度カーブ自動調整エンジン。
/// </summary>
public static class DccBalanceSimulator{
    public static IReadOnlyList<DccLevelCurvePoint> BuildCurves(DccBalanceRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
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
        var Summary=$"模擬バトル Lv.{Lv} ({Count}戦): 勝率 {WinRate*100f:0.#}% / 平均討伐 {AvgKill:0.0}秒 / 残HP {AvgRemHp*100f:0.#}% / レアドロップ {DropsPer100:0.#}/100戦 → {(IsBalanced?"適正バランス":"要調整")}";
        return new DccBattleSimulationReport(Lv,Count,Wins,WinRate,AvgKill,AvgRemHp,DropsPer100,IsBalanced,Curves,Summary);
    }

    public static DccBattleSimulationReport AutoTune(DccBalanceRecipe Recipe,int TestLevel=5){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Report=SimulateBattles(Recipe,TestLevel,100,42);
        for(var Iter=0;Iter<8&&!Report.IsBalanced;Iter++){
            if(Report.WinRate<0.65f){
                Recipe.EnemyBaseAttack*=0.88f;
                Recipe.EnemyAttackPerLevel*=0.88f;
                Recipe.EnemyBaseHp*=0.90f;
            }else if(Report.WinRate>0.95f){
                Recipe.EnemyBaseAttack*=1.12f;
                Recipe.EnemyAttackPerLevel*=1.12f;
                Recipe.EnemyBaseHp*=1.10f;
            }
            if(Report.AverageKillSeconds>35f){
                Recipe.EnemyBaseHp*=0.85f;
                Recipe.EnemyHpPerLevel*=0.85f;
            }else if(Report.AverageKillSeconds<3.0f){
                Recipe.EnemyBaseHp*=1.25f;
                Recipe.EnemyHpPerLevel*=1.25f;
            }
            Report=SimulateBattles(Recipe,TestLevel,100,42);
        }
        return Report;
    }
}
