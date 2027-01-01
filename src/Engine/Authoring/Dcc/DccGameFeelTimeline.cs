namespace AIGameEngine.Authoring.Dcc;

/// <summary>タイムラインに置いた手触りの合図。</summary>
public sealed record DccGameFeelCue(long Tick,DccGameFeelRecipe Recipe);

/// <summary>ある時点の手触り。</summary>
/// <param name="Tick">絵に出す時点。止めとゆっくりの間は、タイムラインの時点より遅れる。</param>
/// <param name="ShakeX">カメラから見た右への揺れ（m）。</param>
/// <param name="ShakeY">カメラから見た上への揺れ（m）。</param>
/// <param name="Flash">画面を白く光らせる濃さ（0〜1）。</param>
public sealed record DccGameFeelMoment(long Tick,float ShakeX,float ShakeY,float Flash);

/// <summary>手触りの合図を、タイムラインの再生と動画に反映する。</summary>
public static class DccGameFeelTimeline{
    /// <summary>揺れを絵のずれに直すときに、写っている物までの距離とみなす値（m）。</summary>
    private const float SubjectMetres=5f;

    /// <summary>
    /// 止めとゆっくりで遅れた分は、終わった後に 2 倍の速さで取り戻す。音とタイムラインの長さは変わらない。
    /// </summary>
    public static DccGameFeelMoment Evaluate(IReadOnlyList<DccGameFeelCue> Cues,long At){
        ArgumentNullException.ThrowIfNull(Cues);
        var Started=Cues.Where(Cue=>Cue.Tick<=At).OrderBy(static Cue=>Cue.Tick).ToArray();
        if(Started.Length==0){return new(At,0,0,0);}
        var Late=0f;
        DccGameFeelFrame? Now=null;
        for(var Index=0;Index<Started.Length;Index++){
            var (From,Recipe)=Started[Index];
            var Until=Index+1<Started.Length?Started[Index+1].Tick:At;
            // 効果の後は、遅れを取り戻すだけなので、長さの分だけ調べれば足りる。
            var Limits=DccGameFeelSimulator.Limited(Recipe);
            var Busy=(int)MathF.Ceiling((Math.Max(Limits.StopSeconds+Limits.SlowSeconds,Limits.ShakeSeconds)+1)*DccGameFeelSimulator.TickRate);
            var Frames=DccGameFeelSimulator.Simulate(Recipe,Busy);
            for(var Tick=From;Tick<Until;Tick++){
                if(Tick-From>=Frames.Count){
                    Late=Math.Max(0,Late-(Until-Tick));
                    break;
                }
                var Scale=Frames[(int)(Tick-From)].TimeScale;
                if(Scale<1){Late+=1-Scale;}
                else{Late=Math.Max(0,Late-1);}
            }
            Now=At-From<Frames.Count?Frames[(int)(At-From)]:null;
        }
        return new(Math.Max(0,At-(long)MathF.Round(Late)),Now?.CameraOffsetX??0,Now?.CameraOffsetY??0,Now?.FlashAlpha??0);
    }

    /// <summary>描いた絵（RGBA）をずらし、白く光らせる。</summary>
    public static void Apply(byte[] Pixels,int Width,int Height,float FovDegrees,DccGameFeelMoment Moment){
        ArgumentNullException.ThrowIfNull(Pixels);
        ArgumentNullException.ThrowIfNull(Moment);
        var PerMetre=Height/(2*SubjectMetres*MathF.Tan(Math.Clamp(FovDegrees,15f,120f)*MathF.PI/360f));
        // カメラが右へ動くと、絵は左へ動く。絵の縦は下が正。
        var (Right,Down)=((int)MathF.Round(Moment.ShakeX*PerMetre),(int)MathF.Round(-Moment.ShakeY*PerMetre));
        if(Right!=0||Down!=0){
            var Source=(byte[])Pixels.Clone();
            for(var Y=0;Y<Height;Y++){
                var FromY=Math.Clamp(Y+Down,0,Height-1);
                for(var X=0;X<Width;X++){
                    Array.Copy(Source,(FromY*Width+Math.Clamp(X+Right,0,Width-1))*4,Pixels,(Y*Width+X)*4,4);
                }
            }
        }
        if(Moment.Flash<=0){return;}
        for(var Index=0;Index<Width*Height*4;Index++){
            if(Index%4!=3){Pixels[Index]=(byte)MathF.Round(Pixels[Index]+(255-Pixels[Index])*Moment.Flash);}
        }
    }
}
