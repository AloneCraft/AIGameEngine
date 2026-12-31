using System.Runtime.InteropServices.WindowsRuntime;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

/// <summary>
/// 効果をブロックとノードの画面で直し、保存した C# の変わった行だけが変わることと、開き直した図が同じことを確かめる。
/// </summary>
/// <param name="Measure">確かめた項目の数を書く JSON。書かないなら null。</param>
internal sealed class EffectBlocksProbe(WorkspaceOptions Options,string Output,string?Measure):Application{
    internal const string GameName="Effect Blocks Probe";
    private const string EffectPath="Glow.cs";
    // 字下げ、空白、説明、改行の書き方が違う行を、わざと混ぜる。
    private const string Source="""
        using System.Numerics;
        using AIGameEngine.Effects;

        /// <summary>試験の光。</summary>
        [Effect(Capacity=256)]
        public struct Glow() {
            /// <summary>1 秒に出す数。</summary>
            public float  Rate=20f;    // 空白が 2 つ
            public struct Dot { public Vector3 Position,Velocity;public float Age,Life; }

            [EffectBirth(PerSecond=nameof(Rate))]
            public static void Born(ref Dot Dot,ref EffectRandom Random)=>Dot.Life=Random.Range(0.5f,1f);
            public static void Move(ref Dot Dot,in Glow Glow,in EffectFrame Frame){
                /* 下へ引く */ Motion.Fall(ref Dot.Velocity,9.8f,Frame.Step);
                Dot.Position   +=   Dot.Velocity*Frame.Step;
            }

            [EffectDraw]
            public static EffectSprite Draw(in Dot Dot)=>new(Dot.Position,0.1f,new(4f,2f,1f));
        }

        """;
    private static int Checked;
    private Window? Window;

