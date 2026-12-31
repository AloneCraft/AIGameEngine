using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

/// <summary>
/// コード欄を実際の画面で開き、画面写真を撮る。ゲームのファイルは読むだけで書き換えない。
/// --code-view=&lt;ゲームの置き場&gt; --code-game=&lt;ゲーム名&gt; --code-file=&lt;相対パス&gt;
/// </summary>
internal sealed class CodeViewProbe(WorkspaceOptions Options,string Output,string Game,string File_):Application{
    private Window?Window;
    private StudioPage Page=null!;

    private InputInjector Injector=null!;

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.Loaded+=async(_,_)=>{
            var Path_=System.IO.Path.Combine(Options.Games,Game,File_);
            var Original=System.IO.File.ReadAllText(Path_);
            try{
                await this.Open();
                this.Injector=InputInjector.TryCreate()??throw new InvalidOperationException("入力を注入できません。");
                if(!File_.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){await this.CheckKeys();return;}
                await this.Check();
                Require(System.IO.File.ReadAllText(Path_)==Original,"試験でゲームのファイルが変わりました。");
                Console.WriteLine("コード欄の色分け、補完、引数とポインターの説明、依存関係を確認しました。 "+Output);
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                await this.Picture("failed");
                Environment.ExitCode=1;
            }finally{this.Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private static async Task Until(Func<bool>Condition,string Message){
        for(var Index=0;Index<900;Index++){
            if(Condition()){return;}
            await Task.Delay(200);
        }
        throw new InvalidDataException("時間内に成立しません："+Message);
    }
    private TextBlock Colors=>this.Find<TextBlock>("CodeColors");
    private int ColorCount=>this.Colors.Inlines.OfType<Run>().Select(Run=>((SolidColorBrush)Run.Foreground).Color).Distinct().Count();
    private Color ColorOf(string Word)=>((SolidColorBrush)this.Colors.Inlines.OfType<Run>().First(Run=>Run.Text.Trim()==Word).Foreground).Color;
    private string Hint=>string.Concat(this.Find<TextBlock>("HintText").Inlines.OfType<Run>().Select(Run=>Run.Text));
    private async Task Press(VirtualKey Key){
        this.Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Key}]);
        this.Injector.InjectKeyboardInput([new InjectedInputKeyboardInfo{VirtualKey=(ushort)Key,KeyOptions=InjectedInputKeyOptions.KeyUp}]);
        await Task.Delay(60);
    }

    /// <summary>候補の一覧を出している間の矢印と Enter が、入力欄に届かないこと。言語サーバーは使わない。</summary>
    private async Task CheckKeys(){
        var Code=this.Find<TextBox>("Code");
        var Suggestions=this.Find<ListView>("Suggestions");
        var Original=Code.Text;
        this.Find<Grid>("ViewportDock").Visibility=Visibility.Collapsed;
        this.Find<Grid>("SourceDock").Visibility=Visibility.Visible;
        await Task.Delay(300);
        Require(Code.Focus(FocusState.Programmatic),"コード欄に入力先を移せません。");
        Code.Select(5,0);
        for(var Index=0;Index<3;Index++){await Task.Delay(270);await this.Picture("plaincaret"+Index);}
        Suggestions.ItemsSource=new[]{"一","二","三"};
        Suggestions.SelectedIndex=0;
        Suggestions.Visibility=Visibility.Visible;
        await Task.Delay(200);
        await this.Press(VirtualKey.Down);
        Require(Suggestions.SelectedIndex==1&&Code.SelectionStart==5,$"矢印が入力欄にも届きました。 選択 {Suggestions.SelectedIndex} カーソル {Code.SelectionStart}");
        await this.Press(VirtualKey.Escape);
        Require(Suggestions.Visibility==Visibility.Collapsed&&Code.Text==Original,"Esc で閉じません。");
        Console.WriteLine("候補の一覧のキー操作を確認しました。");
    }

    private async Task Check(){
        var Code=this.Find<TextBox>("Code");
        var Suggestions=this.Find<ListView>("Suggestions");
        var CodeHint=this.Find<Border>("CodeHint");
        var Original=Code.Text;
        // 画面の入力欄の改行は、ファイルと違うことがある。
        var Break=Original.Contains('\r')?"\r":"\n";
        Require(this.ColorCount>=5,"開いた直後の色が 5 種類未満です。 "+this.ColorCount);
        // 型の区別は言語サーバーの結果で変わる。構文だけでは LogicalScalar はクラス扱いになる。
        await Until(()=>this.ColorOf("LogicalScalar")==this.ColorOf("Vector3")&&this.ColorOf("LogicalScalar")!=this.ColorOf("Environment"),"構造体とクラスの色が分かれる");
        await Task.Delay(500);
        await this.Picture("code");
        // 色付きの文字と入力欄の文字の位置がそろっていること。ずれるとカーソルとクリックの場所が合わない。
        var Inner=Descendants(Descendants(Code).OfType<ScrollViewer>().First(Item=>Item.Name=="ContentElement")).OfType<TextBlock>().First();
        var Plain=new TextBlock{Style=null,FontFamily=this.Colors.FontFamily,FontSize=Code.FontSize,Text=Code.Text};
        Plain.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
        this.Colors.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
        Console.WriteLine($"DEBUG plain={Plain.DesiredSize.Width} colors={this.Colors.DesiredSize.Width} inner={Inner.DesiredSize.Width}/{Inner.ActualWidth} wrap={Inner.TextWrapping} margin={Inner.Margin} pad={Inner.Padding}");
        Require(Math.Abs(this.Colors.ActualHeight-Inner.ActualHeight)<1&&Math.Abs(this.Colors.ActualWidth-Inner.ActualWidth)<12,
            $"色付きの文字の大きさが入力欄と違います。 {this.Colors.ActualWidth}×{this.Colors.ActualHeight} / {Inner.ActualWidth}×{Inner.ActualHeight}");
        Code.Focus(FocusState.Programmatic);
        Code.Select(Original.IndexOf("操作を伝える",StringComparison.Ordinal),0);
        for(var Index=0;Index<3;Index++){await Task.Delay(270);await this.Picture("caret"+Index);}

        // 入力中の補完。「入力.」を書き足し、矢印と Enter で選ぶ。
        var At=Original.IndexOf("        人.跳ぶを押している=",StringComparison.Ordinal);
        Code.Focus(FocusState.Programmatic);
        Code.Text=Original.Insert(At,"        入力."+Break);
        Code.Select(Code.Text.IndexOf("入力."+Break,At,StringComparison.Ordinal)+3,0);
        var Caret=Code.SelectionStart;
        await Until(()=>Suggestions.Visibility==Visibility.Visible,"入力中の補完");
        var Labels=Suggestions.Items.Cast<object>().Select(Item=>Item.ToString()!).ToArray();
        Require(Labels.Contains("走る")&&Labels.Contains("跳ぶ"),"補完にメンバーがありません。 "+string.Join(",",Labels));
        await Until(()=>CodeHint.Visibility==Visibility.Visible,"候補の説明");
        await this.Picture("completion");
        var Chosen=Array.IndexOf(Labels,"走る");
        for(var Index=0;Index<Chosen;Index++){await this.Press(VirtualKey.Down);}
        Require(Suggestions.SelectedIndex==Chosen,"矢印キーで候補を移れません。 "+Suggestions.SelectedIndex);
        await this.Press(VirtualKey.Enter);
        await Until(()=>Code.Text.Contains("        入力.走る",StringComparison.Ordinal),"Enter で候補を確定");
        Require(Code.SelectionStart==Caret+2,"確定後のカーソルが違います。");
        Code.Text=Original;

        // 引数の説明。
        Code.Select(Original.IndexOf("FromSingle(",StringComparison.Ordinal)+"FromSingle(".Length,0);
        this.Invoke("引数");
        await Until(()=>CodeHint.Visibility==Visibility.Visible&&this.Hint.Contains("FromSingle",StringComparison.Ordinal),"引数の説明");
        await this.Picture("signature");

        // ポインターを重ねた場所の説明。
        var Display=Descendants(Descendants(Code).OfType<ScrollViewer>().First(Item=>Item.Name=="ContentElement")).OfType<TextBlock>().First();
        var Line=Original.ReplaceLineEndings("\n").Split('\n').Select((Text,Index)=>(Text,Index)).First(Item=>Item.Text.Contains("ref MoveIntent",StringComparison.Ordinal));
        var Lines=Original.ReplaceLineEndings("\n").Split('\n').Length;
        var Prefix=new TextBlock{FontFamily=this.Colors.FontFamily,FontSize=Code.FontSize,Text=Line.Text[..(Line.Text.IndexOf("MoveIntent",StringComparison.Ordinal)+4)]};
        Prefix.Measure(new(double.PositiveInfinity,double.PositiveInfinity));
        var Point=Display.TransformToVisual(this.Page).TransformPoint(new(Prefix.DesiredSize.Width,(Line.Index+.5)*Display.ActualHeight/Lines));
        this.Injector.InjectMouseInput([new InjectedInputMouseInfo{MouseOptions=InjectedInputMouseOptions.Absolute|InjectedInputMouseOptions.Move,
            DeltaX=(int)Point.X,DeltaY=(int)Point.Y}]);
        await Until(()=>CodeHint.Visibility==Visibility.Visible&&this.Hint.Contains("MoveIntent",StringComparison.Ordinal),"ポインターの説明 "+Point);
        await this.Picture("hover");
        Code.Select(0,0);

        // 依存関係。
        this.Find<ToggleButton>("DependencyToggle").IsChecked=true;
        var Rows=this.Find<StackPanel>("DependencyRows");
        var Shown=string.Join("\n",Rows.Children.Select(Row=>Row is TextBlock Text?Text.Text:((HyperlinkButton)Row).Content.ToString()));
        Console.WriteLine(Shown);
        Require(Shown.Contains("葉を動かす（FixedSimulation・落ちたら戻す の後）",StringComparison.Ordinal),"実行の順番がありません。");
        Require(Shown.Contains("書く　MoveIntent",StringComparison.Ordinal)&&Shown.Contains("読む　操作",StringComparison.Ordinal),"読み書きがありません。");
        await this.Picture("dependency");

        // スクロールしても色付きの文字が追従する。
        var Scroll=Descendants(Code).OfType<ScrollViewer>().First(Item=>Item.Name=="ContentElement");
        Scroll.ChangeView(null,600,null,true);
        await Task.Delay(400);
        var Moved=Display.TransformToVisual(this.Find<Canvas>("CodeLayer")).TransformPoint(default);
        Require(Math.Abs(Canvas.GetTop(this.Colors)-Moved.Y)<1&&Moved.Y<-500,$"スクロールに追従しません。 {Canvas.GetTop(this.Colors)} / {Moved.Y}");
        await this.Picture("scrolled");
    }

    /// <summary>部品の見た目の中までたどる。</summary>
    private static IEnumerable<DependencyObject>Descendants(DependencyObject Root){
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Root);Index++){
            var Child=VisualTreeHelper.GetChild(Root,Index);
            yield return Child;
            foreach(var Item in Descendants(Child)){yield return Item;}
        }
    }

    private void Invoke(string Label){
        var Button=AssetReferenceProbe.Descendants(this.Find<StackPanel>("CodeTools")).OfType<Button>()
            .Concat(this.Find<StackPanel>("CodeMenu").Children.OfType<Button>())
            .Single(Item=>AutomationProperties.GetName(Item)==Label);
        ((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
    }

    private T Find<T>(string Name)where T:FrameworkElement=>(T)this.Page.FindName(Name);

    private async Task Open(){
        this.Find<CheckBox>("Audio").IsChecked=false;
        this.Find<ListView>("GamesBox").SelectedItem=Game;
        await Task.Delay(500);
        ProbeFiles.Select(this.Find<ListView>("Files"),File_);
        await Task.Delay(1000);
        if(this.Find<TextBox>("Code").Text.Length==0){throw new InvalidDataException("コードを開けません。 "+File_);}
    }

    private async Task Picture(string Name){
        this.Page.UpdateLayout();
        await Task.Delay(100);
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(this.Page);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),
            (await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        System.IO.File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
    }
}
