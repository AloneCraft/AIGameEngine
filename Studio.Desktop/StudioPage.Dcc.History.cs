using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>
/// 道具の履歴（<see cref="DccHistory"/>）と画面のつなぎ。道具が書いたファイルは、書く所で自動に控えるので、
/// 道具の画面は、保存の後に <see cref="RecordDccHistory"/> を 1 回呼ぶだけでよい。
/// </summary>
public sealed partial class StudioPage:IDccOpenDocuments{
    private DccHistory? SharedDccHistory;

    /// <summary>今のゲームの履歴。初めて使うときに読む。</summary>
    private DccHistory OpenDccHistory(){
        var GameDir=this.CurrentGameDirectory();
        if(this.SharedDccHistory is {} Known&&string.Equals(Known.GameDirectory,GameDir,StringComparison.OrdinalIgnoreCase)){return Known;}
        var Opened=DccHistory.Open(GameDir,this.CaptureStudioDccState);
        this.SharedDccHistory=Opened;
        // ゲームを開く途中で出すと、続く表示で消える。開き終わってから出す。
        this.DispatcherQueue.TryEnqueue(()=>{
            if(this.SharedDccHistory==Opened){this.ShowDccHistoryNotice();}
        });
        return Opened;
    }

    private DccHistoryTree EnsureDccHistory()=>this.OpenDccHistory().Tree;

    private void SaveDccHistoryToDisk(){
        this.SharedDccHistory?.Save();
        this.ShowDccHistoryNotice();
    }

    /// <summary>履歴が壊れていた、保存できなかった、などを知らせる。後の表示で消えないよう、チャットの記録にも残す。</summary>
    private void ShowDccHistoryNotice(){
        if(this.SharedDccHistory?.TakeNotice() is not {} Notice){return;}
        this.Status.Text=Notice;
        this.History.Text+=$"履歴　{Notice}\n\n";
    }

    private DccProjectState CaptureStudioDccState(){
        var State=new DccProjectState();
        State.Sections["Timeline"]=new(StringComparer.Ordinal){
            ["SequenceId"]=this.TimelineSequence.SequenceId,
            ["LengthTicks"]=this.TimelineSequence.LengthTicks.ToString(),
            ["TrackCount"]=this.TimelineSequence.ScalarTracks.Count.ToString(),
            ["NotifyCount"]=this.TimelineSequence.Notifies.Count.ToString(),
            // 演出の中身は長いので、履歴の木には印だけを入れる。
            [DccHistory.StoredTextKey]=DccFileLog.For(this.CurrentGameDirectory()).Store.PutText(this.Timeline.ToJson()),
        };
        State.Sections["ViewportEdit"]=new(StringComparer.Ordinal){
            ["Mode"]=this.ViewportEdit.Mode.ToString(),
            ["StrokeCount"]=this.ViewportEdit.SculptStrokes.Count.ToString(),
            ["CurvePointCount"]=this.ViewportEdit.CurveControlPoints.Count.ToString(),
        };
        return State;
    }

    internal string RecordDccHistory(
        string Section,
        string Label,
        string Actor="Author",
        IReadOnlyDictionary<string,string>? Entries=null,
        string? AiPromptId=null){
        var History=this.OpenDccHistory();
        if(this.Timeline.ToJson()!=this.Dcc.TimelineKept){this.Dcc.TimelineBar?.MarkChanged();}
        var Snapshot=this.CaptureStudioDccState();
        var NodeId=History.Commit(Label,Actor,State=>{
            foreach(var (SecName,SecEntries) in Snapshot.Sections){
                State.Sections[SecName]=new Dictionary<string,string>(SecEntries,StringComparer.Ordinal);
            }
            if(Entries!=null){
                if(!State.Sections.TryGetValue(Section,out var Target)){
                    Target=new Dictionary<string,string>(StringComparer.Ordinal);
                    State.Sections[Section]=Target;
                }
                foreach(var (Key,Value) in Entries){
                    Target[Key]=Value;
                }
            }
        },AiPromptId);
        this.ShowDccHistoryNotice();
        this.HistoryWorkspace?.RefreshFromHost();
        return NodeId;
    }

    /// <summary>道具が素材を書いた後、一覧を読み直し、書いた物があれば履歴に残す。</summary>
    private void DccFilesWritten(string Label){
        this.RefreshFilesIfOpen();
        if(this.OpenDccHistory().HasPending){this.RecordDccHistory("Files",Label);}
    }

    private string NextAiPromptHistoryId()=>this.OpenDccHistory().NextPromptId();

