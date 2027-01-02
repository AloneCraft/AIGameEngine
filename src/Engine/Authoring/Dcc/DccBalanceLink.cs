using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="Label">計算の値の名前。</param>
/// <param name="Source">ゲームのデータの場所。結び付けていなければ空。</param>
public sealed record DccBalanceChange(string Label,string Source,decimal Before,decimal After);

/// <summary>戦いの計算の値と、ゲームのデータの数を結び付ける。</summary>
public sealed class DccBalanceLink{
    private static readonly string[] PlayerWords=["player","hero","プレイヤー","主人公","自分","勇者","jugador","protagonista","héroe","玩家","主角","自己","플레이어","주인공","용사"];
    private static readonly string[] EnemyWords=["enemy","monster","boss","敵","魔物","ボス","enemigo","jefe","敌","怪物","首领","적군","몬스터","마물","보스"];
    private static readonly string[] GrowthWords=["perlevel","growth","伸び","成長","crecimiento","成长","增长","성장"];
    private static readonly (string Value,string[] Words)[] Kinds=[
        ("AttackIntervalSec",["interval","cooldown","間隔","intervalo","recarga","间隔","间歇","간격","재사용"]),
        ("CritRate",["crit","急所","会心","crít","暴击","치명","급소"]),
        ("BaseDefense",["defense","defence","armor","守り","防御","defensa","armadura","护甲","방어"]),
        ("BaseAttack",["attack","damage","攻撃","ataque","daño","攻击","伤害","공격","피해"]),
        ("BaseHp",["hp","health","体力","salud","生命","체력"]),
    ];
    private readonly Dictionary<string,DccDataAsset> Assets=new(StringComparer.OrdinalIgnoreCase);
    private readonly string GameDirectory;

    public DccBalanceLink(string GameDirectory){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        this.GameDirectory=GameDirectory;
    }

    public static string Join(string Asset,string Path)=>$"{Asset}#{Path}";

    private static (string Asset,string Path) Split(string Source){
        var At=Source.LastIndexOf('#');
        if(At<=0){throw new InvalidDataException(T($"データの場所「{Source}」を読めません。",$"Cannot read the data location “{Source}”.",$"No se puede leer la ubicación de datos “{Source}”.",$"无法读取数据位置“{Source}”。",$"데이터 위치 '{Source}'을(를) 읽을 수 없습니다."));}
        return (Source[..At],Source[(At+1)..]);
    }

    private DccDataAsset Open(string Asset){
        if(!this.Assets.TryGetValue(Asset,out var Opened)){this.Assets.Add(Asset,Opened=DccDataAsset.Load(this.GameDirectory,Asset));}
        return Opened;
    }

    /// <summary>計算に使える、ゲームのデータの数の一覧。読めないデータは <paramref name="Problems"/> に書く。</summary>
    public IReadOnlyList<(string Source,DccDataNumber Number)> Candidates(ICollection<string> Problems){
        var Result=new List<(string,DccDataNumber)>();
        foreach(var Asset in DccDataAsset.List(this.GameDirectory)){
            try{
                Result.AddRange(this.Open(Asset).Numbers.Select(Number=>(Join(Asset,Number.Path),Number)));
            }catch(InvalidDataException Error){
                Problems.Add(T($"{Asset}：{Error.Message}",$"{Asset}: {Error.Message}",$"{Asset}: {Error.Message}",$"{Asset}：{Error.Message}",$"{Asset}: {Error.Message}"));
            }
        }
        return Result;
    }

    /// <summary>名前を見て、仮に結び付ける。今の結び付けは変えない。</summary>
    /// <returns>新しく結び付けた数。</returns>
    public int Suggest(DccBalanceRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Before=Recipe.Sources.Count;
        foreach(var (Source,Number) in this.Candidates([])){
            var (Asset,Path)=Split(Source);
            var Owner=Path.ToLowerInvariant();
            if(!Has(Owner,PlayerWords)&&!Has(Owner,EnemyWords)){Owner=System.IO.Path.GetFileNameWithoutExtension(Asset).ToLowerInvariant()+" "+this.Open(Asset).Type.ToLowerInvariant();}
            // どちらとも読める名前は、人に選んでもらう
            if(Has(Owner,PlayerWords)==Has(Owner,EnemyWords)){continue;}
            var Name=Path[(Path.LastIndexOf('.')+1)..].ToLowerInvariant();
            var Kind=Kinds.FirstOrDefault(Entry=>Has(Name,Entry.Words)).Value;
            if(Kind==null){continue;}
            if(Has(Name,GrowthWords)){
                if(Kind is not("BaseHp" or "BaseAttack")){continue;}
                Kind=Kind["Base".Length..]+"PerLevel";
            }
            var Key=(Has(Owner,PlayerWords)?"Player":"Enemy")+Kind;
            var Value=DccBalanceValues.All.FirstOrDefault(Entry=>Entry.Key==Key);
            if(Value==null||(float)Number.Value<Value.Min||(float)Number.Value>Value.Max){continue;}
            Recipe.Sources.TryAdd(Key,Source);
        }
        return Recipe.Sources.Count-Before;
    }

