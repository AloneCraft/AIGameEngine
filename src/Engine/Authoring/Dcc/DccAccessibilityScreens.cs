using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIGameEngine.Ui;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAccessibilityAuditor{
    /// <summary>字と後ろの明るさの比の下限（WCAG の AA）。大きい字は、低くても読める。</summary>
    private const float SmallTextRatio=4.5f,LargeTextRatio=3f,LargeText=24f;
    /// <summary>短い辺を 1080 とした画面での、字の一番小さい大きさ。</summary>
    internal const float SmallestText=18f;
    /// <summary>押す部品の、縦と横の一番小さい長さ。</summary>
    private const float SmallestTarget=24f;
    /// <summary>色の見え方を変えた後でも、2 つの色を見分けられるとみなす差。</summary>
    private const float SmallestColorGap=0.28f;
    /// <summary>1 秒に 3 回を超える点滅は、発作のおそれがある（WCAG）。</summary>
    private const int MostFlashes=3;

    /// <summary>画面 1 枚と見た目の組を、開ける所を全部開いて調べる。</summary>
    private static void AuditScreen(DccUiHudFiles Files,Vector2 Canvas,string ScreenPath,string LookPath,List<DccAccessibilityFinding> Findings,ref float? Lowest){
        var Name=Path.GetFileNameWithoutExtension(ScreenPath);
        void Unread(string Why)=>Findings.Add(new("画面",DccAccessibilityState.Unmeasured,$"画面「{Name}」を調べられません。{Why}",ScreenPath));
        if(Files.Read(ScreenPath) is not {} ScreenBytes||Files.Read(LookPath) is not {} LookBytes){
            Unread($"「{ScreenPath}」か「{LookPath}」がありません。");
            return;
        }
        var Problems=new UiProblems();
        ReadOnlyMemory<byte>? ReadBase(string Served)=>Files.Read(Served) is {} Bytes?Bytes:null;
        var Document=UiScreenDocument.Read(ScreenBytes,ScreenPath,Problems);
        var Look=UiLook.Read(LookBytes,LookPath,ReadBase,Problems);
        if(Document==null||Look==null||Problems.HasErrors){
            Unread(Problems.Items.FirstOrDefault(static Item=>Item.Severity==Core.DiagnosticSeverity.Error)?.Message??"ファイルを読めません。");
            return;
        }
        var Menu=new UiMenu(Document,Look);
        Menu.Refresh(new SampleValues(Document));
        // ドット絵の画面は引き伸ばして出すので、大きさは、縦 1080 の画面に出たときの値に直して比べる。
        var Sheet=new Measured{Scale=1080f/MathF.Min(Canvas.X,Canvas.Y)};
        foreach(var At in Positions(Menu)){
            var Layout=UiMenuLayout.Create(Menu,At,Canvas,Files.Measure);
            var Draws=new List<UiDraw>();
            UiMenuPainter.Paint(Menu,At,Layout,"","",Files.Measure,Draws);
            Sheet.ReadText(Draws,Menu,At);
            foreach(var Item in Menu.Opened(At)[^1].Items){
                if(Layout.Row(Item.Key) is {} Box){Sheet.Press(Item.Name,Box.Size);}
            }
        }
        var First=Menu.Settle(new("",""));
        ReportText(Sheet,Name,LookPath,Findings,ref Lowest);
        ReportPress(Sheet,Name,LookPath,Findings);
        ReportGauges(Document,Look,Sheet,Name,LookPath,Findings);
        ReportFlashes(Menu,First,Canvas,Files.Measure,Name,LookPath,Findings);
    }

    /// <summary>ゲームの画面 1 枚を、ゲームと同じ並べ方で描く物にする。色の見え方を確かめる下見に使う。</summary>
    /// <returns>読めない画面なら <see langword="null"/>。</returns>
    internal static (Vector2 Canvas,IReadOnlyList<UiDraw> Draws)? PictureOf(DccUiHudFiles Files,string ScreenPath,string LookPath){
        if(Files.Read(ScreenPath) is not {} ScreenBytes||Files.Read(LookPath) is not {} LookBytes){return null;}
        var Problems=new UiProblems();
        var Document=UiScreenDocument.Read(ScreenBytes,ScreenPath,Problems);
        var Look=UiLook.Read(LookBytes,LookPath,Served=>Files.Read(Served) is {} Bytes?Bytes:null,Problems);
        if(Document==null||Look==null||Problems.HasErrors){return null;}
        var Menu=new UiMenu(Document,Look);
        Menu.Refresh(new SampleValues(Document));
        var At=Menu.Settle(new("","")) with{RevealSeconds=3600f};
        var Draws=new List<UiDraw>();
        UiMenuPainter.Paint(Menu,At,UiMenuLayout.Create(Menu,At,Files.Canvas,Files.Measure),"","",Files.Measure,Draws);
        return (Files.Canvas,Draws);
    }

    /// <summary>開けるメニューを全部開き、押せる物を 1 つずつ選んだ状態。</summary>
    private static List<UiMenuState> Positions(UiMenu Menu){
        var Result=new List<UiMenuState>();
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        void Visit(UiMenuState At){
            if(!Seen.Add(At.Path??"")){return;}
            // 1 字ずつ出す文は、全部出た所を見る。
            At=At with{RevealSeconds=3600f};
            Result.Add(At with{Selected=""});
            foreach(var Item in Menu.Opened(At)[^1].Items){
                var Chosen=At with{Selected=Item.Name,Row=Item.Row};
                Result.Add(Chosen);
                var Inside=Chosen;
                if(Menu.Open(ref Inside)){Visit(Inside);}
            }
        }
        Visit(Menu.Settle(new("","")));
        return Result;
    }

    /// <summary>画面を並べて描いた結果から、部品ごとの一番悪い値を集める。</summary>
    private sealed class Measured{
        internal float Scale{get;init;}=1f;
        internal sealed record Words(float Ratio,float Best,float Needed,Vector3 Color,Vector3[] Behind,bool IsOverImage);
        internal readonly Dictionary<string,Words> Texts=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,float> Sizes=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,Vector2> Presses=new(StringComparer.Ordinal);
        /// <summary>数を字で出している部品。</summary>
        internal readonly HashSet<string> WithNumbers=new(StringComparer.Ordinal);

        internal void Press(string Name,Vector2 Size){
            Size*=this.Scale;
            if(this.Presses.TryGetValue(Name,out var Known)){Size=Vector2.Min(Size,Known);}
            this.Presses[Name]=Size;
        }
        internal void ReadText(List<UiDraw> Draws,UiMenu Menu,UiMenuState At){
            var Disabled=Menu.Opened(At).SelectMany(static Opened=>Opened.Items).Where(static Item=>!Item.IsEnabled).Select(static Item=>Item.Name).ToHashSet(StringComparer.Ordinal);
            for(var Index=0;Index<Draws.Count;Index++){
                var Draw=Draws[Index];
                var Part=Draw.Part.Split(':')[0];
                if(Draw.Kind!=UiDrawKind.Text||string.IsNullOrWhiteSpace(Draw.Text)||Draw.Color.W<0.05f){continue;}
                if(Draw.Text.Any(char.IsAsciiDigit)){this.WithNumbers.Add(Part);}
                this.Sizes[Part]=MathF.Min(Draw.FontSize*this.Scale,this.Sizes.GetValueOrDefault(Part,float.MaxValue));
                // 押せない物の字は、薄くてもよい。
                if(Disabled.Contains(Part)){continue;}
                var Center=Centered(Draw);
                var Behind=new[]{Vector3.Zero,Vector3.One};
                var IsOverImage=false;
                foreach(var Under in Draws.Take(Index)){
                    // 太さのある多角形は、縁だけで中を塗らない。
                    if(Under.Kind==UiDrawKind.Text||Under.Color.W<=0f||Under.Points!=null&&Under.LineWidth>0f||!Holds(Under,Center)){continue;}
                    if(Under.Kind==UiDrawKind.Image){
                        IsOverImage=true;
                        continue;
                    }
                    if(Under.Color.W>=0.99f){IsOverImage=false;}
                    for(var Side=0;Side<2;Side++){Behind[Side]=Vector3.Lerp(Behind[Side],Rgb(Under.Color),Math.Clamp(Under.Color.W,0f,1f));}
                }
                var Ratios=Behind.Select(Color=>ComputeContrastRatio(Vector3.Lerp(Color,Rgb(Draw.Color),Math.Clamp(Draw.Color.W,0f,1f)),Color)).ToArray();
                // 濃い縁取りがあれば、縁との差でも読める。
                if(Draw.LineWidth>0f&&Draw.LineColor.W>=0.9f){
                    var Edge=ComputeContrastRatio(Rgb(Draw.Color),Rgb(Draw.LineColor));
                    for(var Side=0;Side<2;Side++){Ratios[Side]=MathF.Max(Ratios[Side],Edge);}
                }
                var Needed=SmallTextRatio;
                if(Draw.FontSize*this.Scale>=LargeText){Needed=LargeTextRatio;}
                var Next=new Words(Ratios.Min(),Ratios.Max(),Needed,Rgb(Draw.Color),Behind,IsOverImage);
                if(!this.Texts.TryGetValue(Part,out var Known)||Next.Ratio/Next.Needed<Known.Ratio/Known.Needed){this.Texts[Part]=Next;}
            }
        }
        private static Vector3 Rgb(Vector4 Color)=>new(Color.X,Color.Y,Color.Z);
        private static Vector2 Centered(UiDraw Draw){
            var Center=Draw.Place+Draw.Size/2f;
            if(Draw.Turn is {} Turn){return Vector2.Transform(Center,Turn);}
            return Center;
        }
        private static bool Holds(UiDraw Draw,Vector2 Point){
            if(Draw.Turn is {} Turn){
                if(!Matrix3x2.Invert(Turn,out var Back)){return false;}
                Point=Vector2.Transform(Point,Back);
            }
            var Local=Point-Draw.Place;
            if(Local.X<0f||Local.Y<0f||Local.X>Draw.Size.X||Local.Y>Draw.Size.Y){return false;}
            return Draw.Points is not {Length:>2} Corners||IsInside(Corners,Point);
        }
        /// <summary>多角形の中か。角は、回す前の画面の場所。</summary>
        private static bool IsInside(Vector2[] Corners,Vector2 Point){
            var Inside=false;
            for(int Index=0,Before=Corners.Length-1;Index<Corners.Length;Before=Index++){
                var (A,B)=(Corners[Index],Corners[Before]);
                if(A.Y>Point.Y!=B.Y>Point.Y&&Point.X<(B.X-A.X)*(Point.Y-A.Y)/(B.Y-A.Y)+A.X){Inside=!Inside;}
            }
            return Inside;
        }
    }

    private static void ReportText(Measured Sheet,string Name,string Look,List<DccAccessibilityFinding> Findings,ref float? Lowest){
        const string Check="字の読みやすさ",SizeCheck="字の大きさ";
        var Poor=0;
        foreach(var (Part,Words) in Sheet.Texts){
            if(Words.IsOverImage){
                Findings.Add(new(Check,DccAccessibilityState.Unmeasured,$"画面「{Name}」の「{Part}」は絵の上に字があり、絵の色しだいです。",Look,Part));
                continue;
            }
            if(Words.Best>=Words.Needed&&Words.Ratio<Words.Needed){
                Findings.Add(new(Check,DccAccessibilityState.Unmeasured,$"画面「{Name}」の「{Part}」は後ろのゲームの絵が透けるため、絵しだいです（明るさの比は {Words.Ratio:0.0}～{Words.Best:0.0}、必要なのは {Words.Needed:0.0}）。字の後ろに濃い面を敷くと、いつでも読めます。",Look,Part));
                continue;
            }
            Lowest=MathF.Min(Lowest??float.MaxValue,Words.Ratio);
            if(Words.Ratio>=Words.Needed){continue;}
            Poor++;
            Findings.Add(new(Check,DccAccessibilityState.Failed,$"画面「{Name}」の「{Part}」は字が読みにくい色です（明るさの比 {Words.Ratio:0.0}、必要なのは {Words.Needed:0.0}）。",Look,Part){Issue=new(DccAccessibilityIssueKind.Contrast,Words.Color,Words.Behind,Words.Needed)});
        }
        var Known=Sheet.Texts.Values.Where(static Words=>!Words.IsOverImage&&Words.Ratio>=Words.Needed).ToArray();
        if(Poor==0&&Known.Length>0){Findings.Add(new(Check,DccAccessibilityState.Passed,$"画面「{Name}」の字 {Known.Length} か所は読める色です（一番低い比は {Known.Min(static Words=>Words.Ratio):0.0}）。",Look));}
        var Small=Sheet.Sizes.Where(static Item=>Item.Value<SmallestText-0.01f).ToArray();
        foreach(var (Part,Size) in Small){
            Findings.Add(new(SizeCheck,DccAccessibilityState.Failed,$"画面「{Name}」の「{Part}」は字が小さすぎます（{Size:0}、必要なのは {SmallestText:0}。縦 1080 の画面での大きさ）。",Look,Part){Issue=new(DccAccessibilityIssueKind.TextSize)});
        }
        if(Small.Length==0&&Sheet.Sizes.Count>0){Findings.Add(new(SizeCheck,DccAccessibilityState.Passed,$"画面「{Name}」の一番小さい字は {Sheet.Sizes.Values.Min():0} です（縦 1080 の画面での大きさ）。",Look));}
    }

    private static void ReportPress(Measured Sheet,string Name,string Look,List<DccAccessibilityFinding> Findings){
        const string Check="押す場所の大きさ";
        if(Sheet.Presses.Count==0){return;}
        var Small=Sheet.Presses.Where(static Item=>MathF.Min(Item.Value.X,Item.Value.Y)<SmallestTarget).ToArray();
        foreach(var (Part,Size) in Small){
            Findings.Add(new(Check,DccAccessibilityState.Failed,$"画面「{Name}」の「{Part}」は押す場所が小さすぎます（{Size.X:0}×{Size.Y:0}、縦も横も {SmallestTarget:0} は必要）。",Look,Part){Issue=new(DccAccessibilityIssueKind.PressSize)});
        }
        if(Small.Length>0){return;}
        var Least=Sheet.Presses.Values.Min(static Size=>MathF.Min(Size.X,Size.Y));
        var Note="";
        if(Least<DccUiHudEngine.SmallestPress){Note=$"スマホの指で押すなら、{DccUiHudEngine.SmallestPress:0} 以上が目安です。";}
        Findings.Add(new(Check,DccAccessibilityState.Passed,$"画面「{Name}」の押す場所は、一番小さい所で {Least:0} です。{Note}",Look));
    }

    private static void ReportGauges(UiScreenDocument Document,UiLook Look,Measured Sheet,string Name,string LookPath,List<DccAccessibilityFinding> Findings){
        const string Check="色の見分け";
        foreach(var Gauge in Document.Parts.Where(static Part=>Part.Kind==UiKind.Gauge)){
            var Target=UiLookTarget.Of(Gauge);
            var Usual=Look.Resolve(Target,UiStates.None);
            if(Usual["low"]==null||Color(Usual["bar.fill"]) is not {} Full||Color(Look.Resolve(Target,UiStates.Low)["bar.fill"]) is not {} Low||Full==Low){continue;}
            var Gap=ColorGap(Full,Low);
            if(Gap>=SmallestColorGap||Sheet.WithNumbers.Contains(Gauge.Name)){
                Findings.Add(new(Check,DccAccessibilityState.Passed,$"画面「{Name}」の目盛り「{Gauge.Name}」は、残りが少ないことが色の見え方によらず分かります。",LookPath,Gauge.Name));
                continue;
            }
            Findings.Add(new(Check,DccAccessibilityState.Failed,$"画面「{Name}」の目盛り「{Gauge.Name}」は、残りが少ないときの色が、見え方によってはふだんの色と見分けられません。",LookPath,Gauge.Name){Issue=new(DccAccessibilityIssueKind.LowGauge,Full)});
        }
        static Vector3? Color(UiLookValue? Value){
            if(Value is not {IsValid:true,Json.Kind:JsonValueKind.String}){return null;}
            var Read=UiColor.Parse(Value.Json.Text);
            return new Vector3(Read.R,Read.G,Read.B)/255f;
        }
    }
    /// <summary>色の見え方を 4 通りに変えたときの、一番小さい差。</summary>
    internal static float ColorGap(Vector3 A,Vector3 B)=>Enum.GetValues<DccColorBlindMode>().Min(Mode=>Vector3.Distance(SimulateColorBlind(A,Mode),SimulateColorBlind(B,Mode)));

    /// <summary>何もしなくても動き続ける所の点滅を、2 秒ぶん描いて数える。</summary>
    private static void ReportFlashes(UiMenu Menu,UiMenuState At,Vector2 Canvas,IUiMeasure Measure,string Name,string Look,List<DccAccessibilityFinding> Findings){
        const int Rate=60;
        var Lights=new Dictionary<string,List<float>>(StringComparer.Ordinal);
        At=At with{RevealSeconds=3600f};
        var Layout=UiMenuLayout.Create(Menu,At,Canvas,Measure);
        for(var Frame=0;Frame<Rate*2;Frame++){
            var Draws=new List<UiDraw>();
            UiMenuPainter.Paint(Menu,At,Layout,"","",Measure,Draws,new UiClock(UiClock.From(Frame/(float)Rate)));
            foreach(var Group in Draws.GroupBy(static Draw=>Draw.Part+"/"+Draw.Kind)){
                var Order=0;
                foreach(var Draw in Group){
                    var Key=Group.Key+"/"+Order++;
                    if(!Lights.TryGetValue(Key,out var List)){Lights.Add(Key,List=[]);}
                    List.Add(RelativeLuminance(new(Draw.Color.X,Draw.Color.Y,Draw.Color.Z))*Draw.Color.W);
                }
            }
        }
        var Worst=Lights.Select(static Item=>(Item.Key,Flashes:FlashesPerSecond(Item.Value,Rate))).OrderByDescending(static Item=>Item.Flashes).FirstOrDefault();
        var Part=(Worst.Key??"").Split('/')[0].Split(':')[0];
        if(Worst.Flashes>MostFlashes){
            Findings.Add(new("点滅",DccAccessibilityState.Failed,$"画面「{Name}」の「{Part}」は、1 秒に {Worst.Flashes} 回点滅します。{MostFlashes} 回以下にしてください。",Look,Part));
            return;
        }
        Findings.Add(new("点滅",DccAccessibilityState.Passed,$"画面「{Name}」に、1 秒に {MostFlashes} 回を超えて点滅し続ける所はありません。",Look));
    }
    /// <summary>明るくなって暗くなるまでを 1 回と数えたときの、一番多い 1 秒の回数。</summary>
    internal static int FlashesPerSecond(IReadOnlyList<float> Light,int Rate){
        if(Light.Count==0){return 0;}
        var Turns=new List<int>();
        var (Low,High,Way)=(Light[0],Light[0],0);
        for(var Index=1;Index<Light.Count;Index++){
            var Now=Light[Index];
            if(Way>=0){High=MathF.Max(High,Now);}
            if(Way<=0){Low=MathF.Min(Low,Now);}
            if(Way>=0&&High-Now>=0.1f){
                Turns.Add(Index);
                (Low,Way)=(Now,-1);
            }else if(Way<=0&&Now-Low>=0.1f){
                Turns.Add(Index);
                (High,Way)=(Now,1);
            }
        }
        return Turns.Select((Start,Index)=>(Turns.Skip(Index).Count(Turn=>Turn<Start+Rate)+1)/2).DefaultIfEmpty(0).Max();
    }

    /// <summary>ゲームを動かさずに並べるための値。入り切りは「入」、数は半分より少し上、字は項目の名前にする。</summary>
    private sealed class SampleValues:IUiValues{
        private readonly HashSet<string> Flags=new(StringComparer.Ordinal),Words=new(StringComparer.Ordinal),Most=new(StringComparer.Ordinal),Least=new(StringComparer.Ordinal);
        internal SampleValues(UiScreenDocument Document){
            foreach(var Part in Document.Parts){
                foreach(var (Name,Written) in Part.Values){
                    if(Written.Kind!=JsonValueKind.String){continue;}
                    var Into=this.Words;
                    if(Name is "visible" or "enabled"||Name=="value"&&Part.Kind==UiKind.Toggle){Into=this.Flags;}
                    else if(Name=="max"){Into=this.Most;}
                    else if(Name=="min"){Into=this.Least;}
                    else if(Name is "value" or "step"){continue;}
                    foreach(Match Found in Regex.Matches(Written.Text,@"\{[^.{}]*\.([^.{}]+)\}")){Into.Add(Found.Groups[1].Value);}
                }
            }
        }
        public IReadOnlyList<UiRow>? RowsOf(string Type)=>[new(1,1),new(2,1)];
        public UiValue Read(string Type,string Member,UiRow? Row){
            if(this.Flags.Contains(Member)){return UiValue.Flag(true);}
            if(this.Most.Contains(Member)){return UiValue.Whole(100);}
            if(this.Least.Contains(Member)){return UiValue.Whole(0);}
            if(this.Words.Contains(Member)){return UiValue.Words(Member);}
            return UiValue.Whole(60);
        }
    }
}
