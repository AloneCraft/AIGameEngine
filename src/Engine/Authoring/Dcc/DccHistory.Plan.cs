using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>戻そうとした 1 つのファイルが、どうなるか。</summary>
internal enum DccRestoreState{
    /// <summary>もう戻した後と同じ。</summary>
    Same,
    /// <summary>書き換える、作る、消す。</summary>
    Restore,
    /// <summary>記録の後に人が直してあるので、そのまま残す。</summary>
    Edited,
    /// <summary>シーンで使っているので、消さずに残す。</summary>
    InUse,
    /// <summary>控えがないので戻せない。</summary>
    NoCopy,
}

/// <param name="Path">ゲームのフォルダーから見た場所。</param>
/// <param name="Current">今の中身の印。なければ null。</param>
/// <param name="Target">戻した後の中身の印。なくなるなら null。</param>
/// <param name="Note">残した物や、戻せない理由。人に見せる文。なければ空。</param>
internal sealed record DccRestoreItem(string Path,DccRestoreState State,string? Current,string? Target,string Note=""){
    /// <summary>人が直した所を戻すときに、控えの記録へ入れる「元の中身」。直していなければ null の組。</summary>
    internal (bool Has,string? Before) HandEdit{get;init;}
}

/// <summary>どのファイルをどう戻すかの案。実行するまで、何も変えない。</summary>
internal sealed class DccRestorePlan{
    internal required IReadOnlyList<DccRestoreItem> Items{get;init;}
    /// <summary>戻した後の、ファイル以外の状態。</summary>
    internal required DccProjectState State{get;init;}
    /// <summary>戻した後にいる記録。新しい記録を作るなら null。</summary>
    internal string? GoTo{get;init;}
    /// <summary>新しく作る記録の名前。</summary>
    internal string Label{get;init;}="";
    internal string? CancelsPromptId{get;init;}
    /// <summary>人が直した所も戻す案を、もう一度作る。</summary>
    internal required Func<DccRestorePlan> MakeForced{get;init;}

    /// <summary>残すことになる物。</summary>
    internal IEnumerable<DccRestoreItem> Kept=>this.Items.Where(static Item=>Item.State is not(DccRestoreState.Same or DccRestoreState.Restore)||Item.Note.Length>0);
    /// <summary>人が直したために残す物があるか。</summary>
    internal bool HasHandEdits=>this.Items.Any(static Item=>Item.HandEdit.Has);
}

/// <summary>画面で開いている文とのやり取り。</summary>
internal interface IDccOpenDocuments{
    /// <summary>画面で開いているシーンの、保存していない編集も含む文。開いていなければ null。</summary>
    string? SceneText(string Path_);
    /// <summary>シーンのほかに、画面で直している途中で、まだ保存していない文か。</summary>
    bool IsBeingEdited(string Path_);
    /// <summary>画面で開いているシーンを置き換える。シーンの「元に戻す」で戻せるようにする。</summary>
    void ShowScene(string Path_,string Before,string After);
}

internal sealed partial class DccHistory{
    /// <param name="IsUndo">変更を打ち消すなら true、もう一度行うなら false。</param>
    private readonly record struct Step(DccHistoryNode Node,DccFileChange Change,bool IsUndo){
        internal string? Expected=>this.IsUndo?this.Change.After:this.Change.Before;
        internal string? Result=>this.IsUndo?this.Change.Before:this.Change.After;
    }

    /// <summary>案を作る途中の、1 つのファイルの様子。</summary>
    private sealed class Slot{
        internal string? First;
        internal string? Now;
        /// <summary>人が直した所だけを元に直した中身。控えの記録に使う。</summary>
        internal string? Clean;
        internal bool IsTouched;
        internal DccRestoreState? Stop;
        internal string Note="";
        internal bool HasHandEdit;
    }

    internal static bool IsScene(string Path_)=>Path_.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&Path_.EndsWith(".json",StringComparison.OrdinalIgnoreCase);

