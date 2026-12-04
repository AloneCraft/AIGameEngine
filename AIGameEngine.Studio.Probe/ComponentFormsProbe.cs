using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Windows;
using Ellipse=Microsoft.UI.Xaml.Shapes.Ellipse;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

/// <summary>
/// 移動アニメーションの割り当て表とパーティクルのカードで値を変え、変えた項目だけがシーンに保存されることを確かめる。
/// </summary>
internal sealed class ComponentFormsProbe(WorkspaceOptions Options,string Output):Application {
    internal const string GameName="Component Forms Probe";
    internal const string ScenePath="Scenes/ProbeForms.json";
    private Window? Window;

    /// <summary>試験用のシーンと、同じフォルダーに並ぶクリップファイルを用意する。</summary>
    internal static void Prepare(GameWorkspace Workspace){
        Workspace.Create(GameName,"TopDown");
        var Anims=Directory.CreateDirectory(Path.Combine(Workspace.GameDirectory(GameName),"Assets","ProbeAnims")).FullName;
        foreach(var Name in new[]{"Idle","Walk","Run","Jump"}){File.WriteAllText(Path.Combine(Anims,Name+".glb"),"");}
        const string Clip="Assets/ProbeAnims/";
        var Scene=new JsonObject{["root"]=new JsonObject{["id"]="root",["name"]="Root",["children"]=new JsonArray(
            Node("hero","Hero",
                ("CSharpGameEngine.Runtime.Animation.Locomotion",new JsonObject{
                    ["Idle"]=Clip+"Idle.glb",["Walk"]=Clip+"Walk.glb",["Jog"]=Clip+"Run.glb",
                    ["Jump"]=Clip+"Jump.glb",["Fall"]=Clip+"Jump.glb",["Land"]=Clip+"Idle.glb",["WalkSpeed"]=3})),
            Node("burst","Burst",("CSharpGameEngine.Runtime.Windows.ParticleBurst",new JsonObject{["Count"]=1,["Lifetime"]=0.7})))}};
        var Path_=Path.Combine(Workspace.GameDirectory(GameName),"Scenes","ProbeForms.json");
        File.WriteAllText(Path_,Scene.ToJsonString(new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
    }

    private static async Task SavePicture(FrameworkElement Page,string FileName){
        var Bitmap=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await Bitmap.RenderAsync(Page);
        var Pixels=System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await Bitmap.GetPixelsAsync());
        using var Image=SkiaSharp.SKImage.FromPixelCopy(new SkiaSharp.SKImageInfo(Bitmap.PixelWidth,Bitmap.PixelHeight,
            SkiaSharp.SKColorType.Bgra8888,SkiaSharp.SKAlphaType.Premul),Pixels);
        using var Png=Image.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
        File.WriteAllBytes(FileName,Png.ToArray());
        Console.WriteLine("画面を保存しました: "+FileName);
    }

    private static JsonObject Node(string Id,string Name,params (string Type,JsonObject Members)[] Components)=>new(){
        ["id"]=Id,["name"]=Name,["children"]=new JsonArray(),
        ["components"]=new JsonArray(Components.Select(Item=>(JsonNode)new JsonObject{["type"]=Item.Type,["members"]=Item.Members}).ToArray())
    };

    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async (_,_)=>{
            try{
                T Find<T>(string Name) where T:FrameworkElement=>(T)Page.FindName(Name);
                Find<CheckBox>("Audio").IsChecked=false;
                var Workspace=Options.Open();
                Find<ListView>("Files").SelectedItem=ScenePath;
                await Task.Delay(200);
                var Nodes=Find<ListView>("Nodes");
                var Cards=Find<StackPanel>("ComponentCards");
                async Task Select(string Name){
                    Nodes.SelectedItem=Nodes.Items.Cast<Grid>().Single(Row=>((SceneEntry)Row.Tag).Name==Name);
                    await Task.Delay(300);
                }
                T Named<T>(string Label) where T:FrameworkElement=>AssetReferenceProbe.Descendants(Cards).OfType<T>()
                    .Single(Item=>AutomationProperties.GetName(Item)==Label);
                void Save(){((IInvokeProvider)new ButtonAutomationPeer(Find<Button>("SaveButton"))).Invoke();}
                JsonObject Members(string Id,string Type)=>SceneEditing.Inspect(Workspace.Read(GameName,ScenePath),Id)["components"]!.AsArray()
                    .OfType<JsonObject>().Single(Component=>(string?)Component["type"]==Type)["members"]!.AsObject();

                // 割り当て表: 同じフォルダーのクリップから選び、変えた欄だけを保存する。
                await Select("Hero");
                var Right=Named<ComboBox>("クリップ · 歩き · 右");
                var Labels=((IEnumerable<string>)Right.ItemsSource).ToArray();
                if(Labels[0]!="前のクリップを使う"||!Labels.SequenceEqual(new[]{"前のクリップを使う","Idle","Jump","Run","Walk"})){
                    throw new InvalidDataException("方向別の欄の候補が一致しません。 "+string.Join(",",Labels));
                }
                if(Named<ComboBox>("クリップ · 待機").SelectedItem as string!="Idle"){throw new InvalidDataException("設定済みのクリップが選ばれていません。");}
                Right.SelectedItem="Run";
                Save();
                await Task.Yield();
                var Motion=Members("hero","CSharpGameEngine.Runtime.Animation.Locomotion");
                if((string?)Motion["WalkRight"]!="Assets/ProbeAnims/Run.glb"||Motion.ContainsKey("WalkLeft")||
                    (string?)Motion["Walk"]!="Assets/ProbeAnims/Walk.glb"||(int?)Motion["WalkSpeed"]!=3){
                    throw new InvalidDataException("割り当て表の保存結果が一致しません。 "+Motion.ToJsonString());
                }
                Console.WriteLine("割り当て表で選んだ方向別クリップだけを保存し、空の欄と数値の項目は変えませんでした。");

                var Rate=Named<TextBox>("再生倍率");
                var Loop=Named<CheckBox>("待機を繰り返す");
                if(Rate.Text!="1"||Rate.TextAlignment!=TextAlignment.Right||Loop.IsChecked!=true||
                    Motion.ContainsKey("PlaybackRate")||Motion.ContainsKey("LoopIdle")){
                    throw new InvalidDataException("再生設定の既定値か数値の配置が一致しません。");
                }
                Rate.Text="2";
                Loop.IsChecked=false;
                Named<TextBox>("待機 → 移動（秒）").Text="0.45";
                Named<TextBox>("移動 → 待機（秒）").Text="0";
                Save();
                await Task.Yield();
                Motion=Members("hero","CSharpGameEngine.Runtime.Animation.Locomotion");
                if((int?)Motion["PlaybackRate"]!=2||(bool?)Motion["LoopIdle"]!=false||
                    (decimal?)Motion["IdleToMoveSeconds"]!=.45m||(int?)Motion["MoveToIdleSeconds"]!=0||
                    (string?)Motion["WalkRight"]!="Assets/ProbeAnims/Run.glb"){
                    throw new InvalidDataException("再生設定または既存のクリップ参照を保存できません。 "+Motion.ToJsonString());
                }
                await Select("Burst");
                await Select("Hero");
                if(Named<TextBox>("再生倍率").Text!="2"||Named<CheckBox>("待機を繰り返す").IsChecked!=false||
                    Named<TextBox>("待機 → 移動（秒）").Text!="0.45"||Named<TextBox>("移動 → 待機（秒）").Text!="0"){
                    throw new InvalidDataException("保存した再生設定が再選択後に一致しません。");
                }
                Console.WriteLine("再生倍率、待機の繰り返し、往復の切替時間を保存し、再選択で同じ値を確認しました。");

                // パーティクル: シーンにない項目を既定値付きで表示し、変えた項目だけを保存する。
                await Select("Burst");
                var Speed=Named<TextBox>("速さ（m/s）");
                if(Speed.Text!=""||Speed.PlaceholderText!="既定 0"){throw new InvalidDataException("シーンにない項目の既定値が表示されません。");}
                // 形状の変更でも描き直すため、文字の欄は形状の後に変えて、欄ごとの描き直しを確かめる。
                Named<ComboBox>("形状").SelectedItem="Box";
                Speed.Text="2.5";
                Named<TextBox>("個数").Text="5";
                Named<TextBox>("重力（m/s²）").Text="4";
                var Seed=Named<TextBox>("乱数シード");
                ((IInvokeProvider)new ButtonAutomationPeer(Named<Button>("乱数シードを変える"))).Invoke();
                if(!uint.TryParse(Seed.Text,out var SeedValue)||SeedValue==0){throw new InvalidDataException("シードを変えられません。 "+Seed.Text);}
                await Task.Delay(150);

                // プレビュー: 実行側と同じ共通計算の結果を、時刻ごとに描く。
                var Surface=Named<Canvas>("パーティクルのプレビュー");
                var Time=Named<Slider>("プレビューの時刻");
                LogicalScalar Scalar(string Text)=>LogicalScalar.ParseInvariant(Text);
                var Expected=ParticleSimulation.Simulate(new ParticleBurstSettings(5,Scalar("0.7"),Scalar("2.5"),Scalar("0"),Scalar("1"),Scalar("4"),
                    Scalar("1"),Scalar("0"),SeedValue),60,60*30).ToArray();
                Ellipse[] Dots()=>Surface.Children.OfType<Ellipse>().Where(Dot=>Dot.Tag is int).ToArray();
                if(Time.Maximum!=Expected.Length-1){throw new InvalidDataException($"プレビューの長さが共通計算と一致しません。 {Time.Maximum} / {Expected.Length-1}");}
                Time.Value=0;
                await Task.Yield();
                var Start=Dots().Select(Dot=>(Canvas.GetLeft(Dot),Canvas.GetTop(Dot))).ToArray();
                if(Start.Length!=5){throw new InvalidDataException("放出時の粒子数が一致しません。 "+Start.Length);}
                Time.Value=20;
                await Task.Yield();
                // 左から並べた点の粒子番号が、共通計算で R の小さい順に並べた粒子番号と一致する（シードと速さの反映を確かめる）。
                var Shown=Dots().OrderBy(Dot=>Canvas.GetLeft(Dot)).Select(Dot=>(int)Dot.Tag).ToArray();
                var Order=Expected[20].Particles.OrderBy(Particle=>{
                    Particle.Position.TryToSingle(out var Point);
                    return Point.X;
                }).Select(Particle=>Particle.Index).ToArray();
                if(!Shown.SequenceEqual(Order)){
                    throw new InvalidDataException($"プレビューの粒子の位置が共通計算と一致しません。 {string.Join(",",Shown)} / {string.Join(",",Order)}");
                }
                var Moved=Dots();
                await SavePicture(Page,Path.Combine(Output,"particle-preview.png"));
                await SavePicture((FrameworkElement)Surface.Parent,Path.Combine(Output,"particle-preview-card.png"));
                if(Moved.Length!=Expected[20].Particles.Length||Moved.Select(Dot=>(Canvas.GetLeft(Dot),Canvas.GetTop(Dot))).SequenceEqual(Start)){
                    throw new InvalidDataException("プレビューの粒子が時刻に合わせて動きません。");
                }
                Time.Value=Time.Maximum;
                await Task.Yield();
                if(Dots().Length!=Expected[^1].Particles.Length){throw new InvalidDataException("寿命が尽きた粒子が残っています。");}
                Time.Value=0;
                ((IInvokeProvider)new ButtonAutomationPeer(Named<Button>("プレビューを再生"))).Invoke();
                await Task.Delay(400);
                if(Time.Value<=0){throw new InvalidDataException("再生しても時刻が進みません。");}
                ((IInvokeProvider)new ButtonAutomationPeer(Named<Button>("プレビューを再生"))).Invoke();
                Console.WriteLine($"プレビューが共通計算と同じ {Expected.Length} フレームを描き、時刻と再生で粒子が動きました。");
                Save();
                await Task.Yield();
                var Burst=Members("burst","CSharpGameEngine.Runtime.Windows.ParticleBurst");
                if((decimal?)Burst["Speed"]!=2.5m||(string?)Burst["Shape"]!="Box"||(uint?)Burst["Seed"]!=SeedValue||
                    (int?)Burst["Count"]!=5||(decimal?)Burst["Gravity"]!=4m||Burst.ContainsKey("Spread")){
                    throw new InvalidDataException("パーティクルの保存結果が一致しません。 "+Burst.ToJsonString());
                }
                Console.WriteLine("パーティクルのカードで変えた速さ・個数・重力・形状・シードだけを保存しました。");

                var BeforePlacement=Workspace.Read(GameName,ScenePath);
                ((IInvokeProvider)new ButtonAutomationPeer(Find<Button>("AddParticleBurstButton"))).Invoke();
                await Task.Yield();
                var Placed=(SceneEntry)((Grid)Nodes.SelectedItem!).Tag;
                if(Placed.Name!="Particle Burst"||Workspace.Read(GameName,ScenePath).Revision!=BeforePlacement.Revision){
                    throw new InvalidDataException("配置したパーティクルを選択した状態のシーン下書きになりませんでした。");
                }
                Save();
                await Task.Yield();
                if((int?)Members(Placed.Id,ComponentForms.ParticleBurstType)["Count"]!=8){
                    throw new InvalidDataException("配置したパーティクルがシーンに保存されませんでした。");
                }
                Console.WriteLine("シーン階層からパーティクルを追加し、選択して保存しました。");

                // 範囲外の値は保存しない。
                await Select("Burst");
                var Before=Workspace.Read(GameName,ScenePath);
                Named<TextBox>("個数").Text="300";
                Save();
                await Task.Yield();
                var Status=Find<TextBlock>("Status").Text;
                if(Workspace.Read(GameName,ScenePath).Revision!=Before.Revision||!Status.Contains("個数",StringComparison.Ordinal)){
                    throw new InvalidDataException("範囲外の個数を保存しました。 "+Status);
                }
                Console.WriteLine("範囲外の個数を保存せず、理由を表示しました: "+Status);
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}
            finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
}
