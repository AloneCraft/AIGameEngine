using System.Text.Json.Nodes;

namespace AIGameEngine.Studio;

/// <summary>窓を付ける向き。<see cref="Center"/> は、同じ場所のタブに加える。</summary>
internal enum DockSide{Center,Left,Right,Top,Bottom}

/// <summary>置き場所の 1 つ。<paramref name="Weight"/> は、同じ枠の中で占める割合。</summary>
internal abstract record DockNode(double Weight);
/// <summary>同じ場所を分け合う窓。タブで切り替える。</summary>
internal sealed record DockTabs(double Weight,string[] Panes,string Active):DockNode(Weight);
/// <summary>横または縦に並べる枠。</summary>
internal sealed record DockSplit(double Weight,bool Columns,DockNode[] Children):DockNode(Weight);
/// <summary>切り離した窓。</summary>
/// <param name="Outside">独立した窓にして、Studio の外へ出す。場所と大きさは、画面の点の単位。false なら、ほかの窓の上に浮かせる。</param>
internal sealed record DockFloat(DockTabs Tabs,double X,double Y,double Width,double Height,bool Outside=false);

/// <summary>
/// Studio の窓の並び。値は変えられず、動かすたびに新しい並びを返す。画面の部品には触れない。
/// 1 つの窓は、並びの中に 1 度だけ現れる。空の枠と、同じ向きの入れ子は残さない。
/// </summary>
internal sealed record DockLayout(DockNode? Root,DockFloat[] Floats){
    internal const double LeastWeight=.05;

    internal IEnumerable<DockTabs> Groups=>GroupsOf(this.Root).Concat(this.Floats.Select(Float=>Float.Tabs));
    internal IEnumerable<string> Panes=>this.Groups.SelectMany(Group=>Group.Panes);
    internal bool Contains(string Pane)=>this.Panes.Contains(Pane,StringComparer.Ordinal);
    /// <summary>開いていて、同じ場所の中でいちばん手前にある。</summary>
    internal bool IsShown(string Pane)=>this.GroupOf(Pane)?.Active==Pane;
    internal DockTabs? GroupOf(string Pane)=>this.Groups.FirstOrDefault(Group=>Group.Panes.Contains(Pane,StringComparer.Ordinal));

    private static IEnumerable<DockTabs> GroupsOf(DockNode? Node)=>Node switch{
        DockTabs Tabs=>[Tabs],
        DockSplit Split=>Split.Children.SelectMany(GroupsOf),
        _=>[],
    };

    internal DockLayout Activate(string Pane)=>this.Change(Tabs=>Tabs.Panes.Contains(Pane,StringComparer.Ordinal)?Tabs with{Active=Pane}:Tabs);

    internal DockLayout Close(string Pane)=>this.Change(Tabs=>{
        var Index=Array.IndexOf(Tabs.Panes,Pane);
        if(Index<0){return Tabs;}
        var Left=Tabs.Panes.Where(Item=>Item!=Pane).ToArray();
        if(Left.Length==0){return null;}
        // 手前の窓を閉じたら、左隣を手前にする。
        return Tabs with{Panes=Left,Active=Tabs.Active==Pane?Left[Math.Max(0,Index-1)]:Tabs.Active};
    });

    /// <summary>窓を、別の窓がある場所の中か隣へ動かす。隣へ付けるときは、その場所を半分に分ける。</summary>
    internal DockLayout Dock(string Pane,string Beside,DockSide Side){
        if(this.GroupOf(Beside) is not {} Goal){return this;}
        // 自分しかいない場所の中や隣へは、動かしても同じ。
        if(Goal.Panes is [var Only]&&Only==Pane){return this;}
        if(Pane==Beside){Beside=Goal.Panes.First(Item=>Item!=Pane);}
        var Rest=this.Close(Pane);
        if(Side==DockSide.Center){
            return Rest.Change(Tabs=>Tabs.Panes.Contains(Beside,StringComparer.Ordinal)?Tabs with{Panes=[..Tabs.Panes,Pane],Active=Pane}:Tabs);
        }
        var Added=new DockTabs(.5,[Pane],Pane);
        // 浮いた窓の横には付けず、同じ窓のタブに加える。
        if(Rest.Floats.Any(Float=>Float.Tabs.Panes.Contains(Beside,StringComparer.Ordinal))){return this.Dock(Pane,Beside,DockSide.Center);}
        return Rest with{Root=Tidy(Replace(Rest.Root,Node=>Node is DockTabs Tabs&&Tabs.Panes.Contains(Beside,StringComparer.Ordinal),
            Node=>Pair(Node,Added,Side,.5)))};
    }