    /// <summary>今いる記録から <paramref name="NodeId"/> まで、打ち消す変更と、もう一度行う変更を順に並べる。</summary>
    private List<Step> StepsTo(string NodeId){
        var From=this.Tree.PathTo(this.Tree.CurrentNodeId);
        var To=this.Tree.PathTo(NodeId);
        var Shared=0;
        while(Shared<From.Count&&Shared<To.Count&&From[Shared].NodeId==To[Shared].NodeId){Shared++;}
        var Steps=new List<Step>();
        foreach(var Node in From.Skip(Shared).Reverse()){Steps.AddRange(Node.Changes.Select(Change=>new Step(Node,Change,true)));}
        foreach(var Node in To.Skip(Shared)){Steps.AddRange(Node.Changes.Select(Change=>new Step(Node,Change,false)));}
        return Steps;
    }

    /// <summary>まだ記録していない道具の変更を、先に記録する。戻す案を作る前に呼ぶ。</summary>
    internal void Settle(){
        this.AbsorbOutside();
        if(!this.Log.HasPending){return;}
        var Changes=this.Log.Take();
        if(Changes.Length>0){this.Add(T("道具が書いたファイル","Files written by tools","Archivos escritos por herramientas","工具写入的文件","도구가 쓴 파일"),"Author",static _=>{},Changes);}
    }

    /// <summary>1 つ前の記録へ戻す案。前がなければ null。</summary>
    internal DccRestorePlan? PlanUndo(IDccOpenDocuments? Open=null){
        this.Settle();
        if(this.Tree.Nodes[this.Tree.CurrentNodeId].ParentId is not {} Parent){return null;}
        return this.PlanSwitch(Parent,Open);
    }

    /// <summary>戻した記録を、もう一度進める案。先がなければ null。</summary>
    internal DccRestorePlan? PlanRedo(IDccOpenDocuments? Open=null){
        this.Settle();
        if(this.Tree.RedoTarget is not {} Next){return null;}
        return this.PlanSwitch(Next,Open);
    }

    /// <summary>その記録の状態へ切り替える案。</summary>
    internal DccRestorePlan PlanSwitch(string NodeId,IDccOpenDocuments? Open=null,bool IsForced=false)=>new(){
        Items=this.Plan(this.StepsTo(NodeId),Open,IsForced),
        State=this.Tree.Nodes[NodeId].State.Clone(),
        GoTo=NodeId,
        MakeForced=()=>this.PlanSwitch(NodeId,Open,true),
    };

    /// <summary>その記録と今とで違うファイル。戻せるかどうかも調べる。</summary>
    internal IReadOnlyList<DccRestoreItem> Compare(string NodeId,IDccOpenDocuments? Open=null)=>this.Plan(this.StepsTo(NodeId),Open,false);

    /// <summary>その記録から、選んだファイルと状態だけを今へ取り込む案。新しい記録になる。</summary>
    internal DccRestorePlan PlanTake(string NodeId,IReadOnlySet<string> Paths,IReadOnlySet<string> Sections,IDccOpenDocuments? Open=null,bool IsForced=false){
        var Source=this.Tree.Nodes[NodeId];
        var State=this.Tree.CurrentState;
        foreach(var Section in Sections){
            if(Source.State.Sections.TryGetValue(Section,out var Entries)){State.Sections[Section]=new(Entries,StringComparer.Ordinal);}
            else{State.Sections.Remove(Section);}
        }
        return new(){
            Items=this.Plan([..this.StepsTo(NodeId).Where(Step=>Paths.Contains(Step.Change.Path))],Open,IsForced),
            State=State,
            Label=T($"「{Source.Label}」から取り込み",$"Brought in from “{Source.Label}”",$"Traído de «{Source.Label}»",$"从“{Source.Label}”引入",$"‘{Source.Label}’에서 가져오기"),
            MakeForced=()=>this.PlanTake(NodeId,Paths,Sections,Open,true),
        };
    }

    /// <summary>
    /// まだ取り消していない AI の指示のうち、今の並びで一番新しい物。なければ null。
    /// </summary>
    internal DccHistoryNode? LastAiNode(){
        var Path_=this.Tree.PathTo(this.Tree.CurrentNodeId);
        var Cancelled=Path_.Select(static Node=>Node.CancelsPromptId).ToHashSet(StringComparer.Ordinal);
        return Path_.LastOrDefault(Node=>Node.AiPromptId!=null&&Node.ParentId!=null&&!Cancelled.Contains(Node.AiPromptId));
    }

