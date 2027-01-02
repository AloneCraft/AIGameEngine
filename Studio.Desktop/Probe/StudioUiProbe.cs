using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.System;
using Windows.UI.Input.Preview.Injection;

/// <summary>
/// 画面の配置、文字の大きさ、C# の型から作る詳細の欄、キーボードだけの編集を確かめる。
/// 入力は Uno の中だけに送り、OS のキーボードとマウスには触れない。
/// </summary>
internal sealed partial class StudioUiProbe(WorkspaceOptions Options,string Output,bool Built=false):Application{
    internal const string GameName="Studio UI Probe";
    private const string ScenePath="Scenes/ProbeUi.json";
    private const string LampFile="Gameplay/ProbeLamp.cs";
    private const string Exact="0.000000000123456789012345678";
    private const string Schema="""
        {"definitions":{
          "component":{"properties":{"type":{"enum":["AIGameEngine.Entities.Transform","Probe.ProbeLamp"]}}},
          "type:Probe.Types.Vector3":{"properties":{"R":{"type":"number"},"U":{"type":"number"},"F":{"type":"number"}}},
          "type:Probe.Types.ReferenceFrameId":{"properties":{}},
          "type:Probe.Types.LogicalQuaternion":{"properties":{"R":{"type":"number"},"U":{"type":"number"},"F":{"type":"number"},"W":{"type":"number"}}},
          "type:Probe.Types.LinearLightColor":{"properties":{"R":{"type":"number"},"G":{"type":"number"},"B":{"type":"number"}}},
          "type:Probe.Types.Illuminance":{"properties":{"Lux":{"type":"number"}}},
          "type:Probe.Types.Flicker":{"properties":{"Speed":{"type":"number","default":2},"Steps":{"type":"integer","default":4}}},
          "type:AIGameEngine.Entities.Transform":{"properties":{
            "Frame":{"$ref":"#/definitions/type:Probe.Types.ReferenceFrameId"},
            "Position":{"$ref":"#/definitions/type:Probe.Types.Vector3","default":{"R":0,"U":0,"F":0}},
            "Rotation":{"$ref":"#/definitions/type:Probe.Types.LogicalQuaternion"},
            "Scale":{"$ref":"#/definitions/type:Probe.Types.Vector3","default":{"R":1,"U":1,"F":1}}}},
          "type:Probe.ProbeLamp":{"properties":{
            "Enabled":{"type":"boolean","default":true,"x-summary":"光らせるかどうか。"},
            "Power":{"$ref":"#/definitions/type:Probe.Types.Illuminance","default":{"Lux":800}},
            "Color":{"$ref":"#/definitions/type:Probe.Types.LinearLightColor","default":{"R":1,"G":0.8,"B":0.5}},
            "Mode":{"enum":["Steady","Blink"],"x-type":"LampMode","default":"Steady"},
            "Label":{"type":"string","default":""},
            "Flicker":{"$ref":"#/definitions/type:Probe.Types.Flicker","default":{"Speed":2,"Steps":4}}}}
        }}
        """;
    private Window? Window;
    private StudioPage Page=null!;
    private InputInjector Injector=null!;