    /// <summary>同じ場所のタブの中で、順番を変える。</summary>
    internal DockLayout Reorder(string Pane,int Index)=>this.Change(Tabs=>{
        if(!Tabs.Panes.Contains(Pane,StringComparer.Ordinal)){return Tabs;}
        var Rest=Tabs.Panes.Where(Item=>Item!=Pane).ToList();
        Rest.Insert(Math.Clamp(Index,0,Rest.Count),Pane);
        return Tabs with{Panes=[..Rest]};
    });

    /// <summary>窓を、全体の端へ付ける。</summary>
    internal DockLayout DockEdge(string Pane,DockSide Side,double Share=.25){
        if(Side==DockSide.Center){return this;}
        var Rest=this.Close(Pane);
        var Added=new DockTabs(1,[Pane],Pane);
        if(Rest.Root is not {} Root){return Rest with{Root=Added};}
        return Rest with{Root=Tidy(Pair(Root,Added,Side,Share))};
    }

    internal DockLayout Float(string Pane,double X,double Y,double Width,double Height,bool Outside=false){
        var Rest=this.Close(Pane);
        return Rest with{Floats=[..Rest.Floats,new(new(1,[Pane],Pane),X,Y,Width,Height,Outside)]};
    }
    /// <summary>浮いた窓を動かすか、大きさを変える。いちばん手前にする。</summary>
    internal DockLayout MoveFloat(string Pane,double X,double Y,double Width,double Height){
        if(this.FloatOf(Pane) is not {} Found){return this;}
        return this with{Floats=[..this.Floats.Where(Float=>Float!=Found),Found with{X=X,Y=Y,Width=Width,Height=Height}]};
    }
    internal DockFloat? FloatOf(string Pane)=>this.Floats.FirstOrDefault(Float=>Float.Tabs.Panes.Contains(Pane,StringComparer.Ordinal));

    /// <summary>
    /// 閉じた窓を、<paramref name="Home"/> と同じ場所に開く。同じタブの仲間がいればその中へ、いなければ、
    /// 隣にいた窓をまとめて囲む場所の隣へ付ける。割合も <paramref name="Home"/> に合わせる。
    /// </summary>
    internal DockLayout Open(string Pane,DockLayout Home){
        if(this.Contains(Pane)){return this.Activate(Pane);}
        var Path=PathTo(Home.Root,Pane);
        // 前は並べてあった窓を、仲間が外にいるからといって、外へは出さない。逆も同じ。
        var Floating=Home.FloatOf(Pane)!=null;
        var Mates=(Home.GroupOf(Pane)?.Panes??[]).Where(Mate=>this.Contains(Mate)&&(this.FloatOf(Mate)!=null)==Floating).ToArray();
        if(Mates.Length==0&&Home.FloatOf(Pane) is {} Floated){return this.Float(Pane,Floated.X,Floated.Y,Floated.Width,Floated.Height,Floated.Outside);}
        if(Mates.Length>0){
            return this.Change(Tabs=>{
                if(!Tabs.Panes.Contains(Mates[0],StringComparer.Ordinal)){return Tabs;}
                var Order=Home.GroupOf(Pane)!.Panes;
                // 前と同じ並び順の場所へ戻す。
                var At=Tabs.Panes.Count(Item=>Array.IndexOf(Order,Item) is >=0 and var Index&&Index<Array.IndexOf(Order,Pane));
                return Tabs with{Panes=[..Tabs.Panes[..At],Pane,..Tabs.Panes[At..]],Active=Pane};
            });
        }
        for(var Depth=Path.Count-1;Depth>=0;Depth--){
            var (Split,Index)=Path[Depth];
            var Total=Split.Children.Sum(Child=>Child.Weight);
            // 近い隣から順に、今も開いている窓を探す。
            foreach(var Near in Enumerable.Range(0,Split.Children.Length).Where(Item=>Item!=Index).OrderBy(Item=>Math.Abs(Item-Index))){
                var Docked=GroupsOf(this.Root).SelectMany(Group=>Group.Panes).ToHashSet(StringComparer.Ordinal);
                var Around=GroupsOf(Split.Children[Near]).SelectMany(Group=>Group.Panes).Where(Docked.Contains).ToArray();
                if(Around.Length==0){continue;}
                var Side=(Split.Columns,Index>Near) switch{
                    (true,true)=>DockSide.Right,(true,false)=>DockSide.Left,(false,true)=>DockSide.Bottom,_=>DockSide.Top,
                };
                return this with{Root=Tidy(PlaceBeside(this.Root!,Around,new DockTabs(1,[Pane],Pane),Side,Split.Children[Index].Weight/Total))};
            }
        }
        return this.DockEdge(Pane,DockSide.Bottom);
    }

