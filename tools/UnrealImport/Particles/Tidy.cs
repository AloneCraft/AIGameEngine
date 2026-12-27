namespace AIGameEngine.UnrealImport.Particles;
/// <summary>粒子の計算が読み書きする値の置き場 1 つ（<c>Context.MapUpdate.Particles.Position</c> など）。<see cref="Path"/> は「_」でつないだ名前。</summary>
internal sealed record Slot(string Map,string Path,HlslType Type):Expression;
/// <summary>文の木をたどる道具。</summary>
internal static class Tree{
    internal static Expression Map(Expression Item,Func<Expression,Expression> Change)=>Change(Item switch{
        Member One=>One with{ Of=Map(One.Of,Change) },
        Index One=>new Index(Map(One.Of,Change),Map(One.At,Change)),
        Call One=>One with{ Arguments=[.. One.Arguments.Select(Part=>Map(Part,Change))] },
        MethodCall One=>new MethodCall(Map(One.Of,Change),One.Function,[.. One.Arguments.Select(Part=>Map(Part,Change))]),
        Binary One=>One with{ Left=Map(One.Left,Change),Right=Map(One.Right,Change) },
        Unary One=>One with{ Of=Map(One.Of,Change) },
        Choice One=>new Choice(Map(One.Condition,Change),Map(One.Yes,Change),Map(One.No,Change)),
        Assign One=>One with{ To=Map(One.To,Change),Value=Map(One.Value,Change) },
        Cast One=>One with{ Of=Map(One.Of,Change) },
        Items One=>new Items([.. One.Values.Select(Part=>Map(Part,Change))]),
        _=>Item,
    });
    private static Statement? Maybe(Statement? Item,Func<Expression,Expression> Change){
        if(Item is null){ return null; }
        return Map(Item,Change);
    }
    private static Expression? Maybe(Expression? Item,Func<Expression,Expression> Change){
        if(Item is null){ return null; }
        return Map(Item,Change);
    }
    private static Block? MaybeBlock(Block? Item,Func<Expression,Expression> Change){
        if(Item is null){ return null; }
        return Map(Item,Change);
    }
    internal static Statement Map(Statement Item,Func<Expression,Expression> Change)=>Item switch{
        Declare One=>One with{ Sizes=[.. One.Sizes.Select(Part=>Map(Part,Change))],Value=Maybe(One.Value,Change) },
        Do One=>new Do(Map(One.Of,Change)),
        If One=>new If(Map(One.Condition,Change),Map(One.Yes,Change),MaybeBlock(One.No,Change)),
        Loop One=>One with{ First=Maybe(One.First,Change),While=Maybe(One.While,Change),Next=Maybe(One.Next,Change),Body=Map(One.Body,Change) },
        Return One=>new Return(Maybe(One.Value,Change)),
        Block One=>Map(One,Change),
        _=>Item,
    };
    internal static Block Map(Block Item,Func<Expression,Expression> Change)=>new([.. Item.Lines.Select(Line=>Map(Line,Change))]);
    internal static IEnumerable<Expression> Parts(Expression? Item){
        if(Item is null){ yield break; }
        yield return Item;
        IEnumerable<Expression?> Inside=Item switch{
            Member One=>[One.Of],Index One=>[One.Of,One.At],Call One=>One.Arguments,MethodCall One=>[One.Of,.. One.Arguments],Binary One=>[One.Left,One.Right],Unary One=>[One.Of],
            Choice One=>[One.Condition,One.Yes,One.No],Assign One=>[One.To,One.Value],Cast One=>[One.Of],Items One=>One.Values,_=>[],
        };
        foreach(var Part in Inside){ foreach(var Deep in Parts(Part)){ yield return Deep; } }
    }
    /// <summary>文に直に書かれた式と、中の文。</summary>
    internal static (IEnumerable<Expression?> Own,IEnumerable<Statement?> Inside) Children(Statement Item)=>Item switch{
        Declare One=>([.. One.Sizes,One.Value],[]),
        Do One=>([One.Of],[]),
        If One=>([One.Condition],[One.Yes,One.No]),
        Loop One=>([One.While,One.Next],[One.First,One.Body]),
        Return One=>([One.Value],[]),
        Block One=>([],One.Lines),
        _=>([],[]),
    };
    internal static IEnumerable<Expression> Parts(Statement? Item){
        if(Item is null){ yield break; }
        var (Own,Inside)=Children(Item);
        foreach(var One in Own){ foreach(var Part in Parts(One)){ yield return Part; } }
        foreach(var One in Inside){ foreach(var Part in Parts(One)){ yield return Part; } }
    }
    internal static IEnumerable<Statement> Lines(Statement? Item){
        if(Item is null){ yield break; }
        yield return Item;
        foreach(var One in Children(Item).Inside){ foreach(var Line in Lines(One)){ yield return Line; } }
    }
    /// <summary>「x.y.z」の一番元。</summary>
    internal static Expression Root(Expression Item)=>Item switch{ Member One=>Root(One.Of),Index One=>Root(One.Of),_=>Item };
}
/// <summary>
/// 粒子の計算を短くする。UE が書き出す文は、1 つの計算ごとに名前を付けるので、とても長い。結果を変えずに、使わない計算を消し、定数と 1 回しか使わない途中の値を、使う所へ入れる。
/// </summary>
internal sealed class Tidy{
    private readonly HlslFile File;
    /// <summary>残す値の置き場（粒が持ち続ける値など）か。</summary>
    private readonly Func<Slot,bool> Keeps;
    /// <summary>手で書いた物を使う、外の口の関数か。中身は読まない。</summary>
    private readonly Func<string,bool> Outside;
    /// <summary>使う関数。同じ名前で引数の違う関数は、番号を足した別の名前にする。</summary>
    internal Dictionary<string,Function> Functions { get; }=new(StringComparer.Ordinal);
    private readonly string[] Entries;
    private const string Context="FSimulationContext";
    internal Tidy(HlslFile File,IEnumerable<string> Entries,Func<Slot,bool> Keeps,Func<string,bool> Outside){
        (this.File,this.Keeps,this.Outside,this.Entries)=(File,Keeps,Outside,[.. Entries]);
        foreach(var Entry in this.Entries){ this.Reach(Entry); }
        for(var Turn=0;Turn<40&&this.Pass();Turn++){ }
    }
    // ---- 使う関数を集める
    private void Reach(string Id){
        if(this.Functions.ContainsKey(Id)||this.Outside(Id)||!this.File.Functions.TryGetValue(Id,out var Same)){ return; }
        if(Same.Count>1){ return; }
        this.Add(Id,Same[0]);
    }
    private void Add(string Id,Function Source){
        this.Functions[Id]=Source;
        var Body=Tree.Map(Source.Body,this.Known);
        Body=(Block)Tree.Map((Statement)Body,this.Pick);
        this.Functions[Id]=Source with{ Id=Id,Body=Body,Parameters=[.. Source.Parameters.Where(static Item=>Item.Type.Name!=Context)] };
        foreach(var Called in Tree.Parts(Body).OfType<Call>().Select(static Item=>Item.Function).Distinct().ToArray()){ this.Reach(Called); }
    }
    /// <summary>名前が同じで引数の違う関数を、引数の数で選ぶ。数も同じなら、型の名前を付けて、直すときに選ぶ。</summary>
    private Expression Pick(Expression Item){
        if(Item is not Call One||!this.File.Functions.TryGetValue(One.Function,out var Same)||Same.Count<2){ return Item; }
        var Fits=Same.FindAll(Function=>Function.Parameters.Count(static Part=>Part.Type.Name!=Context)==One.Arguments.Count);
        if(Fits.Count==0||this.Outside(One.Function)){ return Item; }
        foreach(var Fit in Fits){
            var Id=Overload(Fit);
            if(!this.Functions.ContainsKey(Id)){ this.Add(Id,Fit); }
        }
        if(Fits.Count==1){ return One with{ Function=Overload(Fits[0]) }; }
        return Item;
    }
    internal static string Overload(Function Item)=>Item.Id+"_"+string.Concat(Item.Parameters.Select(static Part=>{
        if(Part.Type.Columns>1){ return Part.Type.Name[0]+Part.Type.Columns.ToString(); }
        return Part.Type.Name[..1];
    }));
    /// <summary><c>Context.…</c> を 1 つの置き場にまとめ、計測の印と、渡すだけの Context を外す。</summary>
    private Expression Known(Expression Item){
        if(Item is Call One){ return One with{ Arguments=[.. One.Arguments.Where(static Part=>Part is not Name{ Id:"Context" })] }; }
        if(Item is not Member Part){ return Item; }
        if(Part.Of is Name{ Id:"Context" }){
            var Map=this.File.Structs[Context].FirstOrDefault(Field=>Field.Id==Part.Id);
            if(Map is null){ return Item; }
            return new Slot(Part.Id,"",Map.Type);
        }
        if(Part.Of is Slot Above&&Above.Type.Name.StartsWith("FParamMap",StringComparison.Ordinal)){
            var Field=this.File.Structs[Above.Type.Name].First(Field=>Field.Id==Part.Id);
            var Path=Part.Id;
            if(Above.Path.Length>0){ Path=Above.Path+"_"+Path; }
            return new Slot(Above.Map,Path,Field.Type);
        }
        return Item;
    }
    // ---- 短くする
    private static readonly HashSet<string> Clean=new(StringComparer.Ordinal){
        "abs","acos","all","any","asfloat","asin","asint","asuint","atan","atan2","ceil","clamp","cos","cosh","cross","degrees","determinant","distance","dot","exp","exp2","floor","fmod","frac","length","lerp","log","log10","log2","mad","max","min",
        "mul","normalize","pow","radians","rcp","reflect","round","rsqrt","saturate","sign","sin","sinh","smoothstep","sqrt","step","tan","tanh","transpose","trunc","NiagaraAll","NiagaraAny","Reciprocal","Modulo","ModuloPrecise","select","isnan","isinf",
    };
    internal static bool IsConstructor(string Function)=>Function.StartsWith("new ",StringComparison.Ordinal)||HlslType.TryParse(Function,out var Type)&&Type.Name!="void";
    private static bool Pure(Expression? Item)=>Item is null||Tree.Parts(Item).All(static Part=>Part switch{
        Assign or MethodCall=>false,Unary{ Operator:"++" or "--" }=>false,Call One=>Clean.Contains(One.Function)||IsConstructor(One.Function),_=>true,
    });
    private static bool Fixed(Expression? Item)=>Item is Literal||Item is Call One&&IsConstructor(One.Function)&&One.Arguments.All(Fixed);
    private sealed class Use{
        internal int Reads,Writes;
        internal Expression? Value;
        internal bool Top;
    }
    /// <summary>式の中の読み書きを数える。関数へ渡す出口（out）は、書く方に数える。</summary>
    private void Count(Expression? Item,Action<Expression,bool,bool> Note){
        switch(Item){
            case null: return;
            case Name or Slot: Note(Item,true,false);return;
            case Assign One:
                this.Count(One.Value,Note);
                this.Write(One.To,One.Operator!="=",Note);
                return;
            case Unary{ Operator:"++" or "--" } One: this.Write(One.Of,true,Note);return;
            case Call One:
                var Shape=this.Shape(One);
                for(var Index=0;Index<One.Arguments.Count;Index++){
                    if(Shape is not null&&Index<Shape.Count&&Shape[Index].Direction!="in"){ this.Write(One.Arguments[Index],Shape[Index].Direction=="inout",Note); } else { this.Count(One.Arguments[Index],Note); }
                }
                return;
            case Member One: this.Count(One.Of,Note);return;
            case Index One: this.Count(One.Of,Note);this.Count(One.At,Note);return;
            case MethodCall One: this.Count(One.Of,Note);foreach(var Part in One.Arguments){ this.Count(Part,Note); }return;
            case Binary One: this.Count(One.Left,Note);this.Count(One.Right,Note);return;
            case Unary One: this.Count(One.Of,Note);return;
            case Choice One: this.Count(One.Condition,Note);this.Count(One.Yes,Note);this.Count(One.No,Note);return;
            case Cast One: this.Count(One.Of,Note);return;
            case Items One: foreach(var Part in One.Values){ this.Count(Part,Note); }return;
        }
    }
    private void Write(Expression To,bool Reads,Action<Expression,bool,bool> Note){
        var Root=Tree.Root(To);
        if(Root is Name or Slot){ Note(Root,Reads,true); }
        static Expression? Under(Expression Item)=>Item switch{ Member Part=>Part.Of,Index One=>One.Of,_=>null };
        for(var Step=To;Step is Member or Index;Step=Under(Step)!){
            if(Step is Index One){ this.Count(One.At,Note); }
        }
    }
    /// <summary>呼ぶ関数の引数の並び。外の口の関数は、宣言だけがある。</summary>
    internal IReadOnlyList<Parameter>? Shape(Call Item){
        if(this.Functions.TryGetValue(Item.Function,out var Own)){ return Own.Parameters; }
        if(this.File.Functions.TryGetValue(Item.Function,out var Same)){
            return Same.Find(One=>One.Parameters.Count(static Part=>Part.Type.Name!=Context)==Item.Arguments.Count)?.Parameters;
        }
        return this.File.Prototypes.GetValueOrDefault(Item.Function)?.Parameters;
    }
    private void CountAll(Statement? Item,Action<Expression,bool,bool> Note){
        if(Item is null){ return; }
        var (Own,Inside)=Tree.Children(Item);
        foreach(var One in Own){ this.Count(One,Note); }
        foreach(var One in Inside){ this.CountAll(One,Note); }
    }
    /// <summary>書き込む置き場。</summary>
    internal HashSet<(string Map,string Path)> Written(){
        var Result=new HashSet<(string,string)>();
        foreach(var Function in this.Functions.Values){ this.CountAll(Function.Body,(Item,_,Writes)=>{ if(Writes&&Item is Slot One){ Result.Add((One.Map,One.Path)); } }); }
        return Result;
    }
    private bool Changed;
    private bool Pass(){
        this.Changed=false;
        // 全部の関数を通した、置き場の使われ方。
        var Slots=new Dictionary<(string,string),Use>();
        var Calls=new Dictionary<string,List<Call>>(StringComparer.Ordinal);
        foreach(var Function in this.Functions.Values){
            this.CountAll(Function.Body,(Item,Reads,Writes)=>{
                if(Item is not Slot One){ return; }
                var Key=(One.Map,One.Path);
                if(!Slots.TryGetValue(Key,out var Use)){ Slots[Key]=Use=new(); }
                if(Reads){ Use.Reads++; }
                if(Writes){ Use.Writes++; }
            });
            foreach(var Line in Function.Body.Lines){
                if(Line is Do{ Of:Assign{ Operator:"=",To:Slot To } Put }&&Slots.TryGetValue((To.Map,To.Path),out var Use)){ Use.Value=Put.Value;Use.Top=true; }
            }
            foreach(var One in Tree.Parts(Function.Body).OfType<Call>()){
                if(!Calls.TryGetValue(One.Function,out var List)){ Calls[One.Function]=List=[]; }
                List.Add(One);
            }
        }
        var Replace=new Dictionary<(string,string),Expression>();
        foreach(var (Key,Use) in Slots){
            if(Use is{ Writes:1,Top:true }&&Fixed(Use.Value)&&Slot(Key) is{ } Known&&!this.Keeps(Known)&&Same(Use.Value!,Known.Type) is{ } Value){ Replace[Key]=Value; }
        }
        Slot? Slot((string Map,string Path) Key)=>this.Functions.Values.SelectMany(static Function=>Tree.Parts(Function.Body)).OfType<Slot>().FirstOrDefault(Item=>Item.Map==Key.Map&&Item.Path==Key.Path);
        foreach(var Id in this.Functions.Keys.ToArray()){
            var Function=this.Functions[Id];
            // 使われなくなった関数。
            var Short=Id;
            if(Id.Contains('_')){ Short=Id[..Id.LastIndexOf('_')]; }
            if(!this.Entries.Contains(Id)&&!Calls.ContainsKey(Id)&&!this.File.Functions.ContainsKey(Short)){ this.Functions.Remove(Id);this.Changed=true;continue; }
            // 1 か所からだけ呼ばれ、いつも同じ定数が渡る引数。
            var Constants=new Dictionary<string,Expression>(StringComparer.Ordinal);
            if(Calls.TryGetValue(Id,out var Places)&&Places.Count==1&&Places[0].Arguments.Count==Function.Parameters.Count){
                for(var Index=0;Index<Function.Parameters.Count;Index++){
                    var Part=Function.Parameters[Index];
                    if(Part.Direction=="in"&&Fixed(Places[0].Arguments[Index])&&Same(Places[0].Arguments[Index],Part.Type) is{ } Value&&!this.Writes(Function.Body,Part.Id)){ Constants[Part.Id]=Value; }
                }
            }
            var Body=Tree.Map(Function.Body,Item=>{
                if(Item is Slot One&&Replace.TryGetValue((One.Map,One.Path),out var Value)){ this.Changed=true;return Value; }
                if(Item is Name Word&&Constants.TryGetValue(Word.Id,out var Given)){ this.Changed=true;return Given; }
                // 定数に置き換えた先への代入は、後で消す。
                return Fold(Item);
            });
            Body=this.Shorten(Body,Function,Item=>Item is Slot One&&!this.Keeps(One)&&(!Slots.TryGetValue((One.Map,One.Path),out var Use)||Use.Reads==0));
            this.Functions[Id]=Function with{ Body=Body };
        }
        return this.Changed;
    }
    private bool Writes(Statement Body,string Id){
        var Found=false;
        this.CountAll(Body,(Item,_,Writes)=>{ if(Writes&&Item is Name One&&One.Id==Id){ Found=true; } });
        return Found;
    }
    /// <summary>定数を、決まった型の定数にする。できなければ null。</summary>
    private static Expression? Same(Expression Item,HlslType Type){
        if(Item is Literal One){
            if(One.Type==Type){ return Item; }
            if(Type==HlslType.Float&&One.Type.Name is "int" or "uint"){ return new Literal(One.Text,Type); }
            return null;
        }
        if(Item is Call Made&&HlslType.TryParse(Made.Function,out var Built)&&Built==Type){ return Item; }
        return null;
    }
    private static Expression Fold(Expression Item){
        switch(Item){
            case Call{ Function:"NiagaraAll" or "NiagaraAny",Arguments:[Literal{ Type.Name:"bool" } One] }: return One;
            case Unary{ Operator:"!",Of:Literal{ Type.Name:"bool" } One }: return Bool(One.Text!="true");
            case Choice{ Condition:Literal{ Type.Name:"bool",Text:"true" } } Two: return Two.Yes;
            case Choice{ Condition:Literal{ Type.Name:"bool" } } Two: return Two.No;
            case Binary{ Operator:"&&" or "||",Left:Literal{ Type.Name:"bool" } One } Two:
                if((One.Text=="true")==(Two.Operator=="&&")){ return Two.Right; }
                return One;
            case Binary{ Operator:"==" or "!=" or "<" or ">" or "<=" or ">=",Left:Literal A,Right:Literal B } Two when !A.Text.StartsWith("0x",StringComparison.Ordinal)&&!B.Text.StartsWith("0x",StringComparison.Ordinal):
                var (Left,Right)=(Number(A),Number(B));
                return Bool(Two.Operator switch{ "=="=>Left==Right,"!="=>Left!=Right,"<"=>Left<Right,">"=>Left>Right,"<="=>Left<=Right,_=>Left>=Right });
        }
        return Item;
        static Literal Bool(bool Yes){
            if(Yes){ return new("true",HlslType.Bool); }
            return new("false",HlslType.Bool);
        }
        static double Number(Literal One)=>One.Text switch{ "true"=>1,"false"=>0,_=>double.Parse(One.Text,System.Globalization.CultureInfo.InvariantCulture) };
    }
    /// <summary>1 つの関数の中の、定数・別名・1 回だけ使う途中の値・使わない値を片付ける。</summary>
    private Block Shorten(Block Body,Function Function,Func<Expression,bool> Dead){
        var Uses=new Dictionary<string,Use>(StringComparer.Ordinal);
        this.CountAll(Body,(Item,Reads,Writes)=>{
            if(Item is not Name One){ return; }
            if(!Uses.TryGetValue(One.Id,out var Use)){ Uses[One.Id]=Use=new(); }
            if(Reads){ Use.Reads++; }
            if(Writes){ Use.Writes++; }
        });
        var Declared=Tree.Lines(Body).OfType<Declare>().GroupBy(static Item=>Item.Id,StringComparer.Ordinal).ToDictionary(static Group=>Group.Key,static Group=>Group.ToArray(),StringComparer.Ordinal);
        Use Of(string Id)=>Uses.GetValueOrDefault(Id)??new();
        bool Steady(string Id)=>Of(Id).Writes==0&&(!Declared.TryGetValue(Id,out var Same)||Same.Length==1);
        var Replace=new Dictionary<string,Expression>(StringComparer.Ordinal);
        foreach(var (Id,Same) in Declared){
            if(Same.Length!=1||Same[0] is not{ Value: { } Value,Sizes.Count:0 } One||Of(Id).Writes>0){ continue; }
            if(Fixed(Value)&&Tidy.Same(Value,One.Type) is{ } Constant){ Replace[Id]=Constant; }
            else if(Value is Name Other&&Steady(Other.Id)&&this.TypeOf(Other.Id,Declared,Function)==One.Type){ Replace[Id]=Other; }
        }
        // 別名の別名。
        Expression Follow(Expression Item){
            while(Item is Name One&&Replace.TryGetValue(One.Id,out var Next)){ Item=Next; }
            return Item;
        }
        Block? Maybe(Block? Now){
            if(Now is null){ return null; }
            return Go(Now);
        }
        Block Go(Block Now){
            var Lines=new List<Statement>();
            for(var Index=0;Index<Now.Lines.Count;Index++){
                var Line=Now.Lines[Index];
                switch(Line){
                    case Declare One when Replace.ContainsKey(One.Id): this.Changed=true;continue;
                    case Declare{ Sizes.Count:0 } One when !Uses.ContainsKey(One.Id)&&Pure(One.Value): this.Changed=true;continue;
                    // 書くだけで読まない値。
                    case Declare{ Sizes.Count:0 } One when Of(One.Id) is{ Reads:0 }&&Pure(One.Value)&&this.OnlyPut(Body,One.Id): this.Changed=true;continue;
                    case Do{ Of:Assign{ Operator:"=" } Put } when Tree.Root(Put.To) is Name To&&Declared.ContainsKey(To.Id)&&Of(To.Id).Reads==0&&Pure(Put.Value)&&this.OnlyPut(Body,To.Id): this.Changed=true;continue;
                    case Do{ Of:Assign Put } when Dead(Tree.Root(Put.To))&&Pure(Put.Value): this.Changed=true;continue;
                    case Do{ Of:Assign{ Operator:"=" } Put } when Put.To==Put.Value: this.Changed=true;continue;
                    // 定数に置き換わった置き場への代入。
                    case Do{ Of:Assign Put } when Tree.Root(Put.To) is Literal or Call: this.Changed=true;continue;
                    case Do{ Of:Call{ Function:"EnterStatScope" or "ExitStatScope" } }: this.Changed=true;continue;
                    case Do{ Of:Call One } when this.Functions.TryGetValue(One.Function,out var Empty)&&Empty.Body.Lines.Count==0&&Empty.Parameters.All(static Item=>Item.Direction=="in")&&One.Arguments.All(Pure): this.Changed=true;continue;
                    case Do{ Of: { } Alone } when Alone is not Assign and not Call and not MethodCall and not Unary&&Pure(Alone): this.Changed=true;continue;
                    case If{ Condition:Literal{ Type.Name:"bool" } Known } One:
                        this.Changed=true;
                        Block? Chosen;
                        if(Known.Text=="true"){ Chosen=One.Yes; } else { Chosen=One.No; }
                        if(Chosen is null){ continue; }
                        // 中で作った名前は、外と重ならない（UE は番号を振る）。
                        if(Chosen.Lines.OfType<Declare>().Any(Item=>Declared[Item.Id].Length>1)){ Lines.Add(Go(Chosen)); } else { Lines.AddRange(Go(Chosen).Lines); }
                        continue;
                    case If One:
                        var Yes=Go(One.Yes);
                        var No=Maybe(One.No);
                        if(No?.Lines.Count==0){ No=null; }
                        if(Yes.Lines.Count==0&&No is null&&Pure(One.Condition)){ this.Changed=true;continue; }
                        Lines.Add(new If(One.Condition,Yes,No));
                        continue;
                    case Loop One: Lines.Add(One with{ Body=Go(One.Body) });continue;
                    case Block One:
                        var Inside=Go(One);
                        if(Inside.Lines.Count>0){ Lines.Add(Inside); }
                        continue;
                    // 「型 x; x=値;」を 1 つにする。
                    case Declare{ Value:null,Sizes.Count:0 } One when Index+1<Now.Lines.Count&&Now.Lines[Index+1] is Do{ Of:Assign{ Operator:"=",To:Name To } Put }&&To.Id==One.Id:
                        Lines.Add(One with{ Value=Put.Value });
                        Index++;
                        this.Changed=true;
                        // 2 つを 1 つにしたので、この名前の書き込みは 1 回減る。
                        continue;
                }
                Lines.Add(Line);
            }
            return new(Lines);
        }
        var Made=Go(Body);
        if(Replace.Count>0){
            Made=Tree.Map(Made,Item=>{
                if(Item is Name){ return Follow(Item); }
                return Item;
            });
        }
        return this.Join(Made);
    }
    /// <summary>この名前に書く所が、代入の文だけか（関数の出口や式の途中で書かれていないか）。</summary>
    private bool OnlyPut(Statement Body,string Id)=>!Tree.Parts(Body).Any(Item=>Item switch{
        Call One when this.Shape(One) is{ } Shape=>One.Arguments.Where((Part,Index)=>Index<Shape.Count&&Shape[Index].Direction!="in"&&Tree.Root(Part) is Name To&&To.Id==Id).Any(),
        Unary{ Operator:"++" or "--" } One=>Tree.Root(One.Of) is Name To&&To.Id==Id,
        Assign{ Operator: not "=" } One=>Tree.Root(One.To) is Name To&&To.Id==Id,
        _=>false,
    });
    private HlslType TypeOf(string Id,Dictionary<string,Declare[]> Declared,Function Function){
        if(Declared.TryGetValue(Id,out var Same)){ return Same[0].Type; }
        if(Function.Parameters.FirstOrDefault(Item=>Item.Id==Id) is{ } Part){ return Part.Type; }
        return HlslType.Void;
    }
    /// <summary>1 回だけ使う途中の値を、使う所へ入れる。間に、値の元が書き換わるときは入れない。</summary>
    private Block Join(Block Body){
        var Uses=new Dictionary<string,(int Reads,int Writes)>(StringComparer.Ordinal);
        this.CountAll(Body,(Item,Reads,Writes)=>{
            if(Item is Name One){
                var Old=Uses.GetValueOrDefault(One.Id);
                if(Reads){ Old.Reads++; }
                if(Writes){ Old.Writes++; }
                Uses[One.Id]=Old;
            }
        });
        var Twice=Tree.Lines(Body).OfType<Declare>().GroupBy(static Item=>Item.Id,StringComparer.Ordinal).Where(static Group=>Group.Count()>1).Select(static Group=>Group.Key).ToHashSet(StringComparer.Ordinal);
        Block? Maybe(Block? Now){
            if(Now is null){ return null; }
            return Go(Now);
        }
        Block Go(Block Now){
            var Lines=Now.Lines.ToList();
            for(var Index=Lines.Count-1;Index>=0;Index--){
                if(Lines[Index] is not Declare{ Sizes.Count:0,Value: { } Value } One||Twice.Contains(One.Id)||Uses.GetValueOrDefault(One.Id)!=(1,0)||!Pure(Value)){ continue; }
                var Needs=Tree.Parts(Value).Where(static Part=>Part is Name or Slot).ToHashSet();
                for(var Next=Index+1;Next<Lines.Count;Next++){
                    var Line=Lines[Next];
                    // 条件の式までは入れてよい。繰り返しの中や、枝の中へは入れない。
                    Expression? Here=Line switch{ Declare Item=>Item.Value,Do Item=>Item.Of,If Item=>Item.Condition,Return Item=>Item.Value,_=>null };
                    if(Here is not null&&Tree.Parts(Here).Any(Part=>Part is Name Word&&Word.Id==One.Id)){
                        if(!this.Safe(Here,One.Id)){ break; }
                        var Put=new Cast(One.Type,Value);
                        Expression Swap(Expression Item){
                            if(Item is Name Word&&Word.Id==One.Id){ return Put; }
                            return Item;
                        }
                        Lines[Next]=Line switch{
                            Declare Item=>Item with{ Value=Tree.Map(Item.Value!,Swap) },Do Item=>new Do(Tree.Map(Item.Of,Swap)),If Item=>Item with{ Condition=Tree.Map(Item.Condition,Swap) },
                            _=>new Return(Tree.Map(((Return)Line).Value!,Swap)),
                        };
                        Lines.RemoveAt(Index);
                        this.Changed=true;
                        break;
                    }
                    if(this.Touches(Line,Needs)||Tree.Parts(Line).Any(Part=>Part is Name Word&&Word.Id==One.Id)){ break; }
                }
            }
            return new([.. Lines.Select(Line=>Line switch{
                Block One=>Go(One),If One=>One with{ Yes=Go(One.Yes),No=Maybe(One.No) },Loop One=>One with{ Body=Go(One.Body) },_=>Line,
            })]);
        }
        return Go(Body);
    }
    /// <summary>この式の中で、先に別の物を書き換えてから使うことが無いか。関数の引数や代入の右側なら、式の値は先に決まる。</summary>
    private bool Safe(Expression Here,string Id){
        if(Here is Assign Put){ return Tree.Parts(Put.To).All(Part=>Part is not Name One||One.Id!=Id)&&Pure(Put.Value)||Put.Value is Call Only&&this.Flat(Only,Id)&&Put.Operator=="="; }
        if(Here is Call One){ return this.Flat(One,Id); }
        return Pure(Here);
    }
    private bool Flat(Call Item,string Id){
        var Shape=this.Shape(Item);
        for(var Index=0;Index<Item.Arguments.Count;Index++){
            var Out=Shape is not null&&Index<Shape.Count&&Shape[Index].Direction!="in";
            if(Out&&Tree.Parts(Item.Arguments[Index]).Any(Part=>Part is Name One&&One.Id==Id)){ return false; }
            if(!Pure(Item.Arguments[Index])){ return false; }
        }
        return true;
    }
    private readonly Dictionary<string,HashSet<(string,string)>> WrittenBy=new(StringComparer.Ordinal);
    /// <summary>この文が、値の元を書き換えるか。関数を呼ぶ文は、その関数が書く置き場も見る。</summary>
    private bool Touches(Statement Line,HashSet<Expression> Needs){
        var Found=false;
        this.CountAll(Line,(Item,_,Writes)=>{ if(Writes&&Needs.Contains(Item)){ Found=true; } });
        if(Found){ return true; }
        if(!Needs.Any(static Item=>Item is Slot)){ return false; }
        return Tree.Parts(Line).OfType<Call>().Any(One=>this.Reaches(One.Function,[]) is var Written&&Needs.Any(Item=>Item is Slot Place&&Written.Contains((Place.Map,Place.Path))));
    }
    private HashSet<(string,string)> Reaches(string Id,HashSet<string> Open){
        if(this.WrittenBy.TryGetValue(Id,out var Known)){ return Known; }
        var Result=new HashSet<(string,string)>();
        if(!this.Functions.TryGetValue(Id,out var Function)||!Open.Add(Id)){ return Result; }
        this.CountAll(Function.Body,(Item,_,Writes)=>{ if(Writes&&Item is Slot One){ Result.Add((One.Map,One.Path)); } });
        foreach(var Called in Tree.Parts(Function.Body).OfType<Call>().Select(static Item=>Item.Function).Distinct()){ Result.UnionWith(this.Reaches(Called,Open)); }
        return this.WrittenBy[Id]=Result;
    }
}