    internal static void Prepare(GameWorkspace Workspace){
        Workspace.Create(GameName,"TopDown");
        var Folder=Workspace.GameDirectory(GameName);
        Directory.CreateDirectory(Path.Combine(Folder,".cge"));
        File.WriteAllText(Path.Combine(Folder,ComponentCatalog.RelativePath),Schema);
        File.WriteAllText(Path.Combine(Folder,LampFile),"namespace Probe;\npublic struct ProbeLamp{\n}\n");
        var Scene=JsonNode.Parse("""
            {"root":{"id":"root","name":"Root","components":[],"children":[
              {"id":"lamp","name":"Lamp","children":[{"id":"bulb","name":"Bulb","children":[],"components":[
                  {"type":"AIGameEngine.Entities.Transform","members":{}}]}],"components":[
                {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":EXACT,"U":2,"F":-20.5}}},
                {"type":"Probe.ProbeLamp","members":{"Mode":"Blink","OldName":7}}]},
              {"id":"post","name":"Post","children":[],"components":[
                {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":1,"U":5,"F":3}}},
                {"type":"Probe.Removed","members":{"Height":2}}]}]}}
            """.Replace("EXACT",Exact))!;
        File.WriteAllText(Path.Combine(Folder,ScenePath),Scene.ToJsonString(new System.Text.Json.JsonSerializerOptions{WriteIndented=true})+Environment.NewLine);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        this.Page=new StudioPage(Options);
        this.Window=new Window{Content=this.Page};
        this.Page.Loaded+=async (_,_)=>{
            try{
                if(Built){
                    await this.CheckBuiltGame();
                }else{
                    await this.Check();
                    Console.WriteLine("新しい画面の配置、文字の大きさ、詳細の欄、キーボードだけの編集を確認しました。 "+Output);
                }
            }catch(Exception Error){
                Console.Error.WriteLine(Error);
                await this.Picture("failed");
                Environment.ExitCode=1;
            }finally{this.Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }

    private T Find<T>(string Name) where T:FrameworkElement=>(T)this.Page.FindName(Name);
    private T Named<T>(string Name) where T:FrameworkElement=>AssetReferenceProbe.Descendants(this.Find<StackPanel>("ComponentCards")).OfType<T>()
        .Single(Item=>AutomationProperties.GetName(Item)==Name);
    private static void Require(bool Condition,string Message){
        if(!Condition){throw new InvalidDataException(Message);}
    }
    private string Focused(){
        var Item=FocusManager.GetFocusedElement(this.Page.XamlRoot!) as DependencyObject;
        if(Item is ListViewItem{Content:Grid{Tag:SceneEntry Entry}}){return "node:"+Entry.Id;}
        for(var Up=Item;Up!=null;Up=VisualTreeHelper.GetParent(Up)){
            if(Up is Expander Section){return "section:"+Section.Header;}
            if(Item is FrameworkElement Named_&&AutomationProperties.GetName(Named_) is {Length:>0} Name){return Name;}
        }
        return Item?.GetType().Name??"なし";
    }
    private void RequireFocus(string Name,string Step)=>Require(this.Focused()==Name,$"{Step}：入力先が「{Name}」ではなく「{this.Focused()}」です。");

    private async Task Press(VirtualKey Key,params VirtualKey[] Held){
        InjectedInputKeyboardInfo Info(VirtualKey Item,bool Up)=>new(){VirtualKey=(ushort)Item,
            KeyOptions=Up?InjectedInputKeyOptions.KeyUp:InjectedInputKeyOptions.None};
        foreach(var Item in Held.Append(Key)){this.Injector.InjectKeyboardInput([Info(Item,false)]);}
        foreach(var Item in Held.Append(Key).Reverse()){this.Injector.InjectKeyboardInput([Info(Item,true)]);}
        await Task.Delay(30);
    }
    private async Task Click(Button Target){
        ((IInvokeProvider)new ButtonAutomationPeer(Target)).Invoke();
        await Task.Delay(60);
    }
    private async Task Picture(string Name){
        this.Page.UpdateLayout();
        await Task.Delay(60);
        var Bitmap=new RenderTargetBitmap();
        await Bitmap.RenderAsync(this.Page);
        using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),
            (await Bitmap.GetPixelsAsync()).ToArray());
        using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(Path.Combine(Output,Name+".png"),Png.ToArray());
    }

    /// <summary>本物のゲームの全部の物と部品を開く。C# の型と食い違う表示がなく、開いただけではシーンが変わらないこと。</summary>
    private async Task CheckBuiltGame(){
        this.Find<CheckBox>("Audio").IsChecked=false;
        var Workspace=Options.Open();
        var Game=Path.GetFileName(Directory.GetDirectories(Options.Games).Single());
        var Nodes=this.Find<ListView>("Nodes");
        var Cards=this.Find<StackPanel>("ComponentCards");
        var Problems=new List<string>();
        var Slowest=(Time:TimeSpan.Zero,Name:"");
        int Objects=0,Parts=0,Cells=0;
        foreach(var Scene in this.Page.LibraryFiles.Where(Name=>Name.StartsWith("Scenes/",StringComparison.Ordinal)).ToArray()){
            this.Page.OpenFile(Scene);
            await Task.Delay(300);
            var FileName=Path.Combine(Workspace.GameDirectory(Game),Scene);
            var Original=File.ReadAllText(FileName);
            var Seen=new HashSet<string>();
            // 長いシーンを下まで見た後で短いシーンへ移っても、一覧の先頭が見えていること。
            var Top=(Nodes.ContainerFromIndex(0) as FrameworkElement)?.TransformToVisual(Nodes).TransformPoint(default).Y;
            Require(Top>=0&&Top<Nodes.ActualHeight,$"{Scene} を開いても、シーン階層の先頭が見えません。 位置: {Top}");
            for(var Index=0;Index<Nodes.Items.Count;Index++){
                var Entry=(SceneEntry)((Grid)Nodes.Items[Index]).Tag;
                var Clock=System.Diagnostics.Stopwatch.StartNew();
                Nodes.SelectedIndex=Index;
                this.Page.UpdateLayout();
                Objects++;
                foreach(var Card in Cards.Children.OfType<Expander>().ToArray()){
                    Card.IsExpanded=true;
                    Parts++;
                }
                this.Page.UpdateLayout();
                if(Clock.Elapsed>Slowest.Time){Slowest=(Clock.Elapsed,Scene+" "+Entry.Name);}
                await Task.Delay(1);
                Require(this.Find<FrameworkElement>("UnsavedMark").Visibility==Visibility.Collapsed,
                    "開いただけで未保存の印が付きました。 "+Scene+" "+Entry.Name+" "+string.Join(",",Cards.Children.OfType<Expander>().Select(Card=>Card.Header)));
                var Shown=AssetReferenceProbe.Descendants(Cards).ToArray();
                Cells+=Shown.OfType<TextBox>().Count();
                Problems.AddRange(Shown.OfType<TextBlock>().Where(Text=>Text.Text.Contains("C# にありません",StringComparison.Ordinal)
                    ||Text.Text.StartsWith("C# に ",StringComparison.Ordinal)).Select(Text=>Scene+" "+Entry.Name+"："+Text.Text));
                // 同じ部品の組み合わせは 1 回だけ撮る。
                if(Seen.Add(string.Join(",",Cards.Children.OfType<Expander>().Select(Card=>Card.Header)))){
                    await this.Picture(Path.GetFileNameWithoutExtension(Scene)+"-"+Entry.Name);
                }
            }
            ((IInvokeProvider)new ButtonAutomationPeer(this.Find<Button>("SaveButton"))).Invoke();
            await Task.Delay(150);
            Require(File.ReadAllText(FileName)==Original,"開いただけでシーンが変わりました。 "+Scene);
        }
        Console.WriteLine($"物 {Objects} 個、部品 {Parts} 個、入力欄 {Cells} 個を開きました。いちばん遅い表示は {Slowest.Time.TotalMilliseconds:0} ms（{Slowest.Name}）です。 {Output}");
        foreach(var Problem in Problems.Distinct()){Console.WriteLine(Problem);}
        Require(Problems.Count==0,"C# と食い違う表示があります。");
    }

