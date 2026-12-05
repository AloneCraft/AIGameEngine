using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Media;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using AIGameEngine.Studio;
using AIGameEngine.Contracts;
using AIGameEngine.Numerics;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using System.Numerics;
using System.Reflection;
using DrawingPoint=System.Drawing.Point;
using DrawingSize=System.Drawing.Size;
namespace AIGameEngine.Studio.Probe;
internal sealed class TopDownSceneProbe(WorkspaceOptions Options,bool Creation=false,bool Pickup=false,string Template="TopDown",bool CameraLight=false,bool Particle=false):Application{
    private const string Game="TopDown UI";
    private Window?Window;
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        try{
            this.Resources.MergedDictionaries.Add(new XamlControlsResources());
            Console.WriteLine("TopDown UI: resources ready");
            var Page=new StudioPage(Options);
            Console.WriteLine("TopDown UI: page created");
            Page.Loaded+=async(_,_)=>{
                try{if(Creation){await CheckCreation(Page);}else{await Check(Page);}}catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
            };
            this.Window=new Window{Content=Page};
            Console.WriteLine("TopDown UI: window created");
            this.Window.Activate();
        }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;this.Exit();}
    }
    private async Task CheckCreation(StudioPage Page){
        string Name;
        if(Template=="TopDown"){
            Name="TopDown Pickup";
        }else{
            Name=$"{Template} Studio";
        }
        string Scene;
        if(Template=="Vehicle"){
            Scene="Scenes/Lvl_VehicleBasic.json";
        }else{
            Scene=$"Scenes/Lvl_{Template}.json";
        }
        T Find<T>(string Key)where T:FrameworkElement=>(T)Page.FindName(Key);
        void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        var Workspace=Options.Open();
        var Settings=Find<Button>("StudioSettingsButton");
        var Status=Find<TextBlock>("Status");
        Find<CheckBox>("Audio").IsChecked=false;
        Click(Settings);
        await Task.Yield();
        Find<ComboBox>("TemplatesBox").SelectedItem=Template;
        Find<TextBox>("GameName").Text=Name;
        Click(FindCommand("作成"));
        await Task.Yield();
        if(Find<ComboBox>("GamesBox").SelectedItem as string!=Name){throw new InvalidDataException("作成: "+Status.Text);}
        Console.WriteLine($"{Template} を Studio の作成ボタンで作成しました。");
        if(Find<ListView>("Files").SelectedItem as string!=Scene){throw new InvalidDataException("起動レベル: "+Status.Text);}
        if(CameraLight){
            if(Find<Grid>("SettingsDock").Visibility==Visibility.Visible){Click(Settings);await Task.Yield();}
            await EditField(Scene,"DirectionalLight","Illuminance","9","Lux");
            await EditField("Scenes/TopDownCharacter.json","TopDownCamera","FovY","0.12");
            Console.WriteLine("ライトの照度とカメラの画角を編集し、同じ Entity に保存・再読込しました。");
            return;
        }
        var Before=Workspace.Read(Name,Scene);
        if(Find<Grid>("SettingsDock").Visibility==Visibility.Visible){Click(Settings);await Task.Yield();}
        Click(Find<Button>("AddFloorButton"));
        await Task.Yield();
        Click(Find<Button>("AddBoxColliderButton"));
        await Task.Yield();
        TextBox PositionField()=>Descendants(Find<StackPanel>("ComponentCards")).OfType<TextBox>().Single(Input=>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Input)=="Position.R");
        var OriginalR=PositionField().Text;
        PositionField().Text="128";
        await Task.Yield();
        Click(Find<Button>("UndoSceneButton"));
        await Task.Yield();
        if(PositionField().Text!=OriginalR){throw new InvalidDataException("位置の変更を取り消せませんでした。");}
        Click(Find<Button>("UndoSceneButton"));
        await Task.Yield();
        if(!Find<Button>("AddBoxColliderButton").IsEnabled){throw new InvalidDataException("Collider の追加を取り消せませんでした。");}
        Click(Find<Button>("RedoSceneButton"));
        await Task.Yield();
        if(Find<Button>("AddBoxColliderButton").IsEnabled){throw new InvalidDataException("Collider の追加をやり直せませんでした。");}
        Click(Find<Button>("RedoSceneButton"));
        await Task.Yield();
        if(PositionField().Text!="128"||Workspace.Read(Name,Scene)!=Before){throw new InvalidDataException("位置のやり直し、または保存前の保護に失敗しました。");}
        Console.WriteLine("Collider と位置を取り消し、やり直しました。");
        Click(Find<Button>("SaveButton"));
        await Task.Yield();
        var Saved=Workspace.Read(Name,Scene);
        var Original=SceneEditing.Outline(Before).Select(Node=>Node.Id).ToHashSet();
        var Floor=SceneEditing.Outline(Saved).Single(Node=>!Original.Contains(Node.Id));
        var Components=SceneEditing.Inspect(Saved,Floor.Id)["components"]!.AsArray();
        if(Components.Count!=3||!Components.Any(C=>(decimal?)C?["members"]?["Position"]?["R"]==128)){
            throw new InvalidDataException("配置と位置の保存: "+Status.Text);
        }
        Console.WriteLine("プリミティブと衝突形状を追加し、シーンを保存しました。");
        Click(Settings);
        await Task.Yield();
        Click(FindCommand("再読込"));
        var ReloadDeadline=DateTime.UtcNow.AddSeconds(5);
        while(Status.Text!="再読込しました"&&DateTime.UtcNow<ReloadDeadline){
            if(VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot).SelectMany(Popup=>Descendants(Popup.Child))
                .OfType<Button>().Any(Button=>Equals(Button.Content,"読み直す"))){
                throw new InvalidDataException("再読込: 保存直後に編集中の内容の破棄を求められました。");
            }
            await Task.Delay(40);
        }
        if(Status.Text!="再読込しました"||Workspace.Read(Name,Scene)!=Saved
            ||!Find<ListView>("Nodes").Items.OfType<Grid>().Any(Row=>Row.Tag is SceneEntry Entry&&Entry.Id==Floor.Id)){
            throw new InvalidDataException("再読込: "+Status.Text);
        }
        Console.WriteLine("再読込したシーン階層にプリミティブが残りました。");
        var WithWall=Environment.GetEnvironmentVariable("STUDIO_TOPDOWN_WALL")=="1"&&Template=="TopDown"&&!Particle;
        if(WithWall){
            var Nodes=Find<ListView>("Nodes");
            Nodes.SelectedItem=Nodes.Items.OfType<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Floor.Id);
            await Task.Yield();
            var Cards=Find<StackPanel>("ComponentCards");
            foreach(var Card in Cards.Children.OfType<Expander>()){Card.IsExpanded=true;}
            var Values=new Dictionary<string,string>{["Position.R"]="3",["Position.U"]="2",["Scale.R"]="1",
                ["Scale.U"]="4",["Scale.F"]="6",["HalfExtents.U"]="2",["HalfExtents.F"]="3"};
            foreach(var Field in Descendants(Cards).OfType<TextBox>()){
                if(Values.Remove(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Field),out var Value)){Field.Text=Value;}
            }
            if(Values.Count!=0){throw new InvalidDataException("壁の設定欄が見つかりません。 "+string.Join(", ",Values.Keys));}
            await Task.Yield();
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            var Wall=SceneEditing.Inspect(Workspace.Read(Name,Scene),Floor.Id)["components"]!.AsArray();
            if((decimal?)Wall[0]?["members"]?["Position"]?["R"]!=3||(decimal?)Wall[2]?["members"]?["HalfExtents"]?["F"]!=3){
                throw new InvalidDataException("壁の位置と衝突寸法が保存されませんでした。");
            }
            Console.WriteLine("移動経路上に壁を置き、描画と衝突寸法をインスペクターから保存しました。");
        }
        if(Particle){
            Click(Find<Button>("AddParticleBurstButton"));
            await Task.Yield();
            var Placed=(SceneEntry)((Grid)Find<ListView>("Nodes").SelectedItem!).Tag;
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            var Emitter=SceneEditing.Inspect(Workspace.Read(Name,Scene),Placed.Id)["components"]!.AsArray()
                .Single(Component=>(string?)Component!["type"]==ComponentForms.ParticleBurstType);
            if((int?)Emitter!["members"]!["Count"]!=8){throw new InvalidDataException("パーティクルの配置を保存できません。 "+Status.Text);}
            Console.WriteLine("起動レベルに粒子8個のエミッターを配置し、保存しました。");
        }
        if(Pickup){
            var Source=Path.Combine(Options.Engine,"AIGameEngine.Studio.Probe","Fixtures","TopDownPickup.cs.txt");
            var Script=await File.ReadAllTextAsync(Source);
            if(Environment.GetEnvironmentVariable("STUDIO_PICKUP_WAV")is{Length:>0}SoundPath){
                var Imported=await Workspace.ImportAssetAsync(Name,SoundPath,CancellationToken.None);
                var Sound=Imported.Children.Single(Asset=>Asset.Kind==ImportedAsset.AudioKind);
                const string DefaultSound="Audio.PlayLocal(Assets.Sounds.Land)";
                if(!Script.Contains(DefaultSound,StringComparison.Ordinal)){throw new InvalidDataException("取得音の設定箇所が見つかりません。");}
                Script=Script.Replace(DefaultSound,$"Audio.PlayLocal(new global::AIGameEngine.Engine.Core.Authoring.SoundAsset(\"{Sound.AssetPath}\"))",StringComparison.Ordinal);
                Console.WriteLine("取り込んだ取得音を C# の SoundAsset で設定しました: "+Sound.AssetPath);
            }
            Workspace.Save(Name,"Gameplay/Pickups.cs",Script,"new");
            var Level=Workspace.Read(Name,Scene);
            var Draft=Level with{Text=WithPickups(Level,WithWall)};
            var Sources=SceneEditing.Outline(Draft).Where(Node=>Node.Name is"Copper Pickup"or"Gold Pickup").ToArray();
            Find<TextBox>("Code").Text=Draft.Text;
            await Task.Yield();
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            var Nodes=Find<ListView>("Nodes");
            Nodes.SelectedItem=Nodes.Items.OfType<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Sources[0].Id);
            await Task.Yield();
            Click(Find<Button>("SaveScenePartButton"));
            await Task.Yield();
            var PartPath=Workspace.Inspect(Name).Files.Single(SceneEditing.IsPartPath);
            if(SceneEditing.PartName(Workspace.Read(Name,PartPath))!="Copper Pickup"){throw new InvalidDataException("部品が保存されていません。");}
            // 検証用の初期 Entity を外して、二つとも保存済み部品から配置する。
            Find<TextBox>("Code").Text=SceneEditing.ApplyBatch(Draft,Sources.Select(Node=>new SceneEditOperation("delete",Node.Id)).ToArray());
            await Task.Yield();
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            for(var Count=0;Count<2;Count++){
                Click(Find<Button>("PlaceScenePartButton"));
                await Task.Yield();
            }
            var Inputs=Descendants(Find<StackPanel>("ComponentCards")).OfType<TextBox>().ToArray();
            TextBox Field(string Key)=>Inputs.Single(Input=>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(Input)==Key||
                (Microsoft.UI.Xaml.Automation.AutomationProperties.GetLabeledBy(Input)as TextBlock)?.Text==Key);
            string 選んだ値;
            if(WithWall){
                選んだ値="2.079";
            }else{
                選んだ値="-5.5";
            }
            Field("Position.R").Text=選んだ値;
            string 選んだ値2;
            if(WithWall){
                選んだ値2="11";
            }else{
                選んだ値2="13.8";
            }
            Field("Position.F").Text=選んだ値2;
            Field("Points").Text="25";
            Field("Slot").Text="2";
            await Task.Yield();
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            var PickupScene=Workspace.Read(Name,Scene);
            var Placed=SceneEditing.Outline(PickupScene).Where(Node=>Node.Name=="Copper Pickup").ToArray();
            if(Placed.Length!=2||Placed.Select(Node=>Node.Id).Distinct().Count()!=2||
                Placed.Any(Node=>Sources.Any(Original=>Original.Id==Node.Id))||
                !SceneEditing.Outline(PickupScene).Any(Node=>Node.Name=="Courtyard NPC")){
                throw new InvalidDataException("部品から取得物二つを保存できません。 "+Status.Text);
            }
            var PickupMembers=Placed.Select(Node=>SceneEditing.Inspect(PickupScene,Node.Id)["components"]!.AsArray()
                .Single(Component=>(string?)Component!["type"]=="TopDown_Pickup.Pickup")!["members"]!).ToArray();
            if(!PickupMembers.Select(Value=>(int)Value["Points"]!).Order().SequenceEqual([10,25])||
                !PickupMembers.Select(Value=>(int)Value["Slot"]!).Order().SequenceEqual([1,2])){
                throw new InvalidDataException("配置した取得物の得点と保存スロットが分離されません。");
            }
            Console.WriteLine("保存したシーン部品から取得物を二つ配置し、別々の ID、得点、保存スロットを確認しました。");
        }
        if(Pickup&&WithWall){
            var SavedLevel=Workspace.Read(Name,Scene);
            if(Find<Grid>("SettingsDock").Visibility!=Visibility.Visible){Click(Settings);await Task.Yield();}
            Click(FindCommand("再読込"));
            var Deadline=DateTime.UtcNow.AddSeconds(5);
            while(Status.Text!="再読込しました"&&DateTime.UtcNow<Deadline){await Task.Delay(40);}
            var Entries=Find<ListView>("Nodes").Items.OfType<Grid>().Select(Row=>(SceneEntry)Row.Tag).ToArray();
            if(Status.Text!="再読込しました"||Workspace.Read(Name,Scene)!=SavedLevel
                ||!Entries.Any(Entry=>Entry.Id==Floor.Id)||Entries.Count(Entry=>Entry.Name=="Copper Pickup")!=2){
                throw new InvalidDataException("壁と取得物を配置したレベルを再読込できません。 "+Status.Text);
            }
            Console.WriteLine("壁と取得物二つが同じ保存済みレベルにあり、再読込後も階層に残ります。");
        }
        if(Template=="FirstPerson"&&Environment.GetEnvironmentVariable("STUDIO_FIRSTPERSON_REBUILD")=="1"){
            const string Controls="Gameplay/PlayerControls.cs";
            const string Movement="View.Planar(Input.Move)";
            const string Missing="MissingFirstPersonMoveForProbe";
            var Files=Find<ListView>("Files");
            var Code=Find<TextBox>("Code");
            static string SourceText(string Value)=>Value.Replace("\r\n","\n",StringComparison.Ordinal).Replace('\r','\n');
            var OriginalControls=Workspace.Read(Name,Controls).Text;
            var Broken=OriginalControls.Replace(Movement,Missing,StringComparison.Ordinal);
            if(Broken==OriginalControls){throw new InvalidDataException("移動式が見つかりません。");}
            Files.SelectedItem=Controls;
            await Task.Yield();
            if(SourceText(Code.Text)!=SourceText(OriginalControls)){
                throw new InvalidDataException("移動の C# ファイルを開けません。 "+Find<TextBlock>("WorkTabTitle").Text+" "+Status.Text);
            }
            Code.Text=Broken;
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            if(SourceText(Workspace.Read(Name,Controls).Text)!=SourceText(Broken)){
                throw new InvalidDataException("編集内容を保存できません。 "+Status.Text);
            }
            Click(Find<Button>("RunGameButton"));
            await Task.Yield();
            using var BuildTimeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));
            while(!Page.IsEnabled){await Task.Delay(100,BuildTimeout.Token);}
            var Log=Find<TextBox>("Inspector").Text;
            if(!Status.Text.Contains("ビルドに失敗しました",StringComparison.Ordinal)
                ||!Log.Contains("CS0103",StringComparison.Ordinal)||!Log.Contains(Missing,StringComparison.Ordinal)
                ||File.Exists(Environment.GetEnvironmentVariable("CGE_AUTOMATION_REPORT"))){
                throw new InvalidDataException("実行時のコンパイル診断が不正です。 "+Status.Text+"\n"+Log);
            }
            Console.WriteLine(Log.Split('\n').First(Line=>Line.Contains("CS0103",StringComparison.Ordinal)));
            Code.Text=OriginalControls;
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            Files.SelectedItem=Scene;
            await Task.Yield();
            Files.SelectedItem=Controls;
            await Task.Yield();
            if(SourceText(Code.Text)!=SourceText(OriginalControls)
                ||SourceText(Workspace.Read(Name,Controls).Text)!=SourceText(OriginalControls)||Workspace.Read(Name,Scene)!=Saved){
                throw new InvalidDataException("修正後に C# と保存済みレベルを開き直せません。 "+Status.Text);
            }
            Console.WriteLine("コンパイル診断を受けて移動式を修正し、保存済み C# とレベルを確認しました。");
        }
        Click(Find<Button>("RunGameButton"));
        await Task.Yield();
        using var Timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        try{
            while(!Page.IsEnabled){await Task.Delay(100,Timeout.Token);}
            if(Status.Text!="Windows ゲームを起動しました"){
                Console.Error.WriteLine(Find<TextBox>("Inspector").Text);
                throw new InvalidDataException("実行: "+Status.Text);
            }
            var Report=Environment.GetEnvironmentVariable("CGE_AUTOMATION_REPORT")
                ??throw new InvalidOperationException("ゲームの観測先が指定されていません。");
            while(!File.Exists(Report)){await Task.Delay(100,Timeout.Token);}
            while(true){
                try{
                    var Runtime=JsonNode.Parse(await File.ReadAllTextAsync(Report,Timeout.Token))!;
                    var ExpectedFrames=int.Parse(Environment.GetEnvironmentVariable("CGE_AUTOMATION_FRAMES")??"1");
                    if((int?)Runtime["frames"]!=ExpectedFrames||(int?)Runtime["d3d12Errors"]!=0){
                        throw new InvalidDataException("ゲームの描画結果が不正です。");
                    }
                    if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CGE_AUTOMATION_INPUT"))){
                        var Positions=Runtime["focusPositions"]!.AsArray().OfType<JsonArray>().ToArray();
                        if(Positions.Length<2||(Positions[0][0]!.GetValue<double>()==Positions[^1][0]!.GetValue<double>()
                            &&Positions[0][2]!.GetValue<double>()==Positions[^1][2]!.GetValue<double>())){
                            throw new InvalidDataException(Template+" が入力で移動しませんでした。");
                        }
                    }
                    if(Particle){
                        var Counts=Runtime["renderObjectCounts"]!.AsArray().Select(Value=>(int)Value!).ToArray();
                        if(Counts.Length<60||Counts.Max()-Counts[^1]!=8||Counts.TakeLast(10).Any(Count=>Count!=Counts[^1])){
                            throw new InvalidDataException("ゲーム実行時の粒子8個の出現・消滅を確認できません。 "+string.Join(",",Counts));
                        }
                        Console.WriteLine($"粒子8個を描画し、寿命後にすべて消えました（描画数 {Counts.Max()} → {Counts[^1]}）。");
                    }
                    if(Pickup){
                        if(WithWall){
                            var Positions=Runtime["focusPositions"]!.AsArray();
                            var AtWall=Positions[29]!.AsArray();
                            var PastWall=Positions[43]!.AsArray();
                            if(Math.Abs(AtWall[0]!.GetValue<double>()-2.079)>0.001
                                ||Math.Abs(PastWall[0]!.GetValue<double>()-2.079)>0.001
                                ||PastWall[2]!.GetValue<double>()<=3){
                                throw new InvalidDataException("壁で止まり、壁の端を回り込む動作を確認できません。");
                            }
                        }
                        var Counts=Runtime["renderObjectCounts"]!.AsArray();
                        var Initial=Counts[0]!.GetValue<int>();
                        if(Counts.Max(Count=>Count!.GetValue<int>())<Initial+6
                            ||Counts[^1]!.GetValue<int>()!=Initial-2||(int?)Runtime["audioStarted"]is not>0){
                            throw new InvalidDataException("粒子の描画、寿命終了後の取得物二つの消滅、音声開始を確認できません。");
                        }
                        var Trace=await File.ReadAllTextAsync(Report+".pickup.log",Timeout.Token);
                        if(!Trace.Contains("TopDownPickup npc-route points=",StringComparison.Ordinal)
                            ||!Trace.Contains("TopDownPickup npc-arrived",StringComparison.Ordinal)
                            ||!Trace.Contains("TopDownPickup pickup-particles-active",StringComparison.Ordinal)
                            ||!Trace.Contains("TopDownPickup points=25 total=35",StringComparison.Ordinal)){
                            throw new InvalidDataException("NPC の経路到達、粒子の移動、得点 35 を確認できません。");
                        }
                    }
                    break;
                }catch(System.Text.Json.JsonException){await Task.Delay(100,Timeout.Token);}catch(IOException Error)when((Error.HResult&0xffff)==32){await Task.Delay(100,Timeout.Token);}
            }
        }catch(OperationCanceledException){throw new TimeoutException("実行: "+Status.Text);}
        Console.WriteLine($"実行ボタンで起動した {Template} の描画と終了を確認しました。");
        Button FindCommand(string Text)=>Descendants(Find<Grid>("SettingsDock")).OfType<Button>().Single(Button=>Equals(Button.Content,Text));
        async Task EditField(string Path,string EntityName,string Member,string Value,string?NestedMember=null){
            var Before=Workspace.Read(Name,Path);
            var Entity=SceneEditing.Outline(Before).Single(Entry=>Entry.Name==EntityName);
            var Files=Find<ListView>("Files");
            var Nodes=Find<ListView>("Nodes");
            Files.SelectedItem=Path;
            await Task.Yield();
            async Task<TextBox>SelectField(){
                Nodes.SelectedItem=null;
                Nodes.SelectedItem=Nodes.Items.OfType<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Entity.Id);
                var Cards=Find<StackPanel>("ComponentCards");
                var Deadline=DateTime.UtcNow.AddSeconds(5);
                while(Find<TextBlock>("EntityTitle").Text!=EntityName&&DateTime.UtcNow<Deadline){await Task.Delay(40);}
                foreach(var Expander in Cards.Children.OfType<Expander>()){Expander.IsExpanded=true;}
                await Task.Yield();
                var Rows=Cards.Children.OfType<Expander>().Select(Card=>(StackPanel)Card.Content).SelectMany(RowsIn);
                var Row=Rows.SingleOrDefault(FieldRow=>FieldRow.Children.OfType<TextBlock>().Any(Label=>Label.Text==(NestedMember??Member)));
                return Row?.Children.OfType<TextBox>().SingleOrDefault()??throw new InvalidDataException(
                    $"{EntityName} の {Member} が開けません。選択={Find<TextBlock>("EntityTitle").Text}。"
                    +$"カード={string.Join(",",Cards.Children.OfType<Expander>().Select(Card=>Card.Header))}。{Status.Text}");
            }
            static IEnumerable<Grid>RowsIn(StackPanel Body)=>Body.Children.OfType<Grid>()
                .Concat(Body.Children.OfType<StackPanel>().SelectMany(RowsIn));
            var Input=await SelectField();
            Input.Text=Value;
            await Task.Yield();
            if(Workspace.Read(Name,Path)!=Before){throw new InvalidDataException(Member+" が保存前に書き換わりました。");}
            Click(Find<Button>("SaveButton"));
            await Task.Yield();
            var Saved=Workspace.Read(Name,Path);
            var SavedMember=SceneEditing.Inspect(Saved,Entity.Id)["components"]!.AsArray().Select(Component=>Component?["members"]?[Member])
                .Single(MemberValue=>MemberValue!=null);
            if(NestedMember!=null){SavedMember=SavedMember![NestedMember];}
            if(!JsonNode.DeepEquals(JsonNode.Parse(Value),SavedMember)){throw new InvalidDataException(Member+" の保存値が一致しません。 "+Status.Text);}
            if(Path==Scene){
                Files.SelectedItem="Scenes/TopDownCharacter.json";
            }else{
                Files.SelectedItem=Scene;
            }
            await Task.Yield();
            Files.SelectedItem=Path;
            await Task.Yield();
            var Reloaded=await SelectField();
            if(Workspace.Read(Name,Path)!=Saved||!JsonNode.DeepEquals(JsonNode.Parse(Value),JsonNode.Parse(Reloaded.Text))){
                throw new InvalidDataException(Member+" の再読込後の表示が一致しません。 "+Status.Text);
            }
        }
        static IEnumerable<DependencyObject>Descendants(DependencyObject?Node){
            if(Node==null){yield break;}
            yield return Node;
            for(int Index=0;Index<VisualTreeHelper.GetChildrenCount(Node);Index++){
                foreach(var Child in Descendants(VisualTreeHelper.GetChild(Node,Index))){yield return Child;}
            }
        }
    }
    private static string WithPickups(Document Scene,bool WithWall){
        var Document=JsonNode.Parse(Scene.Text)!;
        var Root=Document["root"]!;
        var Components=Root["components"]!.AsArray();
        var Children=Root["children"]!.AsArray();
        Components.Add(Component("TopDown_Pickup.PickupScore",new JsonObject()));
        Components.Add(Component("AIGameEngine.Runtime.Windows.ScreenText",new JsonObject{
            ["Text"]="Score  0",["Size"]=44,["OffsetX"]=30,["OffsetY"]=24,["ColorR"]=1,["ColorG"]=0.85,["ColorB"]=0.32
        }));
        decimal 選んだ値;
        if(WithWall){
            選んだ値=2.079m;
        }else{
            選んだ値=-4.4m;
        }
        decimal 選んだ値2;
        if(WithWall){
            選んだ値2=8.9m;
        }else{
            選んだ値2=10.3m;
        }
        decimal 選んだ値3;
        if(WithWall){
            選んだ値3=2.079m;
        }else{
            選んだ値3=-5.5m;
        }
        decimal 選んだ値4;
        if(WithWall){
            選んだ値4=11m;
        }else{
            選んだ値4=13.8m;
        }
        foreach(var(Name,R,F,Points,Slot)in new[]{("Copper Pickup",選んだ値,選んだ値2,10,1),("Gold Pickup",選んだ値3,選んだ値4,25,2)}){
            Children.Add(new JsonObject{
                ["id"]=Guid.NewGuid().ToString(),
                ["name"]=Name,
                ["components"]=new JsonArray(
                    Component("AIGameEngine.Entities.Transform",new JsonObject{
                        ["Position"]=new JsonObject{["R"]=R,["U"]=0.95m,["F"]=F},
                        ["Scale"]=new JsonObject{["R"]=0.8m,["U"]=0.8m,["F"]=0.8m}
                    }),
                    Component("AIGameEngine.Runtime.Windows.PrimitiveMesh",new JsonObject{["Type"]="Sphere"}),
                    Component("TopDown_Pickup.Pickup",new JsonObject{["Points"]=Points,["Slot"]=Slot})),
                ["children"]=new JsonArray()
            });
        }
        Children.Add(new JsonObject{
            ["id"]=Guid.NewGuid().ToString(),["name"]="Courtyard NPC",
            ["components"]=new JsonArray(
                Component("AIGameEngine.Entities.Transform",new JsonObject{
                    ["Position"]=new JsonObject{["R"]=6,["U"]=0.96m,["F"]=10},
                    ["Scale"]=new JsonObject{["R"]=0.55m,["U"]=1.5m,["F"]=0.55m}
                }),
                Component("AIGameEngine.Runtime.Windows.PrimitiveMesh",new JsonObject{["Type"]="Box"}),
                Component("AIGameEngine.Runtime.Character.CharacterMotion",new JsonObject{["CapsuleHalfHeight"]=0.96m}),
                Component("AIGameEngine.Runtime.Character.CharacterMotionState",new JsonObject()),
                Component("AIGameEngine.Runtime.Character.MoveIntent",new JsonObject()),
                Component("AIGameEngine.Navigation.NavAgent",new JsonObject()),
                Component("TopDown_Pickup.PickupNpcDestination",new JsonObject{
                    ["Position"]=new JsonObject{["R"]=10,["U"]=0,["F"]=13}
                })),
            ["children"]=new JsonArray()
        });
        return Document.ToJsonString(new System.Text.Json.JsonSerializerOptions{WriteIndented=true});
        static JsonObject Component(string Type,JsonObject Members)=>new(){["type"]=Type,["members"]=Members};
    }
    internal static void Prepare(WorkspaceOptions Options){
        var Workspace=Options.Open();
        Workspace.Create(Game,"TopDown");
        var Before=Workspace.Read(Game,"Scenes/Lvl_TopDown.json");
        var(Working,Id)=SceneEditing.AddFloor(Before);
        var WithCollider=SceneEditing.AddBoxCollider(Before with{Text=Working},Id);
        var Scene=JsonNode.Parse(WithCollider)!;
        var Body=Scene["root"]!["children"]!.AsArray().OfType<JsonObject>().Single(Node=>(string?)Node["id"]==Id);
        Body["name"]="Joint Probe Body";
        Body["components"]!.AsArray().Add(new JsonObject{["type"]="AIGameEngine.Runtime.Physics.RigidBody"});
        Body["components"]![0]!["members"]!["Scale"]=new JsonObject{["R"]=1,["U"]=1,["F"]=1};
        Workspace.Save(Game,Before.Path,Scene.ToJsonString(),Before.Revision);
    }
    private async Task Check(StudioPage Page){
        Console.WriteLine("TopDown UI: page loaded");
        CheckGizmo();
        CheckSceneOrigin();
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(string Name)=>((IInvokeProvider)new ButtonAutomationPeer(Find<Button>(Name))).Invoke();
        Find<CheckBox>("Audio").IsChecked=false;
        const string Scene="Scenes/Lvl_TopDown.json";
        var Workspace=Options.Open();
        var Before=Workspace.Read(Game,Scene);
        var Existing=SceneEditing.Outline(Before).Select(Node=>Node.Id).ToHashSet();
        if(Find<ListView>("Files").SelectedItem as string!=Scene){throw new InvalidDataException("TopDown のレベルを開けませんでした。");}
        Click("AddFloorButton");
        await Task.Yield();
        var Collider=Find<Button>("AddBoxColliderButton");
        if(Find<TextBlock>("EntityTitle").Text!="Floor"||!Collider.IsEnabled){throw new InvalidDataException("追加した床が選択されませんでした。");}
        Click("AddBoxColliderButton");
        await Task.Yield();
        if(Collider.IsEnabled||Workspace.Read(Game,Scene)!=Before){throw new InvalidDataException("Collider の追加、または保存前の保護に失敗しました。");}
        Click("SaveButton");
        await Task.Yield();
        var After=Workspace.Read(Game,Scene);
        var Floor=SceneEditing.Outline(After).Single(Node=>!Existing.Contains(Node.Id));
        if(SceneEditing.Inspect(After,Floor.Id)["components"]!.AsArray().Count!=3){
            throw new InvalidDataException("床と Collider がシーンに保存されませんでした。");
        }
        var Body=SceneEditing.Outline(After).Single(Node=>Node.Name=="Joint Probe Body");
        var JointButton=Find<Button>("DistanceJointButton");
        if(!JointButton.IsEnabled){throw new InvalidDataException("距離ジョイントの追加を選べません。");}
        Click("DistanceJointButton");
        using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var Choices=await WaitFor<ListView>(List=>List.Items.OfType<SceneEntry>().Any(Node=>Node.Id==Body.Id));
        Choices.SelectedItem=Choices.Items.OfType<SceneEntry>().Single(Node=>Node.Id==Body.Id);
        var Apply=await WaitFor<Button>(Button=>Equals(Button.Content,"適用")&&Button.IsEnabled);
        ((IInvokeProvider)new ButtonAutomationPeer(Apply)).Invoke();
        while(!Equals(JointButton.Content,"ジョイントの接続先を変更")){await Task.Delay(40,Timeout.Token);}
        if(Workspace.Read(Game,Scene)!=After){throw new InvalidDataException("ジョイント編集が保存前にファイルへ反映されました。");}
        Click("SaveButton");
        await Task.Yield();
        var Saved=Workspace.Read(Game,Scene);
        if(SceneEditing.DistanceJointTarget(SceneEditing.Inspect(Saved,Floor.Id))!=Body.Id){
            throw new InvalidDataException("選択した接続相手が保存されませんでした。");
        }
        Console.WriteLine("Studio で接続相手の名前を選び、距離ジョイントのノード GUID を保存しました。");
        async Task<T>WaitFor<T>(Func<T,bool>Match)where T:DependencyObject{
            while(true){
                var Found=VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot).SelectMany(Popup=>Descendants(Popup.Child)).OfType<T>().FirstOrDefault(Match);
                if(Found!=null){return Found;}
                await Task.Delay(40,Timeout.Token);
            }
        }
        static IEnumerable<DependencyObject>Descendants(DependencyObject?Element){
            if(Element==null){yield break;}
            yield return Element;
            for(int Index=0;Index<VisualTreeHelper.GetChildrenCount(Element);Index++){
                foreach(var Child in Descendants(VisualTreeHelper.GetChild(Element,Index))){yield return Child;}
            }
        }
        Console.WriteLine("Studio で TopDown の起動レベル選択、床・Collider の追加、保存を確認しました。");
    }
    internal static void CheckGizmo(){
        const string PreciseAxis="0.000000000123456789123456789";
        var Doc=new Document("Scenes/Gizmo.json",
            """{"root":{"id":"box","components":[{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":0,"U":"""+
            PreciseAxis+""","F":3}}}]}}""","baseline");
        var Camera=new RenderPreviewCamera{Position=[0,2,-6],FovYRadians=2*MathF.Atan(.5f),NearZ=.04f};
        foreach(var Mode in new[]{"Position","Rotation","Scale"}){
            var Gizmo=new SceneGizmo(Doc,new DrawingSize(800,600),Camera){Mode=Mode};
            Gizmo.Select("box");
            var Axis=Gizmo.ScreenAxis(0)??throw new InvalidDataException("軸を表示できません。");
            var DragStart=Vector2.Lerp(Axis.A,Axis.B,.7f);
            var DragDirection=Vector2.Normalize(Axis.B-Axis.A);
            if(Mode=="Rotation"){
                var Ring=Gizmo.ScreenRotationRing(2);
                DragStart=Vector2.Lerp(Ring[5],Ring[6],.5f);
                DragDirection=Vector2.Normalize(Ring[6]-Ring[5]);
            }
            var Start=new DrawingPoint((int)DragStart.X,(int)DragStart.Y);
            var End=new DrawingPoint((int)(DragStart.X+24*DragDirection.X),(int)(DragStart.Y+24*DragDirection.Y));
            if(!Gizmo.TryBeginAxis(Start)){throw new InvalidDataException("操作軸が選ばれません。");}
            if(Gizmo.PointerMove(End)==Matrix4x4.Identity){throw new InvalidDataException("ドラッグ中の変換に変化がありません。");}
            Gizmo.CancelDrag();
            if(Gizmo.PointerMove(End)!=Matrix4x4.Identity||Gizmo.PointerUp(End)!=null){
                throw new InvalidDataException("取り消したドラッグの変換が残っています。");
            }
            if(!Gizmo.TryBeginAxis(Start)){throw new InvalidDataException("再試行で操作軸が選ばれません。");}
            var Edit=Gizmo.PointerUp(End)
                ??throw new InvalidDataException("ドラッグの結果がありません。");
            var Updated=SceneEditing.SetTransform(Doc,Edit.Id,Edit.Member,Edit.Value);
            var Members=SceneEditing.Inspect(Doc with{Text=Updated},"box")["components"]![0]!["members"]!;
            if(Edit.Member!=Mode||Members[Mode]==null||Members["Position"]!["U"]!.ToJsonString()!=PreciseAxis){
                throw new InvalidDataException("Transform の変更と未操作軸の精度を維持できませんでした。");
            }
        }
        var Scaled=Doc with{Text=SceneEditing.SetTransform(Doc,"box","Scale",
            System.Text.Json.JsonSerializer.SerializeToElement(new{R=2,U=1,F=4}))};
        var Uniform=new SceneGizmo(Scaled,new DrawingSize(800,600),Camera){Mode="Scale"};
        Uniform.Select("box");
        var Pivot=Uniform.ScreenPivot??throw new InvalidDataException("中央ハンドルがありません。");
        var Center=new DrawingPoint((int)MathF.Round(Pivot.X),(int)MathF.Round(Pivot.Y));
        if(!Uniform.TryBeginAxis(Center)||Uniform.ActiveAxis!=3){throw new InvalidDataException("中央ハンドルが選ばれません。");}
        var UniformEnd=new DrawingPoint(Center.X+50,Center.Y);
        var Preview=Uniform.PointerMove(UniformEnd);
        var Position=Uniform.SelectedPosition!.Value;
        if(Vector3.Distance(Position,Vector3.Transform(Position,Preview))>1e-5f){
            throw new InvalidDataException("一様拡縮でピボットが動きました。");
        }
        var Scale=Uniform.PointerUp(UniformEnd)?.Value??throw new InvalidDataException("一様拡縮の結果がありません。");
        var Y=Scale.GetProperty("U").GetSingle();
        if(Y<=1||MathF.Abs(Scale.GetProperty("R").GetSingle()-2*Y)>1e-5f
            ||MathF.Abs(Scale.GetProperty("F").GetSingle()-4*Y)>1e-5f){
            throw new InvalidDataException("一様拡縮で軸の比率が変わりました。");
        }
        var Rotate=new SceneGizmo(Doc,new DrawingSize(800,600),Camera){Mode="Rotation",RotationSnapDegrees=10};
        Rotate.Select("box");
        var Orbit=Rotate.ScreenRotationRing(2);
        DrawingPoint Mouse(Vector2 P)=>new((int)MathF.Round(P.X),(int)MathF.Round(P.Y));
        if(!Rotate.TryBeginAxis(Mouse(Orbit[6]))||Rotate.ActiveAxis!=2){throw new InvalidDataException("回転リングを選択できません。");}
        for(var I=7;I<=60;I++){Rotate.PointerMove(Mouse(Orbit[I%48]));}
        if(Rotate.AppliedAngle<MathF.Tau||Rotate.RotationSector().Length<3
            ||MathF.Abs(MathF.IEEERemainder(Rotate.AppliedAngle*180/MathF.PI,10))>.01f){
            throw new InvalidDataException("一周を超えた回転の角度、扇またはスナップが無効です。");
        }
        const string LightType="AIGameEngine.Runtime.Lighting.PointLight";
        var LightDoc=Doc with{Text=Doc.Text.Replace("}]}}",
            "},{\"type\":\""+LightType+"\",\"members\":{\"Range\":{\"Meters\":5}}}]}}",StringComparison.Ordinal)};
        var Light=new SceneGizmo(LightDoc,new DrawingSize(800,600),Camera);
        Light.Select("box");
        var RangeGrip=Light.LightGuides().Single(Guide=>Guide.Label=="距離").Handle!.Value;
        var Grip=Mouse(RangeGrip);
        Light.UpdateLightHover(Grip);
        if(!Light.TryBeginAxis(Grip)){throw new InvalidDataException("点光源の距離ハンドルを選べません。");}
        var LightEdit=Light.PointerUp(new DrawingPoint(Grip.X+30,Grip.Y))
            ??throw new InvalidDataException("ライトの距離が編集されません。");
        var UpdatedLight=LightDoc with{Text=SceneGizmo.ApplyEdit(LightDoc,LightEdit.Id,LightEdit.Member,LightEdit.Value)};
        var ActualRange=SceneEditing.Inspect(UpdatedLight,"box")["components"]!.AsArray()
            .Single(Component=>(string?)Component?["type"]==LightType)!["members"]!["Range"]!["Meters"]!.GetValue<float>();
        if(ActualRange<=5){throw new InvalidDataException("ライトの編集が ECS コンポーネントへ反映されません。");}
        Console.WriteLine("移動・回転・拡縮、未操作軸の精度、ピボット固定、一周を超えるスナップ、点光源の距離編集を確認しました。");
    }
    private static void CheckSceneOrigin(){
        const string Source="""
            {"root":{"id":"root","components":[{"type":"AIGameEngine.Entities.Transform","members":{
              "Position":{"R":ROOT_R,"U":0,"F":0},"Scale":{"R":2,"U":2,"F":2}}}],"children":[
              {"id":"left","components":[{"type":"AIGameEngine.Entities.Transform","members":{
                "Position":{"R":0.125,"F":2},"Scale":{"R":0.02,"U":0.02,"F":0.02}}},
                {"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}]},
              {"id":"right","components":[{"type":"AIGameEngine.Entities.Transform","members":{
                "Position":{"R":0.375,"F":2},"Scale":{"R":0.02,"U":0.02,"F":0.02}}},
                {"type":"AIGameEngine.Runtime.Windows.PrimitiveMesh","members":{"Type":"Box"}}]}
            ]}}
            """;
        const string FarAxis="9460730472580800.375";
        var NearScene=Source.Replace("ROOT_R","0",StringComparison.Ordinal);
        var FarScene=Source.Replace("ROOT_R",FarAxis,StringComparison.Ordinal);
        var Geometry=typeof(StudioPage).Assembly.GetType("AIGameEngine.Studio.ScenePreviewGeometry",throwOnError:true)!;
        const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic;
        var Read=Geometry.GetMethod("Read",Members,null,[typeof(string),typeof(string),typeof(string),typeof(CancellationToken)],null)!;
        object Load(string Text)=>Read.Invoke(null,[Text,"",null,CancellationToken.None])!;
        var Near=Load(NearScene);
        var Far=Load(FarScene);
        var Vertices=Geometry.GetProperty("Vertices")!;
        if(!((float[])Vertices.GetValue(Near)!).SequenceEqual((float[])Vertices.GetValue(Far)!)){
            throw new InvalidDataException("遠方のルートで子の頂点配置が変わりました。");
        }
        var Pick=Geometry.GetMethod("Pick",Members)!;
        if((string?)Pick.Invoke(Far,[new Vector3(.25f,0,0),Vector3.UnitZ,.08f,10000f])!="left"
            ||(string?)Pick.Invoke(Far,[new Vector3(.75f,0,0),Vector3.UnitZ,.08f,10000f])!="right"){
            throw new InvalidDataException("遠方の二つの箱を個別に選べませんでした。");
        }
        var Local=(Vector3)Geometry.GetMethod("RelativeToSceneRoot",Members)!.Invoke(null,[FarScene,new Vector3(.25f,0,4)])!;
        if(Local!=new Vector3(.125f,0,2)){throw new InvalidDataException("ドロップ先の保存座標が一致しません。");}
        var Doc=new Document("Scenes/Far.json",FarScene,"probe");
        var Gizmo=new SceneGizmo(Doc,new DrawingSize(800,600),new RenderPreviewCamera{Position=[0,0,0]},RelativeToRoot:true);
        Gizmo.Select("right");
        if(Gizmo.SelectedPosition!=new Vector3(.75f,0,4)){throw new InvalidDataException("遠方の箱とギズモの位置が一致しません。");}
        var Absolute=new Logical128.Vector3(LogicalScalar.ParseInvariant(FarAxis)+LogicalScalar.FromRatio(1,4),0,4);
        object?[]Diagnostic=[Absolute,null];
        if(Geometry.GetMethod("TryProjectPosition",Members)!.Invoke(Far,Diagnostic)is not true
            ||Diagnostic[1]is not Vector3 Relative||Relative!=new Vector3(.25f,0,4)){
            throw new InvalidDataException("絶対座標の物理診断点と箱が一致しません。");
        }
        var Origin=Geometry.GetProperty("SceneOrigin",Members)!.GetValue(Far);
        var Phase=(Vector3)Geometry.GetMethod("GridPhase",Members)!.Invoke(null,[Origin,1f])!;
        if(Phase!=new Vector3(.375f,0,0)){throw new InvalidDataException("広域座標から求めたグリッド位相が一致しません。");}
        Console.WriteLine("1 光年先で描画頂点、選択、ギズモ、ドロップ位置、物理診断点、グリッドの位相を確認しました。");
    }
}
