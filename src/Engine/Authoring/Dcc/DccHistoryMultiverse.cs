using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public sealed class DccProjectState{
    public Dictionary<string,Dictionary<string,string>> Sections{get;set;}=new(StringComparer.Ordinal);

    public DccProjectState Clone(){
        var Copy=new DccProjectState();
        foreach(var (SectionName,Entries) in this.Sections){
            var SectionCopy=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var (Key,Value) in Entries){
                SectionCopy[Key]=Value;
            }
            Copy.Sections[SectionName]=SectionCopy;
        }
        return Copy;
    }
}

/// <summary>1 つのファイルの前後。中身は置き場に置き、ここには印だけを持つ。</summary>
/// <param name="Path">ゲームのフォルダーから見た場所。区切りは「/」。</param>
/// <param name="Before">変える前の中身の印。なかったなら null。</param>
/// <param name="After">変えた後の中身の印。消したなら null。</param>
public sealed record DccFileChange(string Path,string? Before,string? After);

public sealed class DccHistoryNode{
    public required string NodeId{get;init;}
    public string? ParentId{get;set;}
    public required string Label{get;init;}
    public required string Actor{get;init;}
    public string? AiPromptId{get;init;}
    public required DccProjectState State{get;init;}
    public List<string> Children{get;init;}=[];
    public string? LastVisitedChildId{get;set;}
    /// <summary>この記録で変わったゲームのファイル。</summary>
    public List<DccFileChange> Changes{get;init;}=[];
    /// <summary>記録した時刻。前の版の記録にはない。</summary>
    public DateTimeOffset? At{get;init;}
    /// <summary>この記録が取り消した AI の指示。</summary>
    public string? CancelsPromptId{get;init;}
}

public sealed record DccBranchDiffEntry(string Section,string Key,IReadOnlyDictionary<string,string?> ValuesByNodeId);

file sealed class DccHistorySnapshotDto{
    public required string CurrentNodeId{get;init;}
    public int NextSequence{get;init;}
    public required List<DccHistoryNode> Nodes{get;init;}
}

