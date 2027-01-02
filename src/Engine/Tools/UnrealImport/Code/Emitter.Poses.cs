using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>動きの図（AnimGraph）を、姿勢を作る節の木に直す。値は毎フレーム計算するので、式のまま渡す。</summary>
internal sealed partial class Emitter{
    private static readonly GraphType RealType=new("real");
    private static readonly GraphType BoolType=new("bool");
    private static readonly GraphType IntType=new("int");
    private static readonly GraphType ObjectType=new("object");
    private void WritePoses(){
        if(this.Code.Poses is not {} Graph_||Graph_.Nodes.Find(static Node=>Node.Kind=="AnimGraphNode_Root") is not {} Root){return;}
        this.Begin("姿を作る","internal override 節? 姿を作る()");
        this.InFunction=true;
        var Kept=new List<string>();
        foreach(var Node in Graph_.All().Where(static Node=>Node.Kind=="AnimGraphNode_SaveCachedPose")){Kept.Add("new 覚える("+Names.Quote(Node.Text("CacheName"))+","+this.Pose(Node.In("Pose"))+")");}
        this.Line("return new 図の木("+string.Join(",",[this.Pose(Root.In("Result")),.. Kept])+");");
        this.Finish();
    }
    private static string Lambda(string Text)=>"()=>"+Text;
    /// <summary>節の値。図の変数とのつながり、線、線の既定値、節に書いた値の順に探す。</summary>
    private string? Setting(GraphNode Node,string Name,GraphType Type,string? Key=null){
        if(Bindings(Node).GetValueOrDefault(Name) is {} Path){return this.Bound(Path,Type);}
        var Pin=Node.In(Name);
        if(Pin is {Links.Count:>0}||Pin is {Parts.Count:>0}){return this.Convert(this.Value(Pin),Pin.Type,Type);}
        if(Pin is {Hidden:false}&&(Pin.Default.Length>0||Pin.DefaultObject.Length>0)){return this.Convert(this.Value(Pin),Pin.Type,Type);}
        var Written=UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault(Key??Name);
        if(Written is null){return null;}
        return Names.Literal(Type,UnrealText.Unquote(Written));
    }
    private static Dictionary<string,string[]> Bindings(GraphNode Node){
        var Result=new Dictionary<string,string[]>(StringComparer.Ordinal);
        foreach(var Child in Node.Values.Children.Where(static Item=>Item.Name.StartsWith("AnimGraphNodeBinding",StringComparison.Ordinal))){
            foreach(var Row in UnrealText.Struct(Child.Get("PropertyBindings")).Values){
                var Pair=UnrealText.Struct(Row).Values.ToArray();
                if(Pair.Length<2){continue;}
                var Path=UnrealText.Struct(UnrealText.Struct(Pair[1]).GetValueOrDefault("PropertyPath")).Values.Select(UnrealText.Unquote).ToArray();
                if(Path.Length>0){Result[UnrealText.Unquote(Pair[0])]=Path;}
            }
        }
        return Result;
    }
    /// <summary>変数か関数から始まり、項目をたどる値。</summary>
    private string Bound(string[] Path,GraphType Wanted){
        string Text;
        GraphType Type;
        if(this.Code.FindVariable(Path[0]) is {} Found){(Text,Type)=("this."+Found.Variable.Name,Found.Variable.Type);}else if(this.Code.FindFunction(Path[0]) is {} Function&&Function.Signature.Outputs.Count==1){
            (Text,Type)=("this."+Function.Signature.Method+"()",Function.Signature.Outputs[0].Type);
        }else{
            this.Lack(T("図の値：","Graph value: ","Valor del grafo: ","图的值：","그래프의 값: ")+string.Join('.',Path));
            return Names.Literal(Wanted,"");
        }
        foreach(var Name in Path.Skip(1)){
            if(!Names.Members(Type).Exists(Item=>Names.Identifier(Item.Name)==Names.Identifier(Name))){
                this.Lack(T("図の値：","Graph value: ","Valor del grafo: ","图的值：","그래프의 값: ")+string.Join('.',Path));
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
        if(this.Setting(Node,Name+"_"+Index,RealType) is {} Text){return Lambda(Text);}
        var Rows=UnrealText.Struct(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault(Name)).Values.ToArray();
        if(Index<Rows.Length){return Lambda(Names.Literal(RealType,Rows[Index]));}
        return Lambda(Fallback);
    }
    private static string Word(GraphNode Node,string Name,string Fallback)=>UnrealText.Unquote(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault(Name,Fallback));
    /// <summary>効き目の割合。数か、真偽で決める。</summary>
    private string Alpha(GraphNode Node){
        switch(Word(Node,"AlphaInputType","Float")){
            case "Bool":return Lambda("変える.へ_LogicalScalar("+(this.Setting(Node,"bAlphaBoolEnabled",BoolType)??"true")+")");
            case "Curve":
                this.Lack(T("図の値：動きの曲線","Graph value: animation curve","Valor del grafo: curva de animación","图的值：动画曲线","그래프의 값: 애니메이션 커브"));
                return Lambda("1");
            default:return this.Real_(Node,"Alpha","1");
        }
    }
    private static bool IsPose(GraphPin Pin)=>!Pin.Output&&Pin.Type.ObjectName.EndsWith("PoseLink",StringComparison.Ordinal);
    private string Pose(GraphPin? Pin){
        while(Pin is {Links.Count:>0}){
            var From=Pin.Links[0].Node;
            if(From.Kind!="K2Node_Knot"){return this.Pose(From);}
            Pin=From.Pins.Find(static Item=>!Item.Output);
        }
        return "new 静止()";
    }
    private static int Children(GraphNode Node,string Name){
        var Count=0;
        while(Node.In(Name+"_"+Count) is not null){Count++;}
        return Count;
    }
    /// <summary>節に、進めるときに呼ぶ関数や、図から指す名前が付いていれば、包む。</summary>
    private string Pose(GraphNode Node){
        var Made=this.PoseOf(Node);
        var Extra=new List<string>();
        foreach(var (Name,Field) in (ReadOnlySpan<(string,string)>)[("InitialUpdateFunction","始めて"),("BecomeRelevantFunction","関わる"),("UpdateFunction","毎回")]){
            var Function=UnrealText.Unquote(UnrealText.Struct(Node.Values.Get(Name)).GetValueOrDefault("MemberName",""));
            if(Function.Length==0||Function=="None"){continue;}
            if(this.Code.FindFunction(Function) is {} Found&&Found.Signature.Inputs.Count==2){Extra.Add(Field+"=(場,節)=>this."+Found.Signature.Method+"(場,節)");}else{this.Lack(T("図の節の関数：","Graph node function: ","Función del nodo del grafo: ","图节点的函数：","그래프 노드의 함수: ")+Name);}
        }
        if(Node.Text("Tag") is {Length:>0} Tag&&Tag!="None"){Extra.Add("印="+Names.Quote(Tag));}
        if(Extra.Count==0){return Made;}
        return "new 呼ぶ節("+Made+"){ "+string.Join(",",Extra)+" }";
    }
    /// <summary>選び表で動きを選び、替わるたびに混ぜて移る節（ChooserPlayer）。</summary>
    private string Player(GraphNode Node){
        var Values=UnrealText.Struct(Node.Values.Get("Node"));
        var Settings=UnrealText.Struct(Values.GetValueOrDefault("DefaultSettings"));
        var Loop="false";
        if(UnrealText.Bool(Settings.GetValueOrDefault("bForceLooping"),false)){Loop="true";}
        return "new 選び手("+this.Choosers.Result(Values.GetValueOrDefault("Chooser",""))+",this.self,"+Names.Quote(Values.GetValueOrDefault("EvaluationFrequency","OnBecomeRelevant"))+","+this.Real_(Node,"BlendSpaceX")+","+this.Real_(Node,"BlendSpaceY")
            +"){ 混ぜる秒="+Names.Number(UnrealText.Number(Settings.GetValueOrDefault("BlendTime"),0.2))+",速さ="+Names.Number(UnrealText.Number(Settings.GetValueOrDefault("PlaybackRate"),1))+",始め="+Names.Number(UnrealText.Number(Settings.GetValueOrDefault("StartTime"),0))
            +",繰り返す="+Loop+",曲線="+Names.Quote(Settings.GetValueOrDefault("BlendOption","Linear"))+" }";
    }
    /// <summary>骨の向きが決めた形に近いほど強くなる値を、曲線に書く節（PoseDriver）。</summary>
    private string Driver(GraphNode Node){
        var Values=UnrealText.Struct(Node.Values.Get("Node"));
        var Solver=UnrealText.Struct(Values.GetValueOrDefault("RBFParams"));
        var Rest=new List<string>();
        if(Values.GetValueOrDefault("DriveOutput")!="DriveCurves"){
            if(this.Poses(Values) is {} Given){Rest.Add("姿="+Given);}else{this.Lack(T("図の節：PoseDriver（姿勢の素材が無い）","Graph node: PoseDriver (no pose asset)","Nodo del grafo: PoseDriver (sin recurso de poses)","图节点：PoseDriver（没有姿势素材）","그래프 노드: PoseDriver(포즈 에셋 없음)"));}
        }
        if(Solver.GetValueOrDefault("NormalizeMethod") is "AlwaysNormalize"){Rest.Add("いつも割る=true");}
        if(Solver.GetValueOrDefault("DistanceMethod") is "Quaternion"){Rest.Add("四元で=true");}
        if(Solver.GetValueOrDefault("SolverType")!="Interpolative"||Solver.GetValueOrDefault("DistanceMethod","Quaternion")!="Quaternion"||Solver.GetValueOrDefault("NormalizeMethod","AlwaysNormalize")!="AlwaysNormalize"||Values.ContainsKey("DriveSource")||Values.ContainsKey("bEvalFromRefPose")||Values.ContainsKey("EvalSpaceBone")){this.Lack(T("図の節：PoseDriver（ほかの測り方）","Graph node: PoseDriver (other measurement method)","Nodo del grafo: PoseDriver (otro método de medición)","图节点：PoseDriver（其他测量方式）","그래프 노드: PoseDriver(다른 측정 방식)"));}
        var Bones=UnrealText.Struct(Values.GetValueOrDefault("SourceBones")).Values.Select(static Item=>Names.Quote(UnrealText.Unquote(UnrealText.Struct(Item).GetValueOrDefault("BoneName",""))));
        var Targets=UnrealText.Struct(Values.GetValueOrDefault("PoseTargets")).Values.Select(static Item=>{
            var Target=UnrealText.Struct(Item);
            var Turns=UnrealText.Struct(Target.GetValueOrDefault("BoneTransforms")).Values.Select(static Bone=>{
                var Turn=UnrealText.Struct(UnrealText.Struct(Bone).GetValueOrDefault("TargetRotation"));
                string Angle(string Name)=>UnrealText.Number(Turn.GetValueOrDefault(Name),0).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"f";
                return Angle("Roll")+","+Angle("Pitch")+","+Angle("Yaw");
            });
            return "(["+string.Join(",",Turns)+"],"+Names.Quote(UnrealText.Unquote(Target.GetValueOrDefault("DrivenName","")))+","+UnrealText.Number(Target.GetValueOrDefault("TargetScale"),1).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"f)";
        });
        return "new 近い形("+this.Pose(Node.In("SourcePose"))+",["+string.Join(",",Bones)+"],["+string.Join(",",Targets)+"],"+UnrealText.Number(Solver.GetValueOrDefault("Radius"),1).ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"f,"+Names.Quote(Solver.GetValueOrDefault("Function","Gaussian"))+"){ "+string.Join(",",Rest)+" }";
    }
    /// <summary>姿勢の素材（PoseAsset）。元になった動きの、1 こま目から順に、名前が付いている。</summary>
    private string? Poses(Dictionary<string,string> Values){
        if(!this.PoseSets.TryGetValue(Source.Package(UnrealText.Reference(Values.GetValueOrDefault("PoseAsset"))??""),out var Asset)){return null;}
        if(UnrealText.Reference(Asset.Get("SourceAnimation")) is not {} Animation||!UnrealText.Bool(Asset.Get("bAdditivePose"),false)){return null;}
        var Package=Source.Package(Animation);
        Names.Assets.Add(Package);
        var Titles=UnrealText.Struct(UnrealText.Struct(Asset.Get("PoseContainer")).GetValueOrDefault("PoseFNames")).Values.Select(static Item=>Names.Quote(UnrealText.Unquote(Item)));
        var Only=UnrealText.Struct(Values.GetValueOrDefault("OnlyDriveBones")).Values.Select(static Item=>Names.Quote(UnrealText.Unquote(UnrealText.Struct(Item).GetValueOrDefault("BoneName",""))));
        return "new("+Names.Quote(Package)+",["+string.Join(",",Titles)+"],"+(int)UnrealText.Number(Asset.Get("BasePoseIndex"),0)+",["+string.Join(",",Only)+"])";
    }
    /// <summary>目標へ手足を伸ばす節（IKRig）。目標の値は、線「Position_名前」などか、節に書いた値。</summary>
    private string Reach(GraphNode Node){
        var Values=UnrealText.Struct(Node.Values.Get("Node"));
        var Rig=Source.Package(UnrealText.Reference(Values.GetValueOrDefault("RigDefinitionAsset"))??"");
        var Written=UnrealText.Struct(Values.GetValueOrDefault("Goals")).Values.Select(static Item=>UnrealText.Struct(Item)).ToDictionary(static Item=>UnrealText.Unquote(Item.GetValueOrDefault("Name","")),StringComparer.OrdinalIgnoreCase);
        var Goals=this.Rigs.Goals(Rig).Select(Goal=>{
            var Kept=Written.GetValueOrDefault(Goal.Name)??[];
            string Part(string Name,GraphType Type,string Fallback){
                if(this.Setting(Node,Name+"_"+Goal.Name,Type) is {} Text){return Lambda(Text);}
                if(Kept.TryGetValue(Name,out var Value)){return Lambda(Names.Literal(Type,UnrealText.Unquote(Value)));}
                return Lambda(Fallback);
            }
            string Space(string Name)=>"目標の場."+(Kept.GetValueOrDefault(Name) switch{"Component"=>"体","World"=>"世界",_=>"ずらす"});
            return "new("+Names.Quote(Goal.Name)+","+Names.Quote(Goal.Bone)+"){ 場所の場="+Space("PositionSpace")+",向きの場="+Space("RotationSpace")+",場所="+Part("Position",new("struct","/Script/CoreUObject.Vector"),"default(Vector)")
                +",向き="+Part("Rotation",new("struct","/Script/CoreUObject.Rotator"),"default(Rotator)")+",場所の強さ="+Part("PositionAlpha",RealType,"1")+",向きの強さ="+Part("RotationAlpha",RealType,"1")+" }";
        });
        var Rest="";
        if(UnrealText.Bool(Values.GetValueOrDefault("bStartFromRefPose"),false)){Rest="{ 始めの姿から=true }";}
        return "new 伸ばす("+this.Pose(Node.In("Source"))+",["+string.Join(",",Goals)+"],"+this.Rigs.Solvers(Rig)+","+this.Alpha(Node)+")"+Rest;
    }
    /// <summary>点ごとに小さな図を持ち、2 つの値で混ぜる節（BlendSpaceGraph）。</summary>
    private string Samples(GraphNode Node){
        static string Real(double Value)=>Value.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"f";
        static double Number(IReadOnlyDictionary<string,string> Row,string Name,double Fallback)=>UnrealText.Number(Row.GetValueOrDefault(Name),Fallback);
        var Table=Node.Values.Children.Find(static Item=>Item.Class.EndsWith(".BlendSpaceGraph",StringComparison.Ordinal))?.Children.Find(static Item=>Item.Class.Contains(".BlendSpace",StringComparison.Ordinal));
        if(Table is null){
            this.Lack(T("図の節：BlendSpaceGraph（表が無い）","Graph node: BlendSpaceGraph (no table)","Nodo del grafo: BlendSpaceGraph (sin tabla)","图节点：BlendSpaceGraph（没有表）","그래프 노드: BlendSpaceGraph(표 없음)"));
            return "new 静止()";
        }
        var Points=new List<string>();
        for(var Index=0;Table.Get($"SampleData({Index})") is {} Text;Index++){
            var Row=UnrealText.Struct(Text);
            var At=UnrealText.Struct(Row.GetValueOrDefault("SampleValue"));
            Points.Add("("+Real(Number(At,"X",0))+","+Real(Number(At,"Y",0))+",\"\","+Real(Number(Row,"RateScale",1))+")");
        }
        var Data=UnrealText.Struct(Table.Get("BlendSpaceData"));
        var Triangles=UnrealText.Struct(Data.GetValueOrDefault("Triangles")).Values.Select(static Text=>{
            var Row=UnrealText.Struct(Text);
            return "("+(int)Number(Row,"SampleIndices[0]",0)+","+(int)Number(Row,"SampleIndices[1]",0)+","+(int)Number(Row,"SampleIndices[2]",0)+")";
        });
        var Axes="";
        if(!Data.ContainsKey("Segments")){
            Axes=string.Join(",",Enumerable.Range(0,2).Select(Index=>{
                var Axis=UnrealText.Struct(Table.Get($"BlendParameters({Index})"));
                return "("+Real(Number(Axis,"Min",0))+","+Real(Number(Axis,"Max",100))+","+(int)Number(Axis,"GridNum",4)+")";
            }));
        }
        string Smooth(int Index)=>Real(Number(UnrealText.Struct(Table.Get($"InterpolationParam({Index})")),"InterpolationTime",0));
        return "new 混ぜる図(new(){ 点=["+string.Join(",",Points)+"],寄る速さ="+Real(UnrealText.Number(Table.Get("TargetWeightInterpolationSpeedPerSec"),0))+",軸=["+Axes+"],升目=[],三角=["+string.Join(",",Triangles)+"] },"
            +this.Real_(Node,"X")+","+this.Real_(Node,"Y")+","+Smooth(0)+","+Smooth(1)+",["+string.Join(",",Node.Samples.Select(Item=>this.Pose(Item.Nodes.Find(static Inside=>Inside.Kind=="AnimGraphNode_BlendSpaceSampleResult")?.In("Result"))))+"])";
    }
    /// <summary>操る図（Control Rig）を動かす節。姿勢と割合の口のほかは、図の変数か、つまみに入る値。</summary>
    private string Control(GraphNode Node){
        var Values=UnrealText.Struct(Node.Values.Get("Node"));
        var Rig=Source.Package(UnrealText.Reference(UnrealText.Struct(Values.GetValueOrDefault("ControlRigAssetReference")).GetValueOrDefault("BlueprintRigClass"))??"");
        if(!this.ControlRigs.Has(Rig)){
            if(Rig.Length>0){this.Lack(T("操る図が無い：","No Control Rig: ","Falta el Control Rig: ","缺少控制绑定图：","컨트롤 릭이 없음: ")+Rig);}
            // 後から関数で差し替えられるように、図の無い節として残す。
            return "new 操る姿("+this.Pose(Node.In("Source"))+",null,"+this.Alpha(Node)+")";
        }
        var Class=this.ControlRigs.Class(Rig);
        var Given=new List<string>();
        foreach(var Pin in Node.Pins){
            if(Pin.Output||Pin.Hidden||Pin.Parent is not null||IsPose(Pin)||Pin.Name is "Alpha" or "bAlphaBoolEnabled" or "AlphaCurveName"||this.Setting(Node,Pin.Name,Pin.Type) is not {} Value){continue;}
            if(this.ControlRigs.Variable(Rig,Pin.Name) is {} Kind){
                if(Pin.Type.Container!="None"){
                    this.Lack(T("操る図の変数：","Control Rig variable: ","Variable del Control Rig: ","控制绑定图的变量：","컨트롤 릭의 변수: ")+Kind);
                    continue;
                }
                Given.Add("(("+Class+")操)."+global::AIGameEngine.UnrealImport.Code.ControlRigs.Field(Pin.Name)+"=操り.写す("+Value+");");
            }else{Given.Add("操.つまむ("+Names.Quote(Pin.Name)+","+Value+");");}
        }
        var Rest=new List<string>();
        if(Given.Count>0){Rest.Add("入れる=操=>{ "+string.Concat(Given)+" }");}
        foreach(var (Name,Field) in (ReadOnlySpan<(string,string)>)[("bResetInputPoseToInitial","骨を戻す"),("bTransferInputPose","姿を渡す")]){
            if(!UnrealText.Bool(Values.GetValueOrDefault(Name),true)){Rest.Add(Field+"=false");}
        }
        var Tail="";
        if(Rest.Count>0){Tail="{ "+string.Join(",",Rest)+" }";}
        return "new 操る姿("+this.Pose(Node.In("Source"))+",static (世,体,骨)=>new "+Class+"(){ 世=世,体=体,骨=骨 },"+this.Alpha(Node)+")"+Tail;
    }
    private string PoseOf(GraphNode Node){
        switch(Node.Kind["AnimGraphNode_".Length..]){
            case "SequencePlayer":
                return "new 流す("+this.Asset(Node,"Sequence")+"){ 速さ="+this.Real_(Node,"PlayRate","1")+",繰り返す="+Lambda(this.Setting(Node,"bLoopAnimation",BoolType)??"true")+",始め="+this.Real_(Node,"StartPosition")+" }";
            case "SequenceEvaluator":return "new 時刻で("+this.Asset(Node,"Sequence")+","+this.Real_(Node,"ExplicitTime")+")";
            case "BlendSpacePlayer":return "new 混ぜ表で("+this.Asset(Node,"BlendSpace")+","+this.Real_(Node,"X")+","+this.Real_(Node,"Y")+"){ 速さ="+this.Real_(Node,"PlayRate","1")+" }";
            case "BlendSpaceGraph":return this.Samples(Node);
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
            case "Inertialization":return "new 慣性("+this.Pose(Node.In("Source"))+")";
            case "ChooserPlayer":return this.Player(Node);
            case "PoseDriver":return this.Driver(Node);
            case "IKRig":return this.Reach(Node);
            case "ControlRig":return this.Control(Node);
            case "Constraint":{
                var Own=UnrealText.Struct(Node.Values.Get("Node"));
                static string Bone_(string? Text)=>Names.Quote(UnrealText.Unquote(UnrealText.Struct(Text).GetValueOrDefault("BoneName","")));
                var Rules=UnrealText.Struct(Own.GetValueOrDefault("ConstraintSetup")).Values.Select(UnrealText.Struct).ToArray();
                // 親子のように付く決まりだけを扱う。
                if(Rules.Any(static Rule=>Rule.GetValueOrDefault("TransformType")!="Parent")){goto default;}
                return "new 縛る("+this.Pose(Node.In("ComponentPose"))+","+Bone_(Own.GetValueOrDefault("BoneToModify"))+",["+string.Join(",",Rules.Select((Rule,Index)=>"("+Bone_(Rule.GetValueOrDefault("TargetBone"))+","+this.Item(Node,"ConstraintWeights",Index,"0")+")"))+"],"+this.Alpha(Node)+")";
            }
            case "RigidBody":{
                var Own=UnrealText.Struct(Node.Values.Get("Node"));
                // 素材を書いていない節は、あとから関数で入れる。
                var Asset_=Source.Package(UnrealText.Reference(Own.GetValueOrDefault("OverridePhysicsAsset"))??"");
                if(Asset_.Length>0){this.Bodies.Ask(Asset_);}
                return "new 揺れる体("+this.Pose(Node.In("ComponentPose"))+","+Names.Quote(Asset_)+","+this.Alpha(Node)+")"+global::AIGameEngine.UnrealImport.Code.Bodies.Settings(Own);
            }
            case "RigidBodyWithControl":{
                var Own=UnrealText.Struct(Node.Values.Get("Node"));
                if(UnrealText.Reference(Own.GetValueOrDefault("OverridePhysicsAsset")) is not {} Asset_){goto default;}
                this.Bodies.Ask(Source.Package(Asset_));
                var Rules=this.Pulls.Inline(Own);
                if(UnrealText.Reference(Own.GetValueOrDefault("PhysicsControlAsset")) is {} Written_){Rules="引き寄せの表.全部["+Names.Quote(Source.Package(Written_))+"]";}
                var Parts=new List<string>{"決まり="+Rules,"引き寄せる="+Lambda(this.Setting(Node,"bEnableControls",BoolType)??"false")};
                void Read(string Pin,string Name,GraphType Type){
                    if(Node.In(Pin) is {Links.Count:>0}||Bindings(Node).ContainsKey(Pin)){Parts.Add(Name+"="+Lambda(this.Setting(Node,Pin,Type)!));}
                }
                Read("ControlAndModifierParameters","重ねる",new("struct","/Script/PhysicsControl.PhysicsControlControlAndModifierParameters"));
                Read("ControlAndModifierUpdates","書き換える",new("struct","/Script/PhysicsControl.PhysicsControlControlAndModifierUpdates"));
                Read("ForcesAndTorques","押す力",new("struct","/Script/PhysicsControl.RigidBodyForcesAndTorques"));
                Read("ControlProfile","型",new("name"));
                Read("ConstraintProfile","関節の型",new("name"));
                if(UnrealText.Bool(Own.GetValueOrDefault("bEnableWorldGeometry"),false)){Parts.Add("床に当てる=true");}
                return "new 操る体("+this.Pose(Node.In("ComponentPose"))+","+Names.Quote(Source.Package(Asset_))+","+this.Alpha(Node)+"){ "+string.Join(',',Parts)+","+global::AIGameEngine.UnrealImport.Code.Bodies.Settings(Own)[2..];
            }
            case "LinkedInputPose":return "new 受け取る()";
            case "LinkedAnimGraph":{
                // 始めのクラスが無くても、名前で指して後から入れられる。
                var Class=UnrealText.Reference(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault("InstanceClass"))??"";
                return "new つなぐ図("+Names.Quote(Source.Package(Class))+","+Names.Quote(Node.Text("Tag"))+","+this.Pose(Node.Pins.Find(static Pin=>IsPose(Pin)&&Pin.Links.Count>0))+")";
            }
            // 機器から届く姿勢が無いときは、元の姿勢のまま通る。
            case "LiveLinkPose":return this.Pose(Node.In("InputPose"));
            // 姿勢の素材を選んでいない節は、元の姿勢のまま通る。
            case "PoseBlendNode" when UnrealText.Reference(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault("PoseAsset")) is null:return this.Pose(Node.In("SourcePose"));
            case "ModifyCurve":return this.Pose(Node.In("SourcePose"));
            case "UseCachedPose":return "new 思い出す("+Names.Quote(Node.Text("NameOfCache"))+")";
            case "Slot":return "new 差し込む("+Names.Quote(Word(Node,"SlotName","DefaultSlot"))+","+this.Pose(Node.In("Source"))+")";
            case "Mirror":return "new 鏡("+this.Pose(Node.In("Source"))+","+Lambda(this.Setting(Node,"bMirror",BoolType)??"true")+")";
            case "CopyPoseFromMesh":{
                var Attached="false";
                if(UnrealText.Bool(Word(Node,"bUseAttachedParent","False"),false)){Attached="true";}
                return "new 写す("+this.Partner(Node)+","+Attached+")";
            }
            case "RetargetPoseFromMesh":{
                var Profile="";
                if(this.Setting(Node,"CustomRetargetProfile",new("struct","/Script/IKRig.RetargetProfile")) is {} Text){Profile="{ 設定="+Lambda(Text)+" }";}
                return "new 移す("+this.Partner(Node)+","+this.Asset(Node,"IKRetargeterAsset")+")"+Profile;
            }
            case "StateMachine":return this.Machine(Node);
            default:{
                var Kind=Node.Kind["AnimGraphNode_".Length..];
                this.Lack(T("図の節：","Graph node: ","Nodo del grafo: ","图节点：","그래프 노드: ")+Kind);
                if(Node.Pins.Find(static Pin=>IsPose(Pin)&&Pin.Links.Count>0) is {} Before){return "new まだの節("+Names.Quote(Kind)+","+this.Pose(Before)+")";}
                return "new まだの節("+Names.Quote(Kind)+")";
            }
        }
    }
    /// <summary>姿勢を写す元の体。つないでいなければ、親の体を使う。</summary>
    private string Partner(GraphNode Node){
        if(this.Setting(Node,"SourceMeshComponent",ObjectType) is {} Text&&Text!="default"&&Text!="default(物)"){return Lambda(Text);}
        return "null";
    }
    private string Choose(GraphNode Node,string Which){
        var Rows=Enumerable.Range(0,Children(Node,"BlendPose")).Select(Index=>"("+this.Item(Node,"BlendTime",Index,"数学.数(1,10)")+","+this.Pose(Node.In("BlendPose_"+Index))+")");
        var Reset="";
        if(Word(Node,"ChildUpateMode","Default").StartsWith("ResetChild",StringComparison.Ordinal)){Reset="{ 始めから=true }";}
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
        if(UnrealText.Bool(Word(Node,"bMeshSpaceRotationBlend","False"),false)){Whole="true";}
        return "new 骨で分ける("+this.Pose(Node.In("BasePose"))+",["+string.Join(",",Rows)+"],"+Whole+")";
    }
    private string Bone(GraphNode Node){
        var Name=UnrealText.Unquote(UnrealText.Struct(UnrealText.Struct(Node.Values.Get("Node")).GetValueOrDefault("BoneToModify")).GetValueOrDefault("BoneName",""));
        var Move=this.Setting(Node,"Translation",new("struct","/Script/CoreUObject.Vector"))??"default(Vector)";
        var Turn=this.Setting(Node,"Rotation",new("struct","/Script/CoreUObject.Rotator"))??"default(Rotator)";
        return "new 骨を動かす("+this.Pose(Node.In("ComponentPose"))+","+Names.Quote(Name)+","+Names.Quote(Word(Node,"TranslationMode","BMM_Ignore"))+","+Lambda(Move)+","+Names.Quote(Word(Node,"RotationMode","BMM_Ignore"))+","+Lambda(Turn)+","+this.Alpha(Node)+")";
    }
    private string Machine(GraphNode Node){
        if(Node.Inner is not {} Inside){return "new 静止()";}
        var States=Inside.Nodes.Where(static Item=>Item.Kind=="AnimStateNode").ToList();
        var Rows=States.Select(State=>{
            var Reset="";
            if(UnrealText.Bool(State.Values.Get("bAlwaysResetOnEntry"),false)){Reset=",true";}
            var Result=State.Inner?.Nodes.Find(static Item=>Item.Kind=="AnimGraphNode_StateResult");
            var Notes=new List<string>();
            foreach(var (Key,Field) in (ReadOnlySpan<(string,string)>)[("StateEntered","入った"),("StateLeft","出た")]){
                var Name=UnrealText.Unquote(UnrealText.Struct(State.Values.Get(Key)).GetValueOrDefault("NotifyName",""));
                if(Name.Length>0){Notes.Add(Field+"="+Names.Quote(Name));}
            }
            var Tail="";
            if(Notes.Count>0){Tail="{ "+string.Join(",",Notes)+" }";}
            return "new 状態("+Names.Quote(State.Inner?.Name??State.Name)+","+this.Pose(Result?.In("Result"))+Reset+")"+Tail;
        }).ToArray();
        var Moves=new List<string>();
        foreach(var Move in Inside.Nodes.Where(static Item=>Item.Kind=="AnimStateTransitionNode").OrderBy(static Item=>UnrealText.Number(Item.Values.Get("PriorityOrder"),1))){
            var To=Move.Out("Out")?.Links.FirstOrDefault()?.Node;
            var From=Move.In("In")?.Links.FirstOrDefault()?.Node;
            if(To is null||From is null||UnrealText.Bool(Move.Values.Get("bDisabled"),false)){continue;}
            var Rule="null";
            if(!UnrealText.Bool(Move.Values.Get("bAutomaticRuleBasedOnSequencePlayerInState"),false)){
                Rule=Lambda("false");
                if(Move.Inner?.Nodes.Find(static Item=>Item.Kind=="AnimGraphNode_TransitionResult") is {} Result){Rule=Lambda(this.Setting(Result,"bCanEnterTransition",BoolType)??"false");}
            }
            foreach(var Source_ in Sources(From,States)){
                if(!States.Contains(To)){continue;}
                Moves.Add("new 移り("+States.IndexOf(Source_)+","+States.IndexOf(To)+","+Names.Number(UnrealText.Number(Move.Values.Get("CrossfadeDuration"),0.2))+","+Names.Quote(Move.Values.Get("BlendMode")??"HermiteCubic")+","+Rule+")");
            }
        }
        var First=Math.Max(States.IndexOf(Inside.Nodes.Find(static Item=>Item.Kind=="AnimStateEntryNode")?.Out("Entry")?.Links.FirstOrDefault()?.Node!),0);
        return "new 状態機械("+Names.Quote(Inside.Name)+","+First+",["+string.Join(",",Rows)+"],["+string.Join(",",Moves)+"])";
    }
    /// <summary>別名（いくつかの状態をまとめた印）から出る移り方は、元の状態それぞれから出る。</summary>
    private static IEnumerable<GraphNode> Sources(GraphNode From,List<GraphNode> States){
        if(From.Kind!="AnimStateAliasNode"){return States.Where(Item=>Item==From);}
        if(UnrealText.Bool(From.Values.Get("bGlobalAlias"),false)){return States;}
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
            case "QueryAndMarkTransitionEvent":return "this.世.移りの合図を使う(this.self,"+this.Value(Node.In("EventName"))+")";
            case "GetInstanceCurrentStateElapsedTime":return "this.世.機械の経過(this.self,"+Names.Quote(Machine)+")";
            case "GetRelevantAnimTimeRemaining":return "this.世.機械の残り(this.self,"+Names.Quote(Machine)+",false)";
            case "GetRelevantAnimTimeRemainingFraction":return "this.世.機械の残り(this.self,"+Names.Quote(Machine)+",true)";
        }
        this.Lack(T("図の値：","Graph value: ","Valor del grafo: ","图的值：","그래프의 값: ")+Name);
        return "(default("+Names.Type(Pin.Type)+")!)";
    }
}
