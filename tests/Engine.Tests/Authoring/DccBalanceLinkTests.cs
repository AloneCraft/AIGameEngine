using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Tests.Authoring;

public sealed class DccBalanceLinkTests:IDisposable{
    private const string Enemy="""
        {
          "schemaVersion": 3,
          "type": "試し.EnemyStats",
          "members": { "Hp": 400, "Attack": 90.5, // 人が書いた注釈
            "Waves": [ { "Hp": 3 } ] }
        }
        """;
    private readonly string Game=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"cge-balance-"+Guid.NewGuid().ToString("N"))).FullName;

    public DccBalanceLinkTests(){
        Directory.CreateDirectory(this.Full("Assets"));
        File.WriteAllText(this.Full("値.cs"),"namespace 試し;public struct EnemyStats{public int Hp;public float Attack;}public struct PlayerStats{public float MaxHp=>1;}");
        File.WriteAllText(this.Full("Assets/敵.cgeasset"),Enemy);
        File.WriteAllText(this.Full("Assets/Player.cgeasset"),"""{"schemaVersion":3,"type":"試し.PlayerStats","members":{"MaxHp":300,"Attack":50}}""");
    }

    public void Dispose()=>Directory.Delete(this.Game,recursive:true);

    private string Full(string Relative)=>Path.Combine(this.Game,Relative);

    [Fact,Trait("Category","Unit")]
    public void Suggest(){
        var Recipe=DccBalanceRecipe.CreatePreset("standard","釣り合い");
        Assert.Equal(4,new DccBalanceLink(this.Game).Suggest(Recipe));
        Assert.Equal("Assets/敵.cgeasset#Hp",Recipe.Sources["EnemyBaseHp"]);
        Assert.Equal("Assets/Player.cgeasset#MaxHp",Recipe.Sources["PlayerBaseHp"]);
        Assert.Empty(new DccBalanceLink(this.Game).Read(Recipe));
        Assert.Equal(400f,Recipe.EnemyBaseHp);
        Assert.Equal(90.5f,Recipe.EnemyBaseAttack);
    }

    [Fact,Trait("Category","Unit")]
    public void WriteBack(){
        var Link=new DccBalanceLink(this.Game);
        var Recipe=DccBalanceRecipe.CreatePreset("standard","釣り合い");
        Link.Suggest(Recipe);
        Link.Read(Recipe);
        {
            //変えた数字だけが替わり、注釈と並びは残る。整数の所は整数になる
            Recipe.EnemyBaseHp=250.4f;
            Recipe.EnemyBaseAttack=40.25f;
            Assert.Equal(2,Link.WriteBack(Recipe).Count);
            Assert.Equal(Enemy.Replace("400","250",StringComparison.Ordinal).Replace("90.5","40.25",StringComparison.Ordinal),File.ReadAllText(this.Full("Assets/敵.cgeasset")));
            Assert.Equal(250f,Recipe.EnemyBaseHp);
            Assert.Empty(Link.Changes(Recipe));
        }
        {
            //読んだ後にほかで書き換えられていれば、どのファイルも変えない
            var Other=File.ReadAllText(this.Full("Assets/Player.cgeasset"));
            File.AppendAllText(this.Full("Assets/敵.cgeasset"),"\n");
            Recipe.PlayerBaseHp=500f;
            Recipe.EnemyBaseHp=100f;
            Assert.Throws<InvalidOperationException>(()=>Link.WriteBack(Recipe));
            Assert.Equal(Other,File.ReadAllText(this.Full("Assets/Player.cgeasset")));
        }
        {
            //結び付けた値がなくなれば、前の値のまま知らせる
            Recipe.Sources["EnemyBaseHp"]="Assets/敵.cgeasset#なし";
            Assert.Single(Link.Read(Recipe));
            Assert.Equal(100f,Recipe.EnemyBaseHp);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void SaveBalanceAsset(){
        var Recipe=DccBalanceRecipe.CreatePreset("hardcore","難しい");
        Recipe.Sources["EnemyBaseHp"]="Assets/敵.cgeasset#Hp";
        var Saved=DccAssetBridge.SaveBalanceAsset(this.Game,Recipe);
        Assert.Equal(Recipe.ToJson(),DccBalanceRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
        Assert.Throws<ArgumentException>(()=>DccBalanceRecipe.CreatePreset("とても難しい"));
        Recipe.PlayerAttackIntervalSec=0f;
        Assert.Throws<InvalidOperationException>(()=>DccBalanceSimulator.SimulateBattles(Recipe));
    }
}