    /// <summary>
    /// 一番新しい AI の指示を取り消す案。AI の後に人が何もしていなければ、その前の記録へ戻る。
    /// 人の作業が後にあれば、それを残して、AI の変更だけを打ち消す新しい記録にする。
    /// </summary>
    internal DccRestorePlan? PlanUndoAi(IDccOpenDocuments? Open=null,bool IsForced=false){
        if(this.LastAiNode() is not {AiPromptId:{} PromptId} Last){return null;}
        if(this.Tree.BeforeAiPrompt(PromptId) is {} Before){
            var Straight=this.PlanSwitch(Before,Open,IsForced);
            return Straight;
        }
        var Steps=new List<Step>();
        var State=this.Tree.CurrentState;
        foreach(var Node in this.Tree.PathTo(this.Tree.CurrentNodeId).Where(Node=>Node.AiPromptId==PromptId&&Node.ParentId!=null).Reverse()){
            Steps.AddRange(Node.Changes.Select(Change=>new Step(Node,Change,true)));
            TakeBack(State,Node.State,this.Tree.Nodes[Node.ParentId!].State);
        }
        return new(){
            Items=this.Plan(Steps,Open,IsForced),
            State=State,
            Label=T("取り消し: ","Undo: ","Deshacer: ","撤销：","취소: ")+Last.Label,
            CancelsPromptId=PromptId,
            MakeForced=()=>this.PlanUndoAi(Open,true)!,
        };
    }

    /// <summary>その後に変わっていない項目だけを、前の値に戻す。</summary>
    private static void TakeBack(DccProjectState State,DccProjectState After,DccProjectState Before){
        foreach(var Section in After.Sections.Keys.Union(Before.Sections.Keys,StringComparer.Ordinal).ToArray()){
            var Now=State.Sections.GetValueOrDefault(Section);
            var Made=After.Sections.GetValueOrDefault(Section);
            var Old=Before.Sections.GetValueOrDefault(Section);
            if(!SameEntries(Now,Made)||SameEntries(Made,Old)){continue;}
            if(Old==null){State.Sections.Remove(Section);}
            else{State.Sections[Section]=new(Old,StringComparer.Ordinal);}
        }
    }

    internal static bool SameEntries(Dictionary<string,string>? Left,Dictionary<string,string>? Right){
        if(Left==null||Right==null){return Left==Right;}
        return Left.Count==Right.Count&&Left.All(Item=>Right.TryGetValue(Item.Key,out var Value)&&Value==Item.Value);
    }

    private string FullPath(string RelativePath)=>Path.Combine(this.GameDirectory,RelativePath);

    private DccRestoreItem[] Plan(IReadOnlyList<Step> Steps,IDccOpenDocuments? Open,bool IsForced){
        var Slots=new Dictionary<string,Slot>(StringComparer.OrdinalIgnoreCase);
        foreach(var Step in Steps){
            var Target=Step.Change.Path;
            if(!DccFileLog.IsTracked(Target)){continue;}
            if(!Slots.TryGetValue(Target,out var File_)){
                File_=this.Look(Target,Open);
                Slots.Add(Target,File_);
            }
            if(File_.Stop!=null){continue;}
            this.Follow(Step,File_,IsForced);
            File_.IsTouched=true;
        }
        this.KeepUsed(Steps,Slots,Open);
        return [..Slots.Select(static Item=>new DccRestoreItem(Item.Key,
            Item.Value.Stop??(Item.Value.First==Item.Value.Now?DccRestoreState.Same:DccRestoreState.Restore),
            Item.Value.First,Item.Value.Now,Item.Value.Note){HandEdit=(Item.Value.HasHandEdit,Item.Value.Clean)}).OrderBy(static Item=>Item.Path,StringComparer.Ordinal)];
    }

    /// <summary>今の中身を読む。後で元へ戻せるよう、控えも取る。</summary>
    private Slot Look(string Target,IDccOpenDocuments? Open){
        string? Stamp;
        if(IsScene(Target)&&Open?.SceneText(Target) is {} Text){Stamp=this.Store.PutText(Text);}
        else{Stamp=this.Store.PutFile(this.FullPath(Target));}
        var Found=new Slot{First=Stamp,Now=Stamp,Clean=Stamp};
        if(Open?.IsBeingEdited(Target)==true){
            Found.Stop=DccRestoreState.Edited;
            Found.Note=T("画面で直している途中です。保存してから、もう一度戻してください","Being edited on screen. Save, then revert again","Se está editando en pantalla. Guarda y vuelve a restaurar","正在界面中编辑。请保存后再次还原","화면에서 편집 중입니다. 저장한 뒤 다시 되돌리세요");
        }
        return Found;
    }