    private static Windows.Foundation.Rect Bounds(FrameworkElement Item)=>new(Canvas.GetLeft(Item),Canvas.GetTop(Item),Item.Width,Item.Height);
    private Windows.Foundation.Rect PlaceOf(FrameworkElement Item)=>
        Item.TransformToVisual(this.Page).TransformBounds(new(0,0,Item.ActualWidth,Item.ActualHeight));

    /// <summary>枠は前の部品から次の部品へ滑り、行の光は選んだ行に重なる。動きを切ると、枠は直ちに移り、光は消える。</summary>
    private async Task CheckMotion(){
        var Nodes=this.Find<ListView>("Nodes");
        var Ring=this.Find<FrameworkElement>("FocusRing");
        var Light=this.Find<FrameworkElement>("RowLight");
        var Motion=this.Find<CheckBox>("Motion");
        Require(Motion.IsChecked==true,"動きの初期値がオンではありません。");
        Nodes.SelectedIndex=0;
        await Task.Delay(300);
        var Row=(ListViewItem)Nodes.ContainerFromIndex(0);
        Row.Focus(FocusState.Keyboard);
        await Task.Delay(400);
        Require(Near(Bounds(Ring),this.PlaceOf(Row),3),$"枠が選んだ行にありません。 {Bounds(Ring)} / {this.PlaceOf(Row)}");
        Require(Light.Visibility==Visibility.Visible&&Near(Bounds(Light),this.PlaceOf(Row),1),"行の光が選んだ行にありません。");
        // 遠い部品へ移す間に、途中の場所を通ること。
        var Save=this.Find<Button>("SaveButton");
        var From=Bounds(Ring);
        Save.Focus(FocusState.Keyboard);
        var Passed=new List<double>();
        for(int Step=0;Step<30;Step++){
            await Task.Delay(16);
            Passed.Add(Canvas.GetTop(Ring));
        }
        var End=Canvas.GetTop(Ring);
        Require(Near(Bounds(Ring),this.PlaceOf(Save),3),"枠が次の部品へ移りません。");
        Require(Passed.Any(Top=>Math.Abs(Top-From.Y)>2&&Math.Abs(Top-End)>2),"枠が滑らずに跳びました。");
        await this.Picture("motion");
        ((IToggleProvider)new CheckBoxAutomationPeer(Motion)).Toggle();
        Row.Focus(FocusState.Keyboard);
        await Task.Delay(70);
        Require(Near(Bounds(Ring),this.PlaceOf(Row),3),"動きを切っても、枠が直ちに移りません。");
        Require(Light.Visibility==Visibility.Collapsed,"動きを切っても、行の光が残ります。");
        await this.Picture("motion-off");
        ((IToggleProvider)new CheckBoxAutomationPeer(Motion)).Toggle();
        static bool Near(Windows.Foundation.Rect A,Windows.Foundation.Rect B,double Within)=>
            Math.Abs(A.X-B.X)<=Within&&Math.Abs(A.Y-B.Y)<=Within&&Math.Abs(A.Right-B.Right)<=Within&&Math.Abs(A.Bottom-B.Bottom)<=Within;
    }

