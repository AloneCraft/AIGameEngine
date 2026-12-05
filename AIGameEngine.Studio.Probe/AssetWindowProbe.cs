using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.Studio.Probe;
internal sealed partial class AssetWindowProbe(WorkspaceOptions Options,string Game,AssetSource Imported,ImportedAsset Mesh,string?FbxUpdate,bool VrmExport=false):Application{
    private Window?Window;
    private static IEnumerable<DependencyObject>AssetPopupDescendants(DependencyObject?Node){
        if(Node==null){yield break;}
        yield return Node;
        for(var Index=0;Index<VisualTreeHelper.GetChildrenCount(Node);Index++){
            foreach(var Child in AssetPopupDescendants(VisualTreeHelper.GetChild(Node,Index))){yield return Child;}
        }
    }
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{
                T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
                void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
                bool Named(Button Row,string Text)=>AutomationProperties.GetName(Row)==Text;
                async Task<UIElement>RowPreview(Button Row){
                    await Task.Delay(100);
                    var Scroll=Find<ScrollViewer>("AssetListScroll");
                    var Tree=Find<StackPanel>("AssetTree");
                    var Top=0d;
                    for(DependencyObject?Node=Row;Node!=null&&Node!=Tree;Node=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(Node)){
                        if(Node is FrameworkElement Element){Top+=LayoutInformation.GetLayoutSlot(Element).Y;}
                    }
                    var Offset=Math.Clamp(Top-Scroll.ActualHeight*.33,0,Scroll.ScrollableHeight);
                    var Moved=Scroll.ChangeView(null,Offset,null,true);
                    var Host=((Grid)Row.Content).Children.OfType<ContentControl>().Single();
                    for(var Attempt=0;Attempt<120&&Host.Content==null;Attempt++){await Task.Delay(50);}
                    if(Host.Content is UIElement View){return View;}
                    throw new InvalidDataException($"一覧のサムネイルが表示されません: {AutomationProperties.GetName(Row)} / row={Top:F1}+{Row.ActualHeight:F1}, offset={Scroll.VerticalOffset:F1}/{Offset:F1}, view={Scroll.ActualHeight:F1}, moved={Moved}, loaded={Row.IsLoaded}, detail={AutomationProperties.GetHelpText(Host)}");
                }
                Find<CheckBox>("Audio").IsChecked=false;
                var Toggle=Find<ToggleButton>("AssetLibraryToggle");
                var Files=Find<ListView>("Files");
                var Font=Find<ComboBox>("ContentFontSize");
                Font.SelectedIndex=2;
                if(Files.FontSize!=18||Grid.GetColumn(Find<Border>("ContentDock"))>=Grid.GetColumn(Find<Grid>("DetailsPanel"))){
                    throw new InvalidDataException("コンテンツパネルの位置または文字サイズが不正です。");
                }
                ((IToggleProvider)new ToggleButtonAutomationPeer(Toggle)).Toggle();
                await Task.Yield();
                var Tree=Find<StackPanel>("AssetTree");
                var Source=Tree.Children.OfType<Expander>().Single();
                Source.IsExpanded=false;
                Source.IsExpanded=true;
                if(VrmExport){await this.VerifyVrmExport(Page,(StackPanel)Source.Content);return;}
                if(Mesh.Kind==ImportedAsset.AudioKind){
                    var AudioRow=((StackPanel)Source.Content).Children.OfType<Button>()
                        .Single(Button=>Named(Button,Mesh.Kind+" · "+Mesh.Name));
                    Click(AudioRow);
                    await Task.Yield();
                    var Preview=Find<Button>("AssetPreviewButton");
                    if(!Preview.IsEnabled||!Equals(Preview.Content,"試聴")||AudioRow.CanDrag||Find<Button>("AssetPlaceButton").IsEnabled||
                        Find<Button>("AssetAudioReferenceButton").Visibility!=Visibility.Visible){
                        throw new InvalidDataException("WAV 素材の試聴と C# 参照の操作が表示されません。");
                    }
                    Click(Preview);
                    await Task.Yield();
                    if(Find<TextBlock>("Status").Text!=Mesh.Name+" を試聴しています。"){
                        throw new InvalidDataException("WAV 素材の試聴を開始できませんでした。");
                    }
                    Console.WriteLine("WAV を選択し、試聴を開始しました。C# 音声参照のボタンが表示されています。");
                    return;
                }
                var Workspace=Options.Open();
                var Scene=Workspace.Read(Game,"Scenes/Lvl_TopDown.json");
                var Previous=SceneEditing.Outline(Scene).Select(Node=>Node.Id).ToHashSet();
                var Items=(StackPanel)Source.Content;
                var Rows=Items;
                if(Imported.Children.Any(Asset=>Asset.BlenderObject!=null)){
                    var Objects=Items.Children.OfType<Expander>().Single();
                    Rows=(StackPanel)Objects.Content;
                    if(Rows.Children.OfType<Button>().Count()!=Imported.Children.Count(Asset=>Asset.BlenderObject!=null)){
                        throw new InvalidDataException("元ファイルの全オブジェクトが表示されていません。");
                    }
                    if(Rows.Children.OfType<Button>().FirstOrDefault(Button=>Named(Button,"Marker · EMPTY"))is{}Marker){
                        Click(Marker);
                        await Task.Yield();
                        if(!Find<Button>("AssetBlenderButton").IsEnabled||Find<Button>("AssetPlaceButton").IsEnabled){
                            throw new InvalidDataException("形状を持たないオブジェクトの編集ボタンが不正です。");
                        }
                    }
                }
                string Label;
                if(Mesh.BlenderObject is{}Reference){
                    Label=Mesh.Name+" · "+Reference.Type;
                }else{
                    Label="メッシュ · "+Mesh.Name;
                }
                var Thumbnail=Find<ContentControl>("AssetThumbnail");
                var ClipAsset=Imported.Children.FirstOrDefault(Asset=>Asset.Kind=="アニメーション"&&
                    (Asset.Name=="Bounce"||Asset.Name.EndsWith("|Bounce",StringComparison.Ordinal)));
                Button?Clip;
                if(ClipAsset==null){
                    Clip=null;
                }else{
                    Clip=Items.Children.OfType<Button>().Single(Button=>Named(Button,"アニメーション · "+ClipAsset.Name));
                }
                if(FbxUpdate!=null&&(Clip==null||!Mesh.HasSkin||!Imported.Children.Any(Asset=>Asset.Kind=="ボーン")||
                    !Imported.Children.Any(Asset=>Asset.Kind=="マテリアル")||
                    !Imported.Children.Any(Asset=>Asset.Kind=="画像"&&Asset.PreviewImage!=null))){
                    throw new InvalidDataException("FBX の検証用メッシュ、ボーン、クリップ、マテリアルまたは画像がありません。");
                }
                if(Clip!=null){
                    if(await RowPreview(Clip)is not Viewbox{Child:Canvas RowRig}){throw new InvalidDataException("一覧の骨格画像がありません。");}
                    var RowFace=RowRig.Children.OfType<Microsoft.UI.Xaml.Shapes.Polygon>().First();
                    var RowInitial=RowFace.Points.ToArray();
                    for(var Attempt=0;Attempt<20&&RowInitial.SequenceEqual(RowFace.Points);Attempt++){await Task.Delay(50);}
                    if(RowInitial.SequenceEqual(RowFace.Points)){throw new InvalidDataException("一覧でアニメーションのメッシュ頂点が動きません。");}
                    if(Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_DEFORMATION")=="1"){
                        double[]Edges()=>Enumerable.Range(0,3).Select(Index=>{
                            var A=RowFace.Points[Index];var B=RowFace.Points[(Index+1)%3];
                            return Math.Sqrt((A.X-B.X)*(A.X-B.X)+(A.Y-B.Y)*(A.Y-B.Y));
                        }).ToArray();
                        var InitialEdges=Edges();
                        var Delta=0d;
                        for(var Attempt=0;Attempt<20&&Delta<.05;Attempt++){
                            await Task.Delay(50);
                            Delta=InitialEdges.Zip(Edges(),(A,B)=>Math.Abs(A-B)).Max();
                        }
                        if(Delta<.05){throw new InvalidDataException("2 ボーンのメッシュが変形しません。");}
                        Console.WriteLine($"2 ボーンを持つ三角形の辺長が {Delta:F3} px 変化しました。");
                    }
                    var Motion=Find<CheckBox>("Motion");
                    Motion.IsChecked=false;
                    var Paused=RowFace.Points.ToArray();
                    await Task.Delay(220);
                    if(!Paused.SequenceEqual(RowFace.Points)){throw new InvalidDataException("動きをオフにしても一覧で再生が続きます。");}
                    Motion.IsChecked=true;
                    Click(Clip);
                    for(var Attempt=0;Attempt<100&&Thumbnail.Content==null;Attempt++){await Task.Delay(50);}
                    if(Thumbnail.Content is not Canvas Rig||Rig.Children.OfType<Microsoft.UI.Xaml.Shapes.Polygon>().FirstOrDefault()is not{}Face){
                        throw new InvalidDataException("アニメーションのメッシュプレビューがありません。");
                    }
                    var Initial=Face.Points.ToArray();
                    for(var Attempt=0;Attempt<20&&Initial.SequenceEqual(Face.Points);Attempt++){await Task.Delay(50);}
                    if(Initial.SequenceEqual(Face.Points)){throw new InvalidDataException("クリップの再生でメッシュが動きません。");}
                }
                if(Imported.Children.FirstOrDefault(Asset=>Asset.Kind=="画像"&&Asset.PreviewImage!=null)is{}ImageAsset){
                    var ImageRow=Items.Children.OfType<Button>().Single(Button=>Named(Button,ImageAsset.Kind+" · "+ImageAsset.Name));
                    if(await RowPreview(ImageRow)is not Image{Source:not null}){throw new InvalidDataException("一覧に取り込んだ画像が表示されません。");}
                }
                StackPanel 選んだ値;
                if(Mesh.BlenderObject==null){
                    選んだ値=Items;
                }else{
                    選んだ値=Rows;
                }
                var MeshRow=選んだ値.Children.OfType<Button>().Single(Button=>Named(Button,Label));
                if(await RowPreview(MeshRow)is not Viewbox{Child:Canvas{Children.Count:>0}}){throw new InvalidDataException("一覧のメッシュ形状がありません。");}
                Click(MeshRow);
                await Task.Yield();
                var Detail=Find<TextBlock>("AssetDetail");
                if(!Detail.Text.Contains("ID:")||!Find<Button>("AssetPreviewButton").IsEnabled){throw new InvalidDataException("アセットを選択できません。");}
                for(var Attempt=0;Attempt<100&&Thumbnail.Content==null;Attempt++){await Task.Delay(50);}
                if(Thumbnail.Content is not Canvas{Children.Count:>0}||Tree.Spacing!=2||Rows.Spacing!=2){
                    throw new InvalidDataException("実メッシュのサムネイルまたは 2 px の間隔を確認できません。");
                }
                Click(Find<Button>("AssetPlaceButton"));
                await Task.Yield();
                Click(Find<Button>("SaveButton"));
                await Task.Yield();
                var Saved=Workspace.Read(Game,Scene.Path);
                var Added=SceneEditing.Outline(Saved).Single(Node=>!Previous.Contains(Node.Id));
                var PathName=SceneEditing.Inspect(Saved,Added.Id)["components"]![1]!["members"]!["AssetPath"]!.GetValue<string>();
                if(Added.Name!=Mesh.Name||PathName!=Mesh.AssetPath||!File.Exists(Path.Combine(Workspace.GameDirectory(Game),PathName))){
                    throw new InvalidDataException("メッシュの配置を保存できません。");
                }
                if(Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_MATERIAL")is{Length:>0}MaterialName){
                    var Material=Imported.Children.Single(Asset=>Asset.Kind=="マテリアル"&&Asset.Name==MaterialName);
                    var MaterialLabel=Material.Kind+" · "+Material.Name;
                    async Task<string>ApplyMaterial(string Label){
                        var CurrentSource=Tree.Children.OfType<Expander>().Single();
                        CurrentSource.IsExpanded=true;
                        var Row=((StackPanel)CurrentSource.Content).Children.OfType<Button>().Single(Button=>Named(Button,Label));
                        Click(Row);
                        await Task.Yield();
                        Click(Find<Button>("AssetApplyButton"));
                        await Task.Yield();
                        Click(Find<Button>("SaveButton"));
                        await Task.Yield();
                        return SceneEditing.Inspect(Workspace.Read(Game,Scene.Path),Added.Id)["components"]![1]!["members"]!["AssetPath"]!.GetValue<string>();
                    }
                    var Applied=await ApplyMaterial(MaterialLabel);
                    if(Applied==PathName){throw new InvalidDataException("マテリアルを適用できません。 "+Find<TextBlock>("Status").Text);}
                    var Bytes=File.ReadAllBytes(Path.Combine(Workspace.GameDirectory(Game),Applied));
                    var JsonLength=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(12,4));
                    var Model=JsonNode.Parse(Bytes.AsSpan(20,JsonLength))!;
                    if((int?)Model["meshes"]![0]!["primitives"]![0]!["material"]!=Material.SourceIndex){
                        throw new InvalidDataException("保存先の GLB に選択したマテリアルが適用されていません。");
                    }
                    var Reapplied=await ApplyMaterial(MaterialLabel);
                    if(Reapplied!=Applied){throw new InvalidDataException("同じマテリアルを再適用すると参照が変わりました。 "+Applied+" → "+Reapplied);}
                    var Other=Imported.Children.First(Asset=>Asset.Kind==Material.Kind&&Asset.Id!=Material.Id);
                    if(await ApplyMaterial(Other.Kind+" · "+Other.Name)==Applied||await ApplyMaterial(MaterialLabel)!=Applied){
                        throw new InvalidDataException("別のマテリアルから切り替え直すと参照が変わりました。");
                    }
                    Console.WriteLine("同じ Entity にマテリアルを適用し、保存と再適用で参照を確認しました。 "+Applied);
                    if(Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_MATERIAL_UPDATE")is{Length:>0}Update){
                        var BeforeUpdate=Workspace.Read(Game,Scene.Path);
                        var Temporary=Imported.Path+".tmp";
                        File.Copy(Update,Temporary);
                        File.Move(Temporary,Imported.Path,overwrite:true);
                        using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        ImportedAsset Updated;
                        while(true){
                            var SourceInfo=Workspace.ImportedAssets(Game).SingleOrDefault(Item=>Item.Id==Imported.Id);
                            var Entry=SourceInfo?.Children.SingleOrDefault(Item=>Item.Id==Material.Id);
                            if(Entry!=null&&Entry.SourceIndex!=Material.SourceIndex){Updated=Entry;break;}
                            await Task.Delay(100,Timeout.Token);
                        }
                        var UpdatedBytes=File.ReadAllBytes(Path.Combine(Workspace.GameDirectory(Game),Applied));
                        var Length=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(UpdatedBytes.AsSpan(12,4));
                        var UpdatedModel=JsonNode.Parse(UpdatedBytes.AsSpan(20,Length))!;
                        var Primitive=UpdatedModel["meshes"]![0]!["primitives"]![0]!;
                        var Color=UpdatedModel["materials"]![Updated.SourceIndex]?["emissiveFactor"]as JsonArray;
                        if((int?)Primitive["material"]!=Updated.SourceIndex||Color==null||!Color.Select(Channel=>(int)Channel!).SequenceEqual([0,0,1])||
                            Workspace.Read(Game,Scene.Path)!=BeforeUpdate){
                            throw new InvalidDataException("元材質を再取り込みした後、同じ GLB 参照で内容が更新されません。");
                        }
                        Console.WriteLine("元材質の色と並び順を変更し、シーンと GLB の参照先を保ったまま材質が更新されました。 "+Applied);
                    }
                }
                if(FbxUpdate!=null){
                    Click(Clip!);
                    Click(Find<Button>("AssetApplyButton"));
                    ContentDialog?Assignment=null;
                    for(var Attempt=0;Attempt<100&&Assignment==null;Attempt++){
                        await Task.Delay(50);
                        Assignment=VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                            .SelectMany(Popup=>AssetPopupDescendants(Popup.Child)).OfType<ContentDialog>()
                            .FirstOrDefault(Dialog=>Equals(Dialog.Title,ClipAsset!.Name+" を割り当て"));
                    }
                    if(Assignment?.Content is not ComboBox MotionChoice){
                        throw new InvalidDataException("アニメーションの割り当て先を選ぶ画面が開きません。");
                    }
                    MotionChoice.SelectedIndex=Array.FindIndex(ComponentForms.LocomotionSlots.ToArray(),Slot=>Slot.Member=="WalkLeft");
                    Click(AssetPopupDescendants(Assignment).OfType<Button>().Single(Button=>Equals(Button.Content,"割り当て")));
                    for(var Attempt=0;Attempt<100&&VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot)
                        .SelectMany(Popup=>AssetPopupDescendants(Popup.Child)).Contains(Assignment);Attempt++){await Task.Delay(50);}
                    Click(Find<Button>("SaveButton"));
                    await Task.Yield();
                    Saved=Workspace.Read(Game,Scene.Path);
                    var Components=SceneEditing.Inspect(Saved,Added.Id)["components"]!.AsArray();
                    var Locomotion=Components.Single(Component=>(string?)Component?["type"]==
                        "AIGameEngine.Runtime.Animation.Locomotion");
                    if((string?)Locomotion?["members"]?["Idle"]!=PathName+":"+ClipAsset!.Name||
                        (string?)Locomotion?["members"]?["WalkLeft"]!=PathName+":"+ClipAsset.Name){
                        throw new InvalidDataException("FBX のクリップを配置済みの骨格に割り当てられません。");
                    }
                    var MeshFile=Path.Combine(Workspace.GameDirectory(Game),PathName);
                    var Before=File.ReadAllBytes(MeshFile);
                    var MetadataPath=MeshFile+".meta";
                    var CanonicalMetadata=File.ReadAllText(MetadataPath);
                    var LegacyMetadata=JsonNode.Parse(CanonicalMetadata)!.AsObject();
                    if(!LegacyMetadata.Remove("options")){
                        throw new InvalidDataException("新規取り込みの SDK メタデータに options がありません。");
                    }
                    // 旧 Studio で取り込んだプロジェクトも同じ元ファイル更新で修復する。
                    File.WriteAllText(MetadataPath,LegacyMetadata.ToJsonString());
                    var Temporary=Imported.Path+".tmp";
                    File.Copy(FbxUpdate,Temporary);
                    File.Move(Temporary,Imported.Path,overwrite:true);
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    while(true){
                        Timeout.Token.ThrowIfCancellationRequested();
                        var CurrentHeader=Tree.Children.OfType<Expander>().SingleOrDefault()?.Header;
                        byte[]Current;
                        if(File.Exists(MeshFile)){
                            Current=File.ReadAllBytes(MeshFile);
                        }else{
                            Current=[];
                        }
                        if(Current.Length>0&&!Current.SequenceEqual(Before)&&
                            Equals(CurrentHeader,Path.GetFileName(Imported.Path)+" · 最新")){break;}
                        await Task.Delay(100,Timeout.Token);
                    }
                    var Refreshed=Workspace.ImportedAssets(Game).Single(Source=>Source.Id==Imported.Id);
                    if(!Refreshed.Children.Any(Asset=>Asset.Id==Mesh.Id&&Asset.AssetPath==PathName)||
                        !Refreshed.Children.Any(Asset=>Asset.Id==ClipAsset.Id&&Asset.Name==ClipAsset.Name)||
                        File.ReadAllText(MetadataPath)!=CanonicalMetadata||
                        Workspace.Read(Game,Scene.Path).Text!=Saved.Text){
                        throw new InvalidDataException("FBX の再取り込み後に参照または SDK 用メタデータが一致しません。");
                    }
                    Console.WriteLine($"FBX: 骨格付きメッシュ・画像・アニメーションのプレビュー、クリップ割り当て、再取り込み後の参照維持を確認 · {ClipAsset.Name}");
                }
                if(Environment.GetEnvironmentVariable("STUDIO_ASSET_SIMULATE_BLENDER_EDIT")=="1"){
                    var MeshFile=Path.Combine(Workspace.GameDirectory(Game),PathName);
                    var Before=File.ReadAllBytes(MeshFile);
                    var FromEntity=Find<Button>("EntityBlenderButton");
                    if(!FromEntity.IsEnabled||FromEntity.Visibility!=Visibility.Visible){
                        throw new InvalidDataException("配置した Entity から元の Blender オブジェクトを開けません。");
                    }
                    Click(FromEntity);
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    while(true){
                        Timeout.Token.ThrowIfCancellationRequested();
                        if(File.Exists(MeshFile)&&!File.ReadAllBytes(MeshFile).SequenceEqual(Before)&&
                            FromEntity.IsEnabled){break;}
                        await Task.Delay(150,Timeout.Token);
                    }
                    if((string?)SceneEditing.Inspect(Workspace.Read(Game,Scene.Path),Added.Id)["components"]![1]!["members"]!["AssetPath"]!=PathName){
                        throw new InvalidDataException("Blender 保存後に配置済みの参照が変わりました。");
                    }
                    Console.WriteLine("Entity の Blender 編集ボタン → 選択オブジェクトの保存 → 自動再取り込みを確認しました。");
                }
                Console.WriteLine($"Uno Studio: 一覧プレビュー、子項目の選択、Entity 作成、保存と再読込を確認 · {Added.Name} · {PathName}");
                if(Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_RUN")=="1"){
                    var Report=Environment.GetEnvironmentVariable("CGE_AUTOMATION_REPORT")??throw new InvalidOperationException("ゲームの観測先が指定されていません。");
                    Click(Find<Button>("RunGameButton"));
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
                    await Task.Yield();
                    while(!Page.IsEnabled){await Task.Delay(100,Timeout.Token);}
                    if(Find<TextBlock>("Status").Text!="Windows ゲームを起動しました"){
                        throw new InvalidDataException("保存したシーンを実行できません。 "+Find<TextBox>("Inspector").Text);
                    }
                    while(!File.Exists(Report)){await Task.Delay(100,Timeout.Token);}
                    Console.WriteLine("マテリアルの確認用シーンを Studio の実行ボタンから起動しました。");
                }
                if(Environment.GetEnvironmentVariable("STUDIO_ASSET_PROBE_FAB")=="1"){
                    await VerifyFabSocket(Page,Workspace,Game,Imported.Path);
                }
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private static async Task VerifyFabSocket(StudioPage Page,GameWorkspace Workspace,string Game,string Source){
        using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var PortPicker=new TcpListener(IPAddress.Loopback,0);
        PortPicker.Start();
        var Port=((IPEndPoint)PortPicker.LocalEndpoint).Port;
        PortPicker.Stop();
        var Sent=Path.Combine(Path.GetDirectoryName(Source)!,"Fab socket "+Guid.NewGuid().ToString("N")+Path.GetExtension(Source));
        File.Copy(Source,Sent);
        try{
            Click((Button)Page.FindName("FabButton"));
            (await WaitFor<NumberBox>(_=>true)).Value=Port;
            Click(await WaitFor<Button>(Button=>Equals(Button.Content,"受信を開始")));
            await WaitFor<Button>(Button=>Equals(Button.Content,"受信を中止"));
            using(var Discovery=new TcpClient()){
                await Discovery.ConnectAsync(IPAddress.Loopback,Port,Timeout.Token);
                var Stream=Discovery.GetStream();
                await Stream.WriteAsync("pi"u8.ToArray(),Timeout.Token);
                await Stream.WriteAsync("ng"u8.ToArray(),Timeout.Token);
                var Expected="{'plugin_version': '1.0.0'}"u8.ToArray();
                var Reply=new byte[Expected.Length];
                await Stream.ReadExactlyAsync(Reply,Timeout.Token);
                if(!Reply.SequenceEqual(Expected)){throw new InvalidDataException("Fab の接続確認への応答が一致しません。");}
            }
            using(var Client=new TcpClient()){
                await Client.ConnectAsync(IPAddress.Loopback,Port,Timeout.Token);
                await Client.GetStream().WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new[]{new{meshes=new[]{new{path=Sent}}}}),Timeout.Token);
            }
            var Choices=await WaitFor<ListView>(List=>List.Items.Contains(Sent));
            if(Workspace.ImportedAssets(Game).Any(Item=>Item.Path==Sent)){throw new InvalidDataException("確認前に Fab のアセットが登録されました。");}
            Choices.SelectedItem=Sent;
            Click(await WaitFor<Button>(Button=>Equals(Button.Content,"取り込む")&&Button.IsEnabled));
            while(!Workspace.ImportedAssets(Game).Any(Item=>Item.Path==Sent&&Item.Children.Any(Child=>Child.AssetPath!=null))){
                await Task.Delay(75,Timeout.Token);
            }
            Console.WriteLine("Fab の Studio ダイアログで接続確認、TCP 受信、ファイル選択、アセットの登録を確認しました。");
        }finally{File.Delete(Sent);}
        async Task<T>WaitFor<T>(Func<T,bool>Match)where T:DependencyObject{
            while(true){
                var MatchInPopup=VisualTreeHelper.GetOpenPopupsForXamlRoot(Page.XamlRoot).SelectMany(Popup=>Descendants(Popup.Child)).OfType<T>().FirstOrDefault(Match);
                if(MatchInPopup!=null){return MatchInPopup;}
                await Task.Delay(75,Timeout.Token);
            }
        }
        static IEnumerable<DependencyObject>Descendants(DependencyObject?Element){
            if(Element==null){yield break;}
            yield return Element;
            for(int Index=0;Index<VisualTreeHelper.GetChildrenCount(Element);Index++){
                foreach(var Child in Descendants(VisualTreeHelper.GetChild(Element,Index))){yield return Child;}
            }
        }
        static void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
    }
}
