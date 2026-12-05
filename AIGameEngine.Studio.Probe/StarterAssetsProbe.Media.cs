using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
namespace AIGameEngine.Studio.Probe;
internal sealed partial class StarterAssetsProbe{
    private static async Task VerifyMedia(StudioPage Page,WorkspaceOptions Options,string Game){
        T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
        void Click(Button Button)=>((IInvokeProvider)new ButtonAutomationPeer(Button)).Invoke();
        using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var Workspace=Options.Open();
        var Level=Workspace.TemplateStartupScene("FirstPerson");
        const string Character="Scenes/FirstPersonCharacter.json";
        var Tree=Find<StackPanel>("AssetTree");
        var Status=Find<TextBlock>("Status");
        var Code=Find<ListView>("Files");
        Find<CheckBox>("Audio").IsChecked=false;
        Find<CheckBox>("Motion").IsChecked=true;
        ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("AssetLibraryToggle"))).Toggle();
        const string Wave="Checkpoint-Lv2.wav";
        var Audio=await Import(Wave);
        var Sound=Audio.Children.Single(Asset=>Asset.Kind==ImportedAsset.AudioKind);
        Click(ChildRow(Wave,Sound));
        await WaitUntil(()=>Find<Button>("AssetPreviewButton").IsEnabled);
        Click(Find<Button>("AssetPreviewButton"));
        await WaitUntil(()=>Status.Text.Contains("を試聴しています",StringComparison.Ordinal));
        var Marker=SceneEditing.Outline(Workspace.Read(Game,Level)).Single(Node=>Node.Name=="Checkpoint A");
        await SelectNode(Marker.Id,"Checkpoint");
        TextField("Checkpoint","SoundPath").Text=Sound.AssetPath!;
        Click(Find<Button>("SaveButton"));
        await WaitUntil(()=>Member(Workspace.Read(Game,Level),Marker.Id,"Checkpoint","SoundPath")==Sound.AssetPath);
        Console.WriteLine("Studio で WAV を取り込み、試聴して Checkpoint A に割り当てました。");
        const string FileName="Lv2Locomotion.glb";
        var Animation=await Import(FileName);
        var Mesh=Animation.Children.First(Asset=>Asset.AssetPath!=null&&Asset.HasSkin);
        var Names=new[]{"Lv2 Idle","Lv2 Walk","Lv2 Run","Lv2 Idle Alt"};
        var Thumbnail=Find<ContentControl>("AssetThumbnail");
        foreach(var Name in Names){
            var Clip=Animation.Children.Single(Asset=>Asset.Kind=="アニメーション"&&Asset.Name==Name);
            Click(ChildRow(FileName,Clip));
            await WaitUntil(()=>Find<TextBlock>("AssetDetail").Text.Contains(Clip.Id,StringComparison.Ordinal)&&
                Thumbnail.Content is Canvas{Children.Count:>0});
        }
        Code.SelectedItem=Character;
        await WaitUntil(()=>Find<TextBlock>("ViewportTitle").Text=="FirstPersonCharacter");
        var Rig=SceneEditing.Outline(Workspace.Read(Game,Character)).Single(Node=>Node.Name=="CharacterMesh0");
        await SelectNode(Rig.Id,"SkeletalMesh");
        TextField("SkeletalMesh","AssetPath").Text=Mesh.AssetPath!;
        Click(Find<Button>("SaveButton"));
        await WaitUntil(()=>Member(Workspace.Read(Game,Character),Rig.Id,"SkeletalMesh","AssetPath")==Mesh.AssetPath);
        var Root=SceneEditing.Outline(Workspace.Read(Game,Character)).First();
        await SelectNode(Root.Id,"Transform");
        await SelectNode(Rig.Id,"Locomotion");
        var Slots=new[]{("待機","Idle",Names[0]),("歩き · 前","Walk",Names[1]),("走り · 前","Jog",Names[2])};
        foreach(var(Label,_,ClipName)in Slots){
            ClipBox(Label).SelectedItem=ClipName;
        }
        Click(Find<Button>("SaveButton"));
        await WaitUntil(()=>Slots.All(Slot=>Member(Workspace.Read(Game,Character),Rig.Id,"Locomotion",Slot.Item2)==Mesh.AssetPath+":"+Slot.Item3));
        ClipBox("待機").SelectedItem=Names[3];
        Click(Find<Button>("SaveButton"));
        await WaitUntil(()=>Member(Workspace.Read(Game,Character),Rig.Id,"Locomotion","Idle")==Mesh.AssetPath+":"+Names[3]);
        Code.SelectedItem=Level;
        await WaitUntil(()=>Find<TextBlock>("ViewportTitle").Text=="Lvl_FirstPerson");
        Code.SelectedItem=Character;
        await WaitUntil(()=>Find<TextBlock>("ViewportTitle").Text=="FirstPersonCharacter");
        await SelectNode(Rig.Id,"Locomotion");
        if(!Equals(ClipBox("待機").SelectedItem,Names[3])||
            !Equals(ClipBox("歩き · 前").SelectedItem,Names[1])||!Equals(ClipBox("走り · 前").SelectedItem,Names[2])){
            throw new InvalidDataException("再読込したアニメーションスロットが指定したクリップと一致しません。");
        }
        Console.WriteLine("既存の骨格と待機・歩行・走行クリップをプレビューして割り当て、待機だけ別クリップへ差し替えて再読込しました。");
        Console.WriteLine("Checkpoint A WAV: "+Sound.AssetPath);
        Console.WriteLine("Locomotion model: "+Mesh.AssetPath);
        async Task<AssetSource>Import(string FileName){
            await WaitUntil(()=>Tree.Children.OfType<StackPanel>().SelectMany(Group=>Group.Children.OfType<Button>())
                .Any(Button=>AutomationProperties.GetName(Button)==FileName));
            Click(Tree.Children.OfType<StackPanel>().SelectMany(Group=>Group.Children.OfType<Button>())
                .Single(Button=>AutomationProperties.GetName(Button)==FileName));
            await WaitUntil(()=>Group(FileName)!=null);
            return Workspace.ImportedAssets(Game).Single(Asset=>Path.GetFileName(Asset.Path)==FileName);
        }
        Expander?Group(string Name)=>Tree.Children.OfType<Expander>().FirstOrDefault(Item=>
            Item.Header?.ToString()?.StartsWith(Name+" · 最新",StringComparison.Ordinal)==true);
        Button ChildRow(string Name,ImportedAsset Asset)=>((StackPanel)Group(Name)!.Content).Children.OfType<Button>()
            .Single(Button=>AutomationProperties.GetName(Button)==Asset.Kind+" · "+Asset.Name);
        async Task SelectNode(string Id,string CardName){
            var Nodes=Find<ListView>("Nodes");
            Nodes.SelectedItem=Nodes.Items.OfType<Grid>().Single(Row=>((SceneEntry)Row.Tag).Id==Id);
            await WaitUntil(()=>Find<StackPanel>("ComponentCards").Children.OfType<Expander>().Any(Card=>Equals(Card.Header,CardName)));
        }
        StackPanel Body(string CardName){
            var Card=Find<StackPanel>("ComponentCards").Children.OfType<Expander>().Single(Card=>Equals(Card.Header,CardName));
            Card.IsExpanded=true;
            return(StackPanel)Card.Content;
        }
        TextBox TextField(string Card,string Name)=>Body(Card).Children.OfType<Grid>().Single(Field=>
            Field.Children.OfType<TextBlock>().Any(Label=>Label.Text==Name)).Children.OfType<TextBox>().Single();
        ComboBox ClipBox(string Name)=>Body("Locomotion").Children.OfType<Grid>().SelectMany(Row=>Row.Children.OfType<ComboBox>())
            .Single(Control=>AutomationProperties.GetName(Control)=="クリップ · "+Name);
        static string?Member(Document Scene,string Entity,string Component,string Name)=>SceneEditing.Inspect(Scene,Entity)["components"]!.AsArray()
            .Where(Entry=>((string?)Entry?["type"])?.EndsWith("."+Component,StringComparison.Ordinal)==true)
            .Select(Entry=>(string?)Entry?["members"]?[Name]).SingleOrDefault();
        async Task WaitUntil(Func<bool>Ready){
            while(!Ready()){
                if(Timeout.IsCancellationRequested){throw new TimeoutException("音声・アニメーション操作を確認できません。 "+Status.Text);}
                await Task.Delay(60);
            }
        }
    }
}
