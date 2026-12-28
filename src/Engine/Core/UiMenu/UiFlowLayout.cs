using System.Numerics;
using System.Text;
namespace CSharpGameEngine.Ui;
/// <summary>並べる前の部品 1 つ。</summary>
internal sealed class UiFlowNode(UiNode Source,UiKind Kind,UiStyle Style) {
    internal UiNode Source { get; }=Source;
    internal UiKind Kind { get; }=Kind;
    internal UiStyle Style { get; }=Style;
    /// <summary>中を並べる向きと、寄せ方。</summary>
    internal bool IsRow { get;init; }
    internal string Align { get;init; }="start";
    internal bool IsContainer=>this.Kind is UiKind.Screen or UiKind.Menu or UiKind.Group;
    internal List<UiFlowNode>Children { get; }=[];
    /// <summary>項目の中の、中身のある部品。中の並びは、縦に重ねる。</summary>
    internal List<List<UiInnerPart>>Columns { get; }=[];
    /// <summary>出す字。折り返した所には改行が入る。</summary>
    internal string Text { get;set; }="";
    /// <summary><c>place</c> のある部品。並びに入らず、画面の決まった場所に出す。</summary>
    internal List<UiFlowNode>Placed { get; }=[];
    /// <summary>並ぶ物が無い時の大きさ。入れ物なら、直角の向きだけを使う。</summary>
    internal Vector2 Size { get;set; }
    /// <summary>入れ物の中の、何行目か。まとまりなら、中の最初の行。</summary>
    internal int Row { get;init; }
    /// <summary>中にある行の数。</summary>
    internal int Count { get;set; }=1;
    /// <summary>見せる行の範囲。</summary>
    internal int First { get;set; }
    internal int Last { get;set; }=int.MaxValue;
    /// <summary>見せる範囲に入る子。並びの順に入っているので、二分探索で始まりを探し、範囲を出たら止める。</summary>
    internal IEnumerable<UiFlowNode>Visible(int First,int Last){
        var From=0;
        var To=this.Children.Count;
        while(From<To){
            var Middle=(From+To)/2;
            if(this.Children[Middle].Row+this.Children[Middle].Count>First){ To=Middle; }
            else { From=Middle+1; }
        }
        for(;From<this.Children.Count&&this.Children[From].Row<=Last;From++){
            if(this.Children[From].Count>0){ yield return this.Children[From]; }
        }
    }
    /// <summary>その <see cref="UiNode.Key"/> の部品が、何行目か。無ければ -1。</summary>
    internal int IndexOf(string Key){
        foreach(var Child in this.Children){
            if(Child.IsContainer){
                var Found=Child.IndexOf(Key);
                if(Found>=0){ return Found; }
            }else if(Child.Source.Key==Key){ return Child.Row; }
        }
        return -1;
    }
}
/// <summary>項目の中の部品 1 つと、その大きさ。</summary>
internal sealed record UiInnerPart(string Name,UiStyle Style,string Text,Vector2 Size) {
    /// <summary>余りを分け合う割合。幅を書いていない帯は、残りを全部使う。</summary>
    internal float Grow{
        get{
            if(this.Name==UiLookTable.Bar&&this.Style is { Width:null,Grow:0f }){ return 1f; }
            return this.Style.Grow;
        }
    }
}
/// <summary>箱を並べる計算。1 つの向きに順に置くだけで、同じ入力からはいつも同じ場所になる。</summary>
internal sealed class UiFlowLayout(UiMenu Menu,Vector2 Screen,IUiMeasure Measure) {
    /// <summary>幅を書いていない帯の、一番短い長さ。</summary>
    private const float ShortestBar=200f;
    /// <summary>高さを書いていない帯の、字の大きさに対する割合。</summary>
    private const float BarShare=0.4f;
    /// <summary>小数の足し算の誤差で、1 行減らさないための幅。</summary>
    private const float Tolerance=0.01f;
    /// <summary>行の頭に置かない字。</summary>
    private const string NotAtStart="、。，．・：；？！）」』】〕》〉ー々ぁぃぅぇぉっゃゅょァィゥェォッャュョ,.!?:;)]}";

    internal static float Along(Vector2 Size,bool IsRow){
        if(IsRow){ return Size.X; }
        return Size.Y;
    }
    private static Vector2 Turn(float Main,float Cross,bool IsRow){
        if(IsRow){ return new(Main,Cross); }
        return new(Cross,Main);
    }

