using System.Text.Json;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace AIGameEngine.Studio;

// コード欄の色分けと、カーソルやポインターの近くに出す説明。
// TextBox は文字ごとの色を付けられないので、文字を透明にし、同じ位置に色付きの TextBlock を重ねる。
public sealed partial class StudioPage{
    private static readonly Dictionary<CodeKind,SolidColorBrush>CodeBrushes=new[]{
        (CodeKind.Text,0xD7DCE8),(CodeKind.Keyword,0x569CD6),(CodeKind.Control,0xD8A0DF),(CodeKind.Class,0x4EC9B0),(CodeKind.Struct,0x86C691),
        (CodeKind.Interface,0xB8D7A3),(CodeKind.Method,0xDCDCAA),(CodeKind.Variable,0x9CDCFE),(CodeKind.Field,0xE8C3F0),(CodeKind.Property,0xD7DCE8),
        (CodeKind.Constant,0x4FC1FF),(CodeKind.String,0xD69D85),(CodeKind.Number,0xB5CEA8),(CodeKind.Comment,0x57A64A),(CodeKind.Punctuation,0xB4B0C0),
    }.ToDictionary(Item=>Item.Item1,Item=>new SolidColorBrush(Color.FromArgb(255,(byte)(Item.Item2>>16),(byte)(Item.Item2>>8),(byte)Item.Item2)));
    private TextBlock?CodeDisplay;
    private CancellationTokenSource?SemanticPending;
    private CancellationTokenSource?HoverPending;
    private int HoverOffset=-1;
    private Brush?PlainCodeBrush;
    private bool SwallowingKey;

