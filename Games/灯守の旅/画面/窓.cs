using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace 灯守の旅;
/// <summary>一覧の項目を決めた。どれを決めたかは、画面が選んでいる位置で分かる。</summary>
public readonly record struct 項目を決める:IEvent;
public readonly record struct 一覧を閉じる:IEvent;
/// <summary>出そろった言葉を送る。</summary>
public readonly record struct 言葉を送る:IEvent;
/// <summary>出ている途中でも、言葉を閉じる。</summary>
public readonly record struct 言葉を閉じる:IEvent;
/// <summary>重ねて開く一覧の 1 枚。</summary>
public struct 一覧の窓() {
    /// <summary>何枚目か。1 から数える。</summary>
    public int 段=1;
    public string 題="";
    /// <summary>右の値が 1 つも無い一覧。</summary>
    public bool 狭い;
    public bool 広い;
}
/// <summary>一覧の 1 行。始めに決まった数だけ作り、開いている一覧へ割り当てる。</summary>
public struct 項目の行() {
    /// <summary>全部の行を通した番号。</summary>
    public int 番;
    public string 名前="";
    public string 右="";
    public bool 使える;
    public bool 一段目;
    public bool 二段目;
    public bool 三段目;
    public bool 四段目;
}
public struct 仲間の行() {
    public int 番;
    public bool 居る;
    public bool 元気;
    public bool 倒れた;
    public string 名前="";
    public int レベル;
    public int HP;
    public int 最大HP;
    public int MP;
}
public struct 言葉の窓() {
    public string 文="";
    /// <summary>出そろった後に点滅する印。</summary>
    public bool 続きの印;
}
public struct 仲間の窓;
/// <summary>始まりと終わりに出す、大きな字。</summary>
public struct 題の字() {
    public string 文="";
}
/// <summary>押したキーを画面に渡す。上下を押し続けた時の間隔は、このゲームが決める。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsBefore(typeof(UiScreenBegin))]
internal struct 冒険の入力:ISystem {
    /// <summary>一覧の行の数。四枚を重ねても足りる数にする。</summary>
    internal const int 行の数=64;
    private const int 一行の人数=4;
    public void Update(in 冒険 設定,ref 冒険状態 状態,ref UiInput 画面へ,in 操作 入力,ref State State){
        if(状態.進み is null){
            状態.進み=new(地図帳.読む(AppContext.BaseDirectory));
            状態.記録=SaveSlots.ForGame("灯守の旅",1);
            状態.進み.続きがある=状態.記録.Exists(設定.記録の枠);
            状態.見た移動番号=-1;
            for(var 番=0;番<行の数;番++){ State.World.CreateDeferred(new 項目の行{ 番=番 }); }
            for(var 番=0;番<一行の人数;番++){ State.World.CreateDeferred(new 仲間の行{ 番=番 }); }
        }
        状態.時間+=State.FrameDeltaSeconds;
        var 向き=0;
        if(入力.動く.Y>0.5f){ 向き=1; }
        else if(入力.動く.Y<-0.5f){ 向き=2; }
        // 選ぶ一覧の上下。押し続けると、少し待ってから繰り返す。
        if(向き!=状態.押した向き){
            状態.押した向き=向き;
            状態.押した時間=0f;
            if(向き!=0){ 状態.待つ向き=向き; }
        }else if(向き!=0){
            状態.押した時間+=State.FrameDeltaSeconds;
            if(状態.押した時間>0.35f){
                状態.押した時間-=0.1f;
                状態.待つ向き=向き;
            }
        }
        状態.待つ決定|=入力.決定.Pressed;
        状態.待つ戻る|=入力.戻る.Pressed;
        画面へ=new(){ UsePointer=false };
        状態.渡した決定=false;
        // 画面は、手前に出た最初のフレームに押された物を数えない。1 フレームだけ待って渡す。
        if(状態.手前が替わった){
            状態.手前が替わった=false;
            return;
        }
        if(状態.手前!=0){
            if(状態.待つ向き==1){ 画面へ.MoveY=-1f; }
            else if(状態.待つ向き==2){ 画面へ.MoveY=1f; }
            画面へ.Submit=状態.待つ決定;
            画面へ.Cancel=状態.待つ戻る;
            状態.渡した決定=状態.待つ決定;
        }else{
            // 歩いている間は画面が無いので、直接伝える。
            if(状態.待つ決定){ 状態.進み.押す(鍵.決定); }
            if(状態.待つ戻る){ 状態.進み.押す(鍵.戻る); }
        }
        状態.待つ向き=0;
        状態.待つ決定=状態.待つ戻る=false;
    }
}
/// <summary>画面で選んだ物と知らせを、冒険の決まりへ伝える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenWriteback))]
internal struct 冒険の操作:ISystem {
    private bool 決めた;
    private bool 閉じた;
    private int 選んだ段;
    private int 選んだ位置;
    public void Update(in 項目を決める 知らせ)=>this.決めた=true;
    public void Update(in 言葉を送る 知らせ)=>this.決めた=true;
    public void Update(in 一覧を閉じる 知らせ)=>this.閉じた=true;
    public void Update(in 言葉を閉じる 知らせ)=>this.閉じた=true;
    public void Update(in UiScreen 画面,in 一覧の窓 窓){
        if(画面.Open&&窓.段>this.選んだ段){
            this.選んだ段=窓.段;
            this.選んだ位置=画面.SelectedIndex;
        }
    }
    public void Update(in 冒険 設定,ref 冒険状態 状態){
        if(状態.進み is not{ }進み){ return; }
        if(進み.表示中 is null&&this.選んだ段>0&&this.選んだ段==進み.メニュー列.Count){
            var 一覧=進み.メニュー列[^1];
            一覧.位置=Math.Clamp(this.選んだ位置,0,一覧.項目.Count-1);
            // 使えない項目を決めても、画面は知らせを出さない。断る音は、冒険の決まりが鳴らす。
            this.決めた|=状態.渡した決定&&!一覧.項目[一覧.位置].使える;
        }
        if(this.決めた){ 進み.押す(鍵.決定); }
        if(this.閉じた){ 進み.押す(鍵.戻る); }
        this.決めた=this.閉じた=false;
        this.選んだ段=0;
        if(進み.保存を頼む){
            進み.保存を頼む=false;
            進み.保存した(状態.記録!.TryWrite(設定.記録の枠,進み.書き出す()));
        }
        if(進み.読込を頼む){
            進み.読込を頼む=false;
            if(!状態.記録!.TryRead(設定.記録の枠,out var 中身)||!進み.読み込む(中身)){ 進み.読込に失敗した(); }
        }
    }
}
/// <summary>冒険の今の状態を、画面が読む部品へ写す。画面の形は <c>Assets/UI</c> の画面ファイル、色と場所は見た目ファイルが持つ。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsBefore(typeof(UiScreenGather))]
internal struct 冒険の窓:ISystem {
    /// <summary>言葉の窓が手前にある印。一覧は、段の番号を使う。</summary>
    private const int 言葉が手前=-1;
    private 進行?進み;
    private string 見た目;
    private bool 言葉が替わった;
    private bool 点く;
    private Entity?[]選んだ行;
    public void Update(ref 冒険状態 状態){
        this.進み=状態.進み;
        if(this.進み is not{ }進み){ return; }
        this.選んだ行=new Entity?[進み.メニュー列.Count];
        this.見た目=進み.今 switch{
            場面.歩き=>"Assets/UI/歩き.cgeuitheme",
            場面.戦い=>"Assets/UI/戦い.cgeuitheme",
            _=>"Assets/UI/題.cgeuitheme",
        };
        this.点く=(int)(状態.時間*3f)%2==0;
        this.言葉が替わった=進み.表示中 is not null&&状態.見た表示番号!=進み.表示番号;
        if(this.言葉が替わった){ 状態.見た表示番号=進み.表示番号; }
        var 手前=進み.メニュー列.Count;
        if(進み.表示中 is not null){ 手前=言葉が手前; }
        状態.手前が替わった|=手前!=状態.手前&&手前!=0;
        状態.手前=手前;
        if(進み.メニュー列.Sum(static 一覧=>一覧.項目.Count)>冒険の入力.行の数){ throw new InvalidOperationException($"一覧の行が {冒険の入力.行の数} を超えた。"); }
    }
    public void Update(Entity 本人,ref 項目の行 行){
        行.一段目=行.二段目=行.三段目=行.四段目=false;
        if(this.進み is not{ }進み){ return; }
        var 残り=行.番;
        for(var 番=0;番<進み.メニュー列.Count;番++){
            var 一覧=進み.メニュー列[番];
            if(残り>=一覧.項目.Count){
                残り-=一覧.項目.Count;
                continue;
            }
            var 項目=一覧.項目[残り];
            行.名前=項目.名;
            行.右=項目.右;
            行.使える=項目.使える;
            行.一段目=番==0;
            行.二段目=番==1;
            行.三段目=番==2;
            行.四段目=番==3;
            if(残り==一覧.位置){ this.選んだ行[番]=本人; }
            return;
        }
    }
    public void Update(ref 仲間の行 行){
        行.居る=行.元気=行.倒れた=false;
        if(this.進み is not{ }進み||行.番>=進み.一行.Count){ return; }
        var 人=進み.一行[行.番];
        行.居る=true;
        行.元気=人.生きている;
        行.倒れた=!人.生きている;
        行.名前=人.名前;
        行.レベル=人.レベル;
        行.HP=人.HP;
        行.最大HP=人.最大HP;
        行.MP=人.MP;
    }
    public void Update(ref UiScreen 画面,ref 一覧の窓 窓){
        // 言葉が出ている間は、一覧を隠す。
        画面.Open=this.進み is{ 表示中:null }&&窓.段<=this.進み.メニュー列.Count;
        if(!画面.Open){ return; }
        var 一覧=this.進み!.メニュー列[窓.段-1];
        窓.題=一覧.題;
        窓.広い=一覧.項目.Any(static 項=>項.右.Length>0);
        窓.狭い=!窓.広い;
        画面.Look=this.見た目;
        画面.Row=this.選んだ行[窓.段-1];
        画面.SelectedIndex=一覧.位置;
        if(窓.広い){ 画面.Selected="値のある項目"; }
        else{ 画面.Selected="項目"; }
    }
    public void Update(ref UiScreen 画面,ref 言葉の窓 窓){
        画面.Open=this.進み?.表示中 is not null;
        窓.続きの印=false;
        if(!画面.Open){ return; }
        窓.文=this.進み!.表示中!;
        if(this.言葉が替わった){
            // 同じ文が続いても、始めから出し直す。
            画面.RevealSeconds=0f;
            画面.Revealed=false;
        }
        窓.続きの印=画面.Revealed&&this.点く;
    }
    public void Update(ref UiScreen 画面,in 仲間の窓 窓){
        画面.Open=this.進み is{ 今:場面.戦い }or{ 今:場面.歩き,メニュー列.Count:>0 };
        画面.Look=this.見た目;
    }
    public void Update(ref UiScreen 画面,ref 題の字 窓){
        画面.Open=this.進み is{ 今:場面.題 or 場面.終わり };
        if(!画面.Open){ return; }
        if(this.進み!.今==場面.題){ 窓.文="灯守の旅"; }
        else{ 窓.文="よるが あけた"; }
    }
}