    // ---- 組み立て ----

    /// <summary>入れ物と、その中の並びを作る。中のメニューは開く 1 行になる。</summary>
    internal UiFlowNode Build(UiNode Surface){
        var Style=Menu.StyleOf(Surface.Part,Surface.Row);
        var Result=new UiFlowNode(Surface,Surface.Kind,Style){ IsRow=Style.IsRow,Align=Style.Align??"start" };
        this.Fill(Result);
        return Result;
    }
    private void Fill(UiFlowNode Owner){
        var Rows=Owner.Row;
        var Cross=0f;
        foreach(var Source in Owner.Source.Children){
            var Part=Source.Part;
            // 一番外側のメニューは、画面とは別に並べる。
            if(Part.IsOuterMenu){ continue; }
            var Style=Menu.RowStyleOf(Part,Source.Row);
            if(!Style.IsShown){ continue; }
            var IsPlaced=Style.Place is not null;
            var Row=Rows;
            if(IsPlaced){ Row=0; }
            UiFlowNode Node;
            if(Part.Kind==UiKind.Group){
                // 押せる物を持つまとまりは、矢印と見た目を合わせるため、いつもメニューと同じ向きに並べる。
                var IsRow=Style.IsRow;
                if(Part.All.Any(static Inner=>Inner.IsPressable)){ IsRow=Owner.IsRow; }
                Node=new(Source,UiKind.Group,Style){ IsRow=IsRow,Align=Style.Align??Owner.Align,Row=Row };
                this.Fill(Node);
                if(Node.Count==0&&Node.Placed.Count==0){ continue; }
            }else{
                var Kind=Part.Kind;
                if(Kind==UiKind.Menu){ Kind=UiKind.Item; }
                Node=new(Source,Kind,Style){ Row=Row };
                Node.Size=this.LeafSize(Node);
            }
            if(IsPlaced){
                Owner.Placed.Add(Node);
                continue;
            }
            Owner.Children.Add(Node);
            Rows+=Node.Count;
            Cross=Math.Max(Cross,Along(this.SizeOf(Node),!Owner.IsRow));
        }
        Owner.Count=Rows-Owner.Row;
        Owner.Size=Turn(0f,Cross,Owner.IsRow);
    }

    // ---- 大きさ ----

    internal Vector2 SizeOf(UiFlowNode Node)=>SizeOf(Node,Node.First,Node.Last);
    /// <summary>見せる行だけの大きさ。直角の向きは、送って隠れている行も数えるので、送っても変わらない。</summary>
    private static Vector2 SizeOf(UiFlowNode Node,int First,int Last){
        if(!Node.IsContainer){ return Node.Size; }
        return Written(Node.Style,Turn(ContentOf(Node,First,Last),Along(Node.Size,!Node.IsRow),Node.IsRow)+Node.Style.Padding.Both);
    }
    /// <summary>見せる行の、並ぶ向きの長さ。縁は入れない。</summary>
    private static float ContentOf(UiFlowNode Node,int First,int Last){
        var Main=0f;
        var Shown=0;
        foreach(var Child in Node.Visible(First,Last)){
            Main+=Along(SizeOf(Child,First,Last),Node.IsRow);
            Shown++;
        }
        return Main+Node.Style.Gap*Math.Max(0,Shown-1);
    }
    /// <summary>大きさが書いてあれば、それを使う。</summary>
    private static Vector2 Written(UiStyle Style,Vector2 Natural)=>new(Style.Width??Natural.X,Style.Height??Natural.Y);
    private Vector2 LeafSize(UiFlowNode Node){
        var Style=Node.Style;
        if(Node.Kind==UiKind.Text){
            var Size=this.TextSize(Style,Menu.LabelOf(Node.Source),out var Shown);
            Node.Text=Shown;
            return Size;
        }
        var Inner=Vector2.Zero;
        if(Node.Kind==UiKind.Image){
            // 絵が無いのは普通の状態なので、空の名前で探しに行かない。
            if(Node.Source.Image is { Length:>0 }Path){ Inner=Measure.Image(Path); }
        }else{
            foreach(var Names in Style.Columns){
                var Column=new List<UiInnerPart>(Names.Length);
                foreach(var Name in Names){
                    if(this.InnerOf(Node,Name) is { }Part){ Column.Add(Part); }
                }
                if(Column.Count==0){ continue; }
                Node.Columns.Add(Column);
                Inner=new(Inner.X+WidthOf(Column),Math.Max(Inner.Y,HeightOf(Column)));
            }
            Inner.X+=Style.Gap*Math.Max(0,Node.Columns.Count-1);
        }
        return Written(Style,Inner+Style.Padding.Both);
    }

