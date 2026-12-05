using System.Reflection;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace AIGameEngine.Studio.Probe;
internal sealed partial class StarterAssetsProbe{
    private static async Task VerifyBlender(StudioPage Page,WorkspaceOptions Options,string Game,string SourcePath){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        using var Timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var Workspace=Options.Open();
        var Scene=Workspace.TemplateStartupScene("FirstPerson");
        var Initial=Workspace.Read(Game,Scene);
        var Tree=Find<StackPanel>("AssetTree");
        var Status=Find<TextBlock>("Status");
        var SceneNotice=Find<TextBlock>("SceneNotice");
        var Detail=Find<TextBlock>("AssetDetail");
        var Place=Find<Button>("AssetPlaceButton");
        Find<CheckBox>("Audio").IsChecked=false;
        ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("AssetLibraryToggle"))).Toggle();
        var SourceName=Path.GetFileName(SourcePath);
        Button?SourceRow()=>Tree.Children.OfType<StackPanel>().SelectMany(Group=>Group.Children.OfType<Button>())
            .FirstOrDefault(Button=>AutomationProperties.GetName(Button)==SourceName);
        await WaitUntil(()=>SourceRow()!=null);
        Click(SourceRow()!);
        Expander?ImportedGroup()=>Tree.Children.OfType<Expander>().FirstOrDefault(Group=>
            Group.Header?.ToString()?.StartsWith(SourceName+" · 最新",StringComparison.Ordinal)==true);
        await WaitUntil(()=>ImportedGroup()!=null);
        var Source=Workspace.ImportedAssets(Game).Single(Asset=>Asset.Path==SourcePath);
        var Sibling=Source.Children.Single(Asset=>Asset.BlenderObject?.Name=="Shared Base");
        var Selected=Source.Children.Single(Asset=>Asset.BlenderObject?.Name=="Shared Instance");
        var Group=((StackPanel)ImportedGroup()!.Content).Children.OfType<Expander>().Single();
        foreach(var Asset in new[]{Sibling,Selected}){
            var Row=((StackPanel)Group.Content).Children.OfType<Button>().Single(Button=>
                AutomationProperties.GetName(Button)==Asset.Name+" · "+Asset.BlenderObject!.Type);
            Click(Row);
            await WaitUntil(()=>Place.IsEnabled&&Detail.Text.Contains(Asset.Id,StringComparison.Ordinal));
            Click(Place);
            await Task.Yield();
        }
        Click(Find<Button>("SaveButton"));
        await WaitUntil(()=>Workspace.Read(Game,Scene).Revision!=Initial.Revision);
        var Before=Workspace.Read(Game,Scene);
        var ExistingIds=SceneEditing.Outline(Initial).Select(Node=>Node.Id).ToHashSet();
        var Added=SceneEditing.Outline(Before).Where(Node=>!ExistingIds.Contains(Node.Id)).ToArray();
        if(Added.Length!=2||!Added.Any(Node=>Node.Name==Selected.Name)||!Added.Any(Node=>Node.Name==Sibling.Name)){
            throw new InvalidDataException("Blender の比較対象を2つ配置できません。");
        }
        string ModelPath(ImportedAsset Asset)=>Path.Combine(Workspace.GameDirectory(Game),Asset.AssetPath!);
        var OldSelected=File.ReadAllBytes(ModelPath(Selected));
        var SelectedNode=Added.Single(Node=>Node.Name==Selected.Name).Id;
        var SiblingNode=Added.Single(Node=>Node.Name==Sibling.Name).Id;
        await WaitUntil(()=>SceneNotice.Text!="シーンを読み込み中…"&&Positions(SelectedNode).Length>0&&Positions(SiblingNode).Length>0);
        var OldGeometry=Positions(SelectedNode);
        var SiblingGeometry=Positions(SiblingNode);
        var Edit=Find<Button>("EntityBlenderButton");
        await WaitUntil(()=>Edit.IsEnabled&&Edit.Visibility==Visibility.Visible);
        Click(Edit);
        await WaitUntil(()=>File.Exists(SourcePath+".edit-proof")&&!File.ReadAllBytes(ModelPath(Selected)).SequenceEqual(OldSelected)&&
            ImportedGroup()!=null&&Positions(SelectedNode)is{Length:>0}Updated&&!Updated.SequenceEqual(OldGeometry));
        var After=Options.Open().Read(Game,Scene);
        var Current=Workspace.ImportedAssets(Game).Single(Asset=>Asset.Path==SourcePath);
        var Proof=File.ReadAllText(SourcePath+".edit-proof");
        if(After!=Before||!Positions(SiblingNode).SequenceEqual(SiblingGeometry)||
            Current.Id!=Source.Id||!Proof.Contains("id="+Selected.Id,StringComparison.Ordinal)||
            !Current.Children.Any(Asset=>Asset.Id==Selected.Id&&Asset.AssetPath==Selected.AssetPath)||
            !Current.Children.Any(Asset=>Asset.Id==Sibling.Id&&Asset.AssetPath==Sibling.AssetPath)){
            throw new InvalidDataException("Blender 保存後に配置、別オブジェクト、または素材 ID と参照が変わりました。");
        }
        Console.WriteLine("配置済みの Shared Instance を Blender で選択・変更・保存し、Studio のビューポートに渡す幾何の更新、両 Entity と素材 ID・配置・参照の維持、Shared Base の形状維持を確認しました。");
        Console.WriteLine(Proof);
        (float X,float Y,float Z)[]Positions(string Id){
            var Geometry=typeof(StudioPage).GetField("SceneGeometry",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(Page);
            if(Geometry==null){return[];}
            var Type=Geometry.GetType();
            var Nodes=(string[])Type.GetProperty("Nodes")!.GetValue(Geometry)!;
            var Points=(float[])Type.GetProperty("Vertices")!.GetValue(Geometry)!;
            var Stride=(int)Type.GetField("VertexStride",BindingFlags.Static|BindingFlags.NonPublic)!.GetRawConstantValue()!;
            var NodeIndex=Array.IndexOf(Nodes,Id);
            if(NodeIndex<0){return[];}
            var Result=new List<(float X,float Y,float Z)>();
            for(var Offset=0;Offset<Points.Length;Offset+=Stride){
                if(Points[Offset+6]==NodeIndex){Result.Add((Points[Offset],Points[Offset+1],Points[Offset+2]));}
            }
            Result.Sort();
            return Result.ToArray();
        }
        async Task WaitUntil(Func<bool>Ready){
            while(!Ready()){
                if(Timeout.IsCancellationRequested){throw new TimeoutException("Blender の操作を確認できません。 "+Status.Text+" "+SceneNotice.Text);}
                await Task.Delay(75);
            }
        }
    }
}
