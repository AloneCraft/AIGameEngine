using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>戦いの計算に使う値 1 つの、名前と範囲。</summary>
/// <param name="Key">編集データの中の名前。</param>
public sealed record DccBalanceValue(string Key,Func<string> LabelText,float Min,float Max,Func<DccBalanceRecipe,float> Get,Action<DccBalanceRecipe,float> Set){
    /// <summary>今の表示言語での名前。</summary>
    public string Label=>this.LabelText();
}

/// <summary>画面、データとの結び付け、検査で、同じ値の一覧を使う。</summary>
public static class DccBalanceValues{
    private const float Large=10_000_000f;

    public static IReadOnlyList<DccBalanceValue> All{get;}=[
        new("PlayerBaseHp",static ()=>T("自分の HP","Your HP","HP propia","自身 HP","내 HP"),1f,Large,static Recipe=>Recipe.PlayerBaseHp,static (Recipe,Value)=>Recipe.PlayerBaseHp=Value),
        new("PlayerHpPerLevel",static ()=>T("自分の HP の伸び","Your HP growth","Crecimiento de HP propia","自身 HP 成长","내 HP 성장"),0f,Large,static Recipe=>Recipe.PlayerHpPerLevel,static (Recipe,Value)=>Recipe.PlayerHpPerLevel=Value),
        new("PlayerBaseAttack",static ()=>T("自分の攻撃","Your attack","Ataque propio","自身攻击","내 공격"),0f,Large,static Recipe=>Recipe.PlayerBaseAttack,static (Recipe,Value)=>Recipe.PlayerBaseAttack=Value),
        new("PlayerAttackPerLevel",static ()=>T("自分の攻撃の伸び","Your attack growth","Crecimiento de ataque propio","自身攻击成长","내 공격 성장"),0f,Large,static Recipe=>Recipe.PlayerAttackPerLevel,static (Recipe,Value)=>Recipe.PlayerAttackPerLevel=Value),
        new("PlayerBaseDefense",static ()=>T("自分の守り","Your defense","Defensa propia","自身防御","내 방어"),0f,Large,static Recipe=>Recipe.PlayerBaseDefense,static (Recipe,Value)=>Recipe.PlayerBaseDefense=Value),
        new("PlayerCritRate",static ()=>T("自分の急所の割合","Your critical rate","Índice de crítico propio","自身暴击率","내 급소 확률"),0f,1f,static Recipe=>Recipe.PlayerCritRate,static (Recipe,Value)=>Recipe.PlayerCritRate=Value),
        new("PlayerAttackIntervalSec",static ()=>T("自分の攻撃の間隔[秒]","Your attack interval [s]","Intervalo de ataque propio [s]","自身攻击间隔[秒]","내 공격 간격[초]"),0.25f,60f,static Recipe=>Recipe.PlayerAttackIntervalSec,static (Recipe,Value)=>Recipe.PlayerAttackIntervalSec=Value),
        new("EnemyBaseHp",static ()=>T("敵の HP","Enemy HP","HP del enemigo","敌人 HP","적 HP"),1f,Large,static Recipe=>Recipe.EnemyBaseHp,static (Recipe,Value)=>Recipe.EnemyBaseHp=Value),
        new("EnemyHpPerLevel",static ()=>T("敵の HP の伸び","Enemy HP growth","Crecimiento de HP del enemigo","敌人 HP 成长","적 HP 성장"),0f,Large,static Recipe=>Recipe.EnemyHpPerLevel,static (Recipe,Value)=>Recipe.EnemyHpPerLevel=Value),
        new("EnemyBaseAttack",static ()=>T("敵の攻撃","Enemy attack","Ataque del enemigo","敌人攻击","적 공격"),0f,Large,static Recipe=>Recipe.EnemyBaseAttack,static (Recipe,Value)=>Recipe.EnemyBaseAttack=Value),
        new("EnemyAttackPerLevel",static ()=>T("敵の攻撃の伸び","Enemy attack growth","Crecimiento de ataque del enemigo","敌人攻击成长","적 공격 성장"),0f,Large,static Recipe=>Recipe.EnemyAttackPerLevel,static (Recipe,Value)=>Recipe.EnemyAttackPerLevel=Value),
        new("EnemyBaseDefense",static ()=>T("敵の守り","Enemy defense","Defensa del enemigo","敌人防御","적 방어"),0f,Large,static Recipe=>Recipe.EnemyBaseDefense,static (Recipe,Value)=>Recipe.EnemyBaseDefense=Value),
        new("EnemyAttackIntervalSec",static ()=>T("敵の攻撃の間隔[秒]","Enemy attack interval [s]","Intervalo de ataque del enemigo [s]","敌人攻击间隔[秒]","적 공격 간격[초]"),0.25f,60f,static Recipe=>Recipe.EnemyAttackIntervalSec,static (Recipe,Value)=>Recipe.EnemyAttackIntervalSec=Value),
        new("RareDropRate",static ()=>T("珍しい物が出る割合","Rare drop rate","Probabilidad de objeto raro","稀有物品出现率","희귀품 등장 확률"),0f,1f,static Recipe=>Recipe.RareDropRate,static (Recipe,Value)=>Recipe.RareDropRate=Value),
    ];

    /// <summary>計算できない値があれば、黙って直さずに断る。</summary>
    public static void Validate(DccBalanceRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        foreach(var Value in All){
            var Number=Value.Get(Recipe);
            if(!(Number>=Value.Min&&Number<=Value.Max)){throw new InvalidOperationException(T($"「{Value.Label}」の {Number:0.###} は計算できません。{Value.Min:0.##}～{Value.Max:#,0.##} にしてください。",$"Cannot calculate with {Number:0.###} for “{Value.Label}”. Use a value from {Value.Min:0.##} to {Value.Max:#,0.##}.",$"No se puede calcular con {Number:0.###} en “{Value.Label}”. Usa un valor de {Value.Min:0.##} a {Value.Max:#,0.##}.",$"无法用 {Number:0.###} 计算“{Value.Label}”。请设为 {Value.Min:0.##}～{Value.Max:#,0.##}。",$"'{Value.Label}'의 {Number:0.###}은(는) 계산할 수 없습니다. {Value.Min:0.##}～{Value.Max:#,0.##}(으)로 하세요."));}
        }
    }
}