    // ---- 項目の中 ----

    /// <summary>項目の中の部品 1 つ。中身が無ければ <see langword="null"/>。</summary>
    private UiInnerPart?InnerOf(UiFlowNode Node,string Name){
        var Style=Node.Style[Name];
        var Source=Node.Source;
        var Part=Source.Part;
        if(!Style.IsShown){ return null; }
        var Square=new Vector2(Style.Size);
        switch(Name){
            case UiLookTable.Icon:
                if(!Part.Values.ContainsKey("icon")){ return null; }
                return new(Name,Style,"",Written(Style,Square+Style.Padding.Both));
            case UiLookTable.Arrow:
                if(Part.Kind!=UiKind.Menu){ return null; }
                return new(Name,Style,"",Written(Style,Square+Style.Padding.Both));
            case UiLookTable.Bar:
                return new(Name,Style,"",Written(Style,new(ShortestBar,Style.Size*BarShare)));
            case UiLookTable.Value when Part.Kind==UiKind.Toggle&&Source.IsOn is not null:
                return new(Name,Style,"",Written(Style,Square+Style.Padding.Both));
        }
        var Text=Name switch {
            UiLookTable.Label=>Menu.LabelOf(Source),
            UiLookTable.Help=>Source.TextOf("help"),
            UiLookTable.Value=>Source.TextOf("value"),
            UiLookTable.Access when Part.Values.TryGetValue("access",out var Key)=>$"({Key.Text})",
            // いつでも効くキーの字は、まだ出せない。どのキーがどの知らせを出すかが、C# の宣言から分からないため。
            _=>"",
        };
        if(Text.Length==0){ return null; }
        var Size=this.TextSize(Style,Text,out var Shown);
        return new(Name,Style,Shown,Size);
    }
    private static float WidthOf(List<UiInnerPart>Column){
        var Result=0f;
        foreach(var Part in Column){ Result=Math.Max(Result,Part.Size.X); }
        return Result;
    }
    private static float HeightOf(List<UiInnerPart>Column){
        var Result=0f;
        foreach(var Part in Column){ Result+=Part.Size.Y; }
        return Result;
    }

    /// <summary>字の大きさ。<c>width</c> があれば、その幅で折り返す。</summary>
    private Vector2 TextSize(UiStyle Style,string Text,out string Shown){
        Shown=Text;
        if(Style.Width is { }Width){ Shown=this.Wrap(Style,Text,Width-Style.Padding.Both.X); }
        return Written(Style,this.TextSize(Style,Shown)+Style.Padding.Both);
    }
    private Vector2 TextSize(UiStyle Style,string Text)=>UiText.SizeOf(Measure,Style.Font,Text,Style.Size,Style.Spacing,Style.LineHeight);
    private string Wrap(UiStyle Style,string Text,float Width){
        if(this.TextSize(Style,Text).X<=Width+Tolerance){ return Text; }
        var Result=new StringBuilder();
        foreach(var Paragraph in Text.Split('\n')){
            if(Result.Length>0){ Result.Append('\n'); }
            var Rest=Paragraph;
            while(this.Taken(Style,Rest,Width) is var Count&&Count<Rest.Length){
                Result.Append(Rest.AsSpan(0,Count).TrimEnd(' ')).Append('\n');
                Rest=Rest[Count..].TrimStart(' ');
            }
            Result.Append(Rest);
        }
        return Result.ToString();
    }
    /// <summary>1 行に入る字の数。半角の言葉の途中と、行の頭に置かない字の前では切らない。</summary>
    private int Taken(UiStyle Style,string Text,float Width){
        var Used=0f;
        var Count=0;
        var Best=0;
        foreach(var Letter in Text.EnumerateRunes()){
            if(Count>0){ Used+=Style.Spacing; }
            Used+=Measure.Text(Style.Font,Letter.ToString(),Style.Size).X;
            if(Used>Width+Tolerance&&Count>0){
                if(Letter.Value==' '||CanBreak(Text,Count)){ return Count; }
                if(Best>0){ return Best; }
                return Count;
            }
            if(Count>0&&CanBreak(Text,Count)){ Best=Count; }
            Count+=Letter.Utf16SequenceLength;
        }
        return Text.Length;
    }
    private static bool CanBreak(string Text,int At){
        if(NotAtStart.Contains(Text[At])){ return false; }
        return Text[At-1]==' '||Text[At-1]>=0x3000||Text[At]>=0x3000;
    }