    /// <summary>起動した後に Windows の設定が変わっても従い、止まった理由を示す。OS の設定には触れず、読み方だけを置き換える。</summary>
    private async Task CheckSystemMotion(){
        var Motion=this.Find<CheckBox>("Motion");
        var Light=this.Find<FrameworkElement>("RowLight");
        var Allowed=true;
        Inner("UiMotion").GetProperty("SystemAllows",All)!.SetValue(null,(Func<bool>)(()=>Allowed));
        var Reason=this.Find<TextBlock>("MotionReason");
        var Viewport=typeof(StudioPage).GetField("NavigationPreview",All)!.GetValue(this.Page)!;
        bool Moves()=>(bool)Viewport.GetType().GetProperty("Moving",All)!.GetValue(Viewport)!;
        bool Saved()=>(bool)JsonNode.Parse(File.ReadAllText(Path.Combine(Output,"studio-settings.json")))!["motion"]!;
        void Toggle()=>((IToggleProvider)new CheckBoxAutomationPeer(Motion)).Toggle();
        string State()=>$" 動き: {Moves()}、行の光: {Light.Visibility}、理由: {Reason.Visibility}";
        // 光は次の描き直しで出る。
        await Task.Delay(1300);
        Require(Moves()&&Light.Visibility==Visibility.Visible&&Reason.Visibility==Visibility.Collapsed,"Windows の設定がオンなのに、動きが止まっています。"+State());
        Allowed=false;
        await Task.Delay(1300);
        Require(!Moves()&&Light.Visibility==Visibility.Collapsed,"Windows の設定をオフにしても、動きが止まりません。"+State());
        Require(Motion.IsChecked==true&&Reason.Visibility==Visibility.Visible,"Windows の設定で止まった理由が出ません。");
        await this.Click(this.Find<Button>("DisplayMenuButton"));
        await this.Picture("motion-stopped-by-windows");
        await this.Press(VirtualKey.Escape);
        Toggle();
        Require(Reason.Visibility==Visibility.Collapsed&&!Saved(),"利用者が切ったときの表示か保存が違います。");
        Toggle();
        Require(Reason.Visibility==Visibility.Visible&&Saved(),"Windows の設定で止まっている間に、利用者の「オン」が保存されません。");
        Allowed=true;
        await Task.Delay(1300);
        Require(Moves()&&Light.Visibility==Visibility.Visible&&Reason.Visibility==Visibility.Collapsed,"Windows の設定をオンに戻しても、動きが戻りません。"+State());
    }

    private const System.Reflection.BindingFlags All=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
    private static Type Inner(string Name)=>typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio."+Name,true)!;
    private static void SetScale(int Percent)=>Inner("UiScale").GetMethod("Set",All)!.Invoke(null,[Percent]);
    private static string PoseOf(UiIcon Icon)=>string.Join('|',((Canvas)((Canvas)Icon.Content).Children[0]).Children.Select(Line=>{
        var At=(Microsoft.UI.Xaml.Media.CompositeTransform)Line.RenderTransform;
        return FormattableString.Invariant($"{At.ScaleX:0.000},{At.ScaleY:0.000},{At.Rotation:0.0},{At.TranslateX+0d:0.000},{At.TranslateY+0d:0.000},{Line.Opacity:0.000}");
    }));
    /// <summary>アイコンは種類ごとに動き、止めると元の形に戻る。文字の大きさを変えると、滑らかに同じ比率になる。</summary>
    private async Task CheckIcons(){
        // すべての種類の動きを 0.2 秒ごとに並べた絵。0 秒は、動いていない形と同じになる。
        var Sheet=new StackPanel{Spacing=4,Padding=new(8),Background=new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black)};
        foreach(var Group in ((IEnumerable<string>)Inner("UiIconMotion").GetProperty("Kinds",All)!.GetValue(null)!).Append("save").Chunk(4)){
            var Line=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
            foreach(var Kind in Group){
                for(var Step=0;Step<9;Step++){
                    var Icon=new UiIcon{Kind=Kind};
                    typeof(UiIcon).GetMethod("Play",All)!.Invoke(Icon,[Step*.2]);
                    if(Step==0){Require(PoseOf(Icon)==PoseOf(new UiIcon{Kind=Kind}),Kind+" の動きが、元の形から始まりません。");}
                    Line.Children.Add(Icon);
                }
                Line.Children.Add(new Border{Width=8});
            }
            Sheet.Children.Add(Line);
        }
        var Root=this.Find<Grid>("Root");
        Grid.SetRowSpan(Sheet,9);
        Grid.SetColumnSpan(Sheet,9);
        Root.Children.Add(Sheet);
        await Task.Delay(100);
        await this.Picture("icons");
        Root.Children.Remove(Sheet);