    /// <summary>
    /// Studio の外へ出した窓を、中へ戻す。<paramref name="Plans"/> のうち、その窓を中に置いている最初の並びに合わせる。
    /// どの並びにもない窓は閉じる。
    /// </summary>
    internal DockLayout BringIn(params DockLayout[] Plans){
        var Outside=this.Floats.Where(static Float=>Float.Outside).SelectMany(static Float=>Float.Tabs.Panes).ToArray();
        var Rest=Outside.Aggregate(this,static(Layout,Pane)=>Layout.Close(Pane));
        return Outside.Aggregate(Rest,(Layout,Pane)=>Plans.FirstOrDefault(Plan=>Plan.Contains(Pane)&&Plan.FloatOf(Pane)==null) is {} Found?Layout.Open(Pane,Found):Layout);
    }

    /// <summary>窓の場所と大きさが同じか。手前に出しているタブの違いと、ごく小さい割合の違いは数えない。</summary>
    internal bool SameAs(DockLayout Other)=>Same(this.Root,Other.Root)&&this.Floats.Length==Other.Floats.Length
        &&this.Floats.All(Float=>Other.Floats.Any(Item=>Same(Float.Tabs,Item.Tabs)&&Float.Outside==Item.Outside
            &&(Float.X,Float.Y,Float.Width,Float.Height)==(Item.X,Item.Y,Item.Width,Item.Height)));
    private static bool Same(DockNode? One,DockNode? Two){
        if(One is DockTabs Tabs&&Two is DockTabs Others){return Tabs.Panes.SequenceEqual(Others.Panes,StringComparer.Ordinal);}
        if(One is not DockSplit Split||Two is not DockSplit Pair){return One==null&&Two==null;}
        if(Split.Columns!=Pair.Columns||Split.Children.Length!=Pair.Children.Length){return false;}
        var (All,AllOther)=(Split.Children.Sum(static Child=>Child.Weight),Pair.Children.Sum(static Child=>Child.Weight));
        return Split.Children.Zip(Pair.Children).All(Item=>Math.Abs(Item.First.Weight/All-Item.Second.Weight/AllOther)<.001&&Same(Item.First,Item.Second));
    }

    /// <summary>並んだ 2 つの間の境を動かす。割合は枠全体に対するもの。</summary>
    internal DockLayout Resize(IReadOnlyList<int> Path,int Index,double By){
        return this with{Root=At(this.Root,0)};
        DockNode? At(DockNode? Node,int Depth){
            if(Node is not DockSplit Split){return Node;}
            var Children=Split.Children.ToArray();
            if(Depth<Path.Count){
                Children[Path[Depth]]=At(Children[Path[Depth]],Depth+1)!;
                return Split with{Children=Children};
            }
            var (First,Second)=(Children[Index].Weight,Children[Index+1].Weight);
            var Least=Math.Min(LeastWeight,(First+Second)/2);
            var Next=Math.Clamp(First+By,Least,First+Second-Least);
            Children[Index]=Children[Index] with{Weight=Next};
            Children[Index+1]=Children[Index+1] with{Weight=First+Second-Next};
            return Split with{Children=Children};
        }
    }