    private DccHistoryPane MakeHistoryPane()=>new(this.OpenDccHistory,this,Text=>this.Status.Text=Text,this.AskDccRestore,
        Label=>this.RecordDccHistory("Manual",Label,"Author",new Dictionary<string,string>{["Note"]=Label}));

    /// <summary>手で直した物が混ざっていれば、どうするかをボタンの横で確かめてから戻す。</summary>
    private void AskDccRestore(FrameworkElement Anchor,DccRestorePlan Plan,string What){
        if(!Plan.HasHandEdits){
            this.RunDccRestore(Plan,What);
            return;
        }
        var Edited=Plan.Items.Where(static Item=>Item.HandEdit.Has).ToArray();
        var Panel=new StackPanel{Spacing=UiScale.Gap,MaxWidth=UiScale.Size(420)};
        var Popup=Ui.Flyout(Panel);
        Panel.Children.Add(Ui.Text($"記録の後に、手で直した物が {Edited.Length} 個あります。"));
        foreach(var Item in Edited.Take(8)){Panel.Children.Add(Ui.Text(Item.Path+(Item.Note.Length>0?"\n"+Item.Note:""),Quiet:true));}
        if(Edited.Length>8){Panel.Children.Add(Ui.Text($"ほか {Edited.Length-8} 個",Quiet:true));}
        void Choice(string Icon,string Label,Action Work)=>Panel.Children.Add(Ui.Button(Icon,Label,()=>{
            Popup.Hide();
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,Work);
        }));
        Choice("check","手で直した物は残し、ほかを戻す",()=>this.RunDccRestore(Plan,What));
        Choice("undo","控えを履歴に取ってから、全部戻す",()=>{
            this.RequireStoppedForHistory();
            this.RunDccRestore(this.OpenDccHistory().Force(Plan),What);
        });
        Choice("close","やめる",()=>this.Status.Text="戻していません。");
        Popup.ShowAt(Anchor);
    }

    /// <summary>「実行」の間はシーンの変更が後で巻き戻るので、ファイルと食い違わないよう、先に止めてもらう。</summary>
    private void RequireStoppedForHistory(){
        if(this.PlayModeActive){throw new InvalidOperationException("「実行」を止めてから、履歴を戻してください。");}
    }

    /// <summary>案のとおりにファイルとシーンと演出を戻し、画面に出し直す。</summary>
    /// <returns>結果の文。</returns>
    private string RunDccRestore(DccRestorePlan Plan,string What){
        this.RequireStoppedForHistory();
        var History=this.OpenDccHistory();
        var Before=History.Tree.CurrentState;
        // 演出を読めないと分かるのが後だと、ファイルだけが戻ってしまう。先に読む。
        var Timeline=this.TimelineToRestore(History,Before,Plan.State);
        var Result=History.Apply(Plan,this);
        this.ShowRestoredFiles(Result);
        if(Timeline!=null){this.ShowTimelineState(Timeline);}
        if(!DccHistory.SameEntries(Before.Sections.GetValueOrDefault("Lookdev"),Plan.State.Sections.GetValueOrDefault("Lookdev"))){this.RestoreLookdev(Plan.State);}
        this.HistoryWorkspace?.RefreshFromHost();
        var Parts=Result.Describe();
        if(Timeline!=null){Parts+="。演出も戻しました";}
        var Text=$"{What} → 「{History.Tree.Nodes[Result.NodeId].Label}」の状態へ復元しました。{Parts}";
        this.Status.Text=Text;
        this.ShowDccHistoryNotice();
        return Text;
    }

    /// <summary>戻す演出。今と同じなら null。</summary>
    private DccTimelineDocument? TimelineToRestore(DccHistory History,DccProjectState Before,DccProjectState After){
        if(After.Sections.GetValueOrDefault("Timeline")?.GetValueOrDefault(DccHistory.StoredTextKey) is not {} Stamp){return null;}
        if(Before.Sections.GetValueOrDefault("Timeline")?.GetValueOrDefault(DccHistory.StoredTextKey)==Stamp){return null;}
        if(History.Store.ReadText(Stamp) is not {} Json){throw new InvalidDataException("演出の控えが見つかりません。何も変えていません。");}
        if(Json==this.Timeline.ToJson()){return null;}
        return DccTimelineDocument.ReadJson(Json);
    }

    /// <summary>履歴の演出を画面に出す。同じ名前で保存した物があれば、その続きとして扱い、違いがあれば未保存の印を付ける。</summary>
    private void ShowTimelineState(DccTimelineDocument Next){
        this.Dcc.Timeline=Next;
        this.ShowTimelineDocument();
        this.ShowTimelineInScene();
        var Bar=this.Dcc.TimelineBar!;
        var Name=Next.Sequence.SequenceId;
        var Saved=DccRecipeFiles.Target(this.CurrentGameDirectory(),DccTimelineDocument.Folder,DccTimelineDocument.Suffix,Name);
        if(File.Exists(Saved)){
            Bar.ShowOpened(Name);
            try{this.Dcc.TimelineKept=DccTimelineDocument.ReadJson(File.ReadAllText(Saved)).ToJson();}
            catch(Exception Error)when(Error is InvalidDataException or System.Text.Json.JsonException){this.Dcc.TimelineKept="";}
        }else{
            Bar.StartAs(Name);
            this.Dcc.TimelineKept=new DccTimelineDocument().ToJson();
        }
        if(Next.ToJson()==this.Dcc.TimelineKept){Bar.MarkKept();}
        else{Bar.MarkChanged();}
    }

    /// <summary>ゲームを開いたとき、前に閉じる前の演出を、履歴から読み戻す。</summary>
    private void BringBackTimeline(){
        var History=this.OpenDccHistory();
        var Now=History.Tree.CurrentState.Sections.GetValueOrDefault("Timeline")?.GetValueOrDefault(DccHistory.StoredTextKey);
        if(Now==null){return;}
        try{
            if(History.Store.ReadText(Now) is {} Json&&Json!=this.Timeline.ToJson()){this.ShowTimelineState(DccTimelineDocument.ReadJson(Json));}
        }catch(Exception Error)when(Error is InvalidDataException or System.Text.Json.JsonException or IOException){
            this.Status.Text="前の演出を読み戻せませんでした。"+Error.Message;
        }
    }

    private void ShowRestoredFiles(DccRestoreResult Result){
        if(Result.Changed.Count==0){return;}
        this.RefreshFilesIfOpen();
        foreach(var (PathName,Before,After) in Result.Scenes){
            // 前に開いて編集したシーンなら、そのシーンの「元に戻す」にも入れる。
            if(this.SceneHistories.ContainsKey(PathName)){this.RecordSceneHistory(PathName,"undo","道具の履歴から戻した",PathName,Before,After,null);}
        }
        if(this.Current is {} Doc&&Result.Changed.FirstOrDefault(Change=>Change.Path==Doc.Path) is {} Shown&&!IsScenePath(Doc.Path)){
            this.Display(Shown.After==null?null:this.Workspace.Read(this.Game!,Doc.Path));
        }
        this.InvalidateGameScreens();
        // モデルや材質が変わっていることがあるので、3D 画面を読み直す。
        if(this.OpenScenePath is {} Scene&&File.Exists(Path.Combine(this.CurrentGameDirectory(),Scene))){
            var Text=this.Current is {} Open&&Open.Path==Scene?Open with{Text=this.Code.Text}:this.Workspace.Read(this.Game!,Scene);
            this.RefreshSceneViewport(Text,Reload:true);
        }
    }

    /// <summary>シーンの「元に戻す」で戻った物のモデルなどが、履歴で消えていたら、作り直す。</summary>
    private string? BringBackAssetsFor(string SceneText){
        if(this.SharedDccHistory==null){return null;}
        var Made=this.SharedDccHistory.BringBack(SceneText);
        if(Made.Count==0){return null;}
        this.RefreshFilesIfOpen();
        this.HistoryWorkspace?.RefreshFromHost();
        return $"消えていた素材 {Made.Count} 個も戻しました";
    }

    string? IDccOpenDocuments.SceneText(string PathName){
        if(!IsScenePath(PathName)||this.Current is not {} Doc||!string.Equals(Doc.Path,PathName,StringComparison.OrdinalIgnoreCase)){return null;}
        this.FlushInspector();
        return this.Code.Text;
    }

    bool IDccOpenDocuments.IsBeingEdited(string PathName)=>this.Current is {} Doc&&string.Equals(Doc.Path,PathName,StringComparison.OrdinalIgnoreCase)&&!IsScenePath(PathName)&&this.HasChanges;

    void IDccOpenDocuments.ShowScene(string PathName,string Before,string After){
        var Saved=this.Current!;
        var Chosen=this.ActiveNodeId;
        this.Display(Saved with{Text=After});
        this.Current=Saved;
        this.DisplayedText=Saved.Text;
        this.ShowUnsaved();
        this.SetViewportMode(true);
        if(Chosen!=null&&this.FindNode(Chosen)!=null){this.SelectNode(Chosen);}
        this.RecordSceneHistory(Saved.Path,"undo","道具の履歴から戻した",Saved.Path,Before,After,this.ActiveNodeId,Chosen);
        this.SyncSceneDiffToGame(Before,After);
    }
}