    // ---- 送る ----

    /// <summary>見せる行の範囲を決める。返すのは、一番上に見せる行。</summary>
    /// <param name="First">今まで一番上だった行。</param>
    /// <param name="Wanted">必ず見せる行。無ければ負。</param>
    /// <param name="Room">入れ物が使ってよい、並ぶ向きの長さ。</param>
    internal int Fit(UiFlowNode Surface,int First,int Wanted,float Room){
        var Count=Surface.Count;
        if(Count==0){ return 0; }
        var Style=Surface.Style;
        var Fixed=Style.Height;
        if(Surface.IsRow){ Fixed=Style.Width; }
        var Inner=Math.Min(Fixed??Room,Room)-Along(Style.Padding.Both,Surface.IsRow)+Tolerance;
        bool Holds(int From,int To)=>To-From<Style.Rows&&ContentOf(Surface,From,To)<=Inner;
        if(Holds(0,Count-1)){
            Surface.First=0;
            Surface.Last=Count-1;
            return 0;
        }
        // 下の端まで見せる時の、一番上の行。これより先へは送らない。
        var Most=Count-1;
        while(Most>0&&Holds(Most-1,Count-1)){ Most--; }
        First=Math.Clamp(First,0,Most);
        if(Wanted>=0&&Wanted<First){ First=Wanted; }
        else if(Wanted>First&&!Holds(First,Wanted)){
            First=Wanted;
            while(Holds(First-1,Wanted)){ First--; }
        }
        var Last=First;
        while(Last<Count-1&&Holds(First,Last+1)){ Last++; }
        Surface.First=First;
        Surface.Last=Last;
        return First;
    }

    // ---- 置く ----