    /// <summary>知らない窓と、2 度目に現れた窓を除く。古い設定を読んだときに使う。</summary>
    internal DockLayout Keep(IReadOnlySet<string> Known){
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        return this.Change(Tabs=>{
            var Panes=Tabs.Panes.Where(Pane=>Known.Contains(Pane)&&Seen.Add(Pane)).ToArray();
            if(Panes.Length==0){return null;}
            return Tabs with{Panes=Panes,Active=Panes.Contains(Tabs.Active,StringComparer.Ordinal)?Tabs.Active:Panes[0]};
        });
    }

    // ---- 並びの作り替え ----

    private DockLayout Change(Func<DockTabs,DockTabs?> Next)=>new(Tidy(Each(this.Root,Next)),
        this.Floats.Select(Float=>Next(Float.Tabs) is {} Tabs?Float with{Tabs=Tabs}:null).OfType<DockFloat>().ToArray());
    private static DockNode? Each(DockNode? Node,Func<DockTabs,DockTabs?> Next)=>Node switch{
        DockTabs Tabs=>Next(Tabs),
        DockSplit Split=>Split with{Children=Split.Children.Select(Child=>Each(Child,Next)).OfType<DockNode>().ToArray()},
        _=>null,
    };
    private static DockNode? Replace(DockNode? Node,Func<DockNode,bool> Match,Func<DockNode,DockNode> Next){
        if(Node==null){return null;}
        if(Match(Node)){return Next(Node);}
        return Node is DockSplit Split?Split with{Children=Split.Children.Select(Child=>Replace(Child,Match,Next)!).ToArray()}:Node;
    }
    private static DockSplit Pair(DockNode Old,DockNode Added,DockSide Side,double Share){
        var (Rest,New)=(Old with{Weight=1-Share},Added with{Weight=Share});
        return new(Old.Weight,Side is DockSide.Left or DockSide.Right,Side is DockSide.Left or DockSide.Top?[New,Rest]:[Rest,New]);
    }
    /// <summary>指定した窓をすべて含む、いちばん小さな場所の隣に置く。</summary>
    private static DockNode PlaceBeside(DockNode Node,string[] Around,DockNode Added,DockSide Side,double Share){
        if(Node is DockSplit Split){
            for(var Index=0;Index<Split.Children.Length;Index++){
                if(!Holds(Split.Children[Index])){continue;}
                var Children=Split.Children.ToArray();
                Children[Index]=PlaceBeside(Children[Index],Around,Added,Side,Share);
                // 同じ向きの並びに加わるときは、割合を並び全体に対するものにする。
                if(Children[Index] is DockSplit Made&&Made.Columns==Split.Columns){return Join(Split,Index,Added,Side,Share);}
                return Split with{Children=Children};
            }
        }
        return Pair(Node,Added,Side,Share);
        bool Holds(DockNode Child){
            var Inside=GroupsOf(Child).SelectMany(Group=>Group.Panes).ToHashSet(StringComparer.Ordinal);
            return Around.All(Inside.Contains);
        }
    }
    private static DockSplit Join(DockSplit Split,int Index,DockNode Added,DockSide Side,double Share){
        var Total=Split.Children.Sum(Child=>Child.Weight);
        var Others=Split.Children.Select(Child=>(DockNode)(Child with{Weight=Child.Weight/Total*(1-Share)})).ToList();
        Others.Insert(Side is DockSide.Left or DockSide.Top?Index:Index+1,Added with{Weight=Share});
        return Split with{Children=[..Others]};
    }
    /// <summary>空の枠を除き、子が 1 つの枠と、同じ向きの入れ子をほどき、割合の合計を 1 にする。</summary>
    private static DockNode? Tidy(DockNode? Node){
        if(Node is not DockSplit Split){return Node;}
        var Children=new List<DockNode>();
        foreach(var Child in Split.Children.Select(Tidy).OfType<DockNode>()){
            if(Child is DockSplit Inner&&Inner.Columns==Split.Columns){
                Children.AddRange(Inner.Children.Select(Item=>Item with{Weight=Item.Weight*Inner.Weight}));
            }else{Children.Add(Child);}
        }
        if(Children.Count==0){return null;}
        if(Children.Count==1){return Children[0] with{Weight=Split.Weight};}
        var Total=Children.Sum(Child=>Child.Weight);
        return Split with{Children=Children.Select(Child=>Child with{Weight=Total>0?Child.Weight/Total:1d/Children.Count}).ToArray()};
    }
    private static List<(DockSplit Split,int Index)> PathTo(DockNode? Node,string Pane){
        var Path=new List<(DockSplit,int)>();
        while(Node is DockSplit Split){
            var Index=Array.FindIndex(Split.Children,Child=>GroupsOf(Child).Any(Group=>Group.Panes.Contains(Pane,StringComparer.Ordinal)));
            if(Index<0){return [];}
            Path.Add((Split,Index));
            Node=Split.Children[Index];
        }
        return Path;
    }

