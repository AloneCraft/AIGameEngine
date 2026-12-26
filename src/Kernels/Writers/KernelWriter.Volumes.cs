namespace CSharpGameEngine.Kernels;

/// <summary>
/// 立体の格子の部分。箱の大きさと場所は、置いた物の行の後ろにある（<see cref="KernelVolume.RowWords"/> 語）。
/// 語 0 が箱の置き場の番号に 1 を足した数（0 なら箱がない）、1～3 が目の数、4～6 が中心、7～9 が目の大きさ、10～12 がこの刻みに動いた分。
/// </summary>
internal abstract partial class KernelWriter {
    private const int BoxCounts=1;
    private const int BoxCenter=4;
    private const int BoxMeters=7;
    private const int BoxMoved=10;
    /// <summary>描く煙 1 つの語の数。濃さと熱さを 16 ビットずつと、光の届き方。</summary>
    internal const int FogWords=2;
    /// <summary>箱を読むか書くか。</summary>
    private bool UsesBox;
    private KernelVolume?Volume;
    private VolumeUse Use=new();
    private bool AddsCells;

    /// <summary>16 ビットの小数 2 つを、1 語に詰める。</summary>
    protected abstract string PackHalves(string Low,string High);

    private static string BoxWord(int Word)=>$"Given[BoxAt+{Word}u]";
    private string BoxCount(int Axis)=>$"{this.NameOf(KernelType.Int)}({BoxWord(BoxCounts+Axis)})";
    private string BoxVector(int Word)=>$"{this.NameOf(KernelType.Vector3)}({string.Join(",",Enumerable.Range(Word,3).Select(Item=>this.BitsToFloat(BoxWord(Item))))})";
    /// <summary>読む値を書いたときの、箱の中心。</summary>
    private string CenterOfBox(){
        if(this.Use.IsBeforeMove){ return $"({this.BoxVector(BoxCenter)}-{this.BoxVector(BoxMoved)})"; }
        return this.BoxVector(BoxCenter);
    }
    private string Vector(string X,string Y,string Z)=>$"{this.NameOf(KernelType.Vector3)}({X},{Y},{Z})";
    private string Real(string Digits)=>this.Number(KernelType.Float,Digits);
    private string AsFloat(string Value)=>$"{this.NameOf(KernelType.Float)}({Value})";
    private string AsInt(string Value)=>$"{this.NameOf(KernelType.Int)}({Value})";
    private string AsUInt(string Value)=>$"{this.NameOf(KernelType.UInt)}({Value})";
    private string Function(string Name,IEnumerable<KernelVariable>Parameters,KernelType Type,params string[]Lines)=>
        this.Signature(Name,string.Join(",",Parameters.Select(this.Parameter)),Type)+"{\n"+string.Concat(Lines.Select(static Line=>"    "+Line+"\n"))+"}\n";

    /// <summary>箱の記録と置き場の場所を決める文。</summary>
    private void OpenBox(KernelProgram Program){
        var Volume=Program.Volume!;
        this.UsesBox=true;
        this.Line($"BoxAt=Owner*{Plan("RowWords")}+{Program.BoxWord}u;");
        // 箱がないときも、番号が置き場の外へ出ないようにする。
        this.Line(this.Uint("Slot",$"max({BoxWord(0)},1u)-1u"));
        this.Line($"BoxData={Plan("BoxesAt")}+Slot*{(long)Volume.Cells*Volume.DataWords}u;");
        this.Line($"BoxSums=Slot*{(long)Volume.Cells*Volume.SumWords}u;");
    }
    /// <summary>目の番号 <paramref name="Index"/> の、値 1 つの語。</summary>
    /// <param name="IsWritten">この計算が書く側か。</param>
    private string VolumeWord(KernelMember Member,string Index,int Word,bool IsWritten=false){
        var Volume=this.Volume!;
        var Words=Member.Type.Words;
        var Start=(long)Volume.StartOf(Member)*Volume.Cells+Word;
        if(KernelVolume.IsSum(Member)){ return $"Cells[BoxSums+{Start}u+{Index}*{Words}u]"; }
        var Side=string.Empty;
        if(Volume.Swaps.TryGetValue(Member,out var Swaps)){
            this.Use.Sides.TryGetValue(Member,out var Known);
            var IsSwapped=this.Use.Swapped.Contains(Member);
            if(IsWritten&&IsSwapped){ Known^=1; }
            var Parts=new List<string>{ Known+"u" };
            if((Swaps&1)!=0){ Parts.Add(Plan("Side")); }
            // くり返す段は、1 回ごとに読む側と書く側が入れ替わる。
            if(IsSwapped){ Parts.Add(Plan("Turn")); }
            if(Parts.Count==1){
                Start+=(long)Known*Words*Volume.Cells;
            }else{
                Side=$"+(({string.Join("+",Parts)})&1u)*{(long)Words*Volume.Cells}u";
            }
        }
        return $"Data[BoxData+{Start}u{Side}+{Index}*{Words}u]";
    }
    private string VolumeValue(KernelMember Member,string Index){
        string Read(int Word){
            var Place=this.VolumeWord(Member,Index,Word);
            if(KernelVolume.IsSum(Member)){ Place=this.ReadCell(Place,this.AddsCells); }
            return Place;
        }
        if(Member.Type.Kind!=KernelKind.Vector){ return this.FromWord(Member.Type,Read(0)); }
        return $"{this.NameOf(Member.Type)}({string.Join(",",Enumerable.Range(0,Member.Type.Words).Select(Word=>this.BitsToFloat(Read(Word))))})";
    }

