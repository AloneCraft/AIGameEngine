using System.Numerics;
using CSharpGameEngine.Core;
namespace CSharpGameEngine.Ui;
/// <summary>時間割のきっかけ。名前は、見た目ファイルの言葉と同じにする。</summary>
[Flags]
internal enum UiTriggers:byte { None=0,Opened=1,Closed=2,Hover=4,Pressed=8,Selected=16,Activated=32,Changed=64 }
/// <summary>動きの進み方。名前と式は、場面の動き（<c>Sequence</c>）と同じ。</summary>
internal static class UiEase {
    /// <param name="Share">過ぎた割合。範囲の外なら、端とみなす。</param>
    internal static float At(string Ease,float Share){
        if(Share<=0f){ return 0f; }
        if(Share>=1f){ return 1f; }
        var Rest=1f-Share;
        return Ease switch {
            "smooth"=>Share*Share*(3f-Share-Share),
            "in"=>Share*Share,
            "out"=>1f-Rest*Rest,
            "step"=>0f,
            _=>Share,
        };
    }
}
/// <summary>時間割で動かす値 1 つ。</summary>
/// <param name="Target">部品の中の相手までの道。部品そのものなら空。</param>
internal sealed class UiTrack {
    private readonly float[]Times;
    private readonly UiNumber?[]Numbers,Downs;
    private readonly UiPick<Vector4>?[]Colors;
    private readonly Vector2[]?[]Points;
    private readonly string Ease;
    /// <param name="Keys">時刻と値の組。値が <see langword="null"/> なら「時間割が無い時の値」。</param>
    /// <param name="Name">乱数に混ぜる名前。</param>
    internal UiTrack(string Target,string Property,string Ease,IReadOnlyList<(float Time,UiJsonNode?Value)>Keys,string Name){
        this.Target=Target;
        this.Property=Property;
        this.Ease=Ease;
        this.Times=[.. Keys.Select(static Key=>Key.Time)];
        this.Numbers=new UiNumber?[Keys.Count];
        this.Downs=new UiNumber?[Keys.Count];
        this.Colors=new UiPick<Vector4>?[Keys.Count];
        this.Points=new Vector2[]?[Keys.Count];
        for(var Index=0;Index<Keys.Count;Index++){
            var Value=Keys[Index].Value;
            var Own=Name+"."+Index;
            switch(Property){
                case "shift":
                    this.Numbers[Index]=UiNumber.Read(Value?.Items[0],Own+".0");
                    this.Downs[Index]=UiNumber.Read(Value?.Items[1],Own+".1");
                    break;
                case "points":this.Points[Index]=UiLayer.CornersOf(Value);break;
                case "color" or "fill":this.Colors[Index]=UiPick<Vector4>.Read(Value,Own,UiLayer.ColorOf);break;
                default:this.Numbers[Index]=UiNumber.Read(Value,Own);break;
            }
        }
    }
    internal string Target { get; }
    internal string Property { get; }
    /// <summary>鍵の値が、次の鍵まで変わらない。</summary>
    internal bool IsStep=>this.Ease=="step";
    internal int Last=>this.Times.Length-1;
    /// <summary>もう過ぎた、最後の鍵。最初の鍵より前なら、最初の鍵。</summary>
    internal int StepAt(float Seconds)=>Math.Max(0,Array.FindLastIndex(this.Times,Time=>Time<=Seconds));
    /// <summary>今の時刻を挟む 2 つの鍵と、その間の割合。</summary>
    private (int From,int To,float Share)At(in UiPlay Play){
        if(this.IsStep){ return (Play.Step,Play.Step,0f); }
        var From=this.StepAt(Play.Seconds);
        if(From==this.Last){ return (From,From,0f); }
        return (From,From+1,UiEase.At(this.Ease,(Play.Seconds-this.Times[From])/(this.Times[From+1]-this.Times[From])));
    }
    internal float Number(in UiPlay Play,in UiDice Dice)=>this.Mix(this.Numbers,in Play,in Dice);
    internal Vector2 Pair(in UiPlay Play,in UiDice Dice)=>new(this.Mix(this.Numbers,in Play,in Dice),this.Mix(this.Downs,in Play,in Dice));
    private float Mix(UiNumber?[]Values,in UiPlay Play,in UiDice Dice){
        var (From,To,Share)=this.At(in Play);
        return UiPose.Mix(Values[From]!.At(in Dice),Values[To]!.At(in Dice),Share);
    }
    /// <param name="Usual">時間割が無い時の色。</param>
    internal Vector4 Color(in UiPlay Play,in UiDice Dice,Vector4 Usual){
        var (From,To,Share)=this.At(in Play);
        return Vector4.Lerp(this.Colors[From]?.At(in Dice)??Usual,this.Colors[To]?.At(in Dice)??Usual,Share);
    }
    internal Vector2[]?Corners(in UiPlay Play,Vector2[]?Usual){
        var (From,To,Share)=this.At(in Play);
        var (Before,After)=(this.Points[From]??Usual,this.Points[To]??Usual);
        if(Before is null||After is null||Share<=0f){ return Before; }
        return UiPose.Mix(Before,After,Share,false);
    }
}
/// <summary>きっかけから、決めた長さだけ流れる動き。</summary>
/// <param name="Name">見た目ファイルに書いた名前。</param>
/// <param name="Sound">最初に鳴らす音のファイル。無ければ空。</param>
internal sealed record UiClip(string Name,SourceLocation Location,UiSelector On,UiTriggers Trigger,float Length,string Sound,IReadOnlyList<UiTrack>Tracks);
/// <summary>流れている動き 1 つの、今の時刻。</summary>
/// <param name="Step">次の鍵まで値が変わらない動きの、今見せている鍵。</param>
internal readonly record struct UiPlay(UiTrack Track,float Seconds,int Step);
