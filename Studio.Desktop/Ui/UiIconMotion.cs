namespace AIGameEngine.Studio;

/// <summary>アイコンの 1 つの部分の、元の形からのずれ。単位は 16×16 の枠。</summary>
internal readonly record struct IconPose(double ScaleX,double ScaleY,double Angle=0,double X=0,double Y=0,double Opacity=1){
    internal static readonly IconPose Still=new(1,1);
    internal static IconPose Grow(double Scale,double Opacity=1)=>new(Scale,Scale,Opacity:Opacity);
    internal static IconPose Turn(double Angle)=>new(1,1,Angle);
    internal static IconPose Shift(double X,double Y)=>new(1,1,0,X,Y);
    internal static IconPose Fade(double Opacity)=>new(1,1,Opacity:Opacity);
    /// <summary>0 なら元の形、1 ならこの形。</summary>
    internal IconPose Part(double Amount)=>new(1+(this.ScaleX-1)*Amount,1+(this.ScaleY-1)*Amount,this.Angle*Amount,this.X*Amount,this.Y*Amount,1+(this.Opacity-1)*Amount);
}
/// <summary><paramref name="From"/> 番目の線から次の部分の前までを、秒数に応じて動かす。中心は 16×16 の枠の中の位置。</summary>
internal sealed record IconPart(int From,Func<double,IconPose> Move,double CenterX=8,double CenterY=8);

/// <summary>
/// アイコンの種類ごとの動き。形が表す物に合わせて動かす。どれも 0 秒で元の形から滑らかに始まる。
/// 番号は <see cref="UiIcons.Paths"/> の線を M で区切った順番。
/// </summary>
internal static class UiIconMotion {
    private static readonly IconPart[] Pulse=[new(0,Now=>IconPose.Grow(1+.18*UiMotion.Wave(Now,1.6)))];
    // 立体は、縦の軸で向きを変えて見せる。
    private static readonly IconPart[] Solid=[new(0,Now=>new(1-.4*UiMotion.Wave(Now,1.8),1))];
    private static readonly IconPart[] Tilt=[new(0,Now=>IconPose.Turn(12*Swing(Now,1.4)))];
    private static readonly IconPart[] Hop=[new(0,Now=>IconPose.Shift(0,-1.6*Math.Abs(Swing(Now,1.4))))];
    private static readonly IconPart[] Spin=[new(0,Now=>IconPose.Turn(360*Smooth(Now%1.8/1.2)))];
    private static readonly IconPart[] Down=[new(0,Now=>IconPose.Shift(0,1.6*UiMotion.Wave(Now,1.1))),new(2,_=>IconPose.Still)];