    // ---- 保存 ----

    internal string ToJson()=>new JsonObject{
        ["root"]=Write(this.Root),
        ["floats"]=new JsonArray(this.Floats.Select(Float=>(JsonNode)new JsonObject{
            ["x"]=Float.X,["y"]=Float.Y,["width"]=Float.Width,["height"]=Float.Height,["outside"]=Float.Outside,["tabs"]=Write(Float.Tabs),
        }).ToArray()),
    }.ToJsonString();
    private static JsonNode? Write(DockNode? Node)=>Node switch{
        DockTabs Tabs=>new JsonObject{["weight"]=Tabs.Weight,["active"]=Tabs.Active,["panes"]=new JsonArray(Tabs.Panes.Select(Pane=>(JsonNode)Pane).ToArray())},
        DockSplit Split=>new JsonObject{["weight"]=Split.Weight,["columns"]=Split.Columns,["children"]=new JsonArray(Split.Children.Select(Write).ToArray())},
        _=>null,
    };
    /// <summary>読めない文字のときは null。</summary>
    internal static DockLayout? Parse(string? Text){
        if(string.IsNullOrWhiteSpace(Text)){return null;}
        try{
            var Data=JsonNode.Parse(Text)!;
            var Floats=(Data["floats"] as JsonArray??[]).Select(Item=>new DockFloat((DockTabs)Read(Item!["tabs"]!),
                Size(Item["x"]),Size(Item["y"]),Size(Item["width"]),Size(Item["height"]),Item["outside"]?.GetValue<bool>()==true)).ToArray();
            return new(Data["root"] is {} Root?Tidy(Read(Root)):null,Floats);
        }catch(Exception Error)when(Error is System.Text.Json.JsonException or InvalidOperationException or FormatException or NullReferenceException or InvalidCastException){return null;}
    }
    private static double Size(JsonNode? Value){
        var Number=Value!.GetValue<double>();
        return double.IsFinite(Number)?Number:throw new FormatException();
    }
    private static DockNode Read(JsonNode Node){
        var Weight=Math.Clamp(Size(Node["weight"]),0,1);
        if(Node["panes"] is JsonArray Panes){
            var Names=Panes.Select(Pane=>Pane!.GetValue<string>()).ToArray();
            var Active=Node["active"]!.GetValue<string>();
            return new DockTabs(Weight,Names,Names.Contains(Active,StringComparer.Ordinal)?Active:Names.FirstOrDefault()??"");
        }
        return new DockSplit(Weight,Node["columns"]!.GetValue<bool>(),((JsonArray)Node["children"]!).Select(Child=>Read(Child!)).ToArray());
    }
}