    private void Follow(Step Step,Slot File_,bool IsForced){
        var (Expected,Result)=(Step.Expected,Step.Result);
        if(this.Same(Step.Change.Path,File_.Now,Result)){return;}
        if(Result!=null&&!this.Store.Has(Result)){
            (File_.Stop,File_.Note)=(DccRestoreState.NoCopy,T("前の中身の控えがありません","There is no backup of the previous content","No hay copia del contenido anterior","没有之前内容的备份","이전 내용의 백업이 없습니다"));
            return;
        }
        if(File_.Now!=null&&!this.Store.Has(File_.Now)){
            (File_.Stop,File_.Note)=(DccRestoreState.NoCopy,T("今の中身が大きすぎて控えを取れないため、書き換えません","The current content is too large to back up, so it is not rewritten","El contenido actual es demasiado grande para copiarlo, así que no se reescribe","当前内容过大无法备份，因此不改写","현재 내용이 너무 커서 백업할 수 없으므로 고치지 않습니다"));
            return;
        }
        if(this.Same(Step.Change.Path,File_.Now,Expected)){
            File_.Now=Result;
            if(!File_.HasHandEdit){File_.Clean=File_.First;}
            return;
        }
        if(IsScene(Step.Change.Path)&&File_.Now!=null&&Expected!=null&&Result!=null&&this.MergeScene(File_,Expected,Result,IsForced)){return;}
        // 記録の後に、人が直したか、作ったか、消した。
        if(!File_.HasHandEdit&&File_.Now==File_.First){(File_.HasHandEdit,File_.Clean)=(true,Expected);}
        if(IsForced){
            File_.Now=Result;
            return;
        }
        (File_.Stop,File_.Note)=(DccRestoreState.Edited,File_.Now switch{
            null=>T("記録の後に消してあるので、そのままにします","Deleted after the record, so it is left as is","Se borró después del registro, así que se deja como está","记录之后已删除，因此保持原样","기록 이후에 삭제되어 그대로 둡니다"),
            _ when Expected==null=>T("同じ名前の別のファイルがあるので、残します","Another file with the same name exists, so it is kept","Hay otro archivo con el mismo nombre, así que se conserva","存在同名的其他文件，因此保留","같은 이름의 다른 파일이 있어 남깁니다"),
            _=>T("記録の後に手で直してあるので、残します","Edited by hand after the record, so it is kept","Se modificó a mano después del registro, así que se conserva","记录之后已手动修改，因此保留","기록 이후 손으로 수정되어 남깁니다"),
        });
    }

    /// <summary>道具が変えた所だけを戻し、その後に人が変えた所を残す。シーンとして読めなければ false。</summary>
    private bool MergeScene(Slot File_,string Expected,string Result,bool IsForced){
        if(this.Store.ReadText(Expected) is not {} Base||this.Store.ReadText(Result) is not {} Wanted){return false;}
        var Current=this.Store.ReadText(File_.Now!)!;
        if(DccSceneMerge.Merge(Base,Current,Wanted,IsForced?DccMergeRule.TakeWanted:DccMergeRule.KeepCurrent) is not {} Merged){return false;}
        if(Merged.Conflicts.Count>0){
            if(DccSceneMerge.Merge(Base,this.Store.ReadText(File_.Clean!)!,Wanted,DccMergeRule.RevertCurrent) is {} Clean){
                File_.Clean=this.Store.PutText(Clean.Text);
                File_.HasHandEdit=true;
            }
            if(!IsForced){File_.Note=T("置いた後に変えてある物は、シーンに残します: ","Items changed after placement are kept in the scene: ","Los objetos modificados tras colocarlos se conservan en la escena: ","放置后修改过的物体保留在场景中：","배치한 뒤 바꾼 물체는 씬에 남깁니다: ")+string.Join(T("、",", ",", ","、",", "),Merged.Conflicts.Take(5))+(Merged.Conflicts.Count>5?T($" ほか {Merged.Conflicts.Count-5} 個",$" and {Merged.Conflicts.Count-5} more",$" y {Merged.Conflicts.Count-5} más",$" 另有 {Merged.Conflicts.Count-5} 个",$" 외 {Merged.Conflicts.Count-5}개"):"");}
        }
        File_.Now=this.Store.PutText(Merged.Text);
        return true;
    }

