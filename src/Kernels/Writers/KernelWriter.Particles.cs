namespace CSharpGameEngine.Kernels;

/// <summary>粒が生まれる効果の、入口の部分。寿命、置き場の移し替え、生まれる粒、前後の刻みの間の補いを受け持つ。</summary>
internal abstract partial class KernelWriter {
    private static string Plan(string Name){
        var Word=EffectPlanLayout.WordOf(Name);
        return $"Params[{Word/4}].{"xyzw"[Word%4]}";
    }
    /// <summary>
    /// 曲線の表から読む関数。表は、寿命を 64 に分けた 65 組の値が、下の端、上の端の順に続く。場所の 0 は「値がない」。
    /// CPU の <c>CurveTable.Read</c> と同じ順で計算する。
    /// </summary>
    internal void RequireCurve(KernelType Type){
        const int Steps=64;
        var Size=Type.Words;
        var Table=new KernelVariable("Table",KernelType.UInt);
        var Life=new KernelVariable("Life",KernelType.Float);
        var Spread=new KernelVariable("Spread",KernelType.Float);
        string Real(string Digits)=>this.Number(KernelType.Float,Digits);
        string Whole(int Value)=>this.Number(KernelType.UInt,Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string Word(int Offset){
            var Parts=Enumerable.Range(0,Size).Select(Item=>this.BitsToFloat($"Given[At+{Whole(Offset+Item)}]")).ToArray();
            if(Size==1){ return Parts[0]; }
            return $"{this.NameOf(Type)}({string.Join(",",Parts)})";
        }
        string Between(int Offset)=>$"{Word(Offset)}*({Real("1.0")}-Part)+{Word(Offset+Size)}*Part";
        this.Require(string.Join("\n",
            this.Signature("ReadCurve"+Size,string.Join(",",new[]{ Table,Life,Spread }.Select(this.Parameter)),Type)+"{",
            $"    if(Table=={Whole(0)}){{ return {this.Zero(Type)}; }}",
            "    "+this.Declaration("Place",KernelType.Float,Real("0.0")),
            $"    if(Life>{Real("0.0")}){{ Place=min(Life,{Real("1.0")})*{Real(Steps+".0")}; }}",
            "    "+this.Declaration("First",KernelType.UInt,$"min({this.NameOf(KernelType.UInt)}(Place),{Whole(Steps-1)})"),
            "    "+this.Declaration("Part",KernelType.Float,$"Place-{this.NameOf(KernelType.Float)}(First)"),
            "    "+this.Declaration("At",KernelType.UInt,$"{Plan("TablesAt")}+Table-{Whole(1)}+First*{Whole(Size)}"),
            "    "+this.Declaration("Low",Type,Between(0)),
            "    "+this.Declaration("High",Type,Between((Steps+1)*Size)),
            $"    return Low*({Real("1.0")}-Spread)+High*Spread;",
            "}",string.Empty));
    }
    private string Uint(string Name,string Value)=>this.Declaration(Name,KernelType.UInt,Value);
    private static bool Uses(IEnumerable<KernelStage>Stages,StageRole Role)=>Stages.Any(Stage=>Stage.Roles.Any(Item=>Item.Role==Role));

    private void WriteParticleMain(KernelProgram Program,KernelParticles Particles,KernelPassBody Pass){
        this.OpenMain();
        this.Depth++;
        if(Pass.Kind is KernelPassKind.Cells or KernelPassKind.Fog){
            this.WriteCells(Program,Pass,new("Element",Program.Volume!.Cell));
            this.Depth--;
            this.Line("}");
            return;
        }
        this.Line(this.Uint("Capacity",Plan("Capacity")));
        var Element=new KernelVariable("Element",Program.Element);
        switch(Pass.Kind){
            case KernelPassKind.Update:
                this.WriteUpdate(Program,Particles,Pass,Element);
                break;
            case KernelPassKind.Continue:
                this.WriteContinue(Program,Particles,Pass,Element);
                break;
            default:
                this.WriteDraw(Program,Particles,Pass,Element);
                break;
        }
        this.Depth--;
        this.Line("}");
    }

    private void WriteUpdate(KernelProgram Program,KernelParticles Particles,KernelPassBody Pass,KernelVariable Element){
        var Births=Pass.Stages.Where(static Stage=>Stage.Birth!=null).ToArray();
        var Updates=Pass.Stages.Skip(Births.Length).ToArray();
        this.Line($"if(Index>=Data[{Plan("TotalAt")}]){{ return; }}");
        this.Line(this.Declaration(Element.Name,Element.Type,this.Zero(Element.Type)));
        this.Line(this.Uint("Owner","0u"));
        this.Line(this.Uint("Serial","0u"));
        this.Line(this.Uint("Alive",$"Data[{Plan("FromAliveAt")}]"));
        this.Block("if(Index<Alive)",()=>{
            this.Line(this.Uint("From",$"Data[{Plan("FromListAt")}+Index]"));
            this.Load(Program,Element,Pass.Loads,"FromAt","From");
            this.LoadOwner(Program,"FromAt","From");
            this.Line(this.Value(Part(Element,"Age"))+"="+this.Value(Part(Element,"Age"))+"+"+this.BitsToFloat(Plan("Step"))+";");
            // 置いた物がなくなったら、その粒も消える。
            this.Line($"if(Given[Owner*{Plan("RowWords")}]==0u){{ {this.Value(Part(Element,"Life"))}={this.Zero(KernelType.Float)}; }}");
            this.Block($"if({this.Value(Part(Element,"Age"))}<{this.Value(Part(Element,"Life"))})",()=>this.RunStages(Program,Updates,Element,"Update",$"{Plan("Tick")}*256u"));
        });
        this.Block("else",()=>{
            this.Line(this.Uint("Born","Index-Alive"));
            this.FindRecord("Born");
            this.Line("Owner=Given[RecordAt+1u];");
            this.Line("Serial=Given[RecordAt+2u]+(Born-Given[RecordAt]);");
            this.Line(this.Uint("Kind","Given[RecordAt+3u]&15u"));
            this.Line(this.Uint("EventAt","Given[RecordAt+3u]>>4u"));
            for(var Number=0;Number<Births.Length;Number++){
                var Birth=Births[Number];
                var Mark=Number;
                this.Block($"if(Kind=={Number}u)",()=>{
                    KernelVariable?Event=null;
                    if(Birth.Birth!.Event is { } Type){
                        Event=new("Event"+Mark,Type);
                        this.Line(this.Declaration(Event.Name,Type,this.Zero(Type)));
                        var Word=0;
                        foreach(var Leaf in Leaves(new VariableExpression(Event))){ this.Line(this.Value(Leaf)+"="+this.FromWord(Leaf.Type,$"Given[EventAt+{Word++}u]")+";"); }
                    }
                    this.RunStages(Program,[Birth],Element,"Born"+Mark,"0u",Event);
                });
            }
        });
        this.Store(Program,Element,Pass.Stores);
        this.Line($"Data[{Plan("ToAt")}+{Program.WordOf(KernelParticles.Owner)}u*Capacity+Index]=Owner;");
        this.Line($"Data[{Plan("ToAt")}+{Program.WordOf(KernelParticles.Serial)}u*Capacity+Index]=Serial;");
    }

    private void WriteContinue(KernelProgram Program,KernelParticles Particles,KernelPassBody Pass,KernelVariable Element){
        // 生まれたばかりの粒は、次の刻みから動く。
        this.Line($"if(Index>=Data[{Plan("FromAliveAt")}]){{ return; }}");
        this.Line(this.Uint("Owner","0u"));
        this.Line(this.Uint("Serial","0u"));
        this.Line(this.Declaration(Element.Name,Element.Type,this.Zero(Element.Type)));
        var Known=Pass.Loads.Union([Program.Element.Find("Age")!,Program.Element.Find("Life")!]);
        this.Load(Program,Element,Known,"ToAt","Index");
        this.Line($"if(!({this.Value(Part(Element,"Age"))}<{this.Value(Part(Element,"Life"))})){{ return; }}");
        this.LoadOwner(Program,"ToAt","Index");
        this.RunStages(Program,Pass.Stages,Element,"Update",$"{Plan("Tick")}*256u+128u");
        this.Store(Program,Element,Pass.Stores);
    }

    private void WriteDraw(KernelProgram Program,KernelParticles Particles,KernelPassBody Pass,KernelVariable Element){
        var Stage=Pass.Stages[Pass.Stages.Count-1];
        if(Pass.Stages[0].Loop!=null){
            this.MakeStill(Program,Pass,Element);
        }else{
            this.LoadShown(Program,Pass,Element);
        }
        this.RunStages(Program,[Stage],Element,"Draw",$"{Plan("Tick")}*256u+192u");
        var Result=new KernelVariable("Result",Stage.Drawn!);
        if(Result.Type.Find("Position") is { } Position){
            var Place=this.Value(new MemberExpression(new VariableExpression(Result),Position));
            this.Line($"{Place}={Place}+{this.NameOf(KernelType.Vector3)}({string.Join(",",Enumerable.Range(2,3).Select(Word=>this.BitsToFloat($"Given[Owner*{Plan("RowWords")}+{Word}u]")))});");
            if(Pass.Kind==KernelPassKind.Key&&Stage.Look==KernelLook.Ribbon){
                // 並べ替えは順を変えないので、同じ線の中は生まれた順のままになる。
                this.Line($"Data[{Plan("KeysAt")}+Index]=(Owner<<16u)|({this.Value(Part(Result,"Line"))}&65535u);");
                this.Line($"Data[{Plan("KeysAt")}+Capacity+Index]=Index;");
                return;
            }
            if(Pass.Kind==KernelPassKind.Key){
                var Camera=$"{this.NameOf(KernelType.Vector3)}({string.Join(",",new[]{ "CameraX","CameraY","CameraZ" }.Select(Name=>this.BitsToFloat(Plan(Name))))})";
                // 遠いほど小さい鍵にする。近くほど細かく分かれるように、距離の対数を使う。
                this.Line(this.Declaration("Depth",KernelType.Float,$"clamp(log2({this.Number(KernelType.Float,"1.0")}+length({Place}-{Camera}))*{this.Number(KernelType.Float,"2730.0")},{this.Number(KernelType.Float,"0.0")},{this.Number(KernelType.Float,"65535.0")})"));
                this.Line(this.Uint("Group","Owner"));
                this.Line($"if({Plan("Merged")}!=0u){{ Group=0u; }}");
                this.Line($"Data[{Plan("KeysAt")}+Index]=(Group<<16u)|(65535u-{this.NameOf(KernelType.UInt)}(Depth));");
                this.Line($"Data[{Plan("KeysAt")}+Capacity+Index]=Index;");
                return;
            }
        }
        this.Line($"if(Given[Owner*{Plan("RowWords")}]==0u){{ {Result.Name}={this.Zero(Result.Type)}; }}");
        if(Pass.Stages[0].Loop!=null){ this.Line($"if(Gone<=Wait){{ {Result.Name}={this.Zero(Result.Type)}; }}"); }
        var At=0;
        foreach(var Leaf in Leaves(new VariableExpression(Result))){ this.Line(this.WriteDrawn(KernelParticles.DrawnWords,At++,this.ToWord(Leaf))); }
    }
    /// <summary>状態を持たない粒を、番号と経過時間から作る。順番は整数で数えるので、長く動かしてもずれない。</summary>
    private void MakeStill(KernelProgram Program,KernelPassBody Pass,KernelVariable Element){
        this.Line($"if(Index>={Plan("Born")}){{ return; }}");
        this.Line(this.Uint("Item","Index"));
        if(Pass.Stages[Pass.Stages.Count-1].IsSorted&&Pass.Kind==KernelPassKind.Draw&&this.Language!=KernelLanguage.GlslVertex){ this.Line($"Item=Data[{Plan("KeysAt")}+Capacity+Index];"); }
        this.FindRecord("Item");
        this.Line(this.Uint("Owner","Given[RecordAt+1u]"));
        this.Line(this.Uint("Count","Given[RecordAt+2u]"));
        this.Line(this.Uint("Life","Given[RecordAt+3u]"));
        this.Line(this.Uint("Part","Item-Given[RecordAt]"));
        // 粒は、寿命を数で割った間隔で、順に出始める。
        this.Line(this.Uint("Wait","Part*Life/Count"));
        this.Line(this.Uint("Gone",$"Given[Owner*{Plan("RowWords")}+{KernelParticles.TicksWord}u]"));
        this.Line(this.Uint("Serial","Part"));
        this.Line(this.Declaration("Age",KernelType.Float,this.Number(KernelType.Float,"0.0")));
        this.Line(this.Declaration(Element.Name,Element.Type,this.Zero(Element.Type)));
        this.Block("if(Gone>Wait)",()=>{
            this.Line(this.Uint("Past","Gone-Wait-1u"));
            this.Line("Serial=Past/Life*Count+Part;");
            this.Line($"Age=({this.NameOf(KernelType.Float)}(Past%Life)+{this.BitsToFloat(Plan("Alpha"))})*{this.BitsToFloat($"Given[Owner*{Plan("RowWords")}+{KernelParticles.StepWord}u]")};");
            this.RunStages(Program,[Pass.Stages[0]],Element,"Loop","0u");
        });
    }
    /// <summary>生まれる記録のうち、<paramref name="Place"/> 番目を含む物の場所を探す。</summary>
    private void FindRecord(string Place){
        this.Line(this.Uint("Record","0u"));
        this.Line(this.Uint("Last",Plan("Births")));
        this.Block($"for({this.Declaration("Turn",KernelType.UInt,"0u")}Turn<20u;Turn=Turn+1u)",()=>{
            this.Line("if(Record+1u>=Last){ break; }");
            this.Line(this.Uint("Middle","(Record+Last)>>1u"));
            this.Line($"if(Given[{Plan("BirthsAt")}+Middle*{KernelParticles.BirthWords}u]<={Place}){{ Record=Middle; }}else{{ Last=Middle; }}");
        });
        this.Line(this.Uint("RecordAt",$"{Plan("BirthsAt")}+Record*{KernelParticles.BirthWords}u"));
    }
    /// <summary>描く粒を読み、前の刻みとの間を補う。</summary>
    private void LoadShown(KernelProgram Program,KernelPassBody Pass,KernelVariable Element){
        this.Line($"if(Index>=Data[{Plan("ToAliveAt")}]){{ return; }}");
        this.Line(this.Uint("Item","Index"));
        if(Pass.Stages[Pass.Stages.Count-1].IsSorted&&Pass.Kind==KernelPassKind.Draw){ this.Line($"Item=Data[{Plan("KeysAt")}+Capacity+Index];"); }
        this.Line(this.Uint("Row",$"Data[{Plan("ToListAt")}+Item]"));
        this.Line(this.Uint("Owner","0u"));
        this.Line(this.Uint("Serial","0u"));
        this.Line(this.Declaration(Element.Name,Element.Type,this.Zero(Element.Type)));
        this.Load(Program,Element,Pass.Loads,"ToAt","Row");
        this.LoadOwner(Program,"ToAt","Row");
        // 今の刻みで生まれた粒には、前の刻みの値がない。
        var Moving=Pass.Loads.Where(static Member=>HasFloat(Member.Type)).ToArray();
        if(Moving.Length>0){
            this.Block($"if(Row<Data[{Plan("FromAliveAt")}])",()=>{
                this.Line(this.Uint("From",$"Data[{Plan("FromListAt")}+Row]"));
                foreach(var (Place,Word) in this.Places(Program,Element,Moving)){
                    if(Place.Type.Kind!=KernelKind.Float){ continue; }
                    var (Now,Rate)=(this.Value(Place),this.BitsToFloat(Plan("Alpha")));
                    this.Line($"{Now}={this.BitsToFloat($"Data[{Plan("FromAt")}+{Word}u*Capacity+From]")}*({this.Number(KernelType.Float,"1.0")}-{Rate})+{Now}*{Rate};");
                }
            });
        }
    }
    private static bool HasFloat(KernelType Type)=>Type.Kind==KernelKind.Float||Type.Members.Any(static Member=>HasFloat(Member.Type));

    private static MemberExpression Part(KernelVariable Element,string Name)=>new(new VariableExpression(Element),Element.Type.Find(Name)!);
    private void Load(KernelProgram Program,KernelVariable Element,IEnumerable<KernelMember>Members,string Bank,string Row){
        foreach(var (Place,Word) in this.Places(Program,Element,Members)){ this.Line(this.Value(Place)+"="+this.FromWord(Place.Type,$"Data[{Plan(Bank)}+{Word}u*Capacity+{Row}]")+";"); }
    }
    private void LoadOwner(KernelProgram Program,string Bank,string Row){
        this.Line($"Owner=Data[{Plan(Bank)}+{Program.WordOf(KernelParticles.Owner)}u*Capacity+{Row}];");
        this.Line($"Serial=Data[{Plan(Bank)}+{Program.WordOf(KernelParticles.Serial)}u*Capacity+{Row}];");
    }
    private void Store(KernelProgram Program,KernelVariable Element,IEnumerable<KernelMember>Members){
        foreach(var (Place,Word) in this.Places(Program,Element,Members)){ this.Line($"Data[{Plan("ToAt")}+{Word}u*Capacity+Index]="+this.ToWord(Place)+";"); }
    }

    /// <summary>段を順に呼ぶ。置いた物の値は、使う段があるときだけ読む。</summary>
    /// <param name="Scope">変数の名前を分ける印。</param>
    /// <param name="Turn">乱数の始まりの番号。粒と刻みが同じなら、いつも同じ乱数になる。</param>
    private void RunStages(KernelProgram Program,IReadOnlyList<KernelStage>Stages,KernelVariable Element,string Scope,string Turn,KernelVariable?Event=null){
        if(this.UsesCellBase){
            // 立体の格子の合計が、先に並ぶ。
            var Sums=0L;
            if(Program.Volume is { } Volume){ Sums=(long)Volume.Cells*Volume.Boxes*Volume.SumWords; }
            var First=string.Empty;
            if(Sums>0){ First=$"{Sums}u+"; }
            this.Line($"CellBase={First}Owner*{Program.CellWords}u;");
        }
        if(Stages.Any(static Stage=>!Stage.IsOnCells&&(Stage.ReadsVolume||Stage.AddsVolume))){ this.OpenBox(Program); }
        var Inputs=new Dictionary<KernelType,KernelVariable>();
        for(var Number=0;Number<Program.InputTypes.Length;Number++){
            var Type=Program.InputTypes[Number];
            if(!Stages.Any(Stage=>Stage.Roles.Any(Item=>Item.Role==StageRole.Input&&Item.Type==Type))){ continue; }
            var Input=new KernelVariable(Scope+"Input"+Number,Type);
            Inputs.Add(Type,Input);
            this.Line(this.Declaration(Input.Name,Type,this.Zero(Type)));
            var Word=Program.Inputs[Number].Offset;
            foreach(var Leaf in Leaves(new VariableExpression(Input))){
                this.Line(this.Value(Leaf)+"="+this.FromWord(Leaf.Type,$"Given[Owner*{Plan("RowWords")}+{Word++}u]")+";");
                if(Leaf.Type==KernelType.Table){ this.Line($"if({this.Value(Leaf)}!=0u){{ {this.Value(Leaf)}={this.Value(Leaf)}+{Plan("TablesAt")}-1u; }}"); }
            }
        }
        KernelVariable?Random=null;
        if(Uses(Stages,StageRole.Random)){
            var Type=Stages.SelectMany(static Stage=>Stage.Roles).First(static Item=>Item.Role==StageRole.Random).Type;
            Random=new(Scope+"Random",Type);
            this.Line(this.Declaration(Random.Name,Type,this.Zero(Type)));
            foreach(var (Name,Value) in new[]{ ("Seed",$"Given[Owner*{Plan("RowWords")}+1u]"),("Serial","Serial"),("Turn",Turn) }){
                this.Line(this.Value(new MemberExpression(new VariableExpression(Random),Type.Find(Name)!))+"="+Value+";");
            }
        }
        foreach(var Stage in Stages){
            var Arguments=Stage.Roles.Select(Item=>(KernelExpression)new VariableExpression(Item.Role switch{
                StageRole.Element=>Element,StageRole.Index=>new("Serial",KernelType.UInt),StageRole.Age=>new("Age",KernelType.Float),StageRole.Event=>Event!,StageRole.Cell=>new("Here",Item.Type),StageRole.Random=>Random!,_=>Inputs[Item.Type]
            })).ToArray();
            KernelVariable?Result=null;
            if(Stage.Drawn!=null){ Result=new("Result",Stage.Drawn); }
            if(Stage.Loop!=null){ Result=new("Made",Element.Type); }
            this.Call(new(Stage.Function,Arguments,Result));
            if(Stage.Loop!=null){ this.Line(this.Value(new VariableExpression(Element))+"=Made;"); }
        }
    }

    /// <summary>エンジンの共通の計算 1 つ。</summary>
    internal string WriteShared(KernelFunction Function,IReadOnlyList<KernelType>StructTypes){
        this.WriteFunction(Function,[]);
        this.OpenMain();
        this.Depth++;
        var Input=new KernelVariable("Plan",Function.Parameters[1].Type);
        this.Line(this.Declaration(Input.Name,Input.Type,this.Zero(Input.Type)));
        var Word=0;
        foreach(var Leaf in Leaves(new VariableExpression(Input))){
            this.Line(this.Value(Leaf)+"="+this.FromWord(Leaf.Type,$"Params[{Word/4}].{"xyzw"[Word%4]}")+";");
            Word++;
        }
        this.Call(new(Function,[new VariableExpression(new("Index",KernelType.UInt)),new VariableExpression(Input)],null));
        this.Depth--;
        this.Line("}");
        return this.Finish(StructTypes,EffectPlanLayout.Words/4,new HashSet<string>(Function.AllBuffers),false);
    }
}