        var Nodes=this.Find<ListView>("Nodes");
        var Row=AssetReferenceProbe.Descendants((FrameworkElement)Nodes.ContainerFromItem(Nodes.SelectedItem)).OfType<UiIcon>().Single(Icon=>Icon.Kind is not ("down" or "right" or "eye" or "eyeoff"));
        var Heading=this.Find<UiIcon>("EntityIcon");
        foreach(var (Icon,Name) in new[]{(Row,"選んだ行"),(Heading,"詳細の見出し")}){
            var Seen=new HashSet<string>();
            for(var Step=0;Step<6;Step++){
                Seen.Add(PoseOf(Icon));
                await Task.Delay(120);
            }
            Require(Seen.Count>=4,Name+"のアイコン（"+Icon.Kind+"）が動きません。 "+string.Join(" / ",Seen));
        }
        var Motion=this.Find<CheckBox>("Motion");
        ((IToggleProvider)new CheckBoxAutomationPeer(Motion)).Toggle();
        await Task.Delay(300);
        Require(PoseOf(Row)==PoseOf(new UiIcon{Kind=Row.Kind})&&PoseOf(Heading)==PoseOf(new UiIcon{Kind=Heading.Kind}),"動きを切っても、アイコンが元の形に戻りません。");
        ((IToggleProvider)new CheckBoxAutomationPeer(Motion)).Toggle();

