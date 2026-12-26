namespace 灯守の旅;
/// <summary>職業、呪文、道具、装備、敵の表。数値の調整はこのファイルだけで行う。</summary>
public enum 職業 { 剣士,拳士,癒し手,術師 }
public enum 効き先 { 敵一体,敵全体,味方一人,味方全体,倒れた味方 }
public enum 種類 { 攻撃,回復,蘇生,魔力回復 }
public sealed record 技(string 名前,int 消費,int 威力,効き先 対象,種類 効果,int 習得レベル=1);
public sealed record 道具(string 名前,int 値段,int 威力,効き先 対象,種類 効果);
public sealed record 装備(string 名前,int 値段,int 攻撃,int 守り,bool 武器,職業[]使える);
public sealed record 敵の型(string 名前,int HP,int 攻撃,int 守り,int 速さ,int 経験,int お金,int 絵,bool 主=false);
public static class 表 {
    public static readonly string[]名前=["ソラ","ゴウ","ユイ","レン"];
    public static readonly 職業[]並び=[職業.剣士,職業.拳士,職業.癒し手,職業.術師];
    public const int 最大レベル=20;
    /// <summary>そのレベルになるのに必要な、合計の経験。</summary>
    public static int 必要経験(int レベル){
        if(レベル<=1){
            return 0;
        }else{
            return 10*(レベル-1)*レベル;
        }
    }
    public static (int HP,int MP,int 力,int 守り,int 速さ)能力(職業 職,int レベル){
        var 段=レベル-1;
        return 職 switch{
            職業.剣士=>(42+段*9,0,11+段*3,6+段*2,6+段),
            職業.拳士=>(36+段*8,0,12+段*3,3+段,10+段*2),
            職業.癒し手=>(30+段*6,14+段*5,6+段,4+段,8+段),
            _=>(26+段*5,18+段*6,4+段,3+段,7+段),
        };
    }
    public static readonly Dictionary<職業,技[]>呪文=new(){
        [職業.剣士]=[],
        [職業.拳士]=[],
        [職業.癒し手]=[
            new("いやし",3,32,効き先.味方一人,種類.回復),
            new("いやしのわ",8,28,効き先.味方全体,種類.回復,3),
            new("よびもどし",12,50,効き先.倒れた味方,種類.蘇生,4),
        ],
        [職業.術師]=[
            new("ひのこ",3,22,効き先.敵一体,種類.攻撃),
            new("こおりつぶ",6,46,効き先.敵一体,種類.攻撃,3),
            new("いなずま",9,30,効き先.敵全体,種類.攻撃,4),
        ],
    };
    public static readonly 道具[]道具一覧=[
        new("やくそう",10,35,効き先.味方一人,種類.回復),
        new("まりょくのみず",60,20,効き先.味方一人,種類.魔力回復),
        new("きつけぐすり",80,30,効き先.倒れた味方,種類.蘇生),
    ];
    public static readonly 装備[]装備一覧=[
        new("てつのつるぎ",90,8,0,true,[職業.剣士]),
        new("あかがねのつるぎ",320,18,0,true,[職業.剣士]),
        new("かわのてぶくろ",60,6,0,true,[職業.拳士]),
        new("はがねのこて",260,15,0,true,[職業.拳士]),
        new("かしのつえ",50,4,0,true,[職業.癒し手,職業.術師]),
        new("ほしのつえ",240,10,0,true,[職業.癒し手,職業.術師]),
        new("たびびとのふく",40,0,3,false,[職業.剣士,職業.拳士,職業.癒し手,職業.術師]),
        new("かわのよろい",120,0,7,false,[職業.剣士,職業.拳士,職業.癒し手]),
        new("くさりよろい",360,0,13,false,[職業.剣士]),
        new("まもりのころも",220,0,9,false,[職業.癒し手,職業.術師]),
    ];
    public static readonly 敵の型 どろんこ=new("どろんこ",16,11,3,4,6,6,0);
    public static readonly 敵の型 よるねずみ=new("よるねずみ",20,14,2,12,8,7,1);
    public static readonly 敵の型 こうもり=new("ひくいこうもり",26,17,4,16,13,11,2);
    public static readonly 敵の型 ほねばん=new("ほねばん",48,23,10,6,24,22,3);
    public static readonly 敵の型 いわがめ=new("いわがめ",66,22,18,3,30,30,4);
    public static readonly 敵の型 かげぐらい=new("かげぐらい",420,34,12,11,400,500,5,true);
}
