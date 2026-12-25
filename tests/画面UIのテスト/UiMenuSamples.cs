using System.Numerics;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>メニューの試験で使う、画面、見た目、字の測り方。</summary>
internal static class UiMenuSamples{
    /// <summary>手で計算できる測り方。半角は大きさの半分、全角は大きさと同じ幅。行の高さは大きさの 1.5 倍。</summary>
    internal sealed class Ruler:IUiMeasure{
        public Vector2 Text(string Font,string Text,float Size){
            var Lines=Text.Split('\n');
            return new(Lines.Max(Line=>Line.EnumerateRunes().Sum(Letter=>Letter.Value<0x100?0.5f:1f))*Size,Lines.Length*Size*1.5f);
        }
        public Vector2 Image(string Path)=>new(64f,32f);
    }
    internal static readonly Ruler Measure=new();
    internal static UiMenu Standard()=>new(Samples.Screen(Samples.Text("メニュー.cgeui")),Samples.Look(Samples.Text("標準.cgeuitheme")));
    internal static UiMenu Menu(string Screen,string Rules)=>new(Samples.Screen(Screen),Samples.Look($$"""{"schema":"cge-ui-theme/2","rules":{{Rules}}}"""));
    /// <summary>一番外側のメニューに、書いた部品を入れた画面。</summary>
    internal static string InMenu(string Children)=>$$"""{"schema":"cge-ui/1","kind":"screen","name":"画面","cancel":"閉じる","children":[{"kind":"menu","name":"外","children":[{{Children}}]}]}""";
    internal static string Item(string Name)=>$$"""{"kind":"item","name":"{{Name}}","text":"{{Name}}","action":"押す"}""";
    internal static string Submenu(string Name,params string[]Children)=>$$"""{"kind":"menu","name":"{{Name}}","text":"{{Name}}","children":[{{string.Join(",",Children)}}]}""";
    internal static string Slider(string Name,float Value)=>$$"""{"kind":"slider","name":"{{Name}}","text":"{{Name}}","value":{{Value}},"min":0,"max":10,"step":3,"action":"変える"}""";

    /// <summary>3 段の深さ、slider、使えない項目、空の一覧、まとまりが全部入った画面。</summary>
    internal static readonly string Everything=InMenu(string.Join(",",
        Submenu("甲",Item("甲1"),Slider("音量",4f),"""{"kind":"item","name":"使えない","text":"使えない","enabled":false,"action":"押す"}""",
            Submenu("奥",Item("奥1"),Item("奥2"),Submenu("底",Item("底1"),Item("底2")))),
        Submenu("空"),
        Submenu("乙",$$"""{"kind":"group","name":"組","children":[{{Item("乙1")}},{{Item("乙2")}}]}""",Slider("明るさ",0f)),
        Slider("外の値",5f),
        Item("終わり")));
    /// <summary>並ぶ向きと、下位の出る場所の組。</summary>
    internal static readonly (string Name,string Rules)[]Looks=[
        ("標準",Rules("row","below","column","beside")),
        ("全部縦",Rules("column","beside","column","beside")),
        ("全部横",Rules("row","below","row","below")),
        ("縦の横に横",Rules("column","beside","row","below")),
        ("横の横に縦",Rules("row","beside","column","below")),
        ("場所を譲る",Rules("column","replace","column","replace")),
        ("上に重ねる",Rules("row","over","row","over")),
    ];
    private static string Rules(string First,string FirstOpens,string Second,string SecondOpens)=>$$"""
        {"menu@1":{"layout":"{{First}}","submenu":"{{FirstOpens}}"},"menu@2":{"layout":"{{Second}}","submenu":"{{SecondOpens}}"},
        "item":{"height":40,"size":20},"slider":{"height":40,"size":20,"parts":["label","bar"]},"group":{} }
        """;
    /// <summary>画面ファイルを直接たどって作った、押せる物の全部と、それを入れているメニューの道。</summary>
    internal static Dictionary<string,string>Reachable(UiScreenDocument Document){
        var Result=new Dictionary<string,string>();
        void Walk(UiPart Part,string Path){
            foreach(var Child in Part.Children){
                if(Child.Values.ContainsKey("repeat")){ continue; }
                if(Child.IsPressable){ Result.Add(Child.Name,Path); }
                if(Child is { Kind:UiKind.Menu,IsOuterMenu:false }){ Walk(Child,Join(Path,Child.Name)); }
                else { Walk(Child,Path); }
            }
        }
        Walk(Document.Root,"");
        return Result;
    }
    internal static string Join(string Path,string Name)=>string.Join('/',((string[])[Path,Name]).Where(Item=>Item.Length>0));
    /// <summary>矢印、決定、戻るだけで届く、全部の状態。</summary>
    internal static HashSet<UiMenuState>Explore(UiMenu Menu,bool WithButtons=true){
        var Found=new HashSet<UiMenuState>();
        var Waiting=new Queue<UiMenuState>();
        void Add(UiMenuState At){ if(Found.Add(At)){ Waiting.Enqueue(At); } }
        Add(Menu.Settle(default));
        while(Waiting.TryDequeue(out var At)){
            foreach(var Arrow in Enum.GetValues<UiArrow>()){
                var Next=At;
                Menu.Arrow(ref Next,Arrow,[]);
                Add(Next);
            }
            if(!WithButtons){ continue; }
            var Decided=At;
            Menu.Decide(ref Decided,[]);
            Add(Decided);
            var Backed=At;
            Menu.Back(ref Backed,[]);
            Add(Backed);
        }
        return Found;
    }
}
