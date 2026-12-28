using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Maps;
using CSharpGameEngine.Runtime.Windows;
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
    /// <summary>まだ画面に渡していない、押された物。向きは 1 が上、2 が下。</summary>
    internal int 待つ向き;
    internal bool 待つ決定;
    internal bool 待つ戻る;
    /// <summary>このフレームに、画面へ決定を渡した。</summary>
    internal bool 渡した決定;
    /// <summary>操作を受けている画面。0 なら無い。</summary>
    internal int 手前;
    internal bool 手前が替わった;
    internal int 見た表示番号;
    internal float 時間;
}
/// <summary>冒険の今の曲を鳴らす Entity。</summary>
public struct 曲の音;
/// <summary>効果音を鳴らす Entity。</summary>
public struct 効果の音;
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
