namespace AIGameEngine.UnrealImport.Code;
/// <summary>動きの図（AnimGraph）を、姿勢を作る節の木に直す。値は毎フレーム計算するので、式のまま渡す。</summary>
internal sealed partial class Emitter{
    private static readonly GraphType RealType=new("real");
    private static readonly GraphType BoolType=new("bool");
    private static readonly GraphType IntType=new("int");
    private static readonly GraphType ObjectType=new("object");
    private void WritePoses(){
        if(this.Code.Poses is not { } Graph_||Graph_.Nodes.Find(static Node=>Node.Kind=="AnimGraphNode_Root") is not { } Root){ return; }
        this.Begin("姿を作る","internal override 節? 姿を作る()");
        this.InFunction=true;
        var Kept=new List<string>();
        foreach(var Node in Graph_.All().Where(static Node=>Node.Kind=="AnimGraphNode_SaveCachedPose")){ Kept.Add("new 覚える("+Names.Quote(Node.Text("CacheName"))+","+this.Pose(Node.In("Pose"))+")"); }
        this.Line("return new 図の木("+string.Join(",",[this.Pose(Root.In("Result")),.. Kept])+");");
        this.Finish();
    }
    private static string Lambda(string Text)=>"()=>"+Text;
    /// <summary>節の値。図の変数とのつながり、線、線の既定値、節に書いた値の順に探す。</summary>
    private string? Setting(GraphNode Node,string Name,GraphType Type,string? Key=null){
        if(Bindings(Node).GetValueOrDefault(Name) is { } Path){ return this.Bound(Path,Type); }
        var Pin=Node.In(Name);
        if(Pin is { Links.Count:>0 }||Pin is { Parts.Count:>0 }){ return this.Convert(this.Value(Pin),Pin.Type,Type); }
        if(Pin is { Hidden:false }&&(Pin.Default.Length>0||Pin.DefaultObject.Length>0)){ return this.Convert(this.Value(Pin),Pin.Type,Type); }
        var Written=UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault(Key??Name);
        if(Written is null){ return null; }
        return Names.Literal(Type,UnrealText.Unquote(Written));
    }
    private static Dictionary<string,string[]> Bindings(GraphNode Node){
        var Result=new Dictionary<string,string[]>(StringComparer.Ordinal);
        foreach(var Child in Node.Values.Children.Where(static Item=>Item.Name.StartsWith("AnimGraphNodeBinding",StringComparison.Ordinal))){
            foreach(var Row in UnrealText.Struct(Child.Get("PropertyBindings")).Values){
                var Pair=UnrealText.Struct(Row).Values.ToArray();
                if(Pair.Length<2){ continue; }
                var Path=UnrealText.Struct(UnrealText.Struct(Pair[1]).GetValueOrDefault("PropertyPath")).Values.Select(UnrealText.Unquote).ToArray();
                if(Path.Length>0){ Result[UnrealText.Unquote(Pair[0])]=Path; }
            }
        }
        return Result;
    }
    /// <summary>変数か関数から始まり、項目をたどる値。</summary>
    private string Bound(string[] Path,GraphType Wanted){
        string Text;
        GraphType Type;
        if(this.Code.FindVariable(Path[0]) is { } Found){ (Text,Type)=("this."+Found.Variable.Name,Found.Variable.Type); } else if(this.Code.FindFunction(Path[0]) is { } Function&&Function.Signature.Outputs.Count==1){
            (Text,Type)=("this."+Function.Signature.Method+"()",Function.Signature.Outputs[0].Type);
        } else {
            this.Lack("図の値："+string.Join('.',Path));
            return Names.Literal(Wanted,"");
        }
        foreach(var Name in Path.Skip(1)){
            if(!Names.Members(Type).Exists(Item=>Names.Identifier(Item.Name)==Names.Identifier(Name))){
                this.Lack("図の値："+string.Join('.',Path));
                return Names.Literal(Wanted,"");
            }
            Type=Names.Members(Type).Find(Item=>Names.Identifier(Item.Name)==Names.Identifier(Name)).Type;
            Text+="."+Names.Identifier(Name);
        }
        return this.Convert(Text,Type,Wanted);
    }
    private string Real_(GraphNode Node,string Name,string Fallback="0",string? Key=null)=>Lambda(this.Setting(Node,Name,RealType,Key)??Fallback);
    private string Asset(GraphNode Node,string Name)=>Lambda(this.Setting(Node,Name,ObjectType)??"default(物)");
    /// <summary>並びの値の 1 つ。線は「名前_番号」、書いた値は「(1,2,…)」。</summary>
    private string Item(GraphNode Node,string Name,int Index,string Fallback){
        if(this.Setting(Node,Name+"_"+Index,RealType) is { } Text){ return Lambda(Text); }
        var Rows=UnrealText.Struct(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault(Name)).Values.ToArray();
        if(Index<Rows.Length){ return Lambda(Names.Literal(RealType,Rows[Index])); }
        return Lambda(Fallback);
    }
    private static string Word(GraphNode Node,string Name,string Fallback)=>UnrealText.Unquote(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault(Name,Fallback));
    /// <summary>効き目の割合。数か、真偽で決める。</summary>
    private string Alpha(GraphNode Node){
        switch(Word(Node,"AlphaInputType","Float")){
            case "Bool":return Lambda("変える.へ_LogicalScalar("+(this.Setting(Node,"bAlphaBoolEnabled",BoolType)??"true")+")");
            case "Curve":
                this.Lack("図の値：動きの曲線");
                return Lambda("1");
            default:return this.Real_(Node,"Alpha","1");
        }
    }
    private static bool IsPose(GraphPin Pin)=>!Pin.Output&&Pin.Type.ObjectName.EndsWith("PoseLink",StringComparison.Ordinal);
    private string Pose(GraphPin? Pin){
        while(Pin is { Links.Count:>0 }){
            var From=Pin.Links[0].Node;
            if(From.Kind!="K2Node_Knot"){ return this.Pose(From); }
            Pin=From.Pins.Find(static Item=>!Item.Output);
        }
        return "new 静止()";
    }
    private static int Children(GraphNode Node,string Name){
        var Count=0;
        while(Node.In(Name+"_"+Count) is not null){ Count++; }
        return Count;
    }
    private string Pose(GraphNode Node){
        foreach(var Name in (ReadOnlySpan<string>)["InitialUpdateFunction","BecomeRelevantFunction","UpdateFunction"]){
            if(Node.Values.Get(Name) is not null){ this.Lack("図の節の関数："+Name); }
        }
        switch(Node.Kind["AnimGraphNode_".Length..]){
            case "SequencePlayer":
                return "new 流す("+this.Asset(Node,"Sequence")+"){ 速さ="+this.Real_(Node,"PlayRate","1")+",繰り返す="+Lambda(this.Setting(Node,"bLoopAnimation",BoolType)??"true")+",始め="+this.Real_(Node,"StartPosition")+" }";
            case "SequenceEvaluator":return "new 時刻で("+this.Asset(Node,"Sequence")+","+this.Real_(Node,"ExplicitTime")+")";
            case "BlendSpacePlayer":return "new 混ぜ表で("+this.Asset(Node,"BlendSpace")+","+this.Real_(Node,"X")+","+this.Real_(Node,"Y")+"){ 速さ="+this.Real_(Node,"PlayRate","1")+" }";
            case "RotationOffsetBlendSpace":
                return "new 混ぜ表で("+this.Asset(Node,"BlendSpace")+","+this.Real_(Node,"X")+","+this.Real_(Node,"Y")+"){ 速さ="+this.Real_(Node,"PlayRate","1")+",元="+this.Pose(Node.In("BasePose"))+",割合="+this.Alpha(Node)+" }";
            case "BlendListByInt":return this.Choose(Node,this.Setting(Node,"ActiveChildIndex",IntType)??"0");
            case "BlendListByBool":return this.Choose(Node,this.Setting(Node,"bActiveValue",BoolType)??"false");
            case "TwoWayBlend":return "混ぜる.二つ("+this.Pose(Node.In("A"))+","+this.Pose(Node.In("B"))+","+this.Alpha(Node)+")";
            case "MultiWayBlend":
                return "new 混ぜる(["+string.Join(",",Enumerable.Range(0,Children(Node,"Poses")).Select(Index=>"("+this.Item(Node,"DesiredAlphas",Index,"0")+","+this.Pose(Node.In("Poses_"+Index))+")"))+"])";
            case "ApplyAdditive":
            case "ApplyMeshSpaceAdditive":return "new 足す節("+this.Pose(Node.In("Base"))+","+this.Pose(Node.In("Additive"))+","+this.Alpha(Node)+")";
            case "LayeredBoneBlend":return this.Layers(Node);
            case "ModifyBone":return this.Bone(Node);
            case "LocalToComponentSpace":return this.Pose(Node.In("LocalPose"));
            case "ComponentToLocalSpace":return this.Pose(Node.In("ComponentPose"));
            case "Inertialization":return this.Pose(Node.In("Source"));
            case "ModifyCurve":return this.Pose(Node.In("SourcePose"));
            case "UseCachedPose":return "new 思い出す("+Names.Quote(Node.Text("NameOfCache"))+")";
            case "Slot":return "new 差し込む("+Names.Quote(Word(Node,"SlotName","DefaultSlot"))+","+this.Pose(Node.In("Source"))+")";
            case "Mirror":return "new 鏡("+this.Pose(Node.In("Source"))+","+Lambda(this.Setting(Node,"bMirror",BoolType)??"true")+")";
            case "CopyPoseFromMesh":{
                var Attached="false";
                if(UnrealText.Bool(Word(Node,"bUseAttachedParent","False"),false)){ Attached="true"; }
                return "new 写す("+this.Partner(Node)+","+Attached+")";
            }
            case "RetargetPoseFromMesh":return "new 移す("+this.Partner(Node)+","+this.Asset(Node,"IKRetargeterAsset")+")";
            case "StateMachine":return this.Machine(Node);
            default:{
                var Kind=Node.Kind["AnimGraphNode_".Length..];
                this.Lack("図の節："+Kind);
                if(Node.Pins.Find(static Pin=>IsPose(Pin)&&Pin.Links.Count>0) is { } Before){ return "new まだの節("+Names.Quote(Kind)+","+this.Pose(Before)+")"; }
                return "new まだの節("+Names.Quote(Kind)+")";
            }
        }
    }
    /// <summary>姿勢を写す元の体。つないでいなければ、親の体を使う。</summary>
    private string Partner(GraphNode Node){
        if(this.Setting(Node,"SourceMeshComponent",ObjectType) is { } Text&&Text!="default"&&Text!="default(物)"){ return Lambda(Text); }
        return "null";
    }
    private string Choose(GraphNode Node,string Which){
        var Rows=Enumerable.Range(0,Children(Node,"BlendPose")).Select(Index=>"("+this.Item(Node,"BlendTime",Index,"数学.数(1,10)")+","+this.Pose(Node.In("BlendPose_"+Index))+")");
        var Reset="";
        if(Word(Node,"ChildUpateMode","Default").StartsWith("ResetChild",StringComparison.Ordinal)){ Reset="{ 始めから=true }"; }
        return "new 選ぶ("+Lambda(Which)+","+Names.Quote(Word(Node,"BlendType","HermiteCubic"))+",["+string.Join(",",Rows)+"])"+Reset;
    }
    private string Layers(GraphNode Node){
        var Setup=UnrealText.Struct(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault("LayerSetup")).Values.ToArray();
        var Rows=Enumerable.Range(0,Children(Node,"BlendPoses")).Select(Index=>{
            var Branches="";
            if(Index<Setup.Length){
                Branches=string.Join(",",UnrealText.Struct(UnrealText.Struct(Setup[Index]).GetValueOrDefault("BranchFilters")).Values.Select(static Text=>{
                    var Row=UnrealText.Struct(Text);
                    return "("+Names.Quote(UnrealText.Unquote(Row.GetValueOrDefault("BoneName","")))+","+(int)UnrealText.Number(Row.GetValueOrDefault("BlendDepth"),0)+")";
                }));
            }
            return "("+this.Pose(Node.In("BlendPoses_"+Index))+","+this.Item(Node,"BlendWeights",Index,"1")+",["+Branches+"])";
        });
        var Whole="false";
        if(UnrealText.Bool(Word(Node,"bMeshSpaceRotationBlend","False"),false)){ Whole="true"; }
        return "new 骨で分ける("+this.Pose(Node.In("BasePose"))+",["+string.Join(",",Rows)+"],"+Whole+")";
    }
    private string Bone(GraphNode Node){
        var Name=UnrealText.Unquote(UnrealText.Struct(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault("BoneToModify")).GetValueOrDefault("BoneName",""));
        var Move=this.Setting(Node,"Translation",new("struct","/Script/CoreUObject.Vector"))??"default(Vector)";
        var Turn=this.Setting(Node,"Rotation",new("struct","/Script/CoreUObject.Rotator"))??"default(Rotator)";
        return "new 骨を動かす("+this.Pose(Node.In("ComponentPose"))+","+Names.Quote(Name)+","+Names.Quote(Word(Node,"TranslationMode","BMM_Ignore"))+","+Lambda(Move)+","+Names.Quote(Word(Node,"RotationMode","BMM_Ignore"))+","+Lambda(Turn)+","+this.Alpha(Node)+")";
    }
    private string Machine(GraphNode Node){
        if(Node.Inner is not { } Inside){ return "new 静止()"; }
        var States=Inside.Nodes.Where(static Item=>Item.Kind=="AnimStateNode").ToList();
        var Rows=States.Select(State=>{
            var Reset="";
            if(UnrealText.Bool(State.Values.Get("bAlwaysResetOnEntry"),false)){ Reset=",true"; }
            var Result=State.Inner?.Nodes.Find(static Item=>Item.Kind=="AnimGraphNode_StateResult");
            var Notes=new List<string>();
            foreach(var (Key,Field) in (ReadOnlySpan<(string,string)>)[("StateEntered","入った"),("StateLeft","出た")]){
                var Name=UnrealText.Unquote(UnrealText.Struct(State.Values.Get(Key)).GetValueOrDefault("NotifyName",""));
                if(Name.Length>0){ Notes.Add(Field+"="+Names.Quote(Name)); }
            }
            var Tail="";
            if(Notes.Count>0){ Tail="{ "+string.Join(",",Notes)+" }"; }
            return "new 状態("+Names.Quote(State.Inner?.Name??State.Name)+","+this.Pose(Result?.In("Result"))+Reset+")"+Tail;
        }).ToArray();
        var Moves=new List<string>();
        foreach(var Move in Inside.Nodes.Where(static Item=>Item.Kind=="AnimStateTransitionNode").OrderBy(static Item=>UnrealText.Number(Item.Values.Get("PriorityOrder"),1))){
            var To=Move.Out("Out")?.Links.FirstOrDefault()?.Node;
            var From=Move.In("In")?.Links.FirstOrDefault()?.Node;
            if(To is null||From is null||UnrealText.Bool(Move.Values.Get("bDisabled"),false)){ continue; }
            var Rule="null";
            if(!UnrealText.Bool(Move.Values.Get("bAutomaticRuleBasedOnSequencePlayerInState"),false)){
                Rule=Lambda("false");
                if(Move.Inner?.Nodes.Find(static Item=>Item.Kind=="AnimGraphNode_TransitionResult") is { } Result){ Rule=Lambda(this.Setting(Result,"bCanEnterTransition",BoolType)??"false"); }
            }
            foreach(var Source_ in Sources(From,States)){
                if(!States.Contains(To)){ continue; }
                Moves.Add("new 移り("+States.IndexOf(Source_)+","+States.IndexOf(To)+","+Names.Number(UnrealText.Number(Move.Values.Get("CrossfadeDuration"),0.2))+","+Names.Quote(Move.Values.Get("BlendMode")??"HermiteCubic")+","+Rule+")");
            }
        }
        var First=Math.Max(States.IndexOf(Inside.Nodes.Find(static Item=>Item.Kind=="AnimStateEntryNode")?.Out("Entry")?.Links.FirstOrDefault()?.Node!),0);
        return "new 状態機械("+Names.Quote(Inside.Name)+","+First+",["+string.Join(",",Rows)+"],["+string.Join(",",Moves)+"])";
    }
    /// <summary>別名（いくつかの状態をまとめた印）から出る移り方は、元の状態それぞれから出る。</summary>
    private static IEnumerable<GraphNode> Sources(GraphNode From,List<GraphNode> States){
        if(From.Kind!="AnimStateAliasNode"){ return States.Where(Item=>Item==From); }
        if(UnrealText.Bool(From.Values.Get("bGlobalAlias"),false)){ return States; }
        var Names_=UnrealText.Struct(From.Values.Get("AliasedStateNodes")).Values.Select(static Text=>UnrealText.Reference(Text)??"").Select(static Text=>Text[(Text.LastIndexOfAny(['.',':'])+1)..]).ToHashSet(StringComparer.Ordinal);
        return States.Where(Item=>Names_.Contains(Item.Name));
    }
    /// <summary>図の中から、状態機械などの今の様子を聞く。</summary>
    private string Getter(GraphNode Node,GraphPin Pin){
        var Name=Node.Member("FunctionReference").Name;
        var Source_=UnrealText.Reference(Node.Values.Get("SourceNode"))??"";
        Source_=Source_[(Source_.LastIndexOfAny(['.',':'])+1)..];
        var Machine=this.Code.Chain().SelectMany(static Item=>Item.Poses?.All()??[]).FirstOrDefault(Item=>Item.Name==Source_)?.Inner?.Name??"";
        switch(Name){
            case "GetInstanceCurrentStateElapsedTime":return "this.世.機械の経過(this.self,"+Names.Quote(Machine)+")";
            case "GetRelevantAnimTimeRemaining":return "this.世.機械の残り(this.self,"+Names.Quote(Machine)+",false)";
            case "GetRelevantAnimTimeRemainingFraction":return "this.世.機械の残り(this.self,"+Names.Quote(Machine)+",true)";
        }
        this.Lack("図の値："+Name);
        return "(default("+Names.Type(Pin.Type)+")!)";
    }
}
