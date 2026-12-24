using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Maps;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.Ui;
namespace 灯守の旅;
/// <summary>冒険を進める Entity。地図と主人公の部品と同じ Entity に付ける。</summary>
public struct 冒険() {
    /// <summary>記録を書く枠の番号。</summary>
    public int 記録の枠=0;
}
public struct 冒険状態:IRuntimeComponent<冒険> {
    internal 進行?進み;
    internal SaveSlots?記録;
    internal 場所 描いた地図;
    internal int 見た移動番号;
    internal int 見た歩数;
    internal int 押した向き;
    internal float 押した時間;
    internal TextReveal 文字送り;
    internal int 見た表示番号;
    internal float 時間;
}
/// <summary>冒険の今の曲を鳴らす Entity。</summary>
public struct 曲の音;
/// <summary>効果音を鳴らす Entity。</summary>
public struct 効果の音;
[SystemPhase(SystemPhase.FrameInput)]
internal struct 冒険の操作:ISystem {
    public void Update(in 冒険 設定,ref 冒険状態 状態,in 操作 入力,EngineHost Host,ref State State){
        if(状態.進み is null){
            状態.進み=new(地図帳.読む(AppContext.BaseDirectory));
            状態.記録=SaveSlots.ForGame("灯守の旅",1);
            状態.進み.続きがある=状態.記録.Exists(設定.記録の枠);
            状態.見た移動番号=-1;
        }
        var 進み=状態.進み;
        状態.文字送り.Elapsed+=State.FrameDeltaSeconds;
        状態.時間+=State.FrameDeltaSeconds;
        var 向き=0;
        if(入力.動く.Y>0.5f){ 向き=1; }
        else if(入力.動く.Y<-0.5f){ 向き=2; }
        // 選ぶ一覧の上下。押し続けると、少し待ってから繰り返す。
        var 繰り返し=false;
        if(向き!=状態.押した向き){
            状態.押した向き=向き;
            状態.押した時間=0f;
            繰り返し=向き!=0;
        }else if(向き!=0){
            状態.押した時間+=State.FrameDeltaSeconds;
            if(状態.押した時間>0.35f){
                状態.押した時間-=0.1f;
                繰り返し=true;
            }
        }
        if(繰り返し&&進み.メニュー列.Count>0&&進み.表示中 is null){ 進み.押す(向き==1?鍵.上:鍵.下); }
        if(入力.決定.Pressed){
            // 文字を出している途中の決定は、残りを出すだけ。
            if(進み.表示中 is{ }言葉&&状態.文字送り.Shown(言葉,45f)<言葉.Length){ 状態.文字送り.Skip(); }
            else{ 進み.押す(鍵.決定); }
        }
        if(入力.戻る.Pressed){ 進み.押す(鍵.戻る); }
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
/// <summary><see cref="GridMover"/> の歩きと、冒険の場所を合わせる。</summary>
[SystemPhase(SystemPhase.FixedSimulation)]
[RunsAfter(typeof(GridMoverStep))]
internal struct 冒険の歩き:ISystem {
    public void Update(ref 冒険状態 状態,ref TileMapView 眺め,ref TileMapViewRuntime 描く地図,ref GridMover 歩き手,ref GridMoverState 足,ref ScreenFade 幕,ref ScreenFadeState 幕の濃さ,in 操作 入力){
        if(状態.進み is not{ }進み){ return; }
        if(足.Steps!=状態.見た歩数){
            状態.見た歩数=足.Steps;
            if(状態.見た移動番号==進み.移動番号){ 進み.着いた(歩き手.X,歩き手.Y); }
        }
        if(状態.見た移動番号!=進み.移動番号){
            状態.見た移動番号=進み.移動番号;
            歩き手.X=進み.X;
            歩き手.Y=進み.Y;
            歩き手.Facing=歩き手.Want=(GridDirection)進み.向き;
            足.Moving=false;
            足.Progress=0f;
            眺め.Map=地図帳.道(進み.どこ);
            描く地図.Document=進み.帳[進み.どこ];
            状態.描いた地図=進み.どこ;
            // 場所が変わったら、暗いところから明るくする。
            幕の濃さ.Alpha=1f;
            幕.Target=0f;
        }
        描く地図.Replaced=進み.差し替え;
        var 押している=Math.Abs(入力.動く.X)>0.5f||Math.Abs(入力.動く.Y)>0.5f;
        歩き手.Walking=押している&&進み.歩ける;
        if(歩き手.Walking){
            歩き手.Want=Math.Abs(入力.動く.X)>Math.Abs(入力.動く.Y)
                ?(入力.動く.X<0f?GridDirection.Left:GridDirection.Right)
                :(入力.動く.Y>0f?GridDirection.Up:GridDirection.Down);
        }
        if(!足.Moving){
            進み.向き=(int)歩き手.Facing;
            進み.X=歩き手.X;
            進み.Y=歩き手.Y;
        }
    }
}
[SystemPhase(SystemPhase.Presentation)]
internal struct 冒険の音:ISystem {
    private 曲 今の曲;
    private 効果音?鳴らす音;
    public void Update(ref 冒険状態 状態){
        if(状態.進み is not{ }進み){ return; }
        this.今の曲=進み.今の曲;
        // たまった効果音のうち、最後の 1 つを鳴らす。
        this.鳴らす音=null;
        while(進み.鳴らす.TryDequeue(out var 音)){ this.鳴らす音=音; }
    }
    public void Update(in 曲の音 目印,ref SynthSource 楽譜,ref AudioSource 音){
        if(this.今の曲==曲.なし){ return; }
        var (並び,長さ)=譜面.曲の譜(this.今の曲);
        if(楽譜.Notes!=並び){
            楽譜.Notes=並び;
            楽譜.NoteSeconds=長さ;
            音.Elapsed=0f;
        }
        音.Playing=true;
    }
    public void Update(in 効果の音 目印,ref SynthSource 楽譜,ref AudioSource 音){
        if(this.鳴らす音 is not{ }何){ return; }
        var (並び,長さ,波)=譜面.効果の譜(何);
        楽譜.Notes=並び;
        楽譜.NoteSeconds=長さ;
        楽譜.Wave=波;
        音.Elapsed=0f;
        音.Playing=true;
    }
}
