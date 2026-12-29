using CSharpGameEngine.Core;
using CSharpGameEngine.Maps;
namespace 灯守の旅;
public enum 場面 { 題,歩き,戦い,終わり }
public enum 鍵 { 上,下,左,右,決定,戻る }
public enum 曲 { なし,村,野,洞,戦い,主,勝ち,終わり }
public enum 効果音 { 決定,取消,打つ,術,回復,宝,階段,やられた }
public sealed class 仲間 {
    public string 名前="";
    public 職業 職;
    public int レベル=1;
    public int 経験;
    public int HP;
    public int MP;
    public int 武器=-1;
    public int 防具=-1;
    public int 最大HP=>表.能力(this.職,this.レベル).HP;
    public int 最大MP=>表.能力(this.職,this.レベル).MP;
    public int 攻撃{
        get{
            var 素=表.能力(this.職,this.レベル).力;
            if(this.武器<0){
                return 素;
            }else{
                return 素+表.装備一覧[this.武器].攻撃;
            }
        }
    }
    public int 守り{
        get{
            var 素=表.能力(this.職,this.レベル).守り;
            if(this.防具<0){
                return 素;
            }else{
                return 素+表.装備一覧[this.防具].守り;
            }
        }
    }
    public int 速さ=>表.能力(this.職,this.レベル).速さ;
    public bool 生きている=>this.HP>0;
}
public sealed record 項目(string 名,Action 実行,bool 使える=true,string 右="");
public sealed class メニュー {
    public string 題="";
    public List<項目>項目=[];
    public int 位置;
    /// <summary>戻るで閉じたときに呼ぶ。null なら閉じるだけ。</summary>
    public Action?戻る;
    public bool 閉じられる=true;
}
/// <summary>
/// ゲーム全体の状態と規則。画面や時間に依存しないので、試験はキーの列だけで最後まで動かせる。
/// 画面の側は <see cref="表示中"/> と <see cref="メニュー列"/> を読んで描き、歩きは <see cref="着いた"/> で伝える。
/// </summary>
public sealed partial class 進行 {
    public 場面 今=場面.題;
    public 場所 どこ=場所.村;
    public int X=12;
    public int Y=10;
    /// <summary>0 下、1 上、2 左、3 右。</summary>
    public int 向き;
    /// <summary>歩き以外の理由で場所が変わるたびに増える。画面の側は、これを見て主人公を置き直す。</summary>
    public int 移動番号;
    public readonly List<仲間>一行=[];
    public int お金;
    public readonly int[]持ち物=new int[表.道具一覧.Length];
    public readonly HashSet<string>開けた箱=[];
    public bool 主を倒した;
    public DeterministicRandom くじ=new(1);
    public string?表示中;
    /// <summary>言葉が変わるたびに増える。画面の側は、これで文字送りを始め直す。</summary>
    public int 表示番号;
    public readonly List<メニュー>メニュー列=[];
    public readonly Queue<効果音>鳴らす=[];
    public bool 続きがある;
    public bool 保存を頼む;
    public bool 読込を頼む;
    private readonly List<Func<string?>>手順=[];
    private int 差し込み=-1;
    private int 歩数;
    public readonly 地図帳 帳;
    /// <summary>今の地図で、差し替えて描くイベント（開けた箱、倒した主）。</summary>
    public readonly Dictionary<string,char>差し替え=[];
    public 進行(地図帳 帳){
        this.帳=帳;
        this.題を開く();
    }
    public bool 歩ける=>this.今==場面.歩き&&this.表示中 is null&&this.手順.Count==0&&this.メニュー列.Count==0;
    public TileMapDocument 地=>this.帳[this.どこ];
    private void 差し替える(){
        this.差し替え.Clear();
        foreach(var 出来事 in this.地.Events){
            if(出来事.Kind==TileMapEventKind.Chest&&this.開けた箱.Contains(this.箱の名(出来事))){ this.差し替え[出来事.Id]='c'; }
            if(出来事.Tag=="主"&&this.主を倒した){ this.差し替え[出来事.Id]='\0'; }
        }
    }
    public 曲 今の曲=>this.今 switch{
        場面.戦い when this.相手.Count>0&&this.相手[0].型.主=>曲.主,
        場面.戦い=>曲.戦い,
        場面.終わり=>曲.終わり,
        場面.題=>曲.村,
        _=>this.どこ switch{ 場所.村=>曲.村,場所.野=>曲.野,_=>曲.洞 },
    };
    private void 言う(params string[]文){
        foreach(var 一つ in 文){ this.次(()=>一つ); }
    }
    private void 次(Func<string?>する){
        if(this.差し込み<0){ this.手順.Add(する); }
        else { this.手順.Insert(this.差し込み++,する); }
    }
    private void する(Action する){ this.次(()=>{ する(); return null; }); }
    private void 進める(){
        while(this.表示中 is null&&this.手順.Count>0&&this.メニュー列.Count==0){
            var 一つ=this.手順[0];
            this.手順.RemoveAt(0);
            this.差し込み=0;
            this.表示中=一つ();
            if(this.表示中 is not null){ this.表示番号++; }
            this.差し込み=-1;
        }
    }
    public void 押す(鍵 押した){
        if(this.表示中 is not null){
            if(押した is 鍵.決定 or 鍵.戻る){
                this.表示中=null;
                this.進める();
            }
            return;
        }
        if(this.メニュー列.Count>0){
            this.メニューで押す(押した);
        }else if(this.歩ける){
            if(押した==鍵.決定){ this.調べる(); }
            else if(押した==鍵.戻る){ this.歩きのメニュー(); }
        }
        this.進める();
    }
    private void メニューで押す(鍵 押した){
        var 今の=this.メニュー列[^1];
        switch(押した){
            case 鍵.上:
                今の.位置=(今の.位置+今の.項目.Count-1)%今の.項目.Count;
                break;
            case 鍵.下:
                今の.位置=(今の.位置+1)%今の.項目.Count;
                break;
            case 鍵.決定:
                var 選んだ=今の.項目[今の.位置];
                if(選んだ.使える){
                    this.鳴らす.Enqueue(効果音.決定);
                    選んだ.実行();
                }else{
                    this.鳴らす.Enqueue(効果音.取消);
                }
                break;
            case 鍵.戻る:
                if(今の.閉じられる){
                    this.鳴らす.Enqueue(効果音.取消);
                    this.メニュー列.RemoveAt(this.メニュー列.Count-1);
                    今の.戻る?.Invoke();
                }
                break;
        }
    }
    private メニュー 開く(string 題,IEnumerable<項目>項目,bool 閉じられる=true,Action?戻る=null){
        var 次の=new メニュー { 題=題,項目=[.. 項目],閉じられる=閉じられる,戻る=戻る };
        if(次の.項目.Count==0){ 次の.項目.Add(new("なにもない",static()=>{},false)); }
        this.メニュー列.Add(次の);
        return 次の;
    }
    private void 閉じる(){ this.メニュー列.Clear(); }
    private void 題を開く(){
        this.今=場面.題;
        this.閉じる();
        this.開く("灯守の旅",[
            new("はじめから",this.始める),
            new("つづきから",()=>this.読込を頼む=true),
        ],false);
    }
    public void 始める(){
        this.閉じる();
        this.一行.Clear();
        for(var 番=0;番<表.名前.Length;番++){
            var 人=new 仲間 { 名前=表.名前[番],職=表.並び[番] };
            人.HP=人.最大HP;
            人.MP=人.最大MP;
            this.一行.Add(人);
        }
        Array.Clear(this.持ち物);
        this.持ち物[0]=5;
        this.お金=120;
        this.開けた箱.Clear();
        this.主を倒した=false;
        this.今=場面.歩き;
        this.移る(場所.村,12,10,0);
        this.言う("よるが あけなくなって\nもう 三日に なる。","こだまの洞の おくで\n灯台の 火が きえたのだ。","四人の 灯守よ。\n火を とりもどせ。");
        this.進める();
    }
    public void 移る(場所 先,int 横,int 縦,int 方){
        this.どこ=先;
        this.X=横;
        this.Y=縦;
        this.向き=方;
        this.歩数=0;
        this.移動番号++;
        this.差し替える();
    }
    /// <summary>歩いてマスに入ったときに呼ぶ。出入口と敵との出会いを調べる。</summary>
    public void 着いた(int 横,int 縦){
        this.X=横;
        this.Y=縦;
        if(!this.歩ける){ return; }
        if(this.地.EventAt(横,縦) is{ Kind:TileMapEventKind.Exit }出口&&Enum.TryParse<場所>(出口.ToMap,out var 先)){
            this.鳴らす.Enqueue(効果音.階段);
            this.移る(先,出口.ToX,出口.ToY,(int)出口.ToFacing);
        }else if(this.どこ!=場所.村){
            this.歩数++;
            int 割合;
            if(this.どこ==場所.野){
                割合=16;
            }else{
                割合=13;
            }
            if(this.歩数>4&&this.くじ.Next(割合)==0){
                this.歩数=0;
                this.出会う();
            }
        }
        this.進める();
    }
    /// <summary>1 マス歩く。画面の側は <c>GridMover</c> が歩かせるので、これは試験が使う。</summary>
    public bool 一歩(GridDirection 方){
        if(!this.歩ける){ return false; }
        this.向き=(int)方;
        var (横,縦)=GridWalk.Next(this.X,this.Y,方);
        var 消えた=this.地.EventAt(横,縦) is{ }出来事&&this.差し替え.TryGetValue(出来事.Id,out var 絵)&&絵=='\0';
        if(!消えた&&this.地.IsBlocked(横,縦,this.帳.タイル)){ return false; }
        this.着いた(横,縦);
        return true;
    }
    private string 箱の名(TileMapEvent 箱)=>$"{this.どこ}:{箱.Id}";
    public (int X,int Y)前(int 歩=1)=>this.向き switch{
        0=>(this.X,this.Y+歩),
        1=>(this.X,this.Y-歩),
        2=>(this.X-歩,this.Y),
        3=>(this.X+歩,this.Y),
        _=>(this.X,this.Y),
    };
    private void 調べる(){
        var (横,縦)=this.前();
        // 台の向こうの人には、台越しに話す。
        if(this.地.EventAt(横,縦) is null&&this.地.At(横,縦)=='n'){ (横,縦)=this.前(2); }
        if(this.地.EventAt(横,縦) is not{ }出来事){ return; }
        switch(出来事.Tag){
            case "道具屋":
                this.道具屋();
                break;
            case "武具屋":
                this.武具屋();
                break;
            case "宿":
                this.宿屋();
                break;
            case "長老" when this.主を倒した:
                this.言う("長老「よくぞ もどった！\n　村に 朝が きたぞ。」");
                break;
            case "主" when !this.主を倒した:
                this.言う([.. 出来事.Text]);
                this.する(this.主と戦う);
                break;
            default:
                if(出来事.Kind==TileMapEventKind.Chest){ this.箱を開ける(出来事); }
                else if(出来事.Tag!="主"){ this.言う([.. 出来事.Text]); }
                break;
        }
    }
    private void 箱を開ける(TileMapEvent 箱){
        if(!this.開けた箱.Add(this.箱の名(箱))){ return; }
        this.鳴らす.Enqueue(効果音.宝);
        this.差し替える();
        var 中身=箱.Tag.Split(':');
        if(中身 is ["金",var 額]&&int.TryParse(額,out var 金)){
            this.お金+=金;
            this.言う($"{金} ゴルを てにいれた。");
        }else if(中身 is ["道具",var 番号,var 個数]&&int.TryParse(番号,out var 番)&&int.TryParse(個数,out var 数)&&番>=0&&番<this.持ち物.Length){
            this.持ち物[番]+=数;
            this.言う($"{表.道具一覧[番].名前}を\n{数}つ てにいれた。");
        }else{
            this.言う("中は からっぽだ。");
        }
    }
    private void 歩きのメニュー(){
        this.鳴らす.Enqueue(効果音.決定);
        this.開く("どうする",[
            new("どうぐ",this.道具を選ぶ),
            new("じゅもん",this.呪文の使い手),
            new("つよさ",this.強さ),
            new("きろくする",()=>{
                this.閉じる();
                this.保存を頼む=true;
            }),
        ]);
    }
    private void 強さ(){
        this.開く("つよさ",this.一行.Select(人=>new 項目(人.名前,()=>{
            var (武器,防具)=(装備の名(人.武器),装備の名(人.防具));
            this.閉じる();
            this.言う($"{人.名前}　{人.職}　Lv{人.レベル}\nこうげき {人.攻撃}　まもり {人.守り}\nはやさ {人.速さ}",$"ぶき　{武器}\nよろい　{防具}\nつぎの Lvまで {Math.Max(0,表.必要経験(人.レベル+1)-人.経験)}");
        },true,$"Lv{人.レベル}")));
    }
    private static string 装備の名(int 番){
        if(番<0){
            return "なし";
        }else{
            return 表.装備一覧[番].名前;
        }
    }
    private void 道具を選ぶ(){
        this.開く("どうぐ",Enumerable.Range(0,表.道具一覧.Length).Where(番=>this.持ち物[番]>0).Select(番=>{
            var 物=表.道具一覧[番];
            return new 項目(物.名前,()=>this.相手を選ぶ(物.対象,人=>{
                if(!this.効く(人,物.効果)){
                    this.閉じる();
                    this.言う("いま つかっても\nいみが なさそうだ。");
                    return;
                }
                this.持ち物[番]--;
                this.閉じる();
                this.言う(this.癒やす(人,物.効果,物.威力));
            }),true,$"×{this.持ち物[番]}");
        }));
    }
    private void 呪文の使い手(){
        this.開く("だれが",this.一行.Select(人=>new 項目(人.名前,()=>{
            this.開く("じゅもん",this.覚えた技(人).Select(技=>new 項目(技.名前,()=>this.相手を選ぶ(技.対象,先=>{
                仲間[]対象;
                if(技.対象==効き先.味方全体){
                    対象=[..this.一行.Where(一=>this.効く(一,技.効果))];
                }else if(this.効く(先,技.効果)){
                    対象=[先];
                }else{
                    対象=[];
                }
                this.閉じる();
                if(対象.Length==0){
                    this.言う("いま つかっても\nいみが なさそうだ。");
                    return;
                }
                人.MP-=技.消費;
                foreach(var 一 in 対象){ this.言う(this.癒やす(一,技.効果,技.威力)); }
            }),人.MP>=技.消費&&技.効果!=種類.攻撃,$"MP{技.消費}")));
        },人.生きている&&this.覚えた技(人).Any(),$"MP{人.MP}")));
    }
    private IEnumerable<技>覚えた技(仲間 人)=>表.呪文[人.職].Where(技=>技.習得レベル<=人.レベル);
    private void 相手を選ぶ(効き先 対象,Action<仲間>決めた){
        if(対象==効き先.味方全体){
            決めた(this.一行[0]);
            return;
        }
        this.開く("だれに",this.一行.Select(人=>new 項目(人.名前,()=>決めた(人),true,$"{人.HP}/{人.最大HP}")));
    }
    private bool 効く(仲間 人,種類 効果)=>効果 switch{
        種類.回復=>人.生きている&&人.HP<人.最大HP,
        種類.魔力回復=>人.生きている&&人.MP<人.最大MP,
        種類.蘇生=>!人.生きている,
        _=>false,
    };
    private string 癒やす(仲間 人,種類 効果,int 威力){
        this.鳴らす.Enqueue(効果音.回復);
        if(効果==種類.魔力回復){
            人.MP=Math.Min(人.最大MP,人.MP+威力);
            return $"{人.名前}の MPが もどった。";
        }
        if(効果==種類.蘇生){
            人.HP=Math.Min(人.最大HP,威力);
            return $"{人.名前}が 立ちあがった！";
        }
        var 前の=人.HP;
        人.HP=Math.Min(人.最大HP,人.HP+威力);
        return $"{人.名前}の HPが\n{人.HP-前の} かいふくした。";
    }
    private void 宿屋(){
        const int 値=12;
        this.言う($"宿の主「ひとばん {値}ゴルです。\n　とまりますか？」");
        this.する(()=>this.開く($"{this.お金}ゴル",[
            new("とまる",()=>{
                this.閉じる();
                this.お金-=値;
                foreach(var 人 in this.一行){
                    人.HP=人.最大HP;
                    人.MP=人.最大MP;
                }
                this.鳴らす.Enqueue(効果音.回復);
                this.言う("ぐっすり 休んだ。\n力が みなぎる！");
            },this.お金>=値),
            new("やめる",this.閉じる),
        ]));
    }
    private void 道具屋(){
        this.言う("店番「いらっしゃい。」");
        this.する(this.道具の棚);
    }
    private void 道具の棚(){
        this.開く($"{this.お金}ゴル",Enumerable.Range(0,表.道具一覧.Length).Select(番=>{
            var 物=表.道具一覧[番];
            return new 項目(物.名前,()=>{
                this.お金-=物.値段;
                this.持ち物[番]++;
                var 位置=this.メニュー列[^1].位置;
                this.メニュー列.RemoveAt(this.メニュー列.Count-1);
                this.道具の棚();
                this.メニュー列[^1].位置=位置;
            },this.お金>=物.値段&&this.持ち物[番]<99,$"{物.値段}ゴル");
        }));
    }
    private void 武具屋(){
        this.言う("店番「武器と よろいの店だ。\n　買うと その場で 身につくよ。」");
        this.する(this.武具の棚);
    }
    private void 武具の棚(){
        this.開く($"{this.お金}ゴル",Enumerable.Range(0,表.装備一覧.Length).Select(番=>{
            var 品=表.装備一覧[番];
            return new 項目(品.名前,()=>this.開く("だれが",this.一行.Select(人=>{
                int 今の;
                if(品.武器){
                    今の=人.武器;
                }else{
                    今の=人.防具;
                }
                var 差=効き目(品,品.武器);
                // 古い装備は、半分の値段で引き取る。
                var 引き取り=0;
                if(今の>=0){
                    差-=効き目(表.装備一覧[今の],品.武器);
                    引き取り=表.装備一覧[今の].値段/2;
                }
                var 可=品.使える.Contains(人.職)&&今の!=番;
                string 見せる差;
                if(!可){
                    見せる差="×";
                }else if(差>=0){
                    見せる差=$"+{差}";
                }else{
                    見せる差=$"{差}";
                }
                return new 項目(人.名前,()=>{
                    this.お金+=引き取り-品.値段;
                    if(品.武器){ 人.武器=番; }else{ 人.防具=番; }
                    this.閉じる();
                    this.言う($"{人.名前}は {品.名前}を\n身につけた。");
                    this.する(this.武具の棚);
                },可&&this.お金+引き取り>=品.値段,見せる差);
            })),true,$"{品.値段}ゴル");
        }));
    }
    /// <summary>武器なら攻撃、防具なら守り。</summary>
    private static int 効き目(装備 物,bool 武器){
        if(武器){
            return 物.攻撃;
        }else{
            return 物.守り;
        }
    }
    public byte[]書き出す(){
        using var 流れ=new MemoryStream();
        using(var 書=new BinaryWriter(流れ)){
            書.Write((byte)this.どこ);
            書.Write(this.X);
            書.Write(this.Y);
            書.Write(this.お金);
            書.Write(this.主を倒した);
            書.Write(this.くじ.State);
            書.Write(this.持ち物.Length);
            foreach(var 数 in this.持ち物){ 書.Write(数); }
            書.Write(this.開けた箱.Count);
            foreach(var 名 in this.開けた箱.Order(StringComparer.Ordinal)){ 書.Write(名); }
            書.Write(this.一行.Count);
            foreach(var 人 in this.一行){
                書.Write(人.名前);
                書.Write((byte)人.職);
                書.Write(人.レベル);
                書.Write(人.経験);
                書.Write(人.HP);
                書.Write(人.MP);
                書.Write(人.武器);
                書.Write(人.防具);
            }
        }
        return 流れ.ToArray();
    }
    /// <summary>記録を読む。壊れた記録なら何も変えずに false。</summary>
    public bool 読み込む(byte[]中身){
        try {
            using var 読=new BinaryReader(new MemoryStream(中身));
            var 先=(場所)読.ReadByte();
            var 横=読.ReadInt32();
            var 縦=読.ReadInt32();
            var 金=読.ReadInt32();
            var 倒=読.ReadBoolean();
            var 種=読.ReadUInt64();
            var 数=読.ReadInt32();
            if(数!=this.持ち物.Length||!Enum.IsDefined(先)){ return false; }
            var 物=new int[数];
            for(var 番=0;番<数;番++){ 物[番]=読.ReadInt32(); }
            var 箱=new List<string>();
            for(var 残=読.ReadInt32();残>0;残--){ 箱.Add(読.ReadString()); }
            var 人数=読.ReadInt32();
            if(人数 is <1 or >4){ return false; }
            var 人たち=new List<仲間>();
            for(var 番=0;番<人数;番++){
                var 人=new 仲間 { 名前=読.ReadString(),職=(職業)読.ReadByte(),レベル=読.ReadInt32(),経験=読.ReadInt32(),HP=読.ReadInt32(),MP=読.ReadInt32(),武器=読.ReadInt32(),防具=読.ReadInt32() };
                if(!Enum.IsDefined(人.職)||人.レベル is <1 or >表.最大レベル||人.武器>=表.装備一覧.Length||人.防具>=表.装備一覧.Length){ return false; }
                人たち.Add(人);
            }
            this.閉じる();
            this.手順.Clear();
            this.表示中=null;
            this.お金=金;
            this.主を倒した=倒;
            this.くじ=new(種);
            物.CopyTo(this.持ち物,0);
            this.開けた箱.Clear();
            this.開けた箱.UnionWith(箱);
            this.一行.Clear();
            this.一行.AddRange(人たち);
            this.今=場面.歩き;
            this.移る(先,横,縦,0);
            return true;
        } catch(Exception 誤り) when(誤り is IOException or FormatException or ArgumentException){
            return false;
        }
    }
    public void 保存した(bool 成功){
        this.続きがある|=成功;
        if(成功){
            this.言う("旅の きろくを\nかきとめた。");
        }else{
            this.言う("きろくに しっぱいした。");
        }
        this.進める();
    }
    public void 読込に失敗した(){
        this.言う("きろくが ない。");
        this.進める();
    }
}
