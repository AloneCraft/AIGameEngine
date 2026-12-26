using System.Numerics;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>
/// 状態の差、時間割、帯、下線のような印、字の出方。正しい答えは、設計書「動きと乱数」の決まりと、手で計算した途中の値。
/// 時間は 1 フレーム 1/60 秒で進める。きっかけのあったフレームを、1 フレーム分進んだ所とする。
/// </summary>
public sealed class UiMotionSpec{
    private const float Tick=UiMotionRig.Tick;
    private static void Near(float Expected,float?Actual,float Most=0.01f){
        Assert.NotNull(Actual);
        Assert.InRange(Actual.Value,Expected-Most,Expected+Most);
    }

    // ---- 状態の差 ----

    [Fact,Trait("Category","Unit")]
    public void 遊ぶ人が選ぶと決めた速さで近づく(){
        var Rig=UiMotionRig.Of(""","item:selected":{"shift":[60,0],"fill":"#000000","motion":{"time":0.1}}""");
        Rig.Frame();
        // 開いた時に選ばれている物は、最初から選んだ姿。
        Near(60f,Rig.PlaceOf("甲")?.X);
        Rig.Frames(3);
        for(var Count=1;Count<=8;Count++){
            var Now=default(UiMenuInput);
            if(Count==1){ Now=UiMotionRig.Down; }
            Rig.Frame(Now);
            var Share=Math.Min(1f,Count*Tick/0.1f);
            Near(60f*Share,Rig.PlaceOf("乙")?.X);
            Near(1f-Share,Rig.FaceOf("乙")?.Color.X);
            // 外れる方は、同じ速さで戻る。
            Near(60f*(1f-Share),Rig.PlaceOf("甲")?.X);
        }
    }
    [Theory,Trait("Category","Unit")]
    [InlineData("linear",0.5f)]
    [InlineData("in",0.25f)]
    [InlineData("out",0.75f)]
    [InlineData("smooth",0.5f)]
    [InlineData("step",0f)]
    public void 進み方で半分の時の値が決まる(string Ease,float Expected){
        var Rig=UiMotionRig.Of($$""","item:selected":{"shift":[60,0],"motion":{"time":0.2,"ease":"{{Ease}}"} }""");
        Rig.Frames(2);
        Rig.Frame(UiMotionRig.Down);
        Rig.Frames(5);
        Near(60f*Expected,Rig.PlaceOf("乙")?.X);
        Rig.Frames(6);
        Near(60f,Rig.PlaceOf("乙")?.X);
    }
    [Fact,Trait("Category","Unit")]
    public void 始まりの待ちは入る時だけ(){
        var Rig=UiMotionRig.Of(""","item:selected":{"shift":[60,0],"motion":{"time":0.1,"delay":0.05}}""");
        Rig.Frames(2);
        Rig.Frame(UiMotionRig.Down);
        Rig.Frames(2);
        // 3 フレームは待つ。4 フレーム目から動く。
        Near(0f,Rig.PlaceOf("乙")?.X,0.1f);
        Near(30f,Rig.PlaceOf("甲")?.X);
        Rig.Frame();
        Near(10f,Rig.PlaceOf("乙")?.X,0.1f);
    }
    [Fact,Trait("Category","Unit")]
    public void 中の部品と飾りは自分の速さで動く(){
        var Rig=UiMotionRig.Of(""","item:selected":{"motion":{"time":0.1},"label":{"shift":[60,0]},"decor":{"速い":{"points":[[0,0],[1,0],[0,1]],"fill":"#FF0000","motion":{"time":0.05}},"伸びる":{"order":1,"points":[[0,0],[1,0],[0,1]],"fill":"#00FF00","closed":{"points":[[0,0],[0,0],[0,1]]}}}}""");
        Rig.Frames(2);
        Rig.Frame(UiMotionRig.Down);
        Rig.Frames(2);
        var Text=Rig.TextOf("乙")!.Value;
        Near(30f,Vector2.Transform(Text.Place,Text.Turn??Matrix3x2.Identity).X-Text.Place.X);
        var Decors=Rig.All("乙",UiDrawKind.Fill).Where(static Draw=>Draw.Rank==UiRank.Decor).ToArray();
        // closed が無ければ濃さで、あればその姿から出る。
        Assert.Equal(2,Decors.Length);
        Near(1f,Decors[0].Color.W);
        Near(1f,Decors[1].Color.W);
        Near(100f,Decors[1].Points!.Max(static Point=>Point.X));
        Rig.Frame(UiMotionRig.Up);
        Near(2f/3f,Rig.All("乙",UiDrawKind.Fill).First(static Draw=>Draw.Rank==UiRank.Decor).Color.W);
    }
    [Fact,Trait("Category","Unit")]
    public void エンジンが選んだ時は動かさず音も出さない(){
        var Rig=UiMotionRig.Of(""","item:selected":{"shift":[60,0],"motion":{"time":0.1}}""","""{"選ぶ音":{"on":"item:selected","length":0.1,"sound":"Assets/選ぶ.wav"}}""");
        Rig.Frames(2);
        // 下位を開くと、最初の項目が選ばれる。
        Rig.Frame(UiMotionRig.Submit);
        Assert.Equal("甲",Rig.At.Path);
        Near(Rig.Layout.Row("甲1")!.Place.X+60f,Rig.PlaceOf("甲1")?.X);
        Rig.Frames(2);
        // 戻ると、開いていた行が選ばれる。
        Rig.Frame(UiMotionRig.Cancel);
        Near(60f,Rig.PlaceOf("甲")?.X);
        Assert.Empty(Rig.Sounds);
        Rig.Frame();
        Rig.Frame(UiMotionRig.Down);
        Assert.Equal(["Assets/選ぶ.wav"],Rig.Sounds);
        Assert.InRange(Rig.PlaceOf("乙")!.Value.X,1f,59f);
    }