    private static readonly KernelVariable PlaceValue=new("Place",KernelType.Vector3);
    private static readonly KernelVariable[]Numbers=[new("R",KernelType.Int),new("U",KernelType.Int),new("F",KernelType.Int)];
    private string RequireSpot(){
        this.Require(this.Function("BoxSpot",[PlaceValue],KernelType.Vector3,
            $"return (Place-{this.CenterOfBox()})/{BoxVector(BoxMeters)}+{this.Vector(this.AsFloat(this.BoxCount(0)),this.AsFloat(this.BoxCount(1)),this.AsFloat(this.BoxCount(2)))}*{this.Real("0.5")};"));
        return "BoxSpot";
    }
    /// <summary>番号で選んだ目の、値 1 つを読む関数。</summary>
    private string RequireCell(KernelMember Member){
        var Name="BoxCell"+Member.Name;
        this.Require(this.Function(Name,Numbers,Member.Type,
            $"if({BoxWord(0)}==0u){{ return {this.Zero(Member.Type)}; }}",
            this.Declaration("CountR",KernelType.Int,this.BoxCount(0)),
            this.Declaration("CountU",KernelType.Int,this.BoxCount(1)),
            this.Declaration("CountF",KernelType.Int,this.BoxCount(2)),
            this.Uint("At",this.AsUInt($"clamp(R,{this.Whole(0)},CountR-{this.Whole(1)})+CountR*(clamp(U,{this.Whole(0)},CountU-{this.Whole(1)})+CountU*clamp(F,{this.Whole(0)},CountF-{this.Whole(1)}))")),
            $"return {this.VolumeValue(Member,"At")};"));
        return Name;
    }
    /// <summary>周りの 8 つの目の間を補う関数。</summary>
    private string RequirePlace(KernelMember Member){
        if(KernelVolume.IsSum(Member)){
            var None="BoxNone"+Member.Name;
            this.Require(this.Function(None,[PlaceValue],Member.Type,$"return {this.Zero(Member.Type)};"));
            return None;
        }
        this.RequireSpot();
        var Name="BoxPlace"+Member.Name;
        string Corner(string R,string U,string F)=>this.VolumeValue(Member,$"({R}+{U}+{F})");
        string Row(string U,string F)=>$"({Corner("R0",U,F)}*({this.Real("1.0")}-Part.x)+{Corner("R1",U,F)}*Part.x)";
        string Sheet(string F)=>$"({Row("U0",F)}*({this.Real("1.0")}-Part.y)+{Row("U1",F)}*Part.y)";
        this.Require(this.Function(Name,[PlaceValue],Member.Type,
            $"if({BoxWord(0)}==0u){{ return {this.Zero(Member.Type)}; }}",
            this.Uint("CountR",BoxWord(BoxCounts)),
            this.Uint("CountU",BoxWord(BoxCounts+1)),
            this.Uint("CountF",BoxWord(BoxCounts+2)),
            this.Declaration("Last",KernelType.Vector3,this.Vector(this.AsFloat("CountR-1u"),this.AsFloat("CountU-1u"),this.AsFloat("CountF-1u"))),
            this.Declaration("Spot",KernelType.Vector3,$"clamp(BoxSpot(Place)-{this.Vector(this.Real("0.5"),this.Real("0.5"),this.Real("0.5"))},{this.Vector(this.Real("0.0"),this.Real("0.0"),this.Real("0.0"))},Last)"),
            this.Declaration("Low",KernelType.Vector3,"floor(Spot)"),
            this.Declaration("Part",KernelType.Vector3,"Spot-Low"),
            this.Uint("R0",this.AsUInt("Low.x")),
            this.Uint("U0",this.AsUInt("Low.y")),
            this.Uint("F0",this.AsUInt("Low.z")),
            this.Uint("R1","min(R0+1u,CountR-1u)"),
            this.Uint("U1","min(U0+1u,CountU-1u)*CountR"),
            this.Uint("F1","min(F0+1u,CountF-1u)*CountR*CountU"),
            "U0=U0*CountR;",
            "F0=F0*CountR*CountU;",
            $"return {Sheet("F0")}*({this.Real("1.0")}-Part.z)+{Sheet("F1")}*Part.z;"));
        return Name;
    }
    /// <summary>目の番号から、場所の値を作る関数。</summary>
    private string RequireNumbered(KernelType Type){
        var Turn=new KernelVariable("Number",KernelType.Int);
        var Half=this.Real("0.5");
        string Put(string Name,string Value)=>$"Result.{Type.Find(Name)!.Name}={Value};";
        this.Require(this.Function("BoxNumbered",[..Numbers,Turn],Type,
            this.Declaration("Result",Type,this.Zero(Type)),
            Put("R","R"),Put("U","U"),Put("F","F"),
            Put("CountR",this.BoxCount(0)),Put("CountU",this.BoxCount(1)),Put("CountF",this.BoxCount(2)),
            Put("Turn","Number"),
            Put("Meters",this.BoxVector(BoxMeters)),
            this.Declaration("Middle",KernelType.Vector3,$"{this.CenterOfBox()}+({this.Vector(this.AsFloat("R"),this.AsFloat("U"),this.AsFloat("F"))}+{this.Vector(Half,Half,Half)}-{this.Vector(this.AsFloat(this.BoxCount(0)),this.AsFloat(this.BoxCount(1)),this.AsFloat(this.BoxCount(2)))}*{Half})*{this.BoxVector(BoxMeters)}"),
            Put("Place","Middle"),
            Put("Past",$"Middle+{this.BoxVector(BoxMoved)}"),
            "return Result;"));
        return "BoxNumbered";
    }
    private string RequireCellAt(KernelType Type){
        this.RequireSpot();
        this.RequireNumbered(Type);
        string Along(string Axis,int Count)=>$"clamp({this.AsInt($"floor(Spot.{Axis})")},{this.Whole(0)},max({this.BoxCount(Count)}-{this.Whole(1)},{this.Whole(0)}))";
        // 名前の順に書き出すので、呼ぶ先より後ろに並ぶ名前にする。
        this.Require(this.Function("BoxTouched",[PlaceValue],Type,
            $"if({BoxWord(0)}==0u){{ return {this.Zero(Type)}; }}",
            this.Declaration("Spot",KernelType.Vector3,"BoxSpot(Place)"),
            $"return BoxNumbered({Along("x",0)},{Along("y",1)},{Along("z",2)},{this.Whole(0)});"));
        return "BoxTouched";
    }
    private string RequireContains(){
        this.RequireSpot();
        this.Require(this.Function("BoxWithin",[PlaceValue],KernelType.Bool,
            $"if({BoxWord(0)}==0u){{ return false; }}",
            this.Declaration("Spot",KernelType.Vector3,"BoxSpot(Place)"),
            $"return Spot.x>={this.Real("0.0")}&&Spot.y>={this.Real("0.0")}&&Spot.z>={this.Real("0.0")}&&Spot.x<{this.AsFloat(this.BoxCount(0))}&&Spot.y<{this.AsFloat(this.BoxCount(1))}&&Spot.z<{this.AsFloat(this.BoxCount(2))};"));
        return "BoxWithin";
    }
    private string VolumeText(VolumeExpression Item,KernelMember?Part){
        var Arguments="("+string.Join(",",Item.Arguments.Select(this.Value))+")";
        switch(Item.Read){
            case VolumeRead.CellAt:return this.RequireCellAt(Item.Type)+Arguments;
            case VolumeRead.Contains:return this.RequireContains()+Arguments;
        }
        string Reader(KernelMember Member){
            if(Item.Read==VolumeRead.Cell){ return this.RequireCell(Member); }
            return this.RequirePlace(Member);
        }
        if(Part!=null){ return Reader(Part)+Arguments; }
        // 全体を使うときは、値を 1 つずつ読んで組み立てる。
        var (Name,Parameters)=("BoxWhole",new[]{ PlaceValue });
        if(Item.Read==VolumeRead.Cell){ (Name,Parameters)=("BoxWholeCell",Numbers); }
        var Given="("+string.Join(",",Parameters.Select(static Parameter=>Parameter.Name))+")";
        this.Require(this.Function(Name,Parameters,Item.Type,[this.Declaration("Result",Item.Type,this.Zero(Item.Type)),
            ..Item.Type.Members.Select(Member=>$"Result.{Member.Name}={Reader(Member)}{Given};"),"return Result;"]));
        return Name+Arguments;
    }
    private void AddToVolume(AddVolumeStatement Add){
        var Value=new KernelVariable("Value",Add.Volume.Cell);
        var Sums=new List<string>();
        foreach(var Member in Add.Volume.Cell.Members.Where(KernelVolume.IsSum)){
            Sums.Add($"    {this.AddWord(this.VolumeWord(Member,"At",0),this.ToWord(new MemberExpression(new VariableExpression(Value),Member)))};");
        }
        this.Require(this.Function("BoxAdd",[..Numbers,Value],KernelType.Void,[
            $"if({BoxWord(0)}!=0u&&R>={this.Whole(0)}&&U>={this.Whole(0)}&&F>={this.Whole(0)}&&R<{this.BoxCount(0)}&&U<{this.BoxCount(1)}&&F<{this.BoxCount(2)}){{",
            "    "+this.Uint("At",this.AsUInt($"R+{this.BoxCount(0)}*(U+{this.BoxCount(1)}*F)")),
            ..Sums,"}"]));
        this.Line($"BoxAdd({string.Join(",",Add.Arguments.Select(this.Value))});");
    }

