using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
/// <summary>
/// 元ファイルの保存を Studio が自動で取り込み直すことを、Blender を使わずに確かめる。
/// Studio を閉じている間の保存と、開いている間の Blender と同じ置き換え保存の両方を扱う。
/// </summary>
namespace AIGameEngine.Studio.Probe;
internal sealed class AssetReimportProbe(WorkspaceOptions Options,string SourcePath,string MeshFile,string InitialMesh):Application{
    internal const string GameName="Asset Reimport Probe";
    private Window?Window;
    /// <summary>三角形1枚の glTF を書く。<paramref name="Height"/> を変えるとメッシュの内容が変わる。</summary>
    internal static void WriteTriangle(string PathName,float Height,bool ReplaceLikeBlender,string MeshName="Triangle"){
        var Folder=Path.GetDirectoryName(PathName)!;
        var Buffer=new byte[36];
        float[]Values=[0,0,0,1,0,0,0,Height,0];
        System.Runtime.InteropServices.MemoryMarshal.Cast<float,byte>(Values).CopyTo(Buffer);
        File.WriteAllBytes(Path.Combine(Folder,"triangle.bin"),Buffer);
        var Json=JsonSerializer.Serialize(new{
            asset=new{version="2.0"},
            scene=0,
            scenes=new[]{new{nodes=new[]{0}}},
            nodes=new[]{new{mesh=0,name=MeshName}},
            meshes=new[]{new{name=MeshName,primitives=new[]{new{attributes=new{POSITION=0}}}}},
            buffers=new[]{new{uri="triangle.bin",byteLength=36}},
            bufferViews=new[]{new{buffer=0,byteOffset=0,byteLength=36}},
            accessors=new[]{new{bufferView=0,componentType=5126,count=3,type="VEC3",min=new[]{0f,0f,0f},max=new[]{1f,Height,0f}}}
        });
        if(!ReplaceLikeBlender){
            File.WriteAllText(PathName,Json);
            return;
        }
        var Temporary=PathName+"@";
        File.WriteAllText(Temporary,Json);
        File.Move(PathName,PathName+"1",overwrite:true);
        File.Move(Temporary,PathName);
    }
    protected override void OnLaunched(LaunchActivatedEventArgs Args){
        this.Resources.MergedDictionaries.Add(new XamlControlsResources());
        var Page=new StudioPage(Options);
        this.Window=new Window{Content=Page};
        Page.Loaded+=async(_,_)=>{
            try{
                T Find<T>(string Name)where T:FrameworkElement=>(T)Page.FindName(Name);
                Find<CheckBox>("Audio").IsChecked=false;
                ((IToggleProvider)new ToggleButtonAutomationPeer(Find<ToggleButton>("AssetLibraryToggle"))).Toggle();
                await Task.Yield();
                var Tree=Find<StackPanel>("AssetTree");
                var Name=Path.GetFileName(SourcePath);
                async Task<byte[]>WaitForMesh(byte[]Before,string Step){
                    using var Timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    while(true){
                        if(Timeout.IsCancellationRequested){
                            var Header=Tree.Children.OfType<Expander>().FirstOrDefault()?.Header;
                            throw new TimeoutException(Step+"が反映されません。 見出し: "+Header+" 状態: "+Find<TextBlock>("Status").Text);
                        }
                        byte[]Current;
                        if(File.Exists(MeshFile)){
                            Current=File.ReadAllBytes(MeshFile);
                        }else{
                            Current=[];
                        }
                        var Source=Tree.Children.OfType<Expander>().SingleOrDefault();
                        if(Current.Length>0&&!Current.SequenceEqual(Before)&&(string?)Source?.Header==Name+" · 最新"){
                            return Current;
                        }
                        await Task.Delay(100);
                    }
                }
                var Stale=await WaitForMesh(File.ReadAllBytes(InitialMesh),"Studio を閉じていた間の保存");
                Console.WriteLine("Studio を開いたときに、閉じていた間に保存された元ファイルを取り込み直しました。");
                WriteTriangle(SourcePath,3,ReplaceLikeBlender:true);
                await WaitForMesh(Stale,"開いている間の置き換え保存");
                Console.WriteLine("Blender と同じ置き換え保存を検知し、自動で取り込み直して「最新」と表示しました。");
            }catch(Exception Error){Console.Error.WriteLine(Error);Environment.ExitCode=1;}finally{Page.Stop();this.Exit();}
        };
        this.Window.Activate();
    }
}
