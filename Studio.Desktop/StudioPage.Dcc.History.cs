using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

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
        this.History.Text+=T($"履歴　{Notice}\n\n",$"History　{Notice}\n\n",$"Historial　{Notice}\n\n",$"历史　{Notice}\n\n",$"기록　{Notice}\n\n");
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
        Panel.Children.Add(Ui.Text(T($"記録の後に、手で直した物が {Edited.Length} 個あります。",$"{Edited.Length} items were edited by hand after this record.",$"Hay {Edited.Length} elementos editados a mano después de este registro.",$"记录之后有 {Edited.Length} 个手动修改过的内容。",$"기록 이후 직접 고친 항목이 {Edited.Length}개 있습니다.")));
        foreach(var Item in Edited.Take(8)){Panel.Children.Add(Ui.Text(Item.Path+(Item.Note.Length>0?"\n"+Item.Note:""),Quiet:true));}
        if(Edited.Length>8){Panel.Children.Add(Ui.Text(T($"ほか {Edited.Length-8} 個",$"{Edited.Length-8} more",$"{Edited.Length-8} más",$"其他 {Edited.Length-8} 个",$"그 외 {Edited.Length-8}개"),Quiet:true));}
        void Choice(string Icon,string Label,Action Work)=>Panel.Children.Add(Ui.Button(Icon,Label,()=>{
            Popup.Hide();
            DccRecipeBar.Attempt(Text=>this.Status.Text=Text,Work);
        }));
        Choice("check",T("手で直した物は残し、ほかを戻す","Keep hand edits, restore the rest","Conservar lo editado a mano y restaurar el resto","保留手动修改，还原其余","직접 고친 것은 두고 나머지 되돌리기"),()=>this.RunDccRestore(Plan,What));
        Choice("undo",T("控えを履歴に取ってから、全部戻す","Back up to history, then restore all","Guardar copia en el historial y restaurar todo","先将副本存入历史，再全部还原","사본을 기록에 남기고 모두 되돌리기"),()=>{
            this.RequireStoppedForHistory();
            this.RunDccRestore(this.OpenDccHistory().Force(Plan),What);
        });
        Choice("close",T("やめる","Cancel","Cancelar","取消","취소"),()=>this.Status.Text=T("戻していません。","Not restored.","No se restauró.","未还原。","되돌리지 않았습니다."));
        Popup.ShowAt(Anchor);
    }

    /// <summary>「実行」の間はシーンの変更が後で巻き戻るので、ファイルと食い違わないよう、先に止めてもらう。</summary>
    private void RequireStoppedForHistory(){
        if(this.PlayModeActive){throw new InvalidOperationException(T("「実行」を止めてから、履歴を戻してください。","Stop “Play” before restoring history.","Detén “Ejecutar” antes de restaurar el historial.","请先停止“运行”，再还原历史。","‘실행’을 멈춘 뒤 기록을 되돌리세요."));}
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
        if(Timeline!=null){Parts+=T("。演出も戻しました",". Sequences were restored too",". También se restauraron las secuencias","。演出也已还原",". 연출도 되돌렸습니다");}
        var Text=T($"{What} → 「{History.Tree.Nodes[Result.NodeId].Label}」の状態へ復元しました。{Parts}",$"{What} → Restored to “{History.Tree.Nodes[Result.NodeId].Label}”.{Parts}",$"{What} → Restaurado a “{History.Tree.Nodes[Result.NodeId].Label}”.{Parts}",$"{What} → 已还原到“{History.Tree.Nodes[Result.NodeId].Label}”的状态。{Parts}",$"{What} → ‘{History.Tree.Nodes[Result.NodeId].Label}’ 상태로 복원했습니다.{Parts}");
        this.Status.Text=Text;
        this.ShowDccHistoryNotice();
        return Text;
    }

    /// <summary>戻す演出。今と同じなら null。</summary>
    private DccTimelineDocument? TimelineToRestore(DccHistory History,DccProjectState Before,DccProjectState After){
        if(After.Sections.GetValueOrDefault("Timeline")?.GetValueOrDefault(DccHistory.StoredTextKey) is not {} Stamp){return null;}
        if(Before.Sections.GetValueOrDefault("Timeline")?.GetValueOrDefault(DccHistory.StoredTextKey)==Stamp){return null;}
        if(History.Store.ReadText(Stamp) is not {} Json){throw new InvalidDataException(T("演出の控えが見つかりません。何も変えていません。","Sequence backup not found. Nothing changed.","No se encontró la copia de la secuencia. No se cambió nada.","找不到演出副本，未做任何更改。","연출 사본을 찾을 수 없습니다. 아무것도 바꾸지 않았습니다."));}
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
            this.Status.Text=T("前の演出を読み戻せませんでした。","Could not reload the previous sequence. ","No se pudo releer la secuencia anterior. ","无法读回之前的演出。","이전 연출을 다시 읽지 못했습니다. ")+Error.Message;
        }
    }

    private void ShowRestoredFiles(DccRestoreResult Result){
        if(Result.Changed.Count==0){return;}
        this.RefreshFilesIfOpen();
        foreach(var (PathName,Before,After) in Result.Scenes){
            // 前に開いて編集したシーンなら、そのシーンの「元に戻す」にも入れる。
            if(this.SceneHistories.ContainsKey(PathName)){this.RecordSceneHistory(PathName,"undo",T("道具の履歴から戻した","Restored from tool history","Restaurado desde el historial de herramientas","从工具历史还原","도구 기록에서 되돌림"),PathName,Before,After,null);}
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
        return T($"消えていた素材 {Made.Count} 個も戻しました",$"Also restored {Made.Count} deleted assets",$"También se recuperaron {Made.Count} recursos borrados",$"同时还原了 {Made.Count} 个已删除的素材",$"삭제됐던 소재 {Made.Count}개도 되돌렸습니다");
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
        this.RecordSceneHistory(Saved.Path,"undo",T("道具の履歴から戻した","Restored from tool history","Restaurado desde el historial de herramientas","从工具历史还原","도구 기록에서 되돌림"),Saved.Path,Before,After,this.ActiveNodeId,Chosen);
        this.SyncSceneDiffToGame(Before,After);
    }
}