    /// <summary>目 1 つの計算。書いた値は、段が終わってから置き場へ戻す。</summary>
    private void WriteCells(KernelProgram Program,KernelPassBody Pass,KernelVariable Element){
        var Stage=Pass.Stages[0];
        this.Line($"if(Index>={Plan("Count")}){{ return; }}");
        this.Line(this.Uint("Owner",Plan("BoxRow")));
        this.Line(this.Uint("Serial","Index"));
        this.OpenBox(Program);
        this.Line(this.Declaration("R",KernelType.Int,this.AsInt($"Index%{BoxWord(BoxCounts)}")));
        this.Line(this.Declaration("U",KernelType.Int,this.AsInt($"Index/{BoxWord(BoxCounts)}%{BoxWord(BoxCounts+1)}")));
        this.Line(this.Declaration("F",KernelType.Int,this.AsInt($"Index/({BoxWord(BoxCounts)}*{BoxWord(BoxCounts+1)})")));
        if(Stage.IsCheckerboard){ this.Line($"if((({this.AsUInt("R+U+F")}+{Plan("Turn")})&1u)!=0u){{ return; }}"); }
        if(Stage.Roles.FirstOrDefault(static Item=>Item.Role==StageRole.Cell).Type is { } Place){
            this.Line(this.Declaration("Here",Place,$"{this.RequireNumbered(Place)}(R,U,F,{this.AsInt(Plan("Turn"))})"));
        }
        this.Line(this.Declaration(Element.Name,Element.Type,this.Zero(Element.Type)));
        foreach(var Member in Pass.Loads){ this.Line($"{this.Value(Part(Element,Member.SourceName))}={this.VolumeValue(Member,"Index")};"); }
        this.RunStages(Program,Pass.Stages,Element,"Cells",$"{Plan("Tick")}*256u+{Plan("Turn")}");
        if(Pass.Kind==KernelPassKind.Fog){
            var Result=new VariableExpression(new("Result",Stage.Drawn!));
            string Shown(string Name)=>this.Value(new MemberExpression(Result,Stage.Drawn!.Find(Name)!));
            this.Line(this.Uint("Put",$"(Slot*{Program.Volume!.Cells}u+Index)*{FogWords}u"));
            if(Stage.Look==KernelLook.Liquid){
                this.Line($"Drawn[Put]={this.PackHalves(Shown("Fill"),this.Real("0.0"))};");
                this.Line("Drawn[Put+1u]=0u;");
                return;
            }
            this.Line($"Drawn[Put]={this.PackHalves(Shown("Density"),Shown("Heat"))};");
            this.Line($"Drawn[Put+1u]={this.PackHalves(Shown("Light"),this.Real("0.0"))};");
            return;
        }
        foreach(var Member in Pass.Stores){
            var Word=0;
            foreach(var Leaf in Leaves(Part(Element,Member.SourceName))){ this.Line($"{this.VolumeWord(Member,"Index",Word++,IsWritten:true)}={this.ToWord(Leaf)};"); }
        }
    }
}