    private static readonly Dictionary<string,IconPart[]> Moves=new(StringComparer.Ordinal){
        // 太陽。丸が膨らみ、縦横と斜めの光線が交互に伸びて光る。
        ["light"]=[
            new(0,Now=>IconPose.Grow(1+.12*UiMotion.Wave(Now,1.2))),
            new(1,Now=>IconPose.Grow(1+.12*UiMotion.Wave(Now,1.2),1-.75*UiMotion.Wave(Now+.6,1.2)*Math.Min(1,Now*4))),
            new(5,Now=>IconPose.Grow(1+.2*UiMotion.Wave(Now,1.2)-.1*Math.Min(1,Now*4),1-.75*UiMotion.Wave(Now,1.2))),
        ],
        ["sky"]=[new(0,Now=>IconPose.Shift(1.4*Swing(Now,2.4),0))],
        ["bulb"]=[new(0,Now=>IconPose.Grow(1+.08*UiMotion.Wave(Now,1.2),1-.6*UiMotion.Wave(Now,1.2))),new(1,_=>IconPose.Still)],
        ["flag"]=[new(0,Now=>new(1-.3*UiMotion.Wave(Now,1),1),4)],
        ["person"]=Hop,["user"]=Hop,["pin"]=Hop,
        ["cube"]=Solid,["mesh"]=Solid,["cylinder"]=Solid,["ramp"]=Solid,["method"]=Solid,
        // まばたき。
        ["eye"]=[new(0,Now=>new(1,1-.75*Math.Exp(-Math.Pow((Now%2.2-1)/.09,2))))],
        ["sound"]=[new(0,_=>IconPose.Still),new(1,Now=>IconPose.Fade(1-.8*UiMotion.Wave(Now,1.2))),new(2,Now=>IconPose.Fade(1-.8*UiMotion.Wave(Now-.25,1.2)*Math.Min(1,Now*4)))],
        ["motion"]=[new(0,Now=>new(1,1-.65*UiMotion.Wave(Now,1.4)))],
        ["search"]=[new(0,Now=>IconPose.Shift(1.2*Swing(Now,1.6),1.2*UiMotion.Wave(Now,1.6)))],
        ["ai"]=[new(0,Now=>IconPose.Grow(1-.14*UiMotion.Wave(Now,1.4)),7,8.5),new(1,Now=>IconPose.Grow(1+.3*UiMotion.Wave(Now,.9),1-.7*UiMotion.Wave(Now,.9)),13,3)],
        // 目盛りのつまみが、別々に滑る。
        ["sliders"]=[new(0,_=>IconPose.Still),new(6,Now=>IconPose.Shift(1.3*Swing(Now,1.6),0)),new(7,Now=>IconPose.Shift(-1.3*Swing(Now,1.9),0)),new(8,Now=>IconPose.Shift(1.3*Swing(Now,2.2),0))],
        ["globe"]=[new(0,_=>IconPose.Still),new(2,Now=>new(1-UiMotion.Wave(Now,2)*1.6,1))],
        ["code"]=[new(0,Now=>IconPose.Shift(-1.2*UiMotion.Wave(Now,1.2),0)),new(1,Now=>IconPose.Shift(1.2*UiMotion.Wave(Now,1.2),0))],
        ["run"]=[new(0,Now=>IconPose.Shift(1.4*UiMotion.Wave(Now,1),0))],
        ["send"]=[new(0,Now=>IconPose.Shift(1.2*UiMotion.Wave(Now,1.1),-.6*UiMotion.Wave(Now,1.1)))],
        ["window"]=[new(0,Now=>IconPose.Shift(1.2*UiMotion.Wave(Now,1.1),-1.2*UiMotion.Wave(Now,1.1))),new(2,_=>IconPose.Still)],
        ["import"]=Down,["contact"]=[new(0,_=>IconPose.Still),new(1,Now=>IconPose.Shift(0,-1.6*UiMotion.Wave(Now,1.1)))],
        ["sdk"]=[new(0,Now=>IconPose.Shift(0,-1.6*UiMotion.Wave(Now,1.1))),new(2,_=>IconPose.Still)],
        ["reload"]=Spin,["spin"]=Spin,["target"]=Spin,
        ["game"]=Tilt,["phone"]=Tilt,["edit"]=Tilt,
        // 文字を打つ場所の点滅。
        ["log"]=[new(0,_=>IconPose.Still),new(2,Now=>IconPose.Fade(1-UiMotion.Wave(Now,1)))],
        ["rename"]=[new(0,_=>IconPose.Still),new(2,Now=>IconPose.Fade(1-UiMotion.Wave(Now,1)))],
    };

    /// <summary>決めた動きがない種類は、ゆっくり膨らんで戻る。</summary>
    internal static IconPart[] Of(string Kind)=>Moves.GetValueOrDefault(Kind,Pulse);
    internal static IEnumerable<string> Kinds=>Moves.Keys;

    /// <summary>-1 から 1 の間を往復する、0 から始まる波。</summary>
    private static double Swing(double Seconds,double Period)=>Math.Sin(Seconds/Period*Math.Tau);
    private static double Smooth(double Part){
        Part=Math.Clamp(Part,0,1);
        return Part*Part*(3-2*Part);
    }
}