public sealed class DccHistoryTree{
    private static readonly JsonSerializerOptions JsonOptions=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        WriteIndented=true
    };

    private readonly Dictionary<string,DccHistoryNode> NodeMap=new(StringComparer.Ordinal);
    private string ActiveNodeId;
    private int NextSequence;

    public string CurrentNodeId=>this.ActiveNodeId;
    /// <summary>次に付ける記録の番号。</summary>
    public int NextNumber=>this.NextSequence;
    /// <summary>一番古い記録。古い記録を落とすと替わる。</summary>
    public string RootId{get;private set;}
    public DccProjectState CurrentState=>this.NodeMap[this.ActiveNodeId].State.Clone();
    public IReadOnlyDictionary<string,DccHistoryNode> Nodes=>this.NodeMap;

    public DccHistoryTree(DccProjectState InitialState,string InitialLabel="Initial"){
        ArgumentNullException.ThrowIfNull(InitialState);
        var Root=new DccHistoryNode{
            NodeId="node-0",
            ParentId=null,
            Label=InitialLabel,
            Actor="System",
            AiPromptId=null,
            State=InitialState.Clone()
        };
        this.NodeMap[Root.NodeId]=Root;
        this.RootId=Root.NodeId;
        this.ActiveNodeId=Root.NodeId;
        this.NextSequence=1;
    }

    private DccHistoryTree(string ActiveNodeId,int NextSequence,IEnumerable<DccHistoryNode> Nodes){
        foreach(var Node in Nodes){
            if(Node?.State?.Sections==null||Node.Children==null||Node.Changes==null||!this.NodeMap.TryAdd(Node.NodeId,Node)){throw new InvalidDataException(T("履歴の記録が壊れています。","The history record is corrupted.","El registro del historial está dañado.","历史记录已损坏。","기록이 손상되었습니다."));}
        }
        if(ActiveNodeId==null||!this.NodeMap.ContainsKey(ActiveNodeId)){
            throw new InvalidDataException($"History JSON current node '{ActiveNodeId}' does not exist.");
        }
        var Roots=this.NodeMap.Values.Where(static Node=>Node.ParentId==null).ToArray();
        if(Roots.Length!=1){throw new InvalidDataException(T("履歴の始まりが 1 つではありません。","The history does not have exactly one start.","El historial no tiene un único punto de partida.","历史的起点不是 1 个。","기록의 시작이 하나가 아닙니다."));}
        this.RootId=Roots[0].NodeId;
        // 親と子のつながりが、始まりから全部をちょうど 1 回ずつ通ることを確かめる。
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        var Waiting=new Stack<string>([this.RootId]);
        while(Waiting.TryPop(out var Id)){
            if(!Seen.Add(Id)){throw new InvalidDataException(T("履歴のつながりが輪になっています。","The history links form a loop.","Los enlaces del historial forman un bucle.","历史的关联形成了环。","기록의 연결이 고리를 이룹니다."));}
            foreach(var Child in this.NodeMap[Id].Children){
                if(Child==null||!this.NodeMap.TryGetValue(Child,out var Found)||Found.ParentId!=Id){throw new InvalidDataException(T("履歴のつながりが切れています。","The history links are broken.","Los enlaces del historial están rotos.","历史的关联已断开。","기록의 연결이 끊겼습니다."));}
                Waiting.Push(Child);
            }
        }
        if(Seen.Count!=this.NodeMap.Count){throw new InvalidDataException(T("履歴のつながりが切れています。","The history links are broken.","Los enlaces del historial están rotos.","历史的关联已断开。","기록의 연결이 끊겼습니다."));}
        this.ActiveNodeId=ActiveNodeId;
        this.NextSequence=Math.Max(NextSequence,1+this.NodeMap.Keys.Max(NumberOf));
    }

    /// <summary>「node-12」の 12。</summary>
    internal static int NumberOf(string NodeId){
        if(int.TryParse(NodeId.AsSpan(NodeId.LastIndexOf('-')+1),out var Number)){return Number;}
        return 0;
    }

    public string Commit(string Label,string Actor,Action<DccProjectState> Mutate,string? AiPromptId=null,IEnumerable<DccFileChange>? Changes=null,string? CancelsPromptId=null){
        ArgumentNullException.ThrowIfNull(Mutate);
        var Parent=this.NodeMap[this.ActiveNodeId];
        var NextState=Parent.State.Clone();
        Mutate(NextState);
        var NewId=$"node-{this.NextSequence}";
        this.NextSequence++;
        var Child=new DccHistoryNode{
            NodeId=NewId,
            ParentId=Parent.NodeId,
            Label=Label,
            Actor=Actor,
            AiPromptId=AiPromptId,
            State=NextState,
            Changes=[..Changes??[]],
            At=DateTimeOffset.Now,
            CancelsPromptId=CancelsPromptId
        };
        this.NodeMap[NewId]=Child;
        Parent.Children.Add(NewId);
        Parent.LastVisitedChildId=NewId;
        this.ActiveNodeId=NewId;
        return NewId;
    }

    public bool Undo(){
        if(this.NodeMap[this.ActiveNodeId].ParentId is not {} ParentId){return false;}
        return this.SwitchTo(ParentId);
    }

    public bool Redo(){
        if(this.RedoTarget is not {} Target){return false;}
        return this.SwitchTo(Target);
    }

    public bool SwitchTo(string NodeId){
        if(!this.NodeMap.TryGetValue(NodeId,out var Target)){
            return false;
        }
        // 前にいた枝と、行き先の枝の両方を覚える。「やり直す」が、最後に通った枝へ進む。
        this.RememberPath(this.NodeMap[this.ActiveNodeId]);
        this.RememberPath(Target);
        this.ActiveNodeId=Target.NodeId;
        return true;
    }

    private void RememberPath(DccHistoryNode Node){
        for(;Node.ParentId is {} ParentId;Node=this.NodeMap[ParentId]){this.NodeMap[ParentId].LastVisitedChildId=Node.NodeId;}
    }

    /// <summary>「やり直す」で進む先。先がなければ null。</summary>
    public string? RedoTarget{
        get{
            var Current=this.NodeMap[this.ActiveNodeId];
            if(Current.LastVisitedChildId is {} Last&&Current.Children.Contains(Last)){return Last;}
            return Current.Children.LastOrDefault();
        }
    }

    /// <summary>始まりからその記録までの並び。両端を含む。</summary>
    public IReadOnlyList<DccHistoryNode> PathTo(string NodeId){
        var Path_=new List<DccHistoryNode>();
        for(var Id=NodeId;Id!=null;Id=this.NodeMap[Id].ParentId){Path_.Add(this.NodeMap[Id]);}
        Path_.Reverse();
        return Path_;
    }

    /// <summary>
    /// 一番古い記録を 1 つ落とす。今いる所までの道は、始まりの側から落とす。落とせる物がなければ false。
    /// </summary>
    internal bool DropOldest(){
        var Root=this.NodeMap[this.RootId];
        if(this.RootId!=this.ActiveNodeId&&Root.Children.Count==1){
            var Next=this.NodeMap[Root.Children[0]];
            Next.ParentId=null;
            // ここより前へは戻れないので、前後の控えも要らない。
            Next.Changes.Clear();
            this.NodeMap.Remove(this.RootId);
            this.RootId=Next.NodeId;
            return true;
        }
        var Current=this.PathTo(this.ActiveNodeId).Select(static Node=>Node.NodeId).ToHashSet(StringComparer.Ordinal);
        var Oldest=this.NodeMap.Values.Where(Node=>Node.Children.Count==0&&!Current.Contains(Node.NodeId)).MinBy(static Node=>NumberOf(Node.NodeId));
        if(Oldest==null){return false;}
        var Parent=this.NodeMap[Oldest.ParentId!];
        Parent.Children.Remove(Oldest.NodeId);
        if(Parent.LastVisitedChildId==Oldest.NodeId){Parent.LastVisitedChildId=null;}
        this.NodeMap.Remove(Oldest.NodeId);
        return true;
    }

    public bool UndoAiPrompt(string AiPromptId){
        if(string.IsNullOrWhiteSpace(AiPromptId)){
            return false;
        }
        if(this.BeforeAiPrompt(AiPromptId) is not {} Target){return false;}
        return this.SwitchTo(Target);
    }

    /// <summary>今いる所から続く、その AI の指示の記録を、全部戻した所。今いる所がその指示の記録でなければ null。</summary>
    internal string? BeforeAiPrompt(string AiPromptId){
        var Cursor=this.NodeMap[this.ActiveNodeId];
        while(Cursor.ParentId is {} ParentId&&string.Equals(Cursor.AiPromptId,AiPromptId,StringComparison.Ordinal)){Cursor=this.NodeMap[ParentId];}
        if(Cursor.NodeId==this.ActiveNodeId){return null;}
        return Cursor.NodeId;
    }

    public IReadOnlyList<DccBranchDiffEntry> CompareBranches(IReadOnlyList<string> NodeIds){
        ArgumentNullException.ThrowIfNull(NodeIds);
        var AllSections=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var NodeId in NodeIds){
            if(!this.NodeMap.TryGetValue(NodeId,out var Node)){
                throw new KeyNotFoundException($"Branch node '{NodeId}' does not exist.");
            }
            foreach(var Section in Node.State.Sections.Keys){
                AllSections.Add(Section);
            }
        }
        var Result=new List<DccBranchDiffEntry>();
        foreach(var Section in AllSections){
            var AllKeys=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var NodeId in NodeIds){
                if(this.NodeMap[NodeId].State.Sections.TryGetValue(Section,out var Map)){
                    foreach(var Key in Map.Keys){
                        AllKeys.Add(Key);
                    }
                }
            }
            foreach(var Key in AllKeys){
                var Values=new Dictionary<string,string?>(StringComparer.Ordinal);
                string? First=null;
                var HasFirst=false;
                var Differs=false;
                foreach(var NodeId in NodeIds){
                    string? Value=null;
                    if(this.NodeMap[NodeId].State.Sections.TryGetValue(Section,out var Map)&&Map.TryGetValue(Key,out var Found)){
                        Value=Found;
                    }
                    Values[NodeId]=Value;
                    if(!HasFirst){
                        First=Value;
                        HasFirst=true;
                    }else{
                        if(!string.Equals(First,Value,StringComparison.Ordinal)){
                            Differs=true;
                        }
                    }
                }
                if(Differs){
                    Result.Add(new DccBranchDiffEntry(Section,Key,Values));
                }
            }
        }
        return Result;
    }

    public string MergeCherryPick(string BaseNodeId,IReadOnlyDictionary<string,string> SectionSources,string Label){
        if(!this.NodeMap.TryGetValue(BaseNodeId,out var BaseNode)){
            throw new KeyNotFoundException($"Base node '{BaseNodeId}' does not exist.");
        }
        ArgumentNullException.ThrowIfNull(SectionSources);
        var Merged=BaseNode.State.Clone();
        foreach(var (Section,SourceNodeId) in SectionSources){
            if(!this.NodeMap.TryGetValue(SourceNodeId,out var SourceNode)){
                throw new KeyNotFoundException($"Source branch node '{SourceNodeId}' does not exist.");
            }
            if(SourceNode.State.Sections.TryGetValue(Section,out var SourceEntries)){
                var Copied=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(var (Key,Value) in SourceEntries){
                    Copied[Key]=Value;
                }
                Merged.Sections[Section]=Copied;
            }else{
                Merged.Sections.Remove(Section);
            }
        }
        this.SwitchTo(BaseNodeId);
        return this.Commit(Label,"Merge",State=>{
            State.Sections.Clear();
            foreach(var (Section,Entries) in Merged.Sections){
                State.Sections[Section]=new Dictionary<string,string>(Entries,StringComparer.Ordinal);
            }
        });
    }

    public string ToJson(){
        var Snapshot=new DccHistorySnapshotDto{
            CurrentNodeId=this.ActiveNodeId,
            NextSequence=this.NextSequence,
            Nodes=[..this.NodeMap.Values.OrderBy(static Node=>Node.NodeId,StringComparer.Ordinal)]
        };
        return JsonSerializer.Serialize(Snapshot,JsonOptions);
    }

    public static DccHistoryTree ReadJson(string Json){
        var Snapshot=JsonSerializer.Deserialize<DccHistorySnapshotDto>(Json,JsonOptions);
        if(Snapshot is null||Snapshot.Nodes is null||Snapshot.Nodes.Count==0){
            throw new InvalidDataException("History JSON is invalid or empty.");
        }
        return new DccHistoryTree(Snapshot.CurrentNodeId,Snapshot.NextSequence,Snapshot.Nodes);
    }

    public void SaveToFile(string FilePath){
        ArgumentException.ThrowIfNullOrWhiteSpace(FilePath);
        var Dir=Path.GetDirectoryName(FilePath);
        if(!string.IsNullOrEmpty(Dir)){Directory.CreateDirectory(Dir);}
        var TempPath=FilePath+".tmp";
        System.IO.File.WriteAllText(TempPath,this.ToJson()+"\n",new System.Text.UTF8Encoding(false));
        System.IO.File.Move(TempPath,FilePath,overwrite:true);
    }

    public static DccHistoryTree? TryLoadFromFile(string FilePath){
        if(string.IsNullOrWhiteSpace(FilePath)||!System.IO.File.Exists(FilePath)){return null;}
        try{
            var Json=File.ReadAllText(FilePath,System.Text.Encoding.UTF8);
            return ReadJson(Json);
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException){
            return null;
        }
    }
}
