using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 再取り込みで参照先が見つからなくなったシーンの参照を、アセット一覧の元ファイルの下に表示して置き換えさせる。
/// 自動では書き換えない。「変更しない」を選んだ参照はこのセッションの間は再表示しない。
/// </summary>
public sealed partial class StudioPage{
    private static string KeepReference=>T("変更しない（以前の内容を使う）","Keep (use previous content)","No cambiar (usar lo anterior)","不更改（使用之前内容）","변경 안 함(이전 내용 사용)");
    private readonly Dictionary<string,ImportedReferenceIssue[]> PendingReferences=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> KeptReferences=new(StringComparer.Ordinal);

    /// <summary>参照を調べ、元ファイルの状態を「最新」か「確認待ち」にする。シーンを読めない場合は状態に理由を出す。</summary>
    private void CheckImportedReferences(string Game,IEnumerable<AssetSource> Sources,IReadOnlyDictionary<string,AssetSource>? Previous){
        Document[] Scenes;
        try{
            Scenes=this.SceneDocuments(Game);
        }catch(Exception Error)when(Error is IOException or InvalidDataException or System.Text.Json.JsonException){
            foreach(var Source in Sources){this.SetSourceState(Source.Path,T("参照を確認できません","Can't check references","No se puede revisar","无法检查引用","참조 확인 불가"));}
            this.ShowError(new InvalidDataException(T("シーンを読めないため、取り込み素材の参照を確認できません。","The scene can't be read, so references to imported assets can't be checked.","No se puede leer la escena; no se pueden revisar las referencias a recursos importados.","无法读取场景，不能检查对导入素材的引用。","씬을 읽을 수 없어 가져온 에셋의 참조를 확인할 수 없습니다.")+Environment.NewLine+Error.Message,Error));
            return;
        }
        foreach(var Source in Sources){
            ImportedReferenceIssue[] Issues;
            try{
                Issues=ImportedReferenceCheck.Find(Scenes,Source,Previous?.GetValueOrDefault(Source.Path))
                    .Where(Issue=>!this.KeptReferences.Contains(ReferenceKey(Issue.Reference))).ToArray();
            }catch(Exception Error)when(Error is InvalidDataException or System.Text.Json.JsonException){
                this.SetSourceState(Source.Path,T("参照を確認できません","Can't check references","No se puede revisar","无法检查引用","참조 확인 불가"));
                this.ShowError(Error);
                continue;
            }
            if(Issues.Length==0){
                this.PendingReferences.Remove(Source.Path);
                if(this.SourceStates.TryGetValue(Source.Path,out var State)&&State.StartsWith(T("確認待ち","Pending","Pendiente","待确认","확인 대기"),StringComparison.Ordinal)){
                    this.SetSourceState(Source.Path,T("最新","Up to date","Al día","最新","최신"));
                }
            }else{
                this.PendingReferences[Source.Path]=Issues;
                this.SetSourceState(Source.Path,T($"確認待ち {Issues.Length} 件",$"Pending: {Issues.Length}",$"Pendiente: {Issues.Length}",$"待确认 {Issues.Length} 项",$"확인 대기 {Issues.Length}건"));
            }
        }
    }

    /// <summary>ゲームのシーンを読む。開いているシーンは保存前の編集内容を使う。</summary>
    private Document[] SceneDocuments(string Game){
        return this.Workspace.Inspect(Game).Files.Where(IsScenePath).Select(PathName=>{
            if(this.Current is {} Current&&Current.Path==PathName){
                return Current with{Text=this.Code.Text};
            }
            return this.Workspace.Read(Game,PathName);
        }).ToArray();
    }

    private static string ReferenceKey(ImportedReference Reference)=>
        string.Join('\n',Reference.Scene,Reference.NodeId,Reference.Component,Reference.Member,Reference.Value);