    // ---- 開閉 ----

    private const string Slides=""","item:closed":{"shift":[-90,0],"opacity":0,"motion":{"time":0.1,"each":0.05,"ease":"out"}}""";
    [Fact,Trait("Category","Unit")]
    public void 開く時は上の行から順に出て閉じる時は逆にたどる(){
        var Rig=UiMotionRig.Of(Slides);
        var Opening=new List<(float A,float B,float C)>();
        for(var Index=0;Index<14;Index++){
            Rig.Frame();
            Opening.Add((Rig.OpacityOf("甲"),Rig.OpacityOf("乙"),Rig.OpacityOf("丙")));
        }
        // 0.1 秒の動きが、0.05 秒ずつ遅れて始まる。3 行目が出そろうのは 0.2 秒。
        Near(0.75f,Opening[3].A);
        Near(0f,Opening[3].B);
        Near(1f,Opening[6].A);
        Near(0.75f,Opening[6].B);
        Near(0f,Opening[6].C);
        Assert.True(Opening[11].C<1f);
        Assert.Equal((1f,1f,1f),Opening[12]);
        Rig.Motion.Close();
        var Closing=new List<(float A,float B,float C)>();
        while(!Rig.Motion.IsGone){
            Rig.Frame();
            Closing.Add((Rig.OpacityOf("甲"),Rig.OpacityOf("乙"),Rig.OpacityOf("丙")));
        }
        Assert.Equal(12,Closing.Count);
        Assert.Empty(Rig.Draws);
        for(var Index=0;Index<11;Index++){
            var (Back,Front)=(Closing[Index],Opening[11-Index]);
            Near(Front.A,Back.A,0.02f);
            Near(Front.B,Back.B,0.02f);
            Near(Front.C,Back.C,0.02f);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 閉じた姿が無ければすぐに消えて音だけが鳴る(){
        var Rig=UiMotionRig.Of("","""{"開く音":{"on":"menu:opened","length":0.1,"sound":"Assets/開く.wav"},"閉じる音":{"on":"menu:closed","length":0.1,"sound":"Assets/閉じる.wav"}}""");
        Rig.Frame();
        Assert.NotEmpty(Rig.Draws);
        Assert.Equal(["Assets/開く.wav"],Rig.Sounds);
        Rig.Frames(3);
        Rig.Motion.Close();
        Rig.Frame();
        Assert.True(Rig.Motion.IsGone);
        Assert.Empty(Rig.Draws);
        Assert.Equal(["Assets/開く.wav","Assets/閉じる.wav"],Rig.Sounds);
    }
    [Fact,Trait("Category","Unit")]
    public void 下位メニューは画面と別の時間で開閉し画面を閉じる時は一緒に閉じる(){
        // 一番外側は 0.2 秒、下位は 0.1 秒。
        var Rig=UiMotionRig.Of(""","item@1:closed":{"opacity":0,"motion":{"time":0.2}},"item@2:closed":{"opacity":0,"motion":{"time":0.1}}""");
        Rig.Frames(14);
        Rig.Frame(UiMotionRig.Submit);
        Near(1f/6f,Rig.OpacityOf("甲1"));
        Near(1f,Rig.OpacityOf("甲"));
        Rig.Frames(2);
        Near(0.5f,Rig.OpacityOf("甲1"));
        // 途中で戻ると、今の濃さから消える。階層はもう戻っている。
        Rig.Frame(UiMotionRig.Cancel);
        Assert.Equal("",Rig.At.Path);
        Near(2f/6f,Rig.OpacityOf("甲1"));
        Rig.Frames(2);
        Assert.Equal(0f,Rig.OpacityOf("甲1"));
        Assert.Null(Rig.FaceOf("甲1"));
        Rig.Frame(UiMotionRig.Submit);
        Rig.Frames(8);
        Rig.Motion.Close();
        Rig.Frames(3);
        // 画面の 0.2 秒のうち 0.05 秒が過ぎた所。下位は、自分の 0.1 秒で先に消える。
        Near(0.75f,Rig.OpacityOf("甲"));
        Assert.InRange(Rig.OpacityOf("甲1"),0f,0.51f);
        Rig.Frames(4);
        Assert.Equal(0f,Rig.OpacityOf("甲1"));
        Assert.True(Rig.OpacityOf("甲")>0f);
        Assert.False(Rig.Motion.IsGone);
    }
    [Fact,Trait("Category","Unit")]
    public void 場所を譲った親はopenの姿へ動いてから消え戻る時はそこから出る(){
        var Rig=UiMotionRig.Of(""","menu@1":{"submenu":"replace"},"menu:open":{"opacity":0,"motion":{"time":0.1}}""");
        Rig.Frames(3);
        Rig.Frame(UiMotionRig.Submit);
        Rig.Frames(2);
        Near(0.5f,Rig.OpacityOf("乙"));
        Near(1f,Rig.OpacityOf("甲1"));
        Rig.Frames(5);
        Assert.Null(Rig.FaceOf("乙"));
        Rig.Frame(UiMotionRig.Cancel);
        Near(1f/6f,Rig.OpacityOf("乙"));
        Rig.Frames(6);
        Near(1f,Rig.OpacityOf("乙"));
        // open の姿を書いていなければ、すぐに消える。
        var Plain=UiMotionRig.Of(""","menu@1":{"submenu":"replace"}""");
        Plain.Frames(3);
        Plain.Frame(UiMotionRig.Submit);
        Assert.Null(Plain.FaceOf("乙"));
    }

    // ---- 途中の割り込み ----

    /// <summary>描いた物ごとの、場所、濃さ、大きさ。</summary>
    private static Dictionary<string,(Vector2 Place,float Opacity,float Scale)>Snapshot(UiMotionRig Rig)=>Rig.Draws.Where(static Draw=>Draw is { Kind:UiDrawKind.Fill,Rank:UiRank.Surface }).ToDictionary(static Draw=>Draw.Part,static Draw=>{
        var Turn=Draw.Turn??Matrix3x2.Identity;
        return (Vector2.Transform(Draw.Place+Draw.Size*0.5f,Turn),Draw.Color.W,MathF.Sqrt(MathF.Abs(Turn.GetDeterminant())));
    });
    /// <summary>
    /// どの値も、1 フレームで進むはずの量より大きく動かない。出てくる時と消える時は、濃さ 0 とみなす。
    /// </summary>
    private static void AssertSmooth(Dictionary<string,(Vector2 Place,float Opacity,float Scale)>Before,Dictionary<string,(Vector2 Place,float Opacity,float Scale)>After,float MostPlace,float MostOpacity,float MostScale,string Where){
        foreach(var Name in Before.Keys.Union(After.Keys)){
            var Had=Before.TryGetValue(Name,out var Old);
            var Has=After.TryGetValue(Name,out var New);
            Assert.True(MathF.Abs(Old.Opacity-New.Opacity)<=MostOpacity,$"{Where} {Name} 濃さ {Old.Opacity}→{New.Opacity}");
            if(!Had||!Has){ continue; }
            Assert.True(Vector2.Distance(Old.Place,New.Place)<=MostPlace,$"{Where} {Name} 場所 {Old.Place}→{New.Place}");
            Assert.True(MathF.Abs(Old.Scale-New.Scale)<=MostScale,$"{Where} {Name} 大きさ {Old.Scale}→{New.Scale}");
        }
    }
    // 開閉は 0.18 秒で 48、選択は 0.12 秒で 24 と 1.2 倍。out は、始まりの速さが平均の 2 倍になる。
    private const string Interrupted=""","item:closed":{"shift":[48,0],"opacity":0,"motion":{"time":0.18,"each":0.04,"ease":"out"}},"item:selected":{"shift":[0,24],"scale":1.2,"motion":{"time":0.12,"ease":"out"}}""";
    private const float MostPlace=(48f/0.18f+24f/0.12f)*2f*Tick+0.01f,MostOpacity=2f*Tick/0.18f+0.001f,MostScale=0.2f*2f*Tick/0.12f+0.001f;
    [Fact,Trait("Category","Unit")]
    public void 開閉を途中の20か所で逆にしても値は飛ばない(){
        for(var Turn=1;Turn<=20;Turn++){
            var Rig=UiMotionRig.Of(Interrupted);
            var Before=new Dictionary<string,(Vector2 Place,float Opacity,float Scale)>();
            void Run(int Count,string Where){
                for(var Index=0;Index<Count&&!Rig.Motion.IsGone;Index++){
                    Rig.Frame();
                    var After=Snapshot(Rig);
                    AssertSmooth(Before,After,MostPlace,MostOpacity,MostScale,$"{Turn} {Where} {Index}");
                    Before=After;
                }
            }
            Run(Turn,"開く");
            Rig.Motion.Close();
            Run(Math.Max(1,Turn/2),"閉じる");
            Rig.Motion.Open();
            Run(30,"開き直す");
            Assert.Equal(3,Before.Count);
            Assert.All(Before.Values,static Item=>Assert.Equal(1f,Item.Opacity));
            Rig.Motion.Close();
            Run(60,"閉じ切る");
            Assert.True(Rig.Motion.IsGone);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 選択を途中の20か所で逆にしても値は飛ばない(){
        for(var Turn=1;Turn<=20;Turn++){
            var Rig=UiMotionRig.Of(Interrupted);
            Rig.Frames(30);
            var Before=Snapshot(Rig);
            void Step(UiMenuInput Now,string Where){
                Rig.Frame(Now);
                var After=Snapshot(Rig);
                AssertSmooth(Before,After,MostPlace,MostOpacity,MostScale,$"{Turn} {Where}");
                Before=After;
            }
            // 半分の所で戻し、また進め、下位も開いて閉じる。
            foreach(var Now in new[]{UiMotionRig.Down,UiMotionRig.Up,UiMotionRig.Down,UiMotionRig.Up}){
                Step(Now,Now.ToString());
                for(var Index=1;Index<Turn;Index++){ Step(default,$"{Now} {Index}"); }
                Step(default,"離す");
            }
            Assert.Equal("甲",Rig.At.Selected);
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 下位メニューを途中の20か所で開け閉めしても値は飛ばない(){
        for(var Turn=1;Turn<=20;Turn++){
            // 選んだ姿は、エンジンが選ぶとすぐに替わる決まりなので、ここでは使わない。
            var Rig=UiMotionRig.Of(""","item:closed":{"shift":[48,0],"opacity":0,"motion":{"time":0.18,"each":0.04,"ease":"out"}}""");
            Rig.Frames(30);
            var Before=Snapshot(Rig);
            foreach(var Now in new[]{UiMotionRig.Submit,UiMotionRig.Cancel,UiMotionRig.Submit,UiMotionRig.Cancel}){
                for(var Index=0;Index<Turn+1;Index++){
                    var Used=default(UiMenuInput);
                    if(Index==0){ Used=Now; }
                    Rig.Frame(Used);
                    var After=Snapshot(Rig);
                    AssertSmooth(Before,After,MostPlace,MostOpacity,MostScale,$"{Turn} {Now} {Index}");
                    Before=After;
                }
            }
        }
    }

    // ---- 時間割 ----

    [Fact,Trait("Category","Unit")]
    public void 時間割は足す量と掛ける量と寄せる値を動かして元へ戻る(){
        var Rig=UiMotionRig.Of(""","item:selected":{"scale":1.5}""","""
            {"跳ねる":{"on":"item:selected","length":0.1,"tracks":[
                {"property":"shift","keys":[[0,[60,0]],[0.1,[0,0]]]},
                {"property":"scale","keys":[[0,2],[0.1,1]]},
                {"property":"fill","keys":[[0,"#000000"],[0.1,null]]},
                {"target":"label","property":"color","keys":[[0,"#FF0000"],[0.1,null]]}]}}
            """);
        Rig.Frames(2);
        Rig.Frame(UiMotionRig.Down);
        for(var Count=0;Count<=7;Count++){
            var Share=Math.Min(1f,Count*Tick/0.1f);
            var Face=Rig.FaceOf("乙")!.Value;
            Near(1.5f*(2f-Share),MathF.Sqrt((Face.Turn??Matrix3x2.Identity).GetDeterminant()));
            Near(100f+60f*(1f-Share),Vector2.Transform(Face.Place+Face.Size*0.5f,Face.Turn!.Value).X,0.05f);
            Near(Share,Face.Color.X);
            Near(Share,Rig.TextOf("乙")!.Value.Color.Y);
            Near(1f,Rig.TextOf("乙")!.Value.Color.X);
            Rig.Frame();
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 飛び飛びの鍵は遅い画面でも1フレームは見える(){
        var Rig=UiMotionRig.Of("","""{"光る":{"on":"menu@1:opened","length":0.34,"tracks":[{"property":"fill","keys":[[0,null],[0.3,"#FF0000"],[0.32,null]],"ease":"step"}]}}""");
        var Seen=0;
        // 毎秒 10 フレームでは、0.3 から 0.32 秒の間に当たるフレームが無いことがある。
        for(var Index=0;Index<10;Index++){
            if(Rig.Frame(Seconds:0.07f).Any(static Draw=>Draw.Part=="外"&&Draw.Color==new Vector4(1f,0f,0f,1f))){ Seen++; }
        }
        Assert.Equal(1,Seen);
    }
    [Fact,Trait("Category","Unit")]
    public void 同じ時間割がもう一度始まったら頭から流し直す(){
        var Rig=UiMotionRig.Of("","""{"押した":{"on":"item:activated","length":0.2,"sound":"Assets/決定.wav","tracks":[{"property":"shift","keys":[[0,[60,0]],[0.2,[0,0]]]}]}}""");
        Rig.Frames(2);
        Rig.Frame(UiMotionRig.Down);
        Rig.Frame();
        Rig.Frame(UiMotionRig.Submit);
        Near(60f,Rig.PlaceOf("乙")?.X);
        Rig.Frames(6);
        Near(30f,Rig.PlaceOf("乙")?.X);
        Rig.Frame(UiMotionRig.Submit);
        Near(60f,Rig.PlaceOf("乙")?.X);
        Assert.Equal(["Assets/決定.wav","Assets/決定.wav"],Rig.Sounds);
        // 下位を開く行でも、決定のきっかけは起きる。
        Rig.Frames(20);
        Rig.Frame(UiMotionRig.Down);
        Rig.Frame();
        Rig.Frame(UiMotionRig.Submit);
        Assert.Equal("丙",Rig.At.Path);
        Assert.Equal(3,Rig.Sounds.Count);
    }
    [Fact,Trait("Category","Unit")]
    public void カーソルと指のきっかけは状態に入った時だけ起きる(){
        var Rig=UiMotionRig.Of("","""{"乗る":{"on":"item:hover","length":0.1,"sound":"乗る.wav"},"押す":{"on":"item:pressed","length":0.1,"sound":"押す.wav"}}""".Replace("乗る.wav","Assets/乗る.wav").Replace("押す.wav","Assets/押す.wav"));
        Rig.Frames(2);
        var Over=new UiMenuInput(Pointer:new(20f,60f));
        for(var Index=0;Index<4;Index++){ Rig.Frame(Over); }
        Assert.Equal(["Assets/乗る.wav"],Rig.Sounds);
        for(var Index=0;Index<4;Index++){ Rig.Frame(Over with { Held=true }); }
        Assert.Equal(["Assets/乗る.wav","Assets/押す.wav"],Rig.Sounds);
    }

    // ---- 帯、印、字 ----

    /// <summary>1 つの値だけを持つ、画面の値。</summary>
    private sealed class One:IUiValues{
        internal float Now=100f;
        public UiValue Read(string Type,string Member,UiRow?Row)=>UiValue.Fraction(this.Now);
        public IReadOnlyList<UiRow>?RowsOf(string Type)=>[];
    }
    private static UiMotionRig Gauge(string Bar,One Values,string Clips="{}",bool IsStill=false){
        var Screen=Samples.Screen("""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"gauge","name":"体力","text":"体力","value":"{体.力}","max":100}]}""");
        var Rig=new UiMotionRig(new(Screen,Samples.Look($$"""{"schema":"cge-ui-theme/2","rules":{"gauge":{"parts":["bar"],"bar":{"width":200,"height":20,"fill":"#00FF00"{{Bar}} } },"clips":{{Clips}} }""")),IsStill);
        Rig.Menu.Refresh(Values);
        return Rig;
    }
    /// <summary>緑の帯の幅と、白い「減った分」の左端と幅。</summary>
    private static (float Bar,float From,float Loss)Widths(UiMotionRig Rig){
        var Bar=Rig.Draws.Where(static Draw=>Draw.Color.X==0f).Sum(static Draw=>Draw.Size.X);
        var Loss=Rig.Draws.Where(static Draw=>Draw.Color.X==1f).ToArray();
        if(Loss.Length==0){ return (Bar,Bar,0f); }
        return (Bar,Loss[0].Place.X,Loss[0].Size.X);
    }
    [Fact,Trait("Category","Unit")]
    public void 帯は新しい長さへ進み減った分は遅れて縮む(){
        var Values=new One();
        var Rig=Gauge(""","motion":{"time":0.1}},"loss":{"height":10,"fill":"#FFFFFF","motion":{"delay":0.1,"time":0.1}}""",Values,"""{"減った":{"on":"gauge:changed","length":0.1,"sound":"Assets/減る.wav"}}""");
        void Set(float Now){
            Values.Now=Now;
            Rig.Menu.Refresh(Values);
        }
        Rig.Frame();
        // 出た時は、動かさずに今の値で出す。
        Assert.Equal((200f,200f,0f),Widths(Rig));
        Assert.Empty(Rig.Sounds);
        Set(50f);
        Rig.Frames(3);
        Near(150f,Widths(Rig).Bar);
        Near(50f,Widths(Rig).Loss);
        Assert.Single(Rig.Sounds);
        Rig.Frames(3);
        Assert.Equal(100f,Widths(Rig).Bar,0.01f);
        Assert.Equal(100f,Widths(Rig).From,0.01f);
        Assert.Equal(100f,Widths(Rig).Loss,0.01f);
        // 途中でまた変わったら、今の長さから進む。
        Rig.Frames(3);
        Near(50f,Widths(Rig).Loss);
        Set(100f);
        Rig.Frame();
        Near(100f+100f/6f,Widths(Rig).Bar);
        Assert.Equal(0f,Widths(Rig).Loss);
        Rig.Frames(8);
        Assert.Equal(200f,Widths(Rig).Bar);
    }
    [Fact,Trait("Category","Unit")]
    public void 印は前の項目から次の項目へ滑る(){
        var Rig=UiMotionRig.Of(""","cursor":{"width":10,"height":10,"fill":"#FF0000","motion":{"time":0.1}}""");
        Rig.Frame();
        Near(15f,Rig.PlaceOf("cursor")?.Y);
        Rig.Frame(UiMotionRig.Down);
        Rig.Frames(2);
        Near(35f,Rig.PlaceOf("cursor")?.Y);
        // 途中で戻しても、今の所から滑る。
        Rig.Frame(UiMotionRig.Up);
        Near(35f-20f/6f,Rig.PlaceOf("cursor")?.Y);
        Rig.Frames(8);
        Near(15f,Rig.PlaceOf("cursor")?.Y);
    }
    [Fact,Trait("Category","Unit")]
    public void 新しく出た字だけが薄い所から出る(){
        UiMotionRig Talk(bool IsStill)=>new(new(Samples.Screen("""{"schema":"cge-ui/1","kind":"screen","name":"画面","children":[{"kind":"text","name":"会話","text":"あいうえ","reveal":0.05}]}"""),Samples.Look("""{"schema":"cge-ui-theme/2","rules":{"text":{"letters":{"motion":{"time":0.1}}}}}""")),IsStill);
        var Rig=Talk(false);
        float[]Now(){
            Rig.Frame();
            Rig.At=Rig.Menu.Advance(Rig.At,Tick);
            if(Rig.TextOf("会話")?.Letters is not { }Letters){ return []; }
            return [.. Letters.Select(static Letter=>Letter.Opacity)];
        }
        var Seen=new List<float[]>();
        for(var Index=0;Index<24;Index++){ Seen.Add(Now()); }
        // 3 フレームに 1 字ずつ増え、1 字は 6 フレームで濃くなる。
        Assert.Equal([0,0,0,1,1,1,2,2,2,3,3,3,4,4],Seen.Take(14).Select(static Item=>Item.Length));
        Assert.Equal([0f,1f/6f,2f/6f],Seen.Skip(3).Take(3).Select(static Item=>Item[0]),new Tolerance());
        Assert.Equal([1f,0.5f,0f],Seen[9],new Tolerance());
        Assert.All(Seen[^1],static Item=>Assert.Equal(1f,Item));
        Rig=Talk(true);
        for(var Index=0;Index<6;Index++){ Assert.All(Now(),static Item=>Assert.Equal(1f,Item)); }
    }
    private sealed class Tolerance:IEqualityComparer<float>{
        public bool Equals(float Left,float Right)=>MathF.Abs(Left-Right)<0.01f;
        public int GetHashCode(float Value)=>0;
    }

    // ---- 動きを減らす ----

    [Fact,Trait("Category","Unit")]
    public void 動きを減らすとすぐに終わりの姿になり音は鳴る(){
        const string Clips="""{"選ぶ":{"on":"item:selected","length":0.1,"sound":"Assets/選ぶ.wav","tracks":[{"property":"shift","keys":[[0,[600,0]],[0.1,[0,0]]]}]}}""";
        var Rig=UiMotionRig.Of(Interrupted+""","cursor":{"width":10,"height":10,"fill":"#FF0000","motion":{"time":0.1}}""",Clips,IsStill:true);
        // 正しい答えは、動きの控えを渡さずに描いた姿。
        void AssertSettled(){
            var Expected=new List<UiDraw>();
            UiMenuPainter.Paint(Rig.Menu,Rig.At,Rig.Layout,"","",UiMenuSamples.Measure,Expected);
            Assert.Equal(Expected.Select(static Draw=>(Draw.Part,Draw.Place,Draw.Color,Draw.Turn)),Rig.Draws.Select(static Draw=>(Draw.Part,Draw.Place,Draw.Color,Draw.Turn)));
        }
        foreach(var Now in new[]{default,UiMotionRig.Down,default,UiMotionRig.Up,default,UiMotionRig.Submit,default,UiMotionRig.Down,default,UiMotionRig.Cancel}){
            Rig.Frame(Now);
            AssertSettled();
        }
        Assert.Equal(3,Rig.Sounds.Count);
        Rig.Motion.Close();
        Rig.Frame();
        Assert.True(Rig.Motion.IsGone);
        Assert.Empty(Rig.Draws);
        var Values=new One();
        var Bar=Gauge(""","motion":{"time":0.1}}""",Values,IsStill:true);
        Bar.Frame();
        Values.Now=50f;
        Bar.Menu.Refresh(Values);
        Bar.Frame();
        Assert.Equal(100f,Widths(Bar).Bar);
    }

    // ---- 段階 5 の合格条件の見た目 ----

    [Fact,Trait("Category","Unit")]
    public void 動きが終われば止まった姿と同じになる(){
        var Rig=new UiMotionRig(UiMotionRig.Cut(),Measure:UiShapeSamples.Real);
        foreach(var Now in new[]{default,UiMotionRig.Down,UiMotionRig.Up,UiMotionRig.Submit,UiMotionRig.Down,UiMotionRig.Cancel}){
            Rig.Frame(Now);
            Rig.Frames(60);
            var Expected=new List<UiDraw>();
            UiMenuPainter.Paint(Rig.Menu,Rig.At,Rig.Layout,"","",UiShapeSamples.Real,Expected,Rig.Clock);
            Assert.Equal(Expected.Count(static Draw=>Draw.Rank!=UiRank.Decor),Rig.Draws.Count(static Draw=>Draw.Rank!=UiRank.Decor));
            foreach(var (Left,Right) in Expected.Zip(Rig.Draws)){
                Assert.Equal((Left.Kind,Left.Part,Left.Place,Left.Color,Left.Turn,Left.Text),(Right.Kind,Right.Part,Right.Place,Right.Color,Right.Turn,Right.Text));
            }
        }
    }
    [Fact,Trait("Category","Unit")]
    public void 選んだ瞬間に三角が左へ伸びてから戻る(){
        var Rig=new UiMotionRig(UiMotionRig.Cut(),Measure:UiShapeSamples.Real);
        Rig.Frames(60);
        float Reach(){
            var Row=Rig.Layout.Row("道具")!;
            var Points=Rig.All("道具",UiDrawKind.Fill).Where(static Draw=>Draw.Rank==UiRank.Decor).SelectMany(static Draw=>Draw.Points!);
            return Points.Select(Point=>(Row.Place.X-Point.X)/Row.Size.X).DefaultIfEmpty(0f).Max();
        }
        Assert.Equal(0f,Reach());
        Rig.Frame(UiMotionRig.Down);
        Assert.InRange(Reach(),0.8f,1f);
        Rig.Frames(12);
        Assert.InRange(Reach(),0.05f,0.2f);
        Assert.Contains("Assets/動き/選ぶ.wav",Rig.Sounds);
    }
    [Fact,Trait("Category","Unit")]
    public void 揺れと動きの間に押せる場所は動かない(){
        var Rig=new UiMotionRig(UiMotionRig.Cut(),Measure:UiShapeSamples.Real);
        Rig.Frame();
        string[]Map()=>[.. from X in Enumerable.Range(0,48) from Y in Enumerable.Range(0,27) select Rig.Layout.HitAt(new(X*40f+3f,Y*40f+3f)).Box?.Node?.Key??""];
        var Before=Map();
        Assert.Contains("道具",Before);
        var Faces=new HashSet<float>();
        for(var Index=0;Index<40;Index++){
            var Now=default(UiMenuInput);
            if(Index==20){ Now=UiMotionRig.Down; }
            Rig.Frame(Now);
            Assert.Equal(Before,Map());
            Faces.Add(Rig.Draws.Where(static Draw=>Draw.Points is not null).Select(static Draw=>Draw.Points![0].X).FirstOrDefault());
        }
        // その間も、三角は揺れている。
        Assert.True(Faces.Count>=4,$"{Faces.Count}");
    }
    [Fact,Trait("Category","Unit")]
    public void 広い範囲が1秒に3回を超えて点滅しない(){
        var Rig=new UiMotionRig(UiMotionRig.Cut(),Measure:UiShapeSamples.Real);
        var Light=new UiFlicker();
        UiMenuInput[]Script=[default,UiMotionRig.Down,UiMotionRig.Up,UiMotionRig.Submit,UiMotionRig.Down,UiMotionRig.Down,UiMotionRig.Cancel];
        foreach(var Now in Script){
            Rig.Frame(Now);
            Light.Add(Rig.Draws);
            for(var Index=0;Index<24;Index++){
                Rig.Frame();
                Light.Add(Rig.Draws);
            }
        }
        Rig.Motion.Close();
        while(!Rig.Motion.IsGone){
            Rig.Frame();
            Light.Add(Rig.Draws);
        }
        Assert.InRange(Light.WorstShare,0f,0.25f);
    }
    [Fact,Trait("Category","Unit")]
    public void 点滅の数え方は速い点滅を見つける(){
        // 数え方そのものの確かめ。画面の全部が 0.1 秒ごとに白黒と替われば、全部の範囲で見つかる。
        foreach(var (Frames,Expected) in new[]{(6,1f),(30,0f)}){
            var Light=new UiFlicker();
            for(var Index=0;Index<120;Index++){
                var Level=Index/Frames%2;
                Light.Add([new UiDraw(UiDrawKind.Fill,Vector2.Zero,UiShapeSamples.Wide,new(Level,Level,Level,1f))]);
            }
            Assert.Equal(Expected,Light.WorstShare);
        }
    }
}
