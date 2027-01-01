namespace AIGameEngine.Authoring.Dcc;

/// <summary>戦いの計算に使う値 1 つの、名前と範囲。</summary>
/// <param name="Key">編集データの中の名前。</param>
public sealed record DccBalanceValue(string Key,string Label,float Min,float Max,Func<DccBalanceRecipe,float> Get,Action<DccBalanceRecipe,float> Set);

/// <summary>画面、データとの結び付け、検査で、同じ値の一覧を使う。</summary>
public static class DccBalanceValues{
    private const float Large=10_000_000f;

    public static IReadOnlyList<DccBalanceValue> All{get;}=[
        new("PlayerBaseHp","自分の HP",1f,Large,static Recipe=>Recipe.PlayerBaseHp,static (Recipe,Value)=>Recipe.PlayerBaseHp=Value),
        new("PlayerHpPerLevel","自分の HP の伸び",0f,Large,static Recipe=>Recipe.PlayerHpPerLevel,static (Recipe,Value)=>Recipe.PlayerHpPerLevel=Value),
        new("PlayerBaseAttack","自分の攻撃",0f,Large,static Recipe=>Recipe.PlayerBaseAttack,static (Recipe,Value)=>Recipe.PlayerBaseAttack=Value),
        new("PlayerAttackPerLevel","自分の攻撃の伸び",0f,Large,static Recipe=>Recipe.PlayerAttackPerLevel,static (Recipe,Value)=>Recipe.PlayerAttackPerLevel=Value),
        new("PlayerBaseDefense","自分の守り",0f,Large,static Recipe=>Recipe.PlayerBaseDefense,static (Recipe,Value)=>Recipe.PlayerBaseDefense=Value),
        new("PlayerCritRate","自分の急所の割合",0f,1f,static Recipe=>Recipe.PlayerCritRate,static (Recipe,Value)=>Recipe.PlayerCritRate=Value),
        new("PlayerAttackIntervalSec","自分の攻撃の間隔[秒]",0.25f,60f,static Recipe=>Recipe.PlayerAttackIntervalSec,static (Recipe,Value)=>Recipe.PlayerAttackIntervalSec=Value),
        new("EnemyBaseHp","敵の HP",1f,Large,static Recipe=>Recipe.EnemyBaseHp,static (Recipe,Value)=>Recipe.EnemyBaseHp=Value),
        new("EnemyHpPerLevel","敵の HP の伸び",0f,Large,static Recipe=>Recipe.EnemyHpPerLevel,static (Recipe,Value)=>Recipe.EnemyHpPerLevel=Value),
        new("EnemyBaseAttack","敵の攻撃",0f,Large,static Recipe=>Recipe.EnemyBaseAttack,static (Recipe,Value)=>Recipe.EnemyBaseAttack=Value),
        new("EnemyAttackPerLevel","敵の攻撃の伸び",0f,Large,static Recipe=>Recipe.EnemyAttackPerLevel,static (Recipe,Value)=>Recipe.EnemyAttackPerLevel=Value),
        new("EnemyBaseDefense","敵の守り",0f,Large,static Recipe=>Recipe.EnemyBaseDefense,static (Recipe,Value)=>Recipe.EnemyBaseDefense=Value),
        new("EnemyAttackIntervalSec","敵の攻撃の間隔[秒]",0.25f,60f,static Recipe=>Recipe.EnemyAttackIntervalSec,static (Recipe,Value)=>Recipe.EnemyAttackIntervalSec=Value),
        new("RareDropRate","珍しい物が出る割合",0f,1f,static Recipe=>Recipe.RareDropRate,static (Recipe,Value)=>Recipe.RareDropRate=Value),
    ];

    /// <summary>計算できない値があれば、黙って直さずに断る。</summary>
    public static void Validate(DccBalanceRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        foreach(var Value in All){
            var Number=Value.Get(Recipe);
            if(!(Number>=Value.Min&&Number<=Value.Max)){throw new InvalidOperationException($"「{Value.Label}」の {Number:0.###} は計算できません。{Value.Min:0.##}～{Value.Max:#,0.##} にしてください。");}
        }
    }
}
