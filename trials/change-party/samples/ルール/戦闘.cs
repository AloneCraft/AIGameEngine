namespace 灯守の旅;
public sealed class 敵(敵の型 型,string 名前) {
    public readonly 敵の型 型=型;
    public readonly string 名前=名前;
    public int HP=型.HP;
    public bool 生きている=>this.HP>0;
}
/// <summary>コマンド式の戦闘。三人の命令を決めてから、速い順に一人ずつ動く。</summary>
public sealed partial class 進行 {
    public readonly List<敵>相手=[];
    private sealed record 命令(技?技,int 道具番号,敵?敵,仲間?味方,bool 防御);
    private readonly Dictionary<仲間,命令>命令表=[];
    private readonly HashSet<仲間>防御中=[];
    private void 出会う(){
        敵の型[]候補;
        if(this.どこ==場所.野){
            候補=[表.どろんこ,表.どろんこ,表.よるねずみ,表.こうもり];
        }else{
            候補=[表.こうもり,表.ほねばん,表.ほねばん,表.いわがめ];
        }
        var 数=1+this.くじ.Next(3);
        var 型=new List<敵の型>();
        for(var 番=0;番<数;番++){ 型.Add(候補[this.くじ.Next(候補.Length)]); }
        this.戦う(型);
    }
    private void 主と戦う(){ this.戦う([表.かげぐらい]); }
    private void 戦う(IReadOnlyList<敵の型>型){
        this.閉じる();
        this.今=場面.戦い;
        this.相手.Clear();
        foreach(var 一 in 型){
            var 同じ=型.Count(他=>他==一);
            string 名;
            if(同じ>1){
                名=$"{一.名前}{"ABC"[this.相手.Count(他=>他.型==一)]}";
            }else{
                名=一.名前;
            }
            this.相手.Add(new(一,名));
        }
        this.言う($"{string.Join("と ",型.Select(static 一=>一.名前).Distinct())}が\nあらわれた！");
        this.する(()=>this.命令を聞く(0));
    }
    private void 命令を聞く(int 番){
        if(番==0){
            this.命令表.Clear();
            this.防御中.Clear();
        }
        while(番<this.一行.Count&&!this.一行[番].生きている){ 番++; }
        if(番>=this.一行.Count){
            this.閉じる();
            this.ラウンド();
            return;
        }
        var 人=this.一行[番];
        this.閉じる();
        void 決めた(命令 何){
            this.命令表[人]=何;
            this.命令を聞く(番+1);
        }
        var 覚え=this.覚えた技(人).ToArray();
        this.開く(人.名前,[
            new("たたかう",()=>this.敵を選ぶ(先=>決めた(new(null,-1,先,null,false)))),
            new("じゅもん",()=>this.開く("じゅもん",覚え.Select(技=>new 項目(技.名前,()=>{
                if(技.対象==効き先.敵一体){ this.敵を選ぶ(先=>決めた(new(技,-1,先,null,false))); }
                else if(技.対象 is 効き先.敵全体 or 効き先.味方全体){ 決めた(new(技,-1,null,null,false)); }
                else { this.相手を選ぶ(技.対象,先=>決めた(new(技,-1,null,先,false))); }
            },人.MP>=技.消費,$"MP{技.消費}"))),覚え.Length>0),
            new("どうぐ",()=>this.開く("どうぐ",Enumerable.Range(0,表.道具一覧.Length).Where(番=>this.持ち物[番]>0).Select(番=>new 項目(表.道具一覧[番].名前,()=>this.相手を選ぶ(表.道具一覧[番].対象,先=>決めた(new(null,番,null,先,false))),true,$"×{this.持ち物[番]}")))),
            new("ぼうぎょ",()=>決めた(new(null,-1,null,null,true))),
            new("にげる",this.逃げる,!this.相手[0].型.主),
        ],false);
    }
    private void 敵を選ぶ(Action<敵>決めた)=>this.開く("どれを",this.相手.Where(static 一=>一.生きている).Select(一=>new 項目(一.名前,()=>決めた(一))));
    private void 逃げる(){
        this.閉じる();
        if(this.くじ.Next(4)!=0){
            this.言う("うまく にげきった。");
            this.する(this.戦いを終える);
            return;
        }
        this.言う("にげられない！");
        this.命令表.Clear();
        this.防御中.Clear();
        this.ラウンド();
    }
    private void ラウンド(){
        var 順=new List<(int 早さ,Action 動く)>();
        foreach(var (人,何) in this.命令表){
            var 早さ=人.速さ+this.くじ.Next(8);
            if(何.防御){
                this.防御中.Add(人);
                早さ+=100;
            }
            順.Add((早さ,()=>this.味方が動く(人,何)));
        }
        foreach(var 一 in this.相手){
            順.Add((一.型.速さ+this.くじ.Next(8),()=>this.敵が動く(一)));
        }
        foreach(var 一 in 順.OrderByDescending(static 組=>組.早さ)){
            var 動く=一.動く;
            this.する(()=>{
                if(this.今==場面.戦い&&this.相手.Any(static 敵=>敵.生きている)&&this.一行.Any(static 人=>人.生きている)){ 動く(); }
            });
        }
        this.する(this.決着を調べる);
    }
    private void 味方が動く(仲間 人,命令 何){
        if(!人.生きている){ return; }
        if(何.防御){
            this.言う($"{人.名前}は 身を まもった。");
        }else if(何.道具番号>=0){
            var 物=表.道具一覧[何.道具番号];
            if(this.持ち物[何.道具番号]<=0){ this.言う($"{物.名前}は もう ない。"); return; }
            this.持ち物[何.道具番号]--;
            this.言う($"{人.名前}は\n{物.名前}を つかった。");
            if(this.効く(何.味方!,物.効果)){
                this.言う(this.癒やす(何.味方!,物.効果,物.威力));
            }else{
                this.言う("しかし なにも おきない。");
            }
        }else if(何.技 is{ }技){
            if(人.MP<技.消費){ this.言う($"{人.名前}は MPが たりない。"); return; }
            人.MP-=技.消費;
            this.言う($"{人.名前}は\n{技.名前}を となえた。");
            if(技.効果==種類.攻撃){
                this.鳴らす.Enqueue(効果音.術);
                敵[]的;
                if(技.対象==効き先.敵全体){
                    的=[..this.相手.Where(static 一=>一.生きている)];
                }else{
                    的=[this.狙い直す(何.敵!)];
                }
                foreach(var 一 in 的){ this.傷つける(一,技.威力+人.レベル*2+this.くじ.Next(技.威力/4+1)); }
            }else{
                仲間[]的;
                if(技.対象==効き先.味方全体){
                    的=[..this.一行.Where(一=>this.効く(一,技.効果))];
                }else if(this.効く(何.味方!,技.効果)){
                    的=[何.味方!];
                }else{
                    的=[];
                }
                if(的.Length==0){ this.言う("しかし なにも おきない。"); }
                foreach(var 一 in 的){ this.言う(this.癒やす(一,技.効果,技.威力+人.レベル)); }
            }
        }else{
            var 先=this.狙い直す(何.敵!);
            this.鳴らす.Enqueue(効果音.打つ);
            this.言う($"{人.名前}の こうげき！");
            // 拳士は、たまに会心の一撃を出す。
            var 会心=人.職==職業.拳士&&this.くじ.Next(8)==0;
            if(会心){
                this.傷つける(先,this.傷の量(人.攻撃,0)*2);
            }else{
                this.傷つける(先,this.傷の量(人.攻撃,先.型.守り));
            }
        }
    }
    private 敵 狙い直す(敵 先){
        if(先.生きている){
            return 先;
        }else{
            return this.相手.First(static 一=>一.生きている);
        }
    }
    private int 傷の量(int 攻撃,int 守り){
        var 基=Math.Max(1,攻撃-守り/2);
        return Math.Max(1,基+this.くじ.Next(基/4+2));
    }
    private void 傷つける(敵 先,int 量){
        先.HP=Math.Max(0,先.HP-量);
        if(先.生きている){
            this.言う($"{先.名前}に\n{量}の ダメージ！");
        }else{
            this.言う($"{先.名前}に {量}の ダメージ！\n{先.名前}を たおした。");
        }
    }
    private void 敵が動く(敵 一){
        if(!一.生きている){ return; }
        var 生存=this.一行.Where(static 人=>人.生きている).ToArray();
        // 主は、ときどき全員をまとめて攻める。
        var 全体=一.型.主&&this.くじ.Next(3)==0;
        仲間[]対象;
        if(全体){
            this.言う($"{一.名前}は\nくらやみを はきだした！");
            this.鳴らす.Enqueue(効果音.術);
            対象=生存;
        }else{
            this.言う($"{一.名前}の こうげき！");
            this.鳴らす.Enqueue(効果音.打つ);
            // 前に並ぶ者ほど狙われやすい。
            対象=[生存[Math.Min(this.くじ.Next(生存.Length),this.くじ.Next(生存.Length))]];
        }
        foreach(var 人 in 対象){
            int 量;
            if(全体){
                量=14+this.くじ.Next(8);
            }else{
                量=this.傷の量(一.型.攻撃,人.守り);
            }
            if(this.防御中.Contains(人)){ 量=Math.Max(1,量/2); }
            人.HP=Math.Max(0,人.HP-量);
            if(人.生きている){
                this.言う($"{人.名前}は\n{量}の ダメージを うけた。");
            }else{
                this.鳴らす.Enqueue(効果音.やられた);
                this.言う($"{人.名前}は\nたおれた……。");
            }
        }
    }
    private void 決着を調べる(){
        if(this.今!=場面.戦い){ return; }
        if(!this.一行.Any(static 人=>人.生きている)){
            this.言う("灯守たちは ぜんめつした……。","村の宿で 目が さめた。\nお金が 半分に なった。");
            this.する(()=>{
                this.お金/=2;
                foreach(var 人 in this.一行){
                    人.HP=人.最大HP;
                    人.MP=人.最大MP;
                }
                this.戦いを終える();
                this.移る(場所.村,4,17,1);
            });
        }else if(!this.相手.Any(static 一=>一.生きている)){
            this.勝つ();
        }else{
            this.命令を聞く(0);
        }
    }
    private void 勝つ(){
        var 経験=this.相手.Sum(static 一=>一.型.経験);
        var お金=this.相手.Sum(static 一=>一.型.お金);
        var 主=this.相手[0].型.主;
        this.お金+=お金;
        this.言う($"たたかいに かった！\n経験 {経験}　{お金}ゴル");
        foreach(var 人 in this.一行.Where(static 人=>人.生きている)){
            人.経験+=経験;
            var 上がった=false;
            while(人.レベル<表.最大レベル&&人.経験>=表.必要経験(人.レベル+1)){
                var (前HP,前MP)=(人.最大HP,人.最大MP);
                var 前の技=this.覚えた技(人).Count();
                人.レベル++;
                人.HP+=人.最大HP-前HP;
                人.MP+=人.最大MP-前MP;
                上がった=true;
                foreach(var 技 in this.覚えた技(人).Skip(前の技)){ this.言う($"{人.名前}は\n{技.名前}を おぼえた！"); }
            }
            if(上がった){ this.言う($"{人.名前}は\nレベル {人.レベル}に なった！"); }
        }
        if(主){
            this.言う("かげぐらいは きえさった。","灯台に 火が もどる。\n東の 空が 白んでいく。","こうして 朝は かえってきた。");
            this.する(()=>{
                this.主を倒した=true;
                this.相手.Clear();
                this.今=場面.終わり;
                this.開く("おわり",[new("題へ もどる",this.題を開く)],false);
            });
        }else{
            this.する(this.戦いを終える);
        }
    }
    private void 戦いを終える(){
        this.閉じる();
        this.相手.Clear();
        this.今=場面.歩き;
    }
}
