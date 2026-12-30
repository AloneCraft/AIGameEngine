using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>
/// Studio 全体（造形・3D 直接編集・ドット絵・材質・音楽・タイムライン・AI 操作）で共有する
/// マルチバース分岐履歴（<see cref="DccHistoryTree"/>）と、実状態スナップショットの記録・復元・ディスク自動永続化。
/// </summary>
public sealed partial class StudioPage{
    private DccHistoryTree? SharedDccHistory;
    private string? SharedDccHistoryGameDir;
    private int NextAiHistorySeq=1;

    private string CurrentDccHistoryPath()=>Path.Combine(this.CurrentGameDirectory(),".cge","dcc-history.json");

    private DccHistoryTree EnsureDccHistory(){
        var GameDir=this.CurrentGameDirectory();
        if(this.SharedDccHistory!=null&&string.Equals(this.SharedDccHistoryGameDir,GameDir,StringComparison.OrdinalIgnoreCase)){
            return this.SharedDccHistory;
        }
        this.SharedDccHistoryGameDir=GameDir;
        var Loaded=DccHistoryTree.TryLoadFromFile(this.CurrentDccHistoryPath());
        if(Loaded!=null){
            this.SharedDccHistory=Loaded;
            this.NextAiHistorySeq=Math.Max(1,Loaded.Nodes.Count+1);
            this.HistoryWorkspace=null;
            return this.SharedDccHistory;
        }
        var Initial=this.CaptureStudioDccState();
        this.SharedDccHistory=new DccHistoryTree(Initial,"初期シーン");
        this.HistoryWorkspace=null;
        return this.SharedDccHistory;
    }

    private void SaveDccHistoryToDisk(){
        if(this.SharedDccHistory==null){return;}
        try{
            this.SharedDccHistory.SaveToFile(this.CurrentDccHistoryPath());
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            System.Diagnostics.Trace.WriteLine("DCC 履歴の保存をスキップしました: "+Error.Message);
        }
    }

    private DccProjectState CaptureStudioDccState(){
        var State=new DccProjectState();
        State.Sections["Timeline"]=new(StringComparer.Ordinal){
            ["SequenceId"]=this.TimelineSequence.SequenceId,
            ["LengthTicks"]=this.TimelineSequence.LengthTicks.ToString(),
            ["TrackCount"]=this.TimelineSequence.ScalarTracks.Count.ToString(),
            ["NotifyCount"]=this.TimelineSequence.Notifies.Count.ToString(),
            ["SequenceJson"]=this.TimelineSequence.ToJson(),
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
        var Tree=this.EnsureDccHistory();
        var Snapshot=this.CaptureStudioDccState();
        var NodeId=Tree.Commit(Label,Actor,State=>{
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
        },AiPromptId:AiPromptId);
        this.SaveDccHistoryToDisk();
        this.HistoryWorkspace?.RefreshFromHost();
        return NodeId;
    }

    private string NextAiPromptHistoryId()=>$"ai-{this.NextAiHistorySeq++}";

    private void ApplyHistoryStateToStudio(DccProjectState State,string NodeId,string Label){
        if(State.Sections.TryGetValue("Timeline",out var Timeline)&&Timeline.TryGetValue("SequenceJson",out var SeqJson)&&!string.IsNullOrWhiteSpace(SeqJson)){
            try{
                var Restored=DccSequenceAsset.ReadJson(SeqJson);
                this.TimelineSequence=Restored;
                this.TimelineScrubber.Maximum=Math.Max(1,Restored.LengthTicks);
                this.TimelineTick=Math.Clamp(this.TimelineTick,0,Restored.LengthTicks);
                this.SelectedTimelineKey=null;
                this.RefreshTimelineView();
            }catch(Exception Error)when(Error is InvalidDataException or System.Text.Json.JsonException){
                this.Status.Text=$"タイムライン復元に失敗しました: {Error.Message}";
                return;
            }
        }
        this.SaveDccHistoryToDisk();
        this.Status.Text=$"履歴ノード {NodeId}（{Label}）の状態を Studio へ復元しました";
    }
}