        var Zoom=(Microsoft.UI.Xaml.Media.CompositeTransform)((Canvas)Heading.Content).Children[0].RenderTransform;
        var From=Zoom.ScaleX;
        SetScale(200);
        var Sizes=new List<double>();
        for(var Step=0;Step<30;Step++){
            Sizes.Add(Zoom.ScaleX);
            await Task.Delay(16);
        }
        Require(Heading.ActualWidth==32&&Math.Abs(Zoom.ScaleX-32/16d)<.0001,$"文字を大きくしても、アイコンが同じ比率になりません。 {Heading.ActualWidth} {Zoom.ScaleX}");
        Require(Sizes.Any(Size=>Size>From+.05&&Size<Zoom.ScaleX-.05),"アイコンの大きさが、滑らかに変わりません。");
        SetScale(100);
        await Task.Delay(300);
    }

    private async Task Check(){
        this.Injector=InputInjector.TryCreate()??throw new InvalidOperationException("試験用の入力を作れません。");
        this.Find<CheckBox>("Audio").IsChecked=false;
        var Workspace=Options.Open();
        var FileName=Path.Combine(Workspace.GameDirectory(GameName),ScenePath);
        var Nodes=this.Find<ListView>("Nodes");
        var Status=this.Find<TextBlock>("Status");
        this.Page.OpenFile(ScenePath);
        await Task.Delay(200);
        var Original=File.ReadAllText(FileName);

        await this.CheckMotion();

        // 一覧で選び、詳細へ跳ぶ。
        Nodes.SelectedItem=Nodes.Items.Cast<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id=="lamp");
        await Task.Delay(100);
        await this.CheckIcons();
        // メニューを開くと次の配置が重くなるので、滑らかさを測る試験の後に置く。
        await this.CheckSystemMotion();
        // 行の下の空いた所を押すと、選択が外れて詳細が空になる。
        var List=this.Place(Nodes);
        var Blank=new Windows.Foundation.Point(List.Left+List.Width/2,List.Bottom-4);
        await this.Hold(Blank,Blank);
        await this.Release();
        await Task.Delay(200);
        Require(Nodes.SelectedItem==null&&this.Find<StackPanel>("ComponentCards").Children.Count==0,"何もない所を押しても、選択が外れません。");
        Nodes.SelectedItem=Nodes.Items.Cast<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id=="lamp");
        await Task.Delay(200);
        var Cards=this.Find<StackPanel>("ComponentCards").Children.Cast<Expander>().ToArray();
        Require(Cards.Select(Card=>Card.Header.ToString()).SequenceEqual(["Transform","ProbeLamp"]),"部品の並びが一致しません。");
        Cards[1].IsExpanded=true;
        await Task.Delay(60);
        await this.Picture("detail-100");
        var Texts=AssetReferenceProbe.Descendants(Cards[1]).OfType<TextBlock>().Select(Text=>Text.Text).ToArray();
        foreach(var Text in new[]{"Enabled","Power","Lux","Color","Mode","Label"}){Require(Texts.Contains(Text),"詳細に "+Text+" がありません。");}
        Require(Texts.Any(Text=>Text.StartsWith("OldName は C# にありません",StringComparison.Ordinal)),"C# にない値が示されません。");
        Require(!AssetReferenceProbe.Descendants(Cards[0]).OfType<TextBlock>().Any(Text=>Text.Text=="Frame")
            &&!AssetReferenceProbe.Descendants(Cards[0]).OfType<Expander>().Any(Section=>Section.Header?.ToString()=="Frame"),"識別用の値が画面に出ています。");
        Require((string?)this.Named<ComboBox>("Mode").SelectedItem=="Blink"&&this.Named<CheckBox>("Enabled").IsChecked==true
            &&this.Named<TextBox>("Power.Lux").Text=="800"&&this.Named<TextBox>("Flicker.Steps").Text=="4","C# の既定値と保存した値が欄に出ません。");
        Require(this.Named<TextBox>("Position.R").Text=="0","小さい値が 3 桁で表示されません。");

        ((Control)Nodes.ContainerFromItem(Nodes.SelectedItem)).Focus(FocusState.Keyboard);
        await this.Press(VirtualKey.Tab);
        this.RequireFocus("section:Transform","一覧で Tab");
        await this.Press(VirtualKey.Down);
        this.RequireFocus("Position.R","部品の見出しで ↓");
        // 何も変えずに編集を始めて決めても、値は変わらない。
        await this.Press(VirtualKey.Enter);
        Require(this.Named<TextBox>("Position.R").Text.TrimStart('0','.').StartsWith("000000000123",StringComparison.Ordinal)
            ||this.Named<TextBox>("Position.R").Text==Exact,"入力を始めたときに全部の桁が出ません。 "+this.Named<TextBox>("Position.R").Text);
        await this.Press(VirtualKey.Enter);
        await this.Press(VirtualKey.S,VirtualKey.Control);
        await Task.Delay(120);
        Require(File.ReadAllText(FileName).ReplaceLineEndings("\n")==Original.ReplaceLineEndings("\n"),"変更なしの保存でシーンが変わりました。");
        this.RequireFocus("Position.R","保存の後");

        // 列を保って上下に移り、数字を打つとそのまま入力が始まる。
        await this.Press(VirtualKey.Right);
        this.RequireFocus("Position.U","→");
        await this.Press(VirtualKey.Down);
        this.RequireFocus("Rotation.U","列を保った ↓");
        await this.Press(VirtualKey.Up);
        var U=this.Named<TextBox>("Position.U");
        await this.Press(VirtualKey.Number7);
        Require(!U.IsReadOnly&&U.Text=="7","数字を打っても入力が始まりません。 "+U.Text);
        U.Text="（１＋２）×２";
        await Task.Delay(30);
        await this.Press(VirtualKey.Enter);
        Require(U.Text=="6"&&U.IsReadOnly,"全角の計算式を読めません。 "+U.Text);
        await this.Press(VirtualKey.F2);
        await this.Press(VirtualKey.Up);
        Require(U.Text=="6.1","↑ で 0.1 増えません。 "+U.Text);
        await this.Press(VirtualKey.Up,VirtualKey.Shift);
        Require(U.Text=="7.1","Shift+↑ で 1 増えません。 "+U.Text);
        U.Text="abc";
        await Task.Delay(30);
        await this.Press(VirtualKey.Enter);
        Require(U.Text=="7.1","読めない文字で値が失われました。 "+U.Text);
        await this.Press(VirtualKey.Enter);
        U.Text="99";
        await Task.Delay(30);
        await this.Press(VirtualKey.Escape);
        Require(U.Text=="7.1","Esc で元の値に戻りません。 "+U.Text);
        // 保存する中身が元と同じになったら、未保存の印も消える。
        var Unsaved=this.Find<FrameworkElement>("UnsavedMark");
        Require(Unsaved.Visibility==Visibility.Visible,"値を変えても未保存の印が付きません。");
        U.Text="2";
        await Task.Delay(30);
        Require(Unsaved.Visibility==Visibility.Collapsed,"元の値に戻しても未保存の印が残ります。");
        U.Text="7.1";
        await Task.Delay(30);
        this.RequireFocus("Position.U","編集の取り消しの後");

        // 1 つの値を変えても、触っていない値は元の桁のまま残る。
        await this.Press(VirtualKey.S,VirtualKey.Control);
        await Task.Delay(120);
        JsonObject Members(string Id,string Type)=>SceneEditing.Inspect(Workspace.Read(GameName,ScenePath),Id)["components"]!.AsArray()
            .OfType<JsonObject>().Single(Component=>((string)Component["type"]!).EndsWith("."+Type,StringComparison.Ordinal))["members"]!.AsObject();
        Require(Members("lamp","Transform").ToJsonString()=="{\"Position\":{\"R\":"+Exact+",\"U\":7.1,\"F\":-20.5}}",
            "変えた値だけが保存されません。 "+Members("lamp","Transform").ToJsonString());

        // Delete で既定値に戻し、入れ子の値は残りも含めて書く。
        await this.Press(VirtualKey.Tab);
        this.RequireFocus("section:ProbeLamp","次の部品へ Tab");
        this.Named<TextBox>("Flicker.Steps").Text="9";
        var Mode=this.Named<ComboBox>("Mode");
        Mode.Focus(FocusState.Keyboard);
        await Task.Delay(30);
        await this.Press(VirtualKey.Delete);
        Require((string?)Mode.SelectedItem=="Steady","Delete で既定値に戻りません。");
        await this.Click(this.Named<Button>("OldName を消す"));
        this.Named<Button>("Color の色を選ぶ");
        await this.Press(VirtualKey.S,VirtualKey.Control);
        await Task.Delay(120);
        Require(Members("lamp","ProbeLamp").ToJsonString()=="""{"Flicker":{"Speed":2,"Steps":9}}""",
            "既定値に戻した値か、入れ子の値の保存が一致しません。 "+Members("lamp","ProbeLamp").ToJsonString());

        // 次の物でも、前にいた欄から続けられる。C# にない部品も、値を残して示す。
        this.Named<TextBox>("Position.U").Focus(FocusState.Keyboard);
        await Task.Delay(30);
        await this.Press(VirtualKey.Escape);
        this.RequireFocus("node:lamp","詳細で Esc");
        await this.Press(VirtualKey.Left);
        Require(Nodes.Items.Count==3,"← で子を閉じられません。");
        await this.Press(VirtualKey.Down);
        this.RequireFocus("node:post","子を閉じた後の ↓");
        await this.Press(VirtualKey.Tab);
        this.RequireFocus("Position.U","次の物へ移った後の Tab");
        Require(AssetReferenceProbe.Descendants(this.Find<StackPanel>("ComponentCards")).OfType<TextBlock>()
            .Any(Text=>Text.Text.StartsWith("C# に Removed がありません",StringComparison.Ordinal)),"C# にない部品が示されません。");

        // 名前を変える。
        await this.Press(VirtualKey.Escape);
        await this.Press(VirtualKey.F2);
        await Task.Delay(60);
        var Rename=(TextBox)FocusManager.GetFocusedElement(this.Page.XamlRoot!)!;
        Require(Rename.Text=="Post","F2 で名前の編集が始まりません。");
        await this.Picture("rename");
        Rename.Text="Sign Post";
        await this.Press(VirtualKey.Enter);
        this.RequireFocus("node:post","名前を決めた後");
        Require(this.Find<TextBlock>("EntityTitle").Text=="Sign Post","詳細の名前が変わりません。");
        await this.Press(VirtualKey.S,VirtualKey.Control);
        await Task.Delay(120);
        Require((string?)SceneEditing.Inspect(Workspace.Read(GameName,ScenePath),"post")["name"]=="Sign Post","変えた名前が保存されません。 "+Status.Text);

        // 検索しても、選ぶと詳細に出る。
        this.Find<TextBox>("NodeSearch").Text="bul";
        await Task.Delay(60);
        Require(Nodes.Items.Cast<Grid>().Select(Row=>((SceneEntry)Row.Tag).Id).SequenceEqual(["root","lamp","bulb"]),"シーンの検索結果が一致しません。");
        this.Find<TextBox>("NodeSearch").Text="";
        await Task.Delay(60);

        // 区画の移動、左右のパネル、探す、AI とシーン階層の同時表示。
        await this.Press(VirtualKey.B,VirtualKey.Control);
        Require(this.Find<Grid>("SceneDock").Visibility==Visibility.Collapsed,"Ctrl+B でパネルが隠れません。");
        await this.Press(VirtualKey.B,VirtualKey.Control);
        var Seen=new HashSet<string>();
        for(var Step=0;Step<6;Step++){
            await this.Press(VirtualKey.F6);
            Seen.Add(this.Focused());
        }
        Require(Seen.Count>=5,"F6 で区画を回れません。 "+string.Join(" / ",Seen));
        await this.Press(VirtualKey.F1);
        this.Find<TextBox>("FindBox").Text="Lamp";
        await Task.Delay(60);
        await this.Picture("find");
        Require(this.Find<ListView>("FindResults").Items.Count>=2,"「探す」で物とファイルが見つかりません。");
        await this.Press(VirtualKey.Escape);
        ((IToggleProvider)new ToggleButtonAutomationPeer(this.Find<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>("ChatToggle"))).Toggle();
        await Task.Delay(60);
        Require(this.Find<Grid>("SceneDock").Visibility==Visibility.Visible&&this.Find<Grid>("ChatDock").Visibility==Visibility.Visible,
            "AI を開くとシーン階層が消えます。");
        await this.Picture("chat");
        ((IToggleProvider)new ToggleButtonAutomationPeer(this.Find<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>("ChatToggle"))).Toggle();
        foreach(var (Name,File_) in new[]{("FileMenuButton","menu-file"),("DisplayMenuButton","menu-display"),("ToolMenuButton","menu-tool"),("HelpMenuButton","menu-help"),("TargetButton","target"),("ViewMoreButton","view")}){
            await this.Click(this.Find<Button>(Name));
            await this.Picture(File_);
            await this.Press(VirtualKey.Escape);
            Require(this.Find<Grid>("MenuLayer").Visibility==Visibility.Collapsed,"Esc でメニューが閉じません。 "+Name);
        }
        await this.Click(this.Find<Button>("GameButton"));
        await this.Picture("home");
        Require(this.Find<HomePane>("Home").Visibility==Visibility.Visible&&this.Find<Grid>("LevelArea").Visibility==Visibility.Collapsed,"ホームに移りません。");
        ((IToggleProvider)new ToggleButtonAutomationPeer(this.Find<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>("LevelTab"))).Toggle();
        await Task.Delay(60);
        Require(this.Find<HomePane>("Home").Visibility==Visibility.Collapsed&&this.Find<Grid>("ViewportDock").Visibility==Visibility.Visible,"レベルのタブで、元の画面に戻りません。");
        await this.CheckDocks();

        // 文字の大きさ。設定は保存し、行の高さと文字が一緒に変わる。
        Nodes.SelectedItem=Nodes.Items.Cast<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id=="lamp");
        await Task.Delay(100);
        var Title=this.Find<TextBlock>("EntityTitle");
        for(var Step=0;Step<5;Step++){await this.Press(VirtualKey.Add,VirtualKey.Control);}
        await this.Picture("detail-200");
        Require(Math.Abs(Title.FontSize-28)<.01,"200% で文字の大きさが 2 倍になりません。 "+Title.FontSize);
        for(var Step=0;Step<2;Step++){await this.Press(VirtualKey.Subtract,VirtualKey.Control);}
        await this.Picture("detail-150");
        Require(Math.Abs(Title.FontSize-17.5)<.01||Math.Abs(Title.FontSize-21)<.01,"文字の大きさを戻せません。 "+Title.FontSize);
        Require(File.ReadAllText(Path.Combine(Output,"studio-settings.json")).Contains("150",StringComparison.Ordinal),"文字の大きさが保存されません。");
        await this.Press(VirtualKey.Number0,VirtualKey.Control);
        Require(Math.Abs(Title.FontSize-14)<.01,"Ctrl+0 で 100% に戻りません。");

        // ビルドに失敗したらログを開き、前に成功したときの型を使っていることを詳細に示す。
        var Log=this.Find<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>("LogToggle");
        var Notice=this.Find<TextBlock>("CatalogNotice");
        Require(Log.IsChecked!=true&&Notice.Visibility==Visibility.Collapsed,"ビルドの前から、ログか注意書きが出ています。");
        // 素材ライブラリの有無で先に出るエラーは変わるため、どのエラーかは問わない。
        File.WriteAllText(Path.Combine(Workspace.GameDirectory(GameName),LampFile),"わざと読めない C# にする");
        ((IInvokeProvider)new ButtonAutomationPeer(this.Find<Button>("BuildButton"))).Invoke();
        using var Limit=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        while(Log.IsChecked!=true){
            Require(!Limit.IsCancellationRequested,"ビルドに失敗しても、ログが開きません。 "+this.Find<TextBlock>("Status").Text+" / "+this.Find<TextBox>("Inspector").Text);
            await Task.Delay(100);
        }
        var Output_=this.Find<TextBox>("Inspector").Text;
        Require(Output_.StartsWith("エラー ",StringComparison.Ordinal)&&Output_.Contains("すべての出力",StringComparison.Ordinal),"失敗の理由がログの先頭に出ません。");
        Require(Notice.Visibility==Visibility.Visible&&Notice.Text.StartsWith("ビルドに失敗しています",StringComparison.Ordinal),
            "古い型を使っていることが詳細に出ません。");
        this.Named<TextBox>("Position.U");
        // 作業中は画面を操作できなくする。終わった後も、選んでいた行が見分けられること。
        while(!this.Find<ContentControl>("WorkArea").IsEnabled){await Task.Delay(30,Limit.Token);}
        await this.Picture("build-failed");
        var Marked=Nodes.Items.Select(Item=>Nodes.ContainerFromItem(Item)).OfType<ListViewItem>().Where(Item=>
            ((Grid)VisualTreeHelper.GetChild(Item,0)).Children.OfType<Border>().Single().Visibility==Visibility.Visible).ToArray();
        Require(Marked.Length==1&&Marked[0].IsSelected,"選んだ 1 行だけに選択の色が付いていません。 "+Marked.Length);
    }
}
