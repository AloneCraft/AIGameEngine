using System.Globalization;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Windows;
namespace 横スクロール見本;
/// <summary>入力を、左右の移動と跳ぶ要求に直す。</summary>
internal struct 操作を伝える:ISystem {
    public void Update(in 操作 入力,ref 主人公 人,ref MoveIntent 意図){
        意図.Direction=new Logical.Vector3(LogicalScalar.FromSingle(入力.走る.X),LogicalScalar.Zero,LogicalScalar.Zero);
        if(入力.跳ぶ.Pressed){ 意図.Jump(); }
        人.跳ぶを押している=入力.跳ぶ.Held;
    }
}
/// <summary>跳ぶボタンを早く離すと、上向きの速さを抑えて低く跳ぶ。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 低く跳ぶ:ISystem {
    private static readonly LogicalScalar 離した後の上限=LogicalScalar.FromInt64(3);
    public void Update(in 主人公 人,ref CharacterMotionState 動き){
        if(!人.跳ぶを押している&&動き.Falling&&動き.Velocity.U>離した後の上限){
            動き.Velocity=new Logical.Vector3(動き.Velocity.R,離した後の上限,動き.Velocity.F);
        }
    }
}
/// <summary>始める位置を決め、穴に落ちたら戻す。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 落ちたら戻す:ISystem {
    private static readonly Logical.Vector3? 指定の始まり=読む(Environment.GetEnvironmentVariable("YOKO_START"));
    private static readonly LogicalScalar 穴の底=LogicalScalar.FromInt64(-6);
    public void Update(ref Transform 体,ref CharacterMotionState 動き,ref 進行 進み){
        if(進み.経過==0){
            if(指定の始まり is{ }始まり){ 体.Position=始まり; }
            進み.再開=体.Position;
            return;
        }
        if(体.Position.U<穴の底){
            体.Position=進み.再開;
            動き.Velocity=Logical.Vector3.Zero;
            動き.Mode=CharacterMotionMode.Falling;
            進み.落ちた回数++;
        }
    }
    private static Logical.Vector3? 読む(string?文字){
        var 部分=(文字??string.Empty).Split(',');
        if(部分.Length!=2){ return null; }
        return new Logical.Vector3(LogicalScalar.FromSingle(float.Parse(部分[0],CultureInfo.InvariantCulture)),LogicalScalar.FromSingle(float.Parse(部分[1],CultureInfo.InvariantCulture)),LogicalScalar.Zero);
    }
}
/// <summary>葉を行き来させ、上に乗っている主人公を一緒に運ぶ。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(落ちたら戻す))]
internal struct 葉を動かす:ISystem {
    private Logical.Vector3 足元;
    private bool 立っている;
    private LogicalScalar 運ぶ長さ;
    public void Update(in 主人公 人,in Transform 体,in CharacterMotionState 動き){
        this.足元=体.Position-Logical.Vector3.UnitU*LogicalScalar.FromSingle(0.75f);
        this.立っている=動き.OnGround;
        this.運ぶ長さ=LogicalScalar.Zero;
    }
    public void Update(ref Transform 葉,in 動く葉 動き,ref State State){
        // 三角の波: 周期の前半で左の端から右の端へ、後半で戻る。
        var 半分=動き.周期/2;
        var 位置=(int)(State.FixedTick%(ulong)動き.周期);
        if(位置>半分){ 位置=動き.周期-位置; }
        var 次=LogicalScalar.FromSingle(動き.中心-動き.振れ幅)+LogicalScalar.FromSingle(動き.振れ幅*2f)*LogicalScalar.FromInt64(位置)/LogicalScalar.FromInt64(半分);
        var 前=葉.Position;
        var 上の面=前.U+葉.Scale.U*LogicalScalar.FromSingle(0.5f);
        var 届く=葉.Scale.R*LogicalScalar.FromSingle(0.5f)+LogicalScalar.FromSingle(0.3f);
        var 左右=this.足元.R-前.R;
        var 高さ=this.足元.U-上の面;
        if(this.立っている&&左右>-届く&&左右<届く&&高さ>LogicalScalar.FromSingle(-0.2f)&&高さ<LogicalScalar.FromSingle(0.2f)){ this.運ぶ長さ=次-前.R; }
        葉.Position=new Logical.Vector3(次,前.U,前.F);
    }
    public void Update(in 主人公 人,ref Transform 体,in 進行 進み){
        体.Position+=Logical.Vector3.UnitR*this.運ぶ長さ;
    }
}
/// <summary>手紙を拾い、再開点と届け先を確かめ、自動の確認では 1 ティックごとの記録を書く。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct 進み具合を調べる:ISystem {
    private static readonly StreamWriter? 記録先=開く(Environment.GetEnvironmentVariable("YOKO_TRACE"));
    private Logical.Vector3 体の位置;
    private bool 立っている;
    private int 全部;
    private int 集めた;
    private LogicalScalar? 家の位置;
    private LogicalScalar? 通った再開点;
    public void Update(in 主人公 人,in Transform 体,in CharacterMotionState 動き){
        this.体の位置=体.Position;
        this.立っている=動き.OnGround;
        this.全部=0;
        this.集めた=0;
        this.家の位置=null;
        this.通った再開点=null;
    }
    public void Update(ref 手紙 一通,ref Transform 紙){
        this.全部++;
        if(!一通.集めた){
            var 左右=紙.Position.R-this.体の位置.R;
            var 上下=紙.Position.U-this.体の位置.U;
            var 幅=LogicalScalar.FromSingle(0.8f);
            var 背=LogicalScalar.FromSingle(1.1f);
            if(左右>-幅&&左右<幅&&上下>-背&&上下<背){
                一通.集めた=true;
                // 大きさを 0 にして見えなくする。
                紙.Scale=Logical.Vector3.Zero;
            }
        }
        if(一通.集めた){ this.集めた++; }
    }
    public void Update(in 家 届け先,in Transform 建物){
        this.家の位置=建物.Position.R;
    }
    public void Update(in 再開点 点,in Transform 場所){
        if(this.立っている&&場所.Position.R<=this.体の位置.R&&(this.通った再開点 is not{ }前||場所.Position.R>前)){ this.通った再開点=場所.Position.R; }
    }
    public void Update(ref 進行 進み,in CharacterMotionState 動き){
        進み.経過++;
        進み.手紙=this.集めた;
        if(this.通った再開点 is{ }点&&点>進み.再開.R){ 進み.再開=new Logical.Vector3(点,LogicalScalar.FromSingle(0.75f),LogicalScalar.Zero); }
        if(this.立っている&&this.全部==this.集めた&&this.家の位置 is{ }家の前&&this.体の位置.R>=家の前-LogicalScalar.One){ 進み.終了=true; }
        記録先?.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{{\"tick\":{進み.経過},\"r\":\"{数(this.体の位置.R)}\",\"u\":\"{数(this.体の位置.U)}\",\"grounded\":{真偽(this.立っている)},\"letters\":{進み.手紙},\"cleared\":{真偽(進み.終了)},\"deaths\":{進み.落ちた回数}}}"));
    }
    private static string 数(LogicalScalar 値)=>値.ToString()!;
    private static string 真偽(bool 値){
        if(値){ return "true"; }
        return "false";
    }
    private static StreamWriter? 開く(string?道){
        if(string.IsNullOrEmpty(道)){ return null; }
        return new StreamWriter(道){AutoFlush=true};
    }
}
/// <summary>主人公を左右に追う。高さは変えない。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct カメラで追う:ISystem {
    private LogicalScalar 人の位置;
    public void Update(in 主人公 人,in Transform 体){
        this.人の位置=体.Position.R;
    }
    public void Update(ref Transform 目,in 追うカメラ 追い){
        var 左=LogicalScalar.FromSingle(追い.左端);
        var 右=LogicalScalar.FromSingle(追い.右端);
        var 先=this.人の位置+LogicalScalar.FromInt64(3);
        if(先<左){ 先=左; }
        if(先>右){ 先=右; }
        目.Position=new Logical.Vector3(先,目.Position.U,目.Position.F);
    }
}
/// <summary>手紙の数と、届け終えた知らせを画面に出す。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct 欄を書く:ISystem {
    private int 手紙の数;
    private bool 終了;
    public void Update(in 進行 進み){
        this.手紙の数=進み.手紙;
        this.終了=進み.終了;
    }
    public void Update(ref ScreenText 文字,in 手紙の欄 欄){
        var 次="手紙 "+this.手紙の数.ToString(CultureInfo.InvariantCulture)+"／6";
        if(this.終了){ 次="配達完了！"; }
        if(文字.Text!=次){ 文字.Text=次; }
    }
}
