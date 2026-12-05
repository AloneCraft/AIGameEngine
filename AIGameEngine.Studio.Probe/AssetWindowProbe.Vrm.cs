using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using System.Buffers.Binary;
using System.Text.Json.Nodes;
namespace AIGameEngine.Studio.Probe;
internal sealed partial class AssetWindowProbe{
    private async Task VerifyVrmExport(StudioPage Page,StackPanel Rows){
        static void Click(Button Control)=>((IInvokeProvider)new ButtonAutomationPeer(Control)).Invoke();
        void Select(ImportedAsset Asset)=>Click(Rows.Children.OfType<Button>().Single(Row=>
            AutomationProperties.GetName(Row)==Asset.Kind+" · "+Asset.Name));
        var Export=(Button)Page.FindName("AssetVrmExportButton");
        var Status=(TextBlock)Page.FindName("Status");
        var Avatar=Imported.Children.Single(Item=>GameWorkspace.CanExportVrmAvatar(Imported,Item));
        Select(Imported.Children.First(Item=>Item.Id!=Avatar.Id&&Item.Kind=="メッシュ"));
        await Task.Yield();
        if(Export.Visibility!=Visibility.Collapsed){throw new InvalidDataException("部分メッシュに VRM 書き出しが表示されました。");}
        Select(Avatar);
        await Task.Yield();
        if(Export.Visibility!=Visibility.Visible){throw new InvalidDataException("アバター全体に VRM 書き出しが表示されません。");}
        Click(Export);
        await Task.Yield();
        var Form=(FrameworkElement)Page.FindName("AssetVrmExportForm");
        var Output=((TextBox)Page.FindName("AssetVrmOutput")).Text;
        var Save=(Button)Page.FindName("AssetVrmSave");
        var NeedsMetadata=GameWorkspace.VrmExportNeedsMetadata(Avatar);
        if(NeedsMetadata){
            if(Save.IsEnabled){throw new InvalidDataException("作者名が空のまま書き出せます。");}
            ((TextBox)Page.FindName("AssetVrmAuthor")).Text="Studio Probe";
            await Task.Yield();
        }
        if(Form.Visibility!=Visibility.Visible||!Save.IsEnabled||string.IsNullOrWhiteSpace(Output)){
            throw new InvalidDataException("VRM の出力パネルが初期化されていません。");
        }
        using var Deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var Before=Status.Text;
        Click(Save);
        while(!File.Exists(Output)||!Status.Text.Contains("を書き出しました",StringComparison.Ordinal)){
            if(Deadline.IsCancellationRequested||(Status.Text!=Before&&!Status.Text.Contains("を書き出しました",StringComparison.Ordinal))){
                throw new InvalidDataException($"出力状況: {Status.Text}, 書き出し先: {Output}");
            }
            await Task.Delay(50);
        }
        var Workspace=Options.Open();
        var Original=ReadJson(Path.Combine(Workspace.GameDirectory(Game),Avatar.AssetPath!));
        var Written=ReadJson(Output);
        var Vrm=Written["extensions"]?["VRMC_vrm"];
        if(Vrm==null||(!NeedsMetadata&&!JsonNode.DeepEquals(Original["extensions"],Written["extensions"]))||
            Original["meshes"]?.AsArray().Count!=Written["meshes"]?.AsArray().Count||
            Original["skins"]?.AsArray().Count!=Written["skins"]?.AsArray().Count||
            Original["textures"]?.AsArray().Count!=Written["textures"]?.AsArray().Count){
            throw new InvalidDataException("書き出した VRM の拡張やモデル構成が元ファイルと異なります。");
        }
        if(NeedsMetadata&&(!JsonNode.DeepEquals(Original["extras"]?["aigeUnityHumanoid"]?["humanoid"],Vrm["humanoid"])||
            (string?)Vrm["meta"]?["authors"]?[0]!="Studio Probe")){
            throw new InvalidDataException("Unity Avatar の対応または入力した作者が VRM に反映されません。");
        }
        var Reimported=await Workspace.ImportAssetAsync(Game,Output,Deadline.Token);
        if(!Reimported.Children.Any(Item=>GameWorkspace.CanExportVrmAvatar(Reimported,Item))){
            throw new InvalidDataException("書き出した VRM を再取り込みしてアバター全体を選択できません。");
        }
        Console.WriteLine($"Studio から書き出して再取り込み: {Output}");
        Console.WriteLine($"モデル構成を確認: メッシュ {Written["meshes"]!.AsArray().Count}, スキン {Written["skins"]!.AsArray().Count}, テクスチャ {Written["textures"]?.AsArray().Count??0}");
        static JsonObject ReadJson(string PathName){
            using var Stream=File.OpenRead(PathName);
            Span<byte>Header=stackalloc byte[20];
            Stream.ReadExactly(Header);
            var Chunk=new byte[BinaryPrimitives.ReadInt32LittleEndian(Header[12..])];
            Stream.ReadExactly(Chunk);
            return JsonNode.Parse(Chunk)!.AsObject();
        }
    }
}
