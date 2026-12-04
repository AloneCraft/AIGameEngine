using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

internal sealed class SystemUsageProbe(WorkspaceOptions options,string source):Application {
    private const string Game="Inspector Probe";
    private Window? window;

    internal static string Prepare(WorkspaceOptions options,string? indexedBuild){
        var workspace=options.Open();
        workspace.Create(Game,"TopDown");
        if(indexedBuild==null){
            var build=workspace.Build(Game).GetAwaiter().GetResult();
            if(build.ExitCode!=0){throw new InvalidOperationException(build.Output);}
        }
        var dir=workspace.GameDirectory(Game);
        var scene=Path.Combine(dir,"Scenes","Lvl_TopDown.json");
        var json=JsonNode.Parse(File.ReadAllText(scene))!;
        var components=new JsonArray();
        foreach(var type in new[]{"Entities.Transform","Runtime.Physics.DistanceJoint","Runtime.Physics.RigidBody","Probe.Marker"}){
            components.Add(new JsonObject{["type"]="CSharpGameEngine."+type,["members"]=new JsonObject()});
        }
        json["root"]!["components"]=components;
        JsonObject Node(string name,JsonArray values)=>new(){["id"]=Guid.NewGuid().ToString(),["name"]=name,["components"]=values,["children"]=new JsonArray()};
        JsonObject Component(string type)=>new(){["type"]="CSharpGameEngine."+type,["members"]=new JsonObject()};
        JsonObject Camera(string name)=>Node(name,[Component("Entities.Transform"),Component("Runtime.Character.OrbitCamera")]);
        var parent=Node("View parent",[Component("Runtime.Character.ViewAngles")]);
        parent["children"]=new JsonArray(Camera("Camera with parent view"));
        var reordered=Node("Reordered",new JsonArray(components.Reverse().Select(c=>c!.DeepClone()).ToArray()));
        json["root"]!["children"]=new JsonArray(reordered,parent,Camera("Camera missing parent view"));
        File.WriteAllText(scene,json.ToJsonString());
        var indexDir=Directory.CreateDirectory(Path.Combine(dir,".cge","inspector")).FullName;
        var indexFile=indexedBuild??Path.Combine(indexDir,"Windows.index");
        var index=XElement.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(indexFile).Substring(2))));
        var joint=index.Elements("method").Single(m=>(string?)m.Attribute("owner")=="CSharpGameEngine.Runtime.Physics.PhysicsDistanceJointSync");
        var copy=Path.Combine(indexDir,"PhysicsSystems.cs");
        var original=(string)joint.Attribute("file")!;
        File.WriteAllText(copy,"// moved declaration"+Environment.NewLine+File.ReadAllText(original));
        foreach(var method in index.Elements("method").Where(m=>(string?)m.Attribute("file")==original)){method.SetAttributeValue("file",copy);}
        File.WriteAllText(Path.Combine(indexDir,"Windows.index"),"//"+Convert.ToBase64String(Encoding.UTF8.GetBytes(index.ToString())));
        return copy;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var page=new StudioPage(options,Game);
        this.window=new Window{Content=page};
        page.Loaded+=async (_,_)=>{
            try{await Check(page);}
            catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
            finally{page.Stop();this.Exit();}
        };
        this.window.Activate();
    }

    private async Task Check(StudioPage page){
        T Find<T>(string name) where T:FrameworkElement=>(T)page.FindName(name);
        Find<ListView>("Files").SelectedItem="Scenes/Lvl_TopDown.json";
        await Task.Yield();
        var nodes=Find<ListView>("Nodes");
        var root=nodes.Items.OfType<Grid>().Single(r=>((SceneEntry)r.Tag).Parent==null);
        nodes.SelectedItem=null;
        nodes.SelectedItem=root;
        var cards=Find<StackPanel>("ComponentCards");
        Expander Usage(string type){
            var card=cards.Children.OfType<Expander>().Single(c=>Equals(c.Header,type));
            card.IsExpanded=true;
            return ((StackPanel)card.Content).Children.OfType<Expander>().Last();
        }
        var joint=Usage("DistanceJoint");
        if(joint.IsExpanded){throw new Exception("Usage should start collapsed");}
        joint.IsExpanded=true;
        var body=(StackPanel)joint.Content;
        if(!body.Children.OfType<TextBlock>().Any(t=>t.Text.Contains("Joint")&&t.Text.Contains("読み取り"))){throw new Exception("Missing argument");}
        var link=body.Children.OfType<HyperlinkButton>().Single();
        await Open();
        var dialog=await Dialog();
        var lines=(ListView)dialog.Content;
        var selected=lines.Items.OfType<TextBlock>().Single().Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>().Single(r=>r.FontWeight.Weight==Microsoft.UI.Text.FontWeights.Bold.Weight);
        if(selected.Text!="Joint" || !Equals(lines.Items[0],"// moved declaration")){throw new Exception("Wrong declaration or argument highlight");}
        dialog.Hide();
        await Task.Delay(250);
        if(nodes.SelectedItem!=root || !joint.IsExpanded || link.FocusState==FocusState.Unfocused){throw new Exception("Lost selection");}
        var transform=(StackPanel)Usage("Transform").Content;
        var args=transform.Children.OfType<TextBlock>().Select(t=>t.Text).ToArray();
        if(!args.Any(t=>t.Contains("Body") && t.Contains("読み取り")) || !args.Any(t=>t.Contains("Transform") && t.Contains("読み書き可能"))){
            throw new Exception("Per-method argument names or access lost");
        }
        var bodyLinks=transform.Children.OfType<HyperlinkButton>().Where(b=>
            ToolTipService.GetToolTip(b)?.ToString()?.Contains("PhysicsBodySync.Update")==true).ToArray();
        if(bodyLinks.Length!=2){throw new Exception("PhysicsBodySync overloads missing");}
        foreach(var bodyLink in bodyLinks){
            ((IInvokeProvider)new HyperlinkButtonAutomationPeer(bodyLink)).Invoke();
            var overload=await Dialog();
            var highlighted=((ListView)overload.Content).Items.OfType<TextBlock>().Single();
            var declaration=string.Concat(highlighted.Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>().Select(r=>r.Text));
            if(declaration.Contains("ref RigidBody")!=ToolTipService.GetToolTip(bodyLink)!.ToString()!.Contains("ref RigidBody")){
                throw new Exception("Wrong overload");
            }
            overload.Hide();
            await Task.Delay(250);
        }
        File.WriteAllText(source,File.ReadAllText(source).Replace("in DistanceJoint Joint","in DistanceJoint Other"));
        await Open();
        dialog=await Dialog();
        if(!Equals(dialog.Content,"宣言位置を特定できません")){throw new Exception("Changed signature jumped to another method");}
        dialog.Hide();
        await Task.Delay(250);
        File.Delete(source);
        await Open();
        dialog=await Dialog();
        if(!Equals(dialog.Content,"ソースを取得できません")){throw new Exception("Missing source misreported");}
        dialog.Hide();
        await Task.Delay(250);
        if(!((StackPanel)Usage("RigidBody").Content).Children.OfType<TextBlock>().Any(t=>t.Text.Contains("不足")&&t.Text.Contains("Collider"))){throw new Exception("Missing Collider not reported");}
        if(!((StackPanel)Usage("Marker").Content).Children.OfType<TextBlock>().Any(t=>t.Text.Contains("直接引数"))){throw new Exception("Empty index lookup");}
        ((IInvokeProvider)new ButtonAutomationPeer(Find<Button>("AddBoxColliderButton"))).Invoke();
        await Task.Yield();
        if(((StackPanel)Usage("RigidBody").Content).Children.OfType<TextBlock>().Any(t=>t.Text.Contains("不足")&&t.Text.Contains("Collider"))){throw new Exception("Collider still missing");}
        void Select(string name)=>nodes.SelectedItem=nodes.Items.OfType<Grid>().Single(r=>((SceneEntry)r.Tag).Name==name);
        Select("Reordered");
        var reorderedBody=(StackPanel)Usage("Transform").Content;
        if(!reorderedBody.Children.OfType<TextBlock>().Select(t=>t.Text).Where(s=>s.StartsWith("引数名")).SequenceEqual(args.Where(s=>s.StartsWith("引数名")))){throw new Exception("Component order changed system arguments or eligibility");}
        Select("Camera with parent view");
        if(!((StackPanel)Usage("OrbitCamera").Content).Children.OfType<TextBlock>().Any(t=>t.Text=="構成一致")){throw new Exception("Parent component or runtime companion missing");}
        Select("Camera missing parent view");
        if(!((StackPanel)Usage("OrbitCamera").Content).Children.OfType<TextBlock>().Any(t=>t.Text.Contains("親の ViewAngles"))){throw new Exception("Missing parent requirement lost");}
        Select("Reordered");
        Find<ComboBox>("BuildTarget").SelectedIndex=1;
        if(!((StackPanel)Usage("RigidBody").Content).Children.OfType<TextBlock>().Any(t=>t.Text.Contains("取得できません"))){throw new Exception("Missing target index misreported");}
        Find<ComboBox>("BuildTarget").SelectedIndex=0;
        var indexPath=Path.Combine(Path.GetDirectoryName(source)!,"Windows.index");
        var bytes=File.ReadAllBytes(indexPath);
        File.Delete(indexPath);
        await WaitForIndex(false);
        await File.WriteAllBytesAsync(indexPath,bytes);
        await WaitForIndex(true);
        Console.WriteLine("System usage, overloads, source navigation, entity order, parents, configuration and index replacement verified.");

        async Task WaitForIndex(bool available){
            for(var i=0;i<50;i++){
                var content=(StackPanel)Usage("RigidBody").Content;
                if(content.Children.OfType<HyperlinkButton>().Any()==available){return;}
                await Task.Delay(100);
            }
            throw new Exception("Index replacement did not update the selected card");
        }

        async Task Open(){
            ((IInvokeProvider)new HyperlinkButtonAutomationPeer(link)).Invoke();
            await Task.Yield();
        }
        async Task<ContentDialog> Dialog(){
            for(var i=0;i<100;i++){
                foreach(var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot)){
                    if(Descendants(popup.Child).OfType<ContentDialog>().FirstOrDefault() is {} dialog){await Task.Delay(100);return dialog;}
                }
                await Task.Delay(50);
            }
            throw new Exception("Source dialog did not open");
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node){
        yield return node;
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
            foreach(var child in Descendants(VisualTreeHelper.GetChild(node,i))){yield return child;}
        }
    }
}
