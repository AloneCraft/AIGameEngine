using System.Globalization;
using System.Text;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>画面と一緒に書き出す C#。画面が読む値、押した合図、合図を受ける手本、キーとマウスを画面へ渡す処理。</summary>
internal static class DccUiHudSource{
    internal const string Namespace="DccTools",Folder="Source/Dcc",InputPath=Folder+"/UiScreenInput.cs",InputType="AIGameEngine.Runtime.Windows.UiInput";

    /// <summary>C# の名前に使えない字を「_」にする。</summary>
    internal static string Identifier(string Text){
        var Result=new StringBuilder();
        foreach(var Letter in Text){
            if(char.IsLetterOrDigit(Letter)||Letter=='_'){Result.Append(Letter);}
            else{Result.Append('_');}
        }
        if(Result.Length==0||char.IsDigit(Result[0])){Result.Insert(0,'_');}
        return Result.ToString();
    }
    private static string Stem(DccUiHudRecipe Recipe)=>Identifier(DccAssetBridge.SanitizeFileStem(Recipe.Name,"dcc_ui"));
    internal static string ValuesType(DccUiHudRecipe Recipe)=>Stem(Recipe)+"Ui";
    internal static string CancelEvent(DccUiHudRecipe Recipe)=>"Cancel"+Stem(Recipe);
    internal static string ValuesPath(DccUiHudRecipe Recipe)=>$"{Folder}/{ValuesType(Recipe)}.cs";
    internal static string ActionsPath(DccUiHudRecipe Recipe)=>$"{Folder}/{ValuesType(Recipe)}Actions.cs";
    internal static string EventPath(string Event)=>$"{Folder}/UiEvents/{Event}.cs";

    /// <summary>画面ファイルに書く、値の読み先。ゲームの部品を指してあれば、そのまま使う。</summary>
    internal static string Binding(DccUiHudRecipe Recipe,DccUiElementDef Element,string Tail,string Written){
        if(Written.StartsWith('{')){return Written;}
        return $"{{{ValuesType(Recipe)}.{Member(Element,Tail)}}}";
    }
    private static string Member(DccUiElementDef Element,string Tail)=>Identifier(Element.Name)+Tail;

    /// <summary>画面が出す合図と、この画面が受ける合図。</summary>
    internal static IReadOnlyList<string> Events(DccUiHudRecipe Recipe){
        var Result=Recipe.Elements.Where(static Element=>Element.Kind==DccUiElementDef.Item).Select(static Element=>Element.ActionEvent).ToList();
        if(Recipe.CancelCloses){Result.Add(CancelEvent(Recipe));}
        if(Recipe.OpenEvent.Length>0){Result.Add(Recipe.OpenEvent);}
        return [..Result.Distinct(StringComparer.Ordinal)];
    }

    internal static string EventCode(string Event)=>$"""
        using AIGameEngine.Entities;
        namespace {Namespace};
        /// <summary>画面の部品を押した合図。受ける System に <c>Update(in {Event} Signal)</c> と書く。</summary>
        public readonly record struct {Event}:IEvent;

        """;

    internal static string ValuesCode(DccUiHudRecipe Recipe){
        var Type=ValuesType(Recipe);
        var Fields=new StringBuilder();
        var Texts=new StringBuilder();
        foreach(var Element in Recipe.Elements){
            if(Element.Kind==DccUiElementDef.Gauge){
                foreach(var (Written,Tail) in new[]{(Element.Value,""),(Element.Maximum,"Max")}){
                    if(Written.StartsWith('{')){continue;}
                    Fields.Append("    public float ").Append(Member(Element,Tail)).Append('=').Append(float.Parse(Written,CultureInfo.InvariantCulture).ToString("R",CultureInfo.InvariantCulture)).Append("f;\n");
                }
            }
            if(Element.TextKey.Length==0){continue;}
            var Name=TextMember(Element);
            Fields.Append("    public string ").Append(Name).Append('=').Append(Literal(Element.Text)).Append(";\n");
            Texts.Append("        Ui.").Append(Name).Append("=Host.Texts.Get(Table,").Append(Literal(Element.TextKey)).Append(");\n");
        }
        var Code=new StringBuilder();
        Code.Append("using AIGameEngine.Entities;\nusing AIGameEngine.Runtime.Windows;\nnamespace ").Append(Namespace).Append(";\n");
        Code.Append("/// <summary>画面「").Append(Recipe.Name).Append("」が読む値。ゲームの System が書き換えると、画面に出る。</summary>\n");
        if(Fields.Length==0){Code.Append("public struct ").Append(Type).Append(";\n");}
        else{Code.Append("public struct ").Append(Type).Append("(){\n").Append(Fields).Append("}\n");}
        if(Texts.Length>0){
            Code.Append("/// <summary>今の言語の文を、画面が読む値へ写す。</summary>\n[SystemPhase(SystemPhase.Presentation)]\n[RunsAfter(typeof(TextLanguageSync))]\n[RunsBefore(typeof(UiScreenGather))]\n");
            Code.Append("internal struct ").Append(Type).Append("Texts:ISystem{\n    private const string Table=").Append(Literal(Recipe.TextTable)).Append(";\n");
            Code.Append("    public void Update(ref ").Append(Type).Append(" Ui,EngineHost Host){\n").Append(Texts).Append("    }\n}\n");
        }
        return Code.ToString();
    }
    internal static string TextMember(DccUiElementDef Element)=>Identifier(Element.Name)+"Text";