    /// <summary>元ファイルの子項目の上に置く、参照の確認欄。確認待ちがなければ null。</summary>
    private FrameworkElement? ReferenceReview(AssetSource Source){
        if(!this.PendingReferences.TryGetValue(Source.Path,out var Issues)||Issues.Length==0){return null;}
        var Panel=new StackPanel{Spacing=UiScale.Gap};
        Panel.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,
            Text=T("元ファイルから消えた素材をシーンが参照しています。置き換え先を選んでください。","The scene references assets that no longer exist in the source file. Choose replacements.","La escena usa recursos que ya no están en el archivo de origen. Elige sustitutos.","场景引用了源文件中已不存在的素材。请选择替换目标。","원본 파일에서 사라진 에셋을 씬이 참조합니다. 바꿀 대상을 고르세요.")});
        var Choices=new List<ComboBox>();
        foreach(var Issue in Issues){
            var Reference=Issue.Reference;
            var Member=Reference.Component[(Reference.Component.LastIndexOf('.')+1)..]+"."+Reference.Member;
            var Choice=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
            Choice.Items.Add(KeepReference);
            foreach(var Candidate in Issue.Candidates){Choice.Items.Add(Candidate.Label);}
            var Suggested=Array.FindIndex(Issue.Candidates,Candidate=>Candidate.Value==Issue.Suggested);
            Choice.SelectedIndex=Suggested+1;
            AutomationProperties.SetName(Choice,T("置き換え先 · ","Replacement · ","Sustituto · ","替换目标 · ","바꿀 대상 · ")+Reference.NodeName+" · "+Member);
            Choices.Add(Choice);
            var Row=new StackPanel{Spacing=2};
            Row.Children.Add(new TextBlock{TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true,
                Text=$"{Reference.Scene} · {Reference.NodeName} · {Member}{Environment.NewLine}{Issue.Problem}"});
            Row.Children.Add(Choice);
            Panel.Children.Add(Row);
        }
        var Apply=Ui.Button("check",T("選んだ置き換えを適用","Apply selected replacements","Aplicar sustituciones elegidas","应用所选替换","선택한 교체 적용"));
        AutomationProperties.SetName(Apply,T("参照の置き換えを適用 · ","Apply reference replacements · ","Aplicar sustitución de referencias · ","应用引用替换 · ","참조 교체 적용 · ")+Path.GetFileName(Source.Path));
        Apply.Click+=(Sender,_)=>this.Command(Sender,()=>this.ApplyReferenceChoices(Source.Path,Issues,Choices));
        Panel.Children.Add(Apply);
        return new Border{Child=Panel,Padding=new Thickness(1),BorderThickness=new Thickness(1),BorderBrush=Ui.Brush("UiWarn")};
    }

    private void ApplyReferenceChoices(string SourcePath,ImportedReferenceIssue[] Issues,IReadOnlyList<ComboBox> Choices){
        if(this.Game is not {} Game){return;}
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
        if(this.Current is {} Current&&Saved.FirstOrDefault(Doc=>Doc.Path==Current.Path) is {} Reloaded){
            var Inspected=this.ActiveNodeId;
            this.Display(Reloaded);
            if(Inspected!=null){this.SelectNode(Inspected);}
        }else if(this.ViewportDocument is {} Viewport&&Saved.FirstOrDefault(Doc=>Doc.Path==Viewport.Path) is {} Changed){
            this.RefreshSceneViewport(Changed,Reload:true);
        }
        var Sources=this.Workspace.ImportedAssets(Game).Where(Source=>string.Equals(Source.Path,SourcePath,StringComparison.OrdinalIgnoreCase));
        this.CheckImportedReferences(Game,Sources,null);
        if(!this.PendingReferences.ContainsKey(SourcePath)){this.SetSourceState(SourcePath,T("最新","Up to date","Al día","最新","최신"));}
        this.RefreshContent();
        this.Status.Text=T($"{Replacements.Count} 件の参照を置き換えました · {Saved.Length} シーン",$"Replaced {Replacements.Count} references · {Saved.Length} scenes",$"Se sustituyeron {Replacements.Count} referencias · {Saved.Length} escenas",$"已替换 {Replacements.Count} 处引用 · {Saved.Length} 个场景",$"참조 {Replacements.Count}건을 바꿨습니다 · 씬 {Saved.Length}개");
        this.Feedback("saved",this.StatusPanel);
    }
}