    /// <summary>画面の中の基準に合わせた、左上の場所。</summary>
    internal Vector2 Anchor(string Place,Vector2 Size){
        var Share=ShareOf(Place);
        return (Screen-Size)*Share;
    }
    /// <summary>基準の場所。左上を 0、右下を 1 とする。</summary>
    internal static Vector2 ShareOf(string Place){
        var Result=new Vector2(0.5f);
        if(Place.Contains("left",StringComparison.Ordinal)){ Result.X=0f; }
        if(Place.Contains("right",StringComparison.Ordinal)){ Result.X=1f; }
        if(Place.StartsWith("top",StringComparison.Ordinal)){ Result.Y=0f; }
        if(Place.StartsWith("bottom",StringComparison.Ordinal)){ Result.Y=1f; }
        return Result;
    }
    /// <summary>基準とずれを引いた後の、画面の端までの大きさ。</summary>
    internal Vector2 RoomAt(string Place,Vector2 Offset){
        var Share=ShareOf(Place);
        // 中央に置く物は、ずれの分だけ両側が狭くなる。
        var Sides=new Vector2(1f)+new Vector2(4f)*Share*(Vector2.One-Share);
        return Vector2.Max(Screen-Vector2.Abs(Offset)*Sides,Vector2.Zero);
    }
    internal UiBox Arrange(UiFlowNode Node,Vector2 Place,Vector2 Size)=>this.Arrange(Node,Place,Size,Node.First,Node.Last);
    private UiBox Arrange(UiFlowNode Node,Vector2 Place,Vector2 Size,int First,int Last){
        Size=this.Full(Node.Style,Place,Size);
        var Children=new List<UiBox>();
        if(Node.IsContainer){ this.ArrangeRows(Node,Place,Size,First,Last,Children); }
        else { ArrangeInner(Node,Place,Size,Children); }
        return new(){
            Node=Node.Source,Kind=Node.Kind,Place=Place,Size=Size,Text=Node.Text,Children=Children,IsRow=Node.IsRow,Row=Node.Row,Style=Node.Style,
            HasBefore=Node.IsContainer&&Node.Kind!=UiKind.Group&&First>0,
            HasAfter=Node.IsContainer&&Node.Kind!=UiKind.Group&&Last<Node.Count-1,
        };
    }
    /// <summary><c>"full"</c> なら、置いた所から画面の端まで広げる。</summary>
    private Vector2 Full(UiStyle Style,Vector2 Place,Vector2 Size){
        if(Style.IsFullWidth){ Size.X=Math.Max(0f,Screen.X-Place.X); }
        if(Style.IsFullHeight){ Size.Y=Math.Max(0f,Screen.Y-Place.Y); }
        return Size;
    }
    private void ArrangeRows(UiFlowNode Owner,Vector2 Place,Vector2 Size,int First,int Last,List<UiBox>Result){
        var IsRow=Owner.IsRow;
        var Room=Size-Owner.Style.Padding.Both;
        var Shown=Owner.Visible(First,Last).ToArray();
        var Rest=Math.Max(0f,Along(Room,IsRow)-ContentOf(Owner,First,Last));
        var Weight=Shown.Sum(static Child=>Child.Style.Grow);
        var Main=0f;
        foreach(var Child in Shown){
            var Natural=SizeOf(Child,First,Last);
            var Long=Along(Natural,IsRow);
            if(Weight>0f){ Long+=Rest*Child.Style.Grow/Weight; }
            var Wide=Along(Natural,!IsRow);
            var Free=Along(Room,!IsRow)-Wide;
            var Cross=0f;
            switch(Owner.Align){
                case "center":Cross=Free*0.5f;break;
                case "end":Cross=Free;break;
                case "stretch":Wide+=Math.Max(0f,Free);break;
            }
            var At=Place+Owner.Style.Padding.Start+Turn(Main,Cross,IsRow)+Child.Style.Offset(Child.Row);
            Result.Add(this.Arrange(Child,At,Turn(Long,Wide,IsRow),First,Last));
            Main+=Long+Owner.Style.Gap;
        }
        foreach(var Child in Owner.Placed){
            var Natural=SizeOf(Child,0,int.MaxValue);
            Result.Add(this.Arrange(Child,this.Anchor(Child.Style.Place!,Natural)+Child.Style.Offset(0),Natural));
        }
    }
    private static void ArrangeInner(UiFlowNode Node,Vector2 Place,Vector2 Size,List<UiBox>Result){
        var Style=Node.Style;
        var Room=Size-Style.Padding.Both;
        var Columns=Node.Columns;
        var Weights=Columns.Select(static Column=>Column.Max(static Part=>Part.Grow)).ToArray();
        var Weight=Weights.Sum();
        var Rest=Math.Max(0f,Room.X-Columns.Sum(WidthOf)-Style.Gap*Math.Max(0,Columns.Count-1));
        var X=0f;
        for(var Index=0;Index<Columns.Count;Index++){
            var Column=Columns[Index];
            var Width=WidthOf(Column);
            if(Weight>0f){ Width+=Rest*Weights[Index]/Weight; }
            var Free=Room.Y-HeightOf(Column);
            var Y=0f;
            switch(Style.Align??"center"){
                case "center":Y=Free*0.5f;break;
                case "end":Y=Free;break;
            }
            foreach(var Part in Column){
                var Own=Part.Size;
                if(Part.Grow>0f){ Own.X=Width; }
                if(Style.Align=="stretch"&&Column.Count==1){ Own.Y=Math.Max(Own.Y,Room.Y); }
                Result.Add(new(){ Node=Node.Source,Kind=Node.Kind,Inner=Part.Name,Place=Place+Style.Padding.Start+new Vector2(X,Y)+Part.Style.Offset(Node.Row),Size=Own,Text=Part.Text,Row=Node.Row,Style=Part.Style });
                Y+=Own.Y;
            }
            X+=Width+Style.Gap;
        }
    }

    // ---- エンジンが作る部品 ----

    /// <summary>メニューの名前か、1 行の説明。</summary>
    internal UiBox Made(UiKind Kind,UiStyle Style,string Text){
        var Size=this.TextSize(Style,Text,out var Shown);
        return this.PlaceMade(Kind,Style,Size,Shown);
    }
    /// <summary>戻るボタンか、選んでいる項目に付く印。大きさを書かなければ、字の大きさの四角にする。</summary>
    internal UiBox Mark(UiKind Kind,UiStyle Style)=>this.PlaceMade(Kind,Style,Written(Style,new Vector2(Style.Size)+Style.Padding.Both),"");
    private UiBox PlaceMade(UiKind Kind,UiStyle Style,Vector2 Size,string Text){
        var Place=this.Anchor(Style.Place??"top-left",Size)+Style.Offset(0);
        return new(){ Kind=Kind,Place=Place,Size=this.Full(Style,Place,Size),Text=Text,Style=Style };
    }
}