    /// <summary>合図を受ける手本。ゲームの処理はここに書き足す。手で直した後は、道具は上書きしない。</summary>
    internal static string ActionsCode(DccUiHudRecipe Recipe){
        var Type=ValuesType(Recipe);
        var Code=new StringBuilder();
        Code.Append("using AIGameEngine.Entities;\nusing AIGameEngine.Runtime.Windows;\nnamespace ").Append(Namespace).Append(";\n");
        Code.Append("/// <summary>画面「").Append(Recipe.Name).Append("」の合図を受ける。押したときのゲームの処理を、それぞれの Update に書く。</summary>\n");
        Code.Append("[SystemPhase(SystemPhase.FrameInput)]\n[RunsAfter(typeof(UiScreenWriteback))]\ninternal struct ").Append(Type).Append("Actions:ISystem{\n");
        Code.Append("    private bool Opening;\n    private bool Closing;\n");
        foreach(var Event in Events(Recipe)){
            var Pressed=Recipe.Elements.Where(Element=>Element.Kind==DccUiElementDef.Item&&Element.ActionEvent==Event).ToArray();
            Code.Append("    public void Update(in ").Append(Event).Append(" Signal){\n");
            if(Pressed.Length>0){Code.Append("        // 「").Append(OneLine(string.Join("」「",Pressed.Select(static Element=>Element.Text)))).Append("」を押したときの処理を、ここに書く。\n");}
            if(Event==Recipe.OpenEvent){Code.Append("        this.Opening=true;\n");}
            if(Pressed.Any(static Element=>Element.ClosesScreen)||Recipe.CancelCloses&&Event==CancelEvent(Recipe)){Code.Append("        this.Closing=true;\n");}
            Code.Append("    }\n");
        }
        Code.Append("    public void Update(in ").Append(Type).Append(" Ui,ref UiScreen Screen){\n");
        Code.Append("        if(this.Opening){Screen.Open=true;}\n        if(this.Closing){Screen.Open=false;}\n        this.Opening=this.Closing=false;\n    }\n}\n");
        return Code.ToString();
    }
    private static string OneLine(string Text)=>Text.ReplaceLineEndings(" ");
    private static string Literal(string Text)=>Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(Text,quote:true);

    /// <summary>入力を画面へ渡す処理。画面を使うゲームに 1 つだけ要る。</summary>
    internal const string InputCode="""
        using AIGameEngine.Entities;
        using AIGameEngine.Input;
        using AIGameEngine.Runtime.Windows;
        namespace DccTools;
        /// <summary>画面の部品を選び、決め、戻るための操作。</summary>
        [InputActions]
        public partial struct UiScreenKeys{
            [Keys(Key.Up,Key.Down,Key.Left,Key.Right)]
            [Gamepad(Pad.LeftStick)]
            public Stick Move;
            [Keys(Key.Enter)]
            [Gamepad(Pad.South)]
            public Button Submit;
            [Keys(Key.Escape,Key.Backspace)]
            [Gamepad(Pad.East)]
            public Button Cancel;
            [Mouse(MouseButton.Left)]
            public Button Click;
            [Pointer]
            public Pointer Cursor;
        }
        /// <summary>押したキー、ゲームパッド、マウスを、画面の部品へ渡す。</summary>
        [SystemPhase(SystemPhase.FrameInput)]
        [RunsBefore(typeof(UiScreenBegin))]
        internal struct UiScreenInput:ISystem{
            public void Update(ref UiInput Input,in UiScreenKeys Keys){
                Input=new(){
                    UsePointer=Keys.Cursor.Inside,Held=Keys.Click.Held,
                    MoveX=Keys.Move.X,MoveY=-Keys.Move.Y,Submit=Keys.Submit.Held,Cancel=Keys.Cancel.Held
                };
            }
        }

        """;
}