    /// <summary>同じ中身か。Git などが改行を書き換えただけなら、同じとみなす。</summary>
    private bool Same(string Path_,string? Left,string? Right){
        if(Left==Right){return true;}
        if(Left==null||Right==null||Path.GetExtension(Path_).ToLowerInvariant() is not(".cs" or ".json" or ".md" or ".txt" or ".csv" or ".svg" or ".wgsl" or ".hlsl" or ".cgeui")){return false;}
        return this.Store.ReadText(Left) is {} A&&this.Store.ReadText(Right) is {} B&&DccSceneMerge.SameText(A,B);
    }

    /// <summary>
    /// 消そうとしている物を、戻した後のシーンがまだ使っていたら残す。人が別の所に置いたモデルなどが、参照切れにならない。
    /// 一緒に作った材質や絵も残すため、同じ記録で作った物はまとめて残す。
    /// </summary>
    private void KeepUsed(IReadOnlyList<Step> Steps,Dictionary<string,Slot> Slots,IDccOpenDocuments? Open){
        bool IsRemoved(string Path_)=>Slots.TryGetValue(Path_,out var File_)&&File_ is {Stop:null,First:not null,Now:null};
        if(!Slots.Keys.Any(IsRemoved)){return;}
        var Scenes=new List<string>();
        var SceneRoot=this.FullPath("Scenes");
        if(Directory.Exists(SceneRoot)){
            foreach(var Full in Directory.EnumerateFiles(SceneRoot,"*.json",SearchOption.AllDirectories)){
                var Relative=Path.GetRelativePath(this.GameDirectory,Full).Replace('\\','/');
                if(Slots.ContainsKey(Relative)){continue;}
                Scenes.Add(Open?.SceneText(Relative)??System.IO.File.ReadAllText(Full));
            }
        }
        Scenes.AddRange(Slots.Where(static Item=>IsScene(Item.Key)&&Item.Value.Now!=null).Select(Item=>this.Store.ReadText(Item.Value.Now!)??""));
        foreach(var Node in Steps.Select(static Step=>Step.Node).Distinct()){
            var Removed=Node.Changes.Select(static Change=>Change.Path).Where(IsRemoved).ToArray();
            if(!Removed.Any(Path_=>this.IsUsed(Path_,Slots[Path_].First!,Scenes))){continue;}
            foreach(var Path_ in Removed){
                var File_=Slots[Path_];
                (File_.Now,File_.Stop,File_.Note)=(File_.First,DccRestoreState.InUse,T("シーンでまだ使っているので、残します","Still used in a scene, so it is kept","Aún se usa en una escena, así que se conserva","场景仍在使用，因此保留","씬에서 아직 사용 중이라 남깁니다"));
            }
        }
    }

    private bool IsUsed(string Path_,string Stamp,IReadOnlyList<string> Scenes){
        if(IsScene(Path_)){return false;}
        foreach(var Name in this.NamesOf(Path_,Stamp)){
            // シーンの JSON は、日本語を \u の形で書いていることがある。
            var Escaped=JsonEncodedText.Encode(Name).ToString();
            if(Scenes.Any(Text=>Text.Contains(Name,StringComparison.OrdinalIgnoreCase)||Text.Contains(Escaped,StringComparison.OrdinalIgnoreCase))){return true;}
        }
        return false;
    }

    /// <summary>シーンからの呼び名。素材は場所、C# は中の部品の型の名前。</summary>
    private IEnumerable<string> NamesOf(string Path_,string Stamp){
        if(!Path_.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){return [Path_];}
        if(this.Store.ReadText(Stamp) is not {} Code){return [];}
        var Space=SpaceName().Match(Code).Groups[1].Value;
        return TypeName().Matches(Code).Select(Found=>Space.Length==0?"\""+Found.Groups[1].Value+"\"":Space+"."+Found.Groups[1].Value);
    }

    [GeneratedRegex(@"^\s*namespace\s+([\w.]+)",RegexOptions.Multiline)]
    private static partial Regex SpaceName();
    [GeneratedRegex(@"\bstruct\s+(\w+)")]
    private static partial Regex TypeName();
}