    internal static void Prepare(GameWorkspace Workspace){
        // ビルドはしないので、SDK を使わず、画面が開くのに要るファイルだけを置く。
        var Folder=Directory.CreateDirectory(Workspace.GameDirectory(GameName)).FullName;
        File.WriteAllText(Path.Combine(Folder,"game.json"),"{\"template\":\"TopDown\"}");
        File.WriteAllText(Path.Combine(Folder,GameName+".csproj"),"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>\n");
        File.WriteAllText(Path.Combine(Folder,"Program.cs"),"System.Console.WriteLine();\n");
        File.WriteAllText(Path.Combine(Folder,EffectPath),Source.ReplaceLineEndings("\r\n"));
    }
    private static void Check(bool Right,string Text){
        if(!Right){throw new InvalidDataException(Text);}
        Checked++;
        Console.WriteLine("合格: "+Text);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{
                T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
                Find<CheckBox>("Audio").IsChecked=false;
                var Workspace=Options.Open();
                string Saved()=>File.ReadAllText(Path.Combine(Workspace.GameDirectory(GameName),EffectPath));
                static void Press(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
                async Task Save(){
                    Press(Find<Button>("SaveButton"));
                    await Task.Delay(150);
                }
                var Panel=Find<Grid>("BlocksPanel");
                var Toggle=Find<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>("BlocksToggle");
                T Named<T>(string Label) where T:FrameworkElement=>AssetReferenceProbe.Descendants(Panel).OfType<T>().Single(Item=>AutomationProperties.GetName(Item)==Label);
                string[]Blocks()=>[..AssetReferenceProbe.Descendants(Panel).OfType<Border>().Select(AutomationProperties.GetName).Where(static Name=>Name.StartsWith("ブロック",StringComparison.Ordinal))];
                string[]Nodes()=>[..AssetReferenceProbe.Descendants(Panel).OfType<Button>().Select(AutomationProperties.GetName).Where(static Name=>Name.StartsWith("図の ",StringComparison.Ordinal))];
                // 欄に書いて離れる操作。
                async Task Type(string Label,string Text){
                    var Box=Named<TextBox>(Label);
                    Box.Focus(FocusState.Programmatic);
                    Box.Text=Text;
                    await Task.Delay(50);
                    Find<TextBox>("NodeSearch").Focus(FocusState.Programmatic);
                    await Task.Delay(150);
                }
                async Task Picture(string FileName){
                    var Bitmap=new RenderTargetBitmap();
                    await Bitmap.RenderAsync(Page);
                    using var Image=SKImage.FromPixelCopy(new SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul),(await Bitmap.GetPixelsAsync()).ToArray());
                    using var Png=Image.Encode(SKEncodedImageFormat.Png,100);
                    File.WriteAllBytes(Path.Combine(Output,FileName),Png.ToArray());
                    Console.WriteLine("画面を保存しました: "+Path.Combine(Output,FileName));
                }
                int[]Changed(string Before,string After){
                    var (A,B)=(Before.Split('\n'),After.Split('\n'));
                    if(A.Length!=B.Length){return [-1];}
                    return [..Enumerable.Range(0,A.Length).Where(Index=>A[Index]!=B[Index])];
                }

                ProbeFiles.Select(Find<ListView>("Files"),"Program.cs");
                await Task.Delay(200);
                Check(Toggle.Visibility==Visibility.Collapsed,"効果のないファイルでは、ブロックのボタンを出さない");
                ProbeFiles.Select(Find<ListView>("Files"),EffectPath);
                await Task.Delay(300);
                Check(Toggle.Visibility==Visibility.Visible,"効果のあるファイルで、ブロックのボタンを出す");
                Toggle.IsChecked=true;
                await Task.Delay(300);
                Check(Panel.Visibility==Visibility.Visible&&Blocks().Length==4,"段の中の文が、4 つのブロックになる");
                var Start=Saved();
                await Save();
                Check(Saved()==Start,"開いて保存しただけでは、1 文字も変わらない");

                await Type("値 · Glow · Rate","45f");
                await Save();
                var Step=Saved();
                Check(Changed(Start,Step) is [var Line]&&Step.Split('\n').ElementAtOrDefault(Line)=="    public float  Rate=45f;    // 空白が 2 つ\r","値を変えると、その行の値だけが変わる");

                Press(Named<Button>("ノード · Move/0:0"));
                await Task.Delay(200);
                Check(Nodes().SequenceEqual(["図の 0 · 9.8f"]),"入力の式が、ノードの図になる");
                Named<ComboBox>("後ろにノードをはさむ").SelectedIndex=2;
                await Task.Delay(300);
                Check(Nodes().SequenceEqual(["図の 0 · *","図の 1 · 9.8f","図の 2 · 1f"]),"ノードをはさめる");
                Press(Named<Button>("図の 2 · 1f"));
                await Task.Delay(200);
                Press(Named<Button>("Glow.Rate"));
                await Task.Delay(300);
                var Drawn=Nodes();
                await Picture("effect-nodes.png");
                await Save();
                var Next=Saved();
                Check(Changed(Step,Next) is [var Fall]&&Next.Split('\n').ElementAtOrDefault(Fall)=="        /* 下へ引く */ Motion.Fall(ref Dot.Velocity,9.8f*Glow.Rate,Frame.Step);\r","図で直した式だけが、C# の行に入る");

                // ファイルを離れて開き直す。
                ProbeFiles.Select(Find<ListView>("Files"),"Program.cs");
                await Task.Delay(200);
                ProbeFiles.Select(Find<ListView>("Files"),EffectPath);
                await Task.Delay(300);
                Press(Named<Button>("ノード · Move/0:0"));
                await Task.Delay(200);
                Check(Nodes().SequenceEqual(Drawn)&&Drawn.SequenceEqual(["図の 0 · *","図の 1 · 9.8f","図の 2 · Glow.Rate"]),"開き直した図が、保存したときの図と一致する");

                await Type("入力 · Move/0:0","9.8f*");
                Check(Find<TextBlock>("BlocksStatus").Visibility==Visibility.Visible&&Find<TextBox>("Code").Text.ReplaceLineEndings("\r\n")==Next,"式として読めない文字は、理由を見せて書き込まない");

                Press(Named<Button>("後ろへ · Move/0"));
                await Task.Delay(300);
                Check(Blocks()[1..3].SequenceEqual(["ブロック · Move/0 · Position に足す","ブロック · Move/1 · Fall"]),"ブロックの順番を入れ替えられる");
                Press(Named<Button>("部品を足す"));
                await Task.Delay(200);
                Press(AssetReferenceProbe.Descendants(Panel).OfType<Button>().Single(static Item=>AutomationProperties.GetName(Item).StartsWith("Motion.Drag",StringComparison.Ordinal)));
                await Task.Delay(300);
                Check(Blocks().Contains("ブロック · Move/2 · Drag"),"部品を足せる");
                await Save();
                Check(Saved().Split('\n').Contains("        Motion.Drag(ref Dot.Velocity,Vector3.Zero,1f,Frame.Step);\r"),"足した文が、同じ字下げと改行で入る");
                await Picture("effect-blocks.png");
                Report();
                Console.WriteLine("効果のブロックとノードの画面: 合格");
            }catch(Exception Error){
                // 画面が間違っていたときは、確かめられた数を残す。ほかの理由で止まったときは、測れなかったことにする。
                if(Error is InvalidDataException){Report();}
                Console.Error.WriteLine(Error);
                Environment.ExitCode=1;
            }finally{
                Page.Stop();
                this.Exit();
            }
        };
        this.Window.Activate();
        void Report(){
            if(Measure is not null){File.WriteAllText(Measure,$"{{\"measures\":{{\"checks\":{Checked}}}}}");}
        }
    }
}
