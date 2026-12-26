using System.Numerics;
namespace CSharpGameEngine.Ui;
/// <summary>後ろの画面の染め方。白黒に寄せてから、色を掛ける。</summary>
/// <param name="Saturation">元の色の濃さ。0 で白黒、1 で元のまま。</param>
/// <param name="Tint">掛ける色。0〜1 の sRGB。</param>
/// <param name="Opacity">染めた画面へ、どれだけ近づけるか。</param>
public readonly record struct UiBackdrop(float Saturation,Vector4 Tint,float Opacity);
/// <summary>見た目ファイルの <c>scene</c>、<c>views</c>、<c>backdrop</c>。部品に付かない、画面全体の飾り。</summary>
internal sealed class UiScene {
    private readonly UiLookSheet Sheet;
    private readonly Dictionary<(string Menu,string Path),UiLayers?>Views=[];
    internal UiScene(UiLookSheet Sheet){
        this.Sheet=Sheet;
        this.Decors=UiLayers.ReadScene(Sheet.Scene.Values);
        var Back=Sheet.Backdrop.Values;
        if(Back.Count==0){ return; }
        var Tint=Vector4.One;
        if(Back.GetValueOrDefault("tint") is { IsValid:true }Color){ Tint=UiLayer.ColorOf(Color.Json); }
        this.Backdrop=new(this.Number("saturation"),Tint,this.Number("opacity"));
    }
    private float Number(string Name){
        if(this.Sheet.Backdrop.Values.GetValueOrDefault(Name) is { IsValid:true }Value){ return Value.Json.Number; }
        return 1f;
    }
    /// <summary><c>order</c> の小さい順の飾り。</summary>
    internal IReadOnlyList<(string Name,UiLayers Layers)>Decors { get; }
    internal UiBackdrop?Backdrop { get; }
    /// <summary>このメニューを開いている間の、飾りの姿。メニューごとの指定が無ければ <see langword="null"/>。</summary>
    internal UiLayers?ViewOf(string Menu,string Name,UiLayers Usual){
        if(!this.Sheet.Views.TryGetValue((Menu,Name),out var Written)){ return null; }
        if(this.Views.TryGetValue((Menu,Usual.Path),out var Found)){ return Found; }
        var Prefix=Usual.Path+".";
        var Values=new Dictionary<string,UiLookValue>(StringComparer.Ordinal);
        foreach(var (Path,Value) in this.Sheet.Scene.Values){
            if(!Path.StartsWith(Prefix,StringComparison.Ordinal)){ continue; }
            var Own=Path[Prefix.Length..];
            // 中の飾りと、出ていない時の姿は、メニューでは変わらない。描く物を替えたら、前の物は消す。
            if(Own.StartsWith("children.",StringComparison.Ordinal)||Own.StartsWith("closed.",StringComparison.Ordinal)){ continue; }
            if((Own=="points"&&Written.Values.ContainsKey("source"))||(Own=="source"&&Written.Values.ContainsKey("points"))){ continue; }
            Values.Add(Path,Value);
        }
        foreach(var (Path,Value) in Written.Values){ Values[Prefix+Path]=Value; }
        return this.Views[(Menu,Usual.Path)]=UiLayers.ReadDecor(Values,Usual.Path);
    }
}
/// <summary>飾り 1 つの、描く直前の姿。前の姿から次の姿へつなぐために、値をまとめて持つ。</summary>
internal readonly record struct UiDecorLook(string Source,Vector2 Shift,float Tilt,float Scale,float Opacity,Vector4 Fill,Vector2[]?Points,Vector2[]?Clip,UiNumber?Jitter,UiFrames?Frames) {
    internal static UiDecorLook Of(in UiPose Pose)=>new(Pose.Word(static Layer=>Layer.Source,""),Pose.Shift,Pose.Tilt,Pose.Scale,Pose.Opacity,Pose.DecorFill,Pose.Points,Pose.Clip,Pose.Last(static Layer=>Layer.Jitter),Pose.Last(static Layer=>Layer.Frames));
    /// <summary>絵と、点の数が違う形は、すぐ <paramref name="To"/> の物に替わる。</summary>
    internal static UiDecorLook Mix(in UiDecorLook From,in UiDecorLook To,float Weight){
        if(Weight>=1f){ return To; }
        return To with {
            Shift=Vector2.Lerp(From.Shift,To.Shift,Weight),
            Tilt=UiPose.Mix(From.Tilt,To.Tilt,Weight),
            Scale=UiPose.Mix(From.Scale,To.Scale,Weight),
            Opacity=UiPose.Mix(From.Opacity,To.Opacity,Weight),
            Fill=Vector4.Lerp(From.Fill,To.Fill,Weight),
            Points=Mix(From.Points,To.Points,Weight),
            Clip=Mix(From.Clip,To.Clip,Weight),
        };
    }
    private static Vector2[]?Mix(Vector2[]?From,Vector2[]?To,float Weight){
        if(To is null){ return null; }
        return UiPose.Mix(From,To,Weight,true);
    }
    /// <summary>出ていない時の姿へ近づける。書いてある値だけが動く。</summary>
    internal UiDecorLook Toward(UiLayer Closed,UiDice Dice,float Away){
        if(Away<=0f){ return this; }
        float Number(UiNumber?To,float From){
            if(To is null){ return From; }
            return UiPose.Mix(From,To.At(in Dice,0),Away);
        }
        Vector2[]?Corners(Vector2[]?To,Vector2[]?From){
            if(To is null){ return From; }
            return UiPose.Mix(From,To,Away,false);
        }
        var Fill=this.Fill;
        if(Closed.Fill is { }Color){ Fill=Vector4.Lerp(Fill,Color.At(in Dice),Away); }
        return this with {
            Shift=new(Number(Closed.ShiftX,this.Shift.X),Number(Closed.ShiftY,this.Shift.Y)),
            Tilt=Number(Closed.Tilt,this.Tilt),
            Scale=Number(Closed.Scale,this.Scale),
            Opacity=Number(Closed.Opacity,this.Opacity),
            Fill=Fill,
            Points=Corners(Closed.Points,this.Points),
            Clip=Corners(Closed.Clip,this.Clip),
        };
    }
}
/// <summary>場面の飾り 1 つを、前のメニューの姿から次のメニューの姿へ動かす。</summary>
internal sealed class UiSceneSlide {
    private UiDecorLook From,Shown;
    /// <summary>今の姿を決めているメニュー。ふだんの姿なら空。</summary>
    private string View="";
    private UiMotionTime Own=UiMotionTime.None,Time=UiMotionTime.None;
    private float Elapsed=float.PositiveInfinity;
    private long Frame;
    /// <param name="Own"><paramref name="Target"/> の姿に書いてある速さ。</param>
    internal UiDecorLook Follow(UiMotion Motion,string View,in UiDecorLook Target,UiMotionTime Own){
        var IsNew=this.Frame==0L||this.Frame!=Motion.Frame-1;
        this.Frame=Motion.Frame;
        if(IsNew||Motion.IsStill){
            this.Elapsed=float.PositiveInfinity;
        }else if(this.View!=View){
            (this.From,this.Elapsed)=(this.Shown,0f);
            // ふだんの姿へ戻る時は、離れるメニューに書いてある速さを使う。ふだんの速さは、画面の開閉の物である。
            this.Time=Own;
            if(View.Length==0){ this.Time=this.Own; }
        }
        (this.View,this.Own)=(View,Own);
        this.Elapsed+=Motion.Seconds;
        var Share=1f;
        if(float.IsFinite(this.Elapsed)){ Share=this.Time.At(this.Elapsed); }
        return this.Shown=UiDecorLook.Mix(in this.From,in Target,Share);
    }
}
/// <summary>連番の絵の、出てからの時間。</summary>
internal sealed class UiReel {
    private string Source="";
    private float Elapsed;
    private long Frame;
    /// <param name="Delay">今出てきたなら、最初の 1 枚のまま待つ秒数。</param>
    /// <returns>見せる絵の番号。0 から数える。</returns>
    internal int At(UiMotion Motion,UiFrames Frames,string Source,float Delay){
        if(this.Frame==0L||this.Frame!=Motion.Frame-1){ this.Elapsed=-Delay; }
        else if(this.Source!=Source){ this.Elapsed=0f; }
        else { this.Elapsed+=Motion.Seconds; }
        (this.Frame,this.Source)=(Motion.Frame,Source);
        if(Motion.IsStill){ return Frames.Resting; }
        return Frames.At(this.Elapsed);
    }
}
