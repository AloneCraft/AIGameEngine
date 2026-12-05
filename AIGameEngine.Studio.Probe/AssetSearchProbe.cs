using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace AIGameEngine.Studio.Probe;
internal sealed class AssetSearchProbe(WorkspaceOptions Options,string Output):Application{
    private const string Game="FirstPerson Search";
    private const string FileName="Level marker for the checkpoint entrance.gltf";
    private const string MeshName="Shared checkpoint marker";
    private Window?Window;
    internal static void Prepare(WorkspaceOptions Options,string Output){
        var Workspace=Options.Open();
        Workspace.Create(Game,"FirstPerson");
        foreach(var Area in new[]{"North","South"}){
            var Folder=Directory.CreateDirectory(Path.Combine(Output,Area,"Models")).FullName;
            var Source=Path.Combine(Folder,FileName);
            float 選んだ値;
            if(Area=="North"){
                選んだ値=1;
            }else{
                選んだ値=2;
            }
            AssetReimportProbe.WriteTriangle(Source,選んだ値,false,MeshName);
            Workspace.ImportAssetAsync(Game,Source,default).GetAwaiter().GetResult();
        }
    }
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options,Game);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{
                T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
                void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
                Find<CheckBox>("Audio").IsChecked=false;
                ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("AssetLibraryToggle"))).Toggle();
                var Search=Find<TextBox>("FileSearch");
                var Tree=Find<StackPanel>("AssetTree");
                var Errors=new List<string>();
                foreach(var FontIndex in new[]{0,3}){
                    Find<ComboBox>("ContentFontSize").SelectedIndex=FontIndex;
                    Search.Text=MeshName;
                    await Task.Yield();
                    Page.UpdateLayout();
                    var Groups=Tree.Children.OfType<Expander>().ToArray();
                    var Headers=Groups.Select(Group=>Group.Header?.ToString()).ToArray();
                    Console.WriteLine($"fontIndex={FontIndex} sourceHeaders=[{string.Join(", ",Headers)}]");
                    if(Groups.Length!=2||Headers.Distinct().Count()!=2){Errors.Add("同名の親見出しを区別できません。");}
                    if(Tree.Spacing!=2){Errors.Add("素材一覧の行間が変わりました。");}
                    foreach(var Group in Groups){
                        var Rows=(StackPanel)Group.Content;
                        if(Rows.Spacing!=2){Errors.Add("子素材の行間が変わりました。");}
                        var Mesh=Rows.Children.OfType<Button>().Single(Item=>AutomationProperties.GetName(Item).EndsWith(MeshName,StringComparison.Ordinal));
                        int ExpectedSize;
                        if(FontIndex==0){
                            ExpectedSize=12;
                        }else{
                            ExpectedSize=22;
                        }
                        if(Group.FontSize!=ExpectedSize||Mesh.FontSize!=ExpectedSize||!Mesh.Padding.Equals(new Thickness(1))){
                            Errors.Add("素材見出し・子メッシュの文字サイズまたは内側の余白が設定と異なります。");
                        }
                        Click(Mesh);
                        await Task.Yield();
                        var SourcePath=ToolTipService.GetToolTip(Group)as string;
                        if(SourcePath==null||!Find<TextBlock>("AssetDetail").Text.Contains(SourcePath,StringComparison.Ordinal)){
                            Errors.Add("選択前と選択後の元ファイルを照合できません。");
                        }
                    }
                    Search.Text="___no_asset_matches_here___";
                    await Task.Yield();
                    var HasMessage=Tree.Children.OfType<TextBlock>().Any(Item=>Item.Text.Contains("一致",StringComparison.Ordinal));
                    var Clear=Tree.Children.OfType<Button>().SingleOrDefault(Item=>Equals(Item.Content,"検索を解除"));
                    Console.WriteLine($"emptyResultMessage={HasMessage} clearAction={Clear!=null}");
                    if(!HasMessage||Clear==null){Errors.Add("検索結果0件の表示または解除操作がありません。");Search.Text="";}else{Click(Clear);}
                    await Task.Yield();
                    if(Search.Text.Length!=0||Tree.Children.OfType<Expander>().Count()!=2){Errors.Add("検索解除後に元の一覧へ戻れません。");}
                }
                var Workspace=Options.Open();
                var GroupToReload=Tree.Children.OfType<Expander>().First();
                var Reload=((StackPanel)GroupToReload.Content).Children.OfType<Button>().Single(Item=>Equals(Item.Content,"元ファイルから再取り込み"));
                var PathName=(string)Reload.Tag;
                var BeforeSources=Workspace.ImportedAssets(Game);
                var Source=BeforeSources.Single(Item=>Item.Path==PathName);
                var Child=Source.Children.Single(Item=>Item.Name==MeshName);
                var MeshFile=Path.Combine(Workspace.GameDirectory(Game),Child.AssetPath!);
                var Converted=File.ReadAllBytes(MeshFile);
                var Bin=Path.Combine(Path.GetDirectoryName(PathName)!,"triangle.bin");
                var Bytes=File.ReadAllBytes(Bin);
                File.Delete(Bin);
                try{
                    Click(Reload);
                    await Wait(()=>GroupToReload.Header?.ToString()?.Contains("失敗")==true&&Find<TextBlock>("Status").Text.Contains("triangle.bin"));
                    var Status=Find<TextBlock>("Status").Text;
                    var Preserved=Converted.SequenceEqual(File.ReadAllBytes(MeshFile));
                    if(!Status.Contains(FileName)||!Preserved){
                        Errors.Add("失敗した元ファイルを特定できないか、前回のメッシュが失われました。");
                    }
                    Console.WriteLine($"reimportFailure source={FileName} dependency=triangle.bin previousMeshPreserved={Preserved}");
                }finally{File.WriteAllBytes(Bin,Bytes);}
                Click(Reload);
                await Wait(()=>Tree.Children.OfType<Expander>().Any(Item=>Item.Header?.ToString()?.Contains("最新")==true));
                var AfterSources=Workspace.ImportedAssets(Game);
                if(!BeforeSources.Select(Item=>(Item.Path,Item.Id)).SequenceEqual(AfterSources.Select(Item=>(Item.Path,Item.Id)))||
                    AfterSources.Single(Item=>Item.Path==PathName).Children.Single(Item=>Item.Name==MeshName)!=Child){
                    Errors.Add("再試行で元ファイルまたは子メッシュの参照が変わりました。");
                }
                if(Errors.Count>0){throw new InvalidDataException(string.Join(Environment.NewLine,Errors.Distinct()));}
                Console.WriteLine("同名素材の選択、検索0件からの復帰、依存ファイルを戻した後の再取り込みが成功しました。 "+Output);
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
    private static async Task Wait(Func<bool>Ready){
        using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while(!Ready()){await Task.Delay(60,Timeout.Token);}
    }
}