    private static bool Has(string Text,string[] Words)=>Words.Any(Word=>Text.Contains(Word,StringComparison.Ordinal));

    /// <summary>結び付けた値を、ゲームのデータから読み直す。</summary>
    /// <returns>読めなかった値と理由。その値は、前のまま残る。</returns>
    public IReadOnlyList<string> Read(DccBalanceRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        this.Assets.Clear();
        var Problems=new List<string>();
        foreach(var Value in DccBalanceValues.All){
            if(!Recipe.Sources.TryGetValue(Value.Key,out var Source)){continue;}
            try{
                var (Asset,Path)=Split(Source);
                Value.Set(Recipe,(float)this.Open(Asset).Number(Path).Value);
            }catch(Exception Error)when(Error is IOException or InvalidDataException or InvalidOperationException){
                Problems.Add(T($"{Value.Label}：{Error.Message}",$"{Value.Label}: {Error.Message}",$"{Value.Label}: {Error.Message}",$"{Value.Label}：{Error.Message}",$"{Value.Label}: {Error.Message}"));
            }
        }
        return Problems;
    }

    /// <summary>書き戻すと変わる所。まだ書かない。</summary>
    public IReadOnlyList<DccBalanceChange> Changes(DccBalanceRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Result=new List<DccBalanceChange>();
        foreach(var Value in DccBalanceValues.All){
            if(!Recipe.Sources.TryGetValue(Value.Key,out var Source)){continue;}
            var (Asset,Path)=Split(Source);
            var Opened=this.Open(Asset);
            var Before=Opened.Number(Path).Value;
            // 書けるけた数に丸めただけの違いは、変えたことにしない
            if((float)Before==Value.Get(Recipe)){continue;}
            var After=Opened.Fit(Path,Value.Get(Recipe));
            if(After!=Before){Result.Add(new(Value.Label,Source,Before,After));}
        }
        return Result;
    }

    /// <summary>変わった値だけを、ゲームのデータへ書き戻す。1 つでも書けなければ、何も書かない。</summary>
    public IReadOnlyList<DccBalanceChange> WriteBack(DccBalanceRecipe Recipe){
        DccBalanceValues.Validate(Recipe);
        var Changes=this.Changes(Recipe);
        var Files=new Dictionary<string,Dictionary<string,decimal>>(StringComparer.OrdinalIgnoreCase);
        foreach(var Change in Changes){
            var (Asset,Path)=Split(Change.Source);
            if(!Files.TryGetValue(Asset,out var Values)){Files.Add(Asset,Values=[]);}
            if(Values.TryGetValue(Path,out var Other)&&Other!=Change.After){throw new InvalidOperationException(T($"「{Change.Source}」を 2 つの値に使っていて、数が違います。同じ数にするか、結び付けを変えてください。",$"“{Change.Source}” is used for two values with different numbers. Make them equal or change the links.",$"“{Change.Source}” se usa para dos valores con números distintos. Iguálalos o cambia los vínculos.",$"“{Change.Source}”用于两个数值不同的项目。请使数值相同，或更改关联。",$"'{Change.Source}'을(를) 두 값에 사용하는데 수가 다릅니다. 같은 수로 하거나 연결을 바꾸세요."));}
            Values[Path]=Change.After;
        }
        foreach(var Asset in Files.Keys){this.Open(Asset).RequireUnchanged(this.GameDirectory);}
        foreach(var (Asset,Values) in Files){this.Assets[Asset]=this.Open(Asset).Save(this.GameDirectory,Values);}
        this.Read(Recipe);
        return Changes;
    }
}
