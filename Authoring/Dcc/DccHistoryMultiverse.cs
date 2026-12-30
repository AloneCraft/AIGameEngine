using System.Text.Json;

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

public sealed class DccHistoryNode{
    public required string NodeId{get;init;}
    public string? ParentId{get;init;}
    public required string Label{get;init;}
    public required string Actor{get;init;}
    public string? AiPromptId{get;init;}
    public required DccProjectState State{get;init;}
    public List<string> Children{get;init;}=[];
    public string? LastVisitedChildId{get;set;}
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
        this.ActiveNodeId=Root.NodeId;
        this.NextSequence=1;
    }

    private DccHistoryTree(string ActiveNodeId,int NextSequence,IEnumerable<DccHistoryNode> Nodes){
        foreach(var Node in Nodes){
            this.NodeMap[Node.NodeId]=Node;
        }
        if(!this.NodeMap.ContainsKey(ActiveNodeId)){
            throw new InvalidDataException($"History JSON current node '{ActiveNodeId}' does not exist.");
        }
        this.ActiveNodeId=ActiveNodeId;
        this.NextSequence=NextSequence;
    }

    public string Commit(string Label,string Actor,Action<DccProjectState> Mutate,string? AiPromptId=null){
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
            State=NextState
        };
        this.NodeMap[NewId]=Child;
        Parent.Children.Add(NewId);
        Parent.LastVisitedChildId=NewId;
        this.ActiveNodeId=NewId;
        return NewId;
    }

    public bool Undo(){
        var Current=this.NodeMap[this.ActiveNodeId];
        if(Current.ParentId is null){
            return false;
        }
        var Parent=this.NodeMap[Current.ParentId];
        Parent.LastVisitedChildId=Current.NodeId;
        this.ActiveNodeId=Parent.NodeId;
        return true;
    }

    public bool Redo(){
        var Current=this.NodeMap[this.ActiveNodeId];
        if(Current.Children.Count==0){
            return false;
        }
        string TargetId;
        if(Current.LastVisitedChildId is not null&&this.NodeMap.ContainsKey(Current.LastVisitedChildId)){
            TargetId=Current.LastVisitedChildId;
        }else{
            TargetId=Current.Children[^1];
        }
        Current.LastVisitedChildId=TargetId;
        this.ActiveNodeId=TargetId;
        return true;
    }

    public bool SwitchTo(string NodeId){
        if(!this.NodeMap.TryGetValue(NodeId,out var Target)){
            return false;
        }
        if(Target.ParentId is not null&&this.NodeMap.TryGetValue(Target.ParentId,out var Parent)){
            Parent.LastVisitedChildId=Target.NodeId;
        }
        this.ActiveNodeId=Target.NodeId;
        return true;
    }

    public bool UndoAiPrompt(string AiPromptId){
        if(string.IsNullOrWhiteSpace(AiPromptId)){
            return false;
        }
        var Cursor=this.NodeMap[this.ActiveNodeId];
        var MatchedAny=false;
        while(Cursor.ParentId is not null&&string.Equals(Cursor.AiPromptId,AiPromptId,StringComparison.Ordinal)){
            MatchedAny=true;
            var Parent=this.NodeMap[Cursor.ParentId];
            Parent.LastVisitedChildId=Cursor.NodeId;
            Cursor=Parent;
        }
        if(!MatchedAny){
            return false;
        }
        this.ActiveNodeId=Cursor.NodeId;
        return true;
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
        File.WriteAllText(TempPath,this.ToJson()+"\n",new System.Text.UTF8Encoding(false));
        File.Move(TempPath,FilePath,overwrite:true);
    }

    public static DccHistoryTree? TryLoadFromFile(string FilePath){
        if(string.IsNullOrWhiteSpace(FilePath)||!File.Exists(FilePath)){return null;}
        try{
            var Json=File.ReadAllText(FilePath,System.Text.Encoding.UTF8);
            return ReadJson(Json);
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException){
            return null;
        }
    }
}
