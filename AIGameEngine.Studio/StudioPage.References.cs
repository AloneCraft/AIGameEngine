using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
namespace AIGameEngine.Studio;
/// <summary>
/// 再取り込みで参照先が見つからなくなったシーンの参照を、アセット一覧の元ファイルの下に表示して置き換えさせる。
/// 自動では書き換えない。「変更しない」を選んだ参照はこのセッションの間は再表示しない。
/// </summary>
public sealed partial class StudioPage{
    private const string KeepReference="変更しない（以前の内容を使う）";
    private readonly Dictionary<string,ImportedReferenceIssue[]>PendingReferences=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string>KeptReferences=new(StringComparer.Ordinal);
    /// <summary>参照を調べ、元ファイルの状態を「最新」か「確認待ち」にする。シーンを読めない場合は状態に理由を出す。</summary>
    private void CheckImportedReferences(string Game,IEnumerable<AssetSource>Sources,IReadOnlyDictionary<string,AssetSource>?Previous){
        Document[]Scenes;
        try{
            Scenes=this.SceneDocuments(Game);
        }catch(Exception Error)when(Error is IOException or InvalidDataException or System.Text.Json.JsonException){
            foreach(var Source in Sources){this.SetSourceState(Source.Path,"参照を確認できません");}
            this.ShowError(new InvalidDataException("シーンを読めないため、取り込み素材の参照を確認できません。"+Environment.NewLine+Error.Message,Error));
            return;
        }
        foreach(var Source in Sources){
            ImportedReferenceIssue[]Issues;
            try{
                Issues=ImportedReferenceCheck.Find(Scenes,Source,Previous?.GetValueOrDefault(Source.Path))
                    .Where(Issue=>!this.KeptReferences.Contains(ReferenceKey(Issue.Reference))).ToArray();
            }catch(Exception Error)when(Error is InvalidDataException or System.Text.Json.JsonException){
                this.SetSourceState(Source.Path,"参照を確認できません");
                this.ShowError(Error);
                continue;
            }
            if(Issues.Length==0){
                this.PendingReferences.Remove(Source.Path);
                if(this.SourceStates.TryGetValue(Source.Path,out var State)&&State.StartsWith("確認待ち",StringComparison.Ordinal)){
                    this.SetSourceState(Source.Path,"最新");
                }
            }else{
                this.PendingReferences[Source.Path]=Issues;
                this.SetSourceState(Source.Path,$"確認待ち {Issues.Length} 件");
            }
        }
    }
    /// <summary>ゲームのシーンを読む。開いているシーンは保存前の編集内容を使う。</summary>
    private Document[]SceneDocuments(string Game){
        return this.Workspace.Inspect(Game).Files.Where(IsScenePath).Select(PathName=>{
            if(this.Current is{}Current&&Current.Path==PathName){
                return Current with{Text=this.Code.Text};
            }
            return this.Workspace.Read(Game,PathName);
        }).ToArray();
    }
    private static string ReferenceKey(ImportedReference Reference)=>
        string.Join('\n',Reference.Scene,Reference.NodeId,Reference.Component,Reference.Member,Reference.Value);
    /// <summary>元ファイルの子項目の上に置く、参照の確認欄。確認待ちがなければ null。</summary>
    private FrameworkElement?ReferenceReview(AssetSource Source){
        if(!this.PendingReferences.TryGetValue(Source.Path,out var Issues)||Issues.Length==0){return null;}
        var Panel=new StackPanel{Spacing=6};
        Panel.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,
            Text="元ファイルから消えた素材をシーンが参照しています。置き換え先を選んでください。"});
        var Choices=new List<ComboBox>();
        var DuplicateNames=Issues.GroupBy(Item=>(Item.Reference.Scene,Item.Reference.NodeName,Item.Reference.Component,Item.Reference.Member))
            .Where(Group=>Group.Count()>1).Select(Group=>Group.Key).ToHashSet();
        foreach(var Issue in Issues){
            var Reference=Issue.Reference;
            var Member=Reference.Component[(Reference.Component.LastIndexOf('.')+1)..]+"."+Reference.Member;
            var Choice=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
            Choice.Items.Add(KeepReference);
            foreach(var Candidate in Issue.Candidates){Choice.Items.Add(Candidate.Label);}
            var Suggested=Array.FindIndex(Issue.Candidates,Candidate=>Candidate.Value==Issue.Suggested);
            Choice.SelectedIndex=Suggested+1;
            var Distinguish=DuplicateNames.Contains((Reference.Scene,Reference.NodeName,Reference.Component,Reference.Member));
            string 前の値=Reference.NodeName+" · "+Member;
            string 選んだ値;
            if(Distinguish){
                選んだ値=" · "+Reference.NodeId;
            }else{
                選んだ値="";
            }
            var Label=前の値+選んだ値;
            AutomationProperties.SetName(Choice,"置き換え先 · "+Label);
            Choices.Add(Choice);
            var Row=new StackPanel{Spacing=2};
            Row.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true,
                Text=$"{Reference.Scene} · {Label}{Environment.NewLine}{Issue.Problem}"});
            if(Distinguish){
                var Locate=new Button{Content="シーンで選択"};
                AutomationProperties.SetName(Locate,"シーンで選択 · "+Reference.NodeId);
                Locate.Click+=(Sender,_)=>this.Command(Sender,()=>this.SelectReferenceNode(Reference));
                Row.Children.Add(Locate);
            }
            Row.Children.Add(Choice);
            Panel.Children.Add(Row);
        }
        var Apply=new Button{Content="選んだ置き換えを適用"};
        AutomationProperties.SetName(Apply,"参照の置き換えを適用 · "+Path.GetFileName(Source.Path));
        Apply.Click+=(Sender,_)=>this.Command(Sender,()=>this.ApplyReferenceChoices(Source.Path,Issues,Choices));
        Panel.Children.Add(Apply);
        return new Border{Child=Panel,Padding=new Thickness(8),CornerRadius=new CornerRadius(6),BorderThickness=new Thickness(1),
            BorderBrush=new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255,230,180,80))};
    }
    private void SelectReferenceNode(ImportedReference Reference){
        this.OpenProjectFile(Reference.Scene);
        var Row=this.Nodes.Items.OfType<Grid>().FirstOrDefault(Item=>((SceneEntry)Item.Tag).Id==Reference.NodeId)
            ??throw new InvalidDataException("参照元の Entity が見つかりません。");
        this.Nodes.SelectedItem=Row;
        this.Nodes.ScrollIntoView(Row);
    }
    private void ApplyReferenceChoices(string SourcePath,ImportedReferenceIssue[]Issues,IReadOnlyList<ComboBox>Choices){
        if(this.Game is not{}Game){return;}
        this.SavePending();
        var Replacements=new List<ImportedReferenceReplacement>();
        for(var Index=0;Index<Issues.Length;Index++){
            var Selected=Choices[Index].SelectedIndex;
            if(Selected<=0){
                this.KeptReferences.Add(ReferenceKey(Issues[Index].Reference));
            }else{
                Replacements.Add(new(Issues[Index].Reference,Issues[Index].Candidates[Selected-1].Value));
            }
        }
        var Saved=ImportedReferenceCheck.Apply(this.Workspace,Game,Replacements);
        this.RefreshSavedDocuments(Saved);
        var Sources=this.Workspace.ImportedAssets(Game).Where(Source=>string.Equals(Source.Path,SourcePath,StringComparison.OrdinalIgnoreCase));
        this.CheckImportedReferences(Game,Sources,null);
        if(!this.PendingReferences.ContainsKey(SourcePath)){this.SetSourceState(SourcePath,"最新");}
        this.RefreshAssetLibrary();
        this.Status.Text=$"{Replacements.Count} 件の参照を置き換えました · {Saved.Length} シーン";
        this.Feedback("saved",this.StatusPanel);
    }
    private void RefreshSavedDocuments(IReadOnlyList<Document>Saved){
        if(this.Current is{}Current&&Saved.FirstOrDefault(Doc=>Doc.Path==Current.Path)is{}Reloaded){
            var Inspected=this.ActiveNodeId;
            this.Display(Reloaded);
            if(Inspected!=null){this.Nodes.SelectedItem=this.Nodes.Items.OfType<Grid>().FirstOrDefault(Row=>((SceneEntry)Row.Tag).Id==Inspected);}
        }
        if(this.ViewportDocument is{}Viewport&&Saved.FirstOrDefault(Doc=>Doc.Path==Viewport.Path)is{}Changed&&Changed!=Viewport){
            this.RefreshSceneViewport(Changed);
        }
    }
}
