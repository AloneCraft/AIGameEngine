using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Runtime.Windows;
/// <summary>一覧の 1 行。</summary>
[Obsolete("UiListItem は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
public readonly record struct UiListItem(string Label,string Right="",bool Enabled=true);
/// <summary>
/// <see cref="UiTheme"/> の見た目で、窓、文字、選ぶ一覧、会話、目盛りを <see cref="ScreenUi"/> に描く。状態を持たないので、
/// ゲームは自分の状態から毎フレーム呼ぶ。場所と大きさは画面の左上からの値で、<see cref="PixelScreen"/> があれば 1 が 1 ドット。
/// </summary>
[Obsolete("UiKit は次の版で無くなる。画面ファイル（.cgeui）と UiScreen に置き換える。移し方は Document/ゲーム画面のUI/前の部品から移す/lv2.md。")]
public sealed class UiKit(ScreenUi Ui,UiTheme Theme) {
    private readonly ScreenUi Ui=Ui;
    public UiTheme Theme { get; set; }=Theme;
    /// <summary>ドット絵の画面向けに、文字をぼかさずに描く。</summary>
    public bool Pixelated { get; set; }=true;
    public void Fill(float X,float Y,float Width,float Height,UiColor Color,int Layer){
        if(!(Width>0f)||!(Height>0f)){ return; }
        this.Ui.Add(new ScreenImage { Width=Width,Height=Height,OffsetX=X,OffsetY=Y,ColorR=Color.R/255f,ColorG=Color.G/255f,ColorB=Color.B/255f,ColorA=Color.A/255f,Layer=Layer });
    }
    /// <summary>角を欠いた、縁のある窓。<paramref name="Layer"/> とその次の層を使う。</summary>
    public void Window(float X,float Y,float Width,float Height,int Layer){
        var Cut=this.Theme.Corner;
        var Border=this.Theme.BorderWidth;
        this.Notched(X,Y,Width,Height,Cut,this.Theme.Border,Layer);
        this.Notched(X+Border,Y+Border,Width-Border*2f,Height-Border*2f,Math.Max(0f,Cut-Border*0.5f),this.Theme.Window,Layer+1);
    }
    private void Notched(float X,float Y,float Width,float Height,float Cut,UiColor Color,int Layer){
        if(!(Cut>0f)||Width<=Cut*2f||Height<=Cut*2f){
            this.Fill(X,Y,Width,Height,Color,Layer);
            return;
        }
        this.Fill(X+Cut,Y,Width-Cut*2f,Cut,Color,Layer);
        this.Fill(X,Y+Cut,Width,Height-Cut*2f,Color,Layer);
        this.Fill(X+Cut,Y+Height-Cut,Width-Cut*2f,Cut,Color,Layer);
    }
    public void Text(float X,float Y,string Value,UiColor Color,int Layer,ScreenAnchor Pivot=ScreenAnchor.TopLeft){
        if(string.IsNullOrEmpty(Value)){ return; }
        this.Ui.Add(new ScreenText {
            Text=Value,Font=this.Theme.Font,Size=this.Theme.FontSize,OffsetX=MathF.Round(X),OffsetY=MathF.Round(Y),Pivot=Pivot,
            ColorR=Color.R/255f,ColorG=Color.G/255f,ColorB=Color.B/255f,ColorA=Color.A/255f,Layer=Layer,Pixelated=this.Pixelated,
        });
    }
    /// <summary>一覧の窓の高さ。<paramref name="Title"/> があれば 1 行足す。</summary>
    public float ListHeight(int Rows,bool Title)=>(Rows+(Title?1:0))*this.Theme.LineHeight+this.Theme.Padding*2f;
    /// <summary>選ぶ一覧の窓。<paramref name="Rows"/> 行に入らなければ、選んだ行が見えるようにずらす。</summary>
    public void List(float X,float Y,float Width,string Title,IReadOnlyList<UiListItem>Items,int Selected,int Rows,int Layer){
        ArgumentNullException.ThrowIfNull(Items);
        var Line=this.Theme.LineHeight;
        var Padding=this.Theme.Padding;
        var Shown=Math.Min(Math.Max(Rows,1),Items.Count);
        var HasTitle=!string.IsNullOrEmpty(Title);
        this.Window(X,Y,Width,this.ListHeight(Shown,HasTitle),Layer);
        var Top=Y+Padding;
        if(HasTitle){
            this.Text(X+Padding,Top,Title,this.Theme.Accent,Layer+2);
            Top+=Line;
        }
        var First=Math.Clamp(Selected-Shown+1,0,Math.Max(0,Items.Count-Shown));
        var Indent=this.Theme.FontSize;
        for(var Row=0;Row<Shown;Row++){
            var Item=Items[First+Row];
            var Color=Item.Enabled?this.Theme.Text:this.Theme.Dim;
            if(First+Row==Selected){ this.Text(X+Padding,Top,this.Theme.Cursor,this.Theme.Accent,Layer+2); }
            this.Text(X+Padding+Indent,Top,Item.Label,Color,Layer+2);
            this.Text(X+Width-Padding,Top,Item.Right,Color,Layer+2,ScreenAnchor.TopRight);
            Top+=Line;
        }
        if(First>0){ this.Text(X+Width*0.5f,Y,"▲",this.Theme.Accent,Layer+2,ScreenAnchor.TopCenter); }
        if(First+Shown<Items.Count){ this.Text(X+Width*0.5f,Top-Line*0.25f,"▼",this.Theme.Accent,Layer+2,ScreenAnchor.TopCenter); }
    }
    /// <summary>会話の窓。<paramref name="Shown"/> 文字だけ出し、幅に入らない行は折り返す。</summary>
    public void Message(float X,float Y,float Width,float Height,string Value,int Shown,int Layer){
        ArgumentNullException.ThrowIfNull(Value);
        this.Window(X,Y,Width,Height,Layer);
        var Lines=this.Wrap(Value,Width-this.Theme.Padding*2f);
        var Left=Math.Max(Shown,0);
        var Top=Y+this.Theme.Padding;
        foreach(var Line in Lines){
            if(Left<=0){ break; }
            this.Text(X+this.Theme.Padding,Top,Line[..Math.Min(Left,Line.Length)],this.Theme.Text,Layer+2);
            Left-=Line.Length;
            Top+=this.Theme.LineHeight;
        }
    }
    /// <summary>改行で分け、<paramref name="Width"/> に入らない行を 1 文字の単位で折り返す。</summary>
    public IReadOnlyList<string>Wrap(string Value,float Width){
        ArgumentNullException.ThrowIfNull(Value);
        List<string>Result=[];
        foreach(var Paragraph in Value.Split('\n')){
            var Start=0;
            for(var End=1;End<=Paragraph.Length;End++){
                if(End-Start>1&&this.Ui.MeasureText(this.Theme.Font,Paragraph[Start..End],this.Theme.FontSize).X>Width){
                    Result.Add(Paragraph[Start..(End-1)]);
                    Start=End-1;
                }
            }
            Result.Add(Paragraph[Start..]);
        }
        return Result;
    }
    /// <summary>横に伸びる目盛り。</summary>
    public void Gauge(float X,float Y,float Width,float Height,float Value,float Maximum,UiColor Color,int Layer){
        this.Fill(X,Y,Width,Height,this.Theme.GaugeBack,Layer);
        var Share=Maximum>0f?Math.Clamp(Value/Maximum,0f,1f):0f;
        this.Fill(X,Y,MathF.Ceiling(Width*Share),Height,Color,Layer+1);
    }
}
