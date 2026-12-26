using System.Globalization;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
namespace 水門の荷運び;
/// <summary>押しているかを、門へ伝える。</summary>
internal struct 操作を伝える:ISystem{
    public void Update(in 操作 入力,ref 水門 門){
        門.上げている=入力.門を上げる.Held;
    }
}
/// <summary>門を上げ下げする。せき止めるのも流すのも、エンジンの水がする。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
internal struct 門を動かす:ISystem{
    private static readonly LogicalScalar 一秒の回数=LogicalScalar.FromInt64(60);
    public void Update(Entity 板,ref 水門 門,in Transform 場所,IPhysicsHost 物理,ref State 状態){
        if(状態.ExecutionMode!=EngineExecutionMode.Runtime){return;}
        var 前=門.上がった高さ;
        var 動き=門.速さ/一秒の回数;
        if(門.上げている){
            門.上がった高さ=前+動き;
            if(門.上がった高さ>門.上がる高さ){門.上がった高さ=門.上がる高さ;}
        }else{
            門.上がった高さ=前-動き;
            if(門.上がった高さ<LogicalScalar.Zero){門.上がった高さ=LogicalScalar.Zero;}
        }
        if(門.上がった高さ==前){return;}
        物理.Physics.Active.Commands.SetKinematicTarget(状態.FixedTick,1,0,板,場所.Position+Logical.Vector3.UnitU*(門.上がった高さ-前),場所.Rotation);
    }
}
/// <summary>届いた荷物を数える。自動の確認では、1 ティックごとの記録も書く。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct 荷物を数える:ISystem{
    private static readonly StreamWriter?記録先=開く(Environment.GetEnvironmentVariable("SUIMON_TRACE"));
    private LogicalScalar 線;
    private int 全部;
    private int 届いた;
    private string 場所の記録;
    public void Update(in 届け先 印,in Transform 場所){
        this.線=場所.Position.R;
        this.全部=0;
        this.届いた=0;
        this.場所の記録=string.Empty;
    }
    public void Update(in 荷物 印,in Transform 場所){
        this.全部++;
        if(場所.Position.R>this.線){this.届いた++;}
        if(記録先 is not null){this.場所の記録+=$",\"r{this.全部}\":\"{場所.Position.R}\",\"u{this.全部}\":\"{場所.Position.U}\"";}
    }
    public void Update(ref 進行 進み,in 水門 門){
        進み.経過++;
        進み.荷物の数=this.全部;
        進み.届いた数=Math.Max(進み.届いた数,this.届いた);
        if(this.全部>0&&進み.届いた数==this.全部){進み.終了=true;}
        記録先?.WriteLine(string.Create(CultureInfo.InvariantCulture,$"{{\"tick\":{進み.経過},\"gate\":\"{門.上がった高さ}\",\"delivered\":{進み.届いた数}{this.場所の記録}}}"));
    }
    private static StreamWriter?開く(string?道){
        if(string.IsNullOrEmpty(道)){return null;}
        return new StreamWriter(道){AutoFlush=true};
    }
}
/// <summary>届いた数と、届け終えた知らせを画面に出す。</summary>
[SystemPhase(SystemPhase.Presentation)]
internal struct 欄を書く:ISystem{
    private 進行 今;
    public void Update(in 進行 進み){
        this.今=進み;
    }
    public void Update(ref ScreenText 文字,in 数の欄 印){
        var 次=string.Create(CultureInfo.InvariantCulture,$"荷物 {this.今.届いた数}／{this.今.荷物の数}");
        if(this.今.終了){次="配達完了！";}
        if(文字.Text!=次){文字.Text=次;}
    }
}