    private void InitializeCodeView(){
        this.PlainCodeBrush=this.Code.Foreground;
        this.Code.TextChanged+=(_,_)=>this.ColorCode();
        this.Code.LayoutUpdated+=(_,_)=>this.PlaceColors();
        this.Code.AddHandler(UIElement.PointerMovedEvent,new PointerEventHandler(this.CodePointerMoved),true);
        this.Code.AddHandler(UIElement.PointerExitedEvent,new PointerEventHandler((_,_)=>this.HideHover()),true);
        this.Code.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>this.HideHint()),true);
        this.Code.PreviewKeyDown+=this.CodeKeyDown;
        this.Code.SelectionChanged+=(_,_)=>this.HideHover();
        this.Code.BeforeTextChanging+=(_,Args)=>Args.Cancel|=this.SwallowingKey;
        this.Code.SelectionChanging+=(_,Args)=>Args.Cancel|=this.SwallowingKey;
        this.Suggestions.SelectionChanged+=this.DescribeSuggestion;
    }

    /// <summary>
    /// 候補の一覧などで使うキーを、入力欄に効かせずに処理する。
    /// Uno の TextBox は受け取り済みの印を付けてもカーソルを動かし、改行を入れるので、その変更を取り消してから実行する。
    /// </summary>
    private void Consume(KeyRoutedEventArgs Args,Action Then){
        Args.Handled=true;
        this.SwallowingKey=true;
        this.DispatcherQueue.TryEnqueue(()=>{this.SwallowingKey=false;Then();});
    }

    private bool ColorsCode=>this.Current?.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)==true;

    /// <summary>開いている C# に色を付ける。構文の色はすぐに付け、型の区別は言語サーバーの結果が届いたら上書きする。</summary>
    private void ColorCode(){
        this.SemanticPending?.Cancel();
        this.HideHover();
        var Text=this.Code.Text;
        if(!this.ColorsCode||Text.Length==0){
            this.CodeColors.Inlines.Clear();
            this.CodeColors.Visibility=Visibility.Collapsed;
            this.Code.Foreground=this.PlainCodeBrush;
            return;
        }
        var Kinds=CodeColoring.FromSyntax(Text);
        this.Paint(Text,Kinds);
        this.CodeColors.Visibility=Visibility.Visible;
        // カーソルは文字色の色だけを使うので、透明でも明るい色を指定する。黒にするとカーソルが見えない。
        this.Code.Foreground=new SolidColorBrush(Color.FromArgb(0,237,234,244));
        this.ColorBySymbols(Text,Kinds);
    }

    private async void ColorBySymbols(string Text,CodeKind[]Kinds){
        // 画面に出す前や、ゲームのないときは言語サーバーを起動しない。
        if(!this.CanAnalyze||!this.IsLoaded){return;}
        var Pending=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.SemanticPending=Pending;
        try{
            await Task.Delay(300,Pending.Token);
            var C=await this.Context(Pending.Token);
            if(C.Text!=Text||C.Server.TokenTypes.Length==0){return;}
            var Result=await C.Server.Request("textDocument/semanticTokens/full",new{textDocument=new{uri=C.Uri}},Pending.Token);
            if(!this.Matches(C.Uri,Text)||Result.ValueKind!=JsonValueKind.Object){return;}
            CodeColoring.ApplySemantic(Kinds,Text,Result.GetProperty("data"),C.Server.TokenTypes);
            this.Paint(Text,Kinds);
        }catch(OperationCanceledException){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){if(!Pending.IsCancellationRequested){this.Status.Text="型の色分けを取得できません。 "+Error.GetBaseException().Message;}}
        finally{if(this.SemanticPending==Pending){this.SemanticPending=null;}Pending.Dispose();}
    }

    private void Paint(string Text,CodeKind[]Kinds){
        this.CodeColors.Inlines.Clear();
        for(var Start=0;Start<Text.Length;){
            var End=Start+1;
            // 空白と改行は色が見えないので、直前の色にまとめて部品の数を減らす。
            while(End<Text.Length&&(Kinds[End]==Kinds[Start]||char.IsWhiteSpace(Text[End]))){End++;}
            var Part=Text[Start..End].Replace("\r\n","\n").Replace('\r','\n');
            this.CodeColors.Inlines.Add(new Run{Text=Part,Foreground=CodeBrushes[Kinds[Start]]});
            Start=End;
        }
    }

    /// <summary>TextBox の中の文字の位置を調べ、色付きの文字をそこへ重ねる。スクロールもこれで追従する。</summary>
    private void PlaceColors(){
        if(this.CodeColors.Visibility!=Visibility.Visible){return;}
        if(this.CodeDisplay==null||!this.CodeDisplay.IsLoaded){
            var Host=Descend(this.Code).OfType<ScrollViewer>().FirstOrDefault(Item=>Item.Name=="ContentElement");
            if(Host==null){return;}
            this.CodeDisplay=Descend(Host).OfType<TextBlock>().FirstOrDefault();
            if(this.CodeDisplay==null){return;}
        }
        var Point=this.CodeDisplay.TransformToVisual(this.CodeLayer).TransformPoint(default);
        // 文字が動いたら、前の場所に出した説明は消す。
        if(Math.Abs(Canvas.GetLeft(this.CodeColors)-Point.X)>.1){Canvas.SetLeft(this.CodeColors,Point.X);this.HideHover();}
        if(Math.Abs(Canvas.GetTop(this.CodeColors)-Point.Y)>.1){Canvas.SetTop(this.CodeColors,Point.Y);this.HideHover();}
        if(this.CodeColors.FontSize!=this.Code.FontSize){this.CodeColors.FontSize=this.Code.FontSize;}
        var Size=new Rect(0,0,this.CodeLayer.ActualWidth,this.CodeLayer.ActualHeight);
        if(this.CodeLayer.Clip is not RectangleGeometry Clip||Clip.Rect!=Size){this.CodeLayer.Clip=new RectangleGeometry{Rect=Size};}
    }

    private static IEnumerable<DependencyObject>Descend(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            yield return Child;
            foreach(var Item in Descend(Child)){yield return Item;}
        }
    }

    private double MeasureCode(string Text){
        // 末尾の空白は幅に数えられないので、目印を足してその幅を引く。
        var Probe=new TextBlock{FontFamily=this.CodeColors.FontFamily,FontSize=this.Code.FontSize,Text=Text+"|"};
        var Mark=new TextBlock{FontFamily=this.CodeColors.FontFamily,FontSize=this.Code.FontSize,Text="|"};
        Probe.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        Mark.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        return Probe.DesiredSize.Width-Mark.DesiredSize.Width;
    }

    private static string[]CodeLines(string Text)=>Text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');

    /// <summary>文字の位置の左下を、説明を置く面の座標で返す。</summary>
    private Point CaretPoint(int Offset){
        if(this.CodeDisplay==null){return default;}
        var Text=this.Code.Text;
        var Before=CodeLines(Text[..Math.Clamp(Offset,0,Text.Length)]);
        var LineHeight=this.CodeDisplay.ActualHeight/Math.Max(1,CodeLines(Text).Length);
        return this.CodeDisplay.TransformToVisual(this.CodePopups).TransformPoint(new Point(this.MeasureCode(Before[^1]),Before.Length*LineHeight));
    }

    /// <summary>ポインターの下にある文字の位置。文字の上でなければ -1。</summary>
    private int OffsetAt(Point Point){
        if(this.CodeDisplay==null||Point.X<0||Point.Y<0){return-1;}
        var Text=this.Code.Text;
        var Lines=CodeLines(Text);
        var Line=(int)(Point.Y/(this.CodeDisplay.ActualHeight/Math.Max(1,Lines.Length)));
        if(Line>=Lines.Length||Point.X>this.MeasureCode(Lines[Line])){return-1;}
        int Low=0,High=Lines[Line].Length;
        while(Low<High){
            var Middle=(Low+High)/2;
            if(this.MeasureCode(Lines[Line][..(Middle+1)])<=Point.X){Low=Middle+1;}
            else{High=Middle;}
        }
        var Start=0;
        for(var Index=0;Index<Line;Index++){
            Start=Text.IndexOfAny(['\r','\n'],Start)+1;
            if(Start<Text.Length&&Text[Start-1]=='\r'&&Text[Start]=='\n'){Start++;}
        }
        return Start+Low;
    }

    private void Put(FrameworkElement Item,Point At){
        var MaxX=Math.Max(0,this.CodePopups.ActualWidth-Item.DesiredSize.Width);
        var Y=At.Y;
        // 下に収まらないときは、その行の上に出す。
        if(Y+Item.DesiredSize.Height>this.CodePopups.ActualHeight){Y=Math.Max(0,At.Y-Item.DesiredSize.Height-this.Code.FontSize*1.5);}
        Canvas.SetLeft(Item,Math.Clamp(At.X,0,MaxX));
        Canvas.SetTop(Item,Y);
    }

    private void ShowHint(IEnumerable<Inline>Content,Point At,double Width=560){
        this.CodeHint.MaxWidth=Width;
        this.HintText.Inlines.Clear();
        foreach(var Part in Content){this.HintText.Inlines.Add(Part);}
        this.CodeHint.Visibility=Visibility.Visible;
        this.CodeHint.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        this.Put(this.CodeHint,At);
    }
    private void HideHint(){
        this.HoverOffset=-1;
        this.CodeHint.Visibility=Visibility.Collapsed;
    }
    private void HideHover(){
        this.HoverPending?.Cancel();
        this.HideHint();
    }

    private void CodePointerMoved(object Sender,PointerRoutedEventArgs Args){
        if(this.CodeDisplay==null||!this.CanAnalyze||this.Suggestions.Visibility==Visibility.Visible){return;}
        var Offset=this.OffsetAt(Args.GetCurrentPoint(this.CodeDisplay).Position);
        if(Offset<0||Offset>=this.Code.Text.Length||!IsNamePart(this.Code.Text[Offset])){this.HideHover();return;}
        // 同じ語の上で動かしても、出し直さない。
        while(Offset>0&&IsNamePart(this.Code.Text[Offset-1])){Offset--;}
        if(Offset==this.HoverOffset){return;}
        this.HideHover();
        this.HoverOffset=Offset;
        this.Describe(Offset);
    }
    private static bool IsNamePart(char Value)=>char.IsLetterOrDigit(Value)||Value=='_';

    private async void Describe(int Offset){
        var Pending=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.HoverPending=Pending;
        try{
            await Task.Delay(350,Pending.Token);
            var Text=await this.HoverText(Offset,Pending.Token);
            if(Text!=null&&this.HoverOffset==Offset){this.ShowHint([new Run{Text=Text}],this.CaretPoint(Offset));}
        }catch(OperationCanceledException){}
        catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){if(!Pending.IsCancellationRequested){this.Status.Text=Error.GetBaseException().Message;}}
        finally{if(this.HoverPending==Pending){this.HoverPending=null;}Pending.Dispose();}
    }

    private async Task<string?>HoverText(int Offset,CancellationToken Token){
        var C=await this.Context(Token);
        var R=await C.Server.Request("textDocument/hover",new{textDocument=new{uri=C.Uri},position=CSharpSession.Position(C.Text,Offset)},Token);
        if(!this.Matches(C.Uri,C.Text)||R.ValueKind!=JsonValueKind.Object||!R.TryGetProperty("contents",out var Contents)){return null;}
        return Plain(Contents);
    }

    /// <summary>LSP の説明（Markdown）から、囲みの行と記号の打ち消しを除いた文字にする。</summary>
    private static string?Plain(JsonElement Value){
        var Text=Value.ValueKind switch{
            JsonValueKind.String=>Value.GetString(),
            JsonValueKind.Object=>Value.TryGetProperty("value",out var Inner)?Inner.GetString():null,
            JsonValueKind.Array=>string.Join("\n",Value.EnumerateArray().Select(Plain)),
            _=>null,
        };
        if(Text==null){return null;}
        var Lines=Text.Replace("\r\n","\n").Split('\n').Where(Line=>!Line.StartsWith("```",StringComparison.Ordinal))
            .Select(Line=>System.Text.RegularExpressions.Regex.Replace(Line,@"\\(\p{P}|\p{S})","$1"));
        var Result=string.Join("\n",Lines).Trim();
        return Result.Length==0?null:Result;
    }
}
