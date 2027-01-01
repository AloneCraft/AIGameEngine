using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAccessibilityAuditor{
    /// <summary>ゲームのフォルダーにある画面、見た目、操作の割り当てを読んで調べる。</summary>
    /// <param name="EngineRoot">エンジンに付いてくる字体を読む場所。</param>
    public static DccAccessibilityReport Audit(string GameDirectory,string? EngineRoot=null)=>Audit(GameDirectory,new DccUiHudFiles(GameDirectory,EngineRoot));
    private static DccAccessibilityReport Audit(string GameDirectory,DccUiHudFiles Files){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        var Findings=new List<DccAccessibilityFinding>();
        float? Lowest=null;
        AuditScreens(GameDirectory,Files,Findings,ref Lowest);
        AuditControls(GameDirectory,Findings);
        Findings.Add(new("3D の場面",DccAccessibilityState.Unmeasured,"敵と味方の色の見分け、効果や画面の光の点滅は、ゲームを動かさないと測れません。試遊で確かめてください。"));
        Findings.Add(new("音の情報",DccAccessibilityState.Unmeasured,"音だけで知らせている事があるかは、調べられません。字幕や印でも分かるか、試遊で確かめてください。"));
        return new(Findings,Lowest);
    }

    private static void AuditScreens(string GameDirectory,DccUiHudFiles Files,List<DccAccessibilityFinding> Findings,ref float? Lowest){
        var Pairs=ScreensOf(GameDirectory,out var Alone);
        var Canvas=DccUiHudScene.CanvasOf(GameDirectory);
        foreach(var (Screen,Look) in Pairs){AuditScreen(Files,Canvas,Screen,Look,Findings,ref Lowest);}
        foreach(var Screen in Alone){Findings.Add(new("画面",DccAccessibilityState.Unmeasured,$"「{Screen}」は、どの見た目と組で使うのか分からないため、調べていません。",Screen));}
        if(Pairs.Count==0&&Alone.Count==0){Findings.Add(new("画面",DccAccessibilityState.Unmeasured,"ゲームに画面（.cgeui）がありません。C# で直接描く画面は調べられません。"));}
    }

    /// <summary>画面と見た目の組。シーン、C#、同じ名前のファイルの順に探す。</summary>
    internal static IReadOnlyList<(string Screen,string Look)> ScreensOf(string GameDirectory,out IReadOnlyList<string> Alone){
        var Pairs=new SortedSet<(string Screen,string Look)>();
        foreach(var (Type,Members) in DccUiHudScene.PartsInScenes(GameDirectory)){
            if(Type==DccUiHudScene.ScreenType&&Members["Screen"] is JsonValue Screen&&Members["Look"] is JsonValue Look&&Screen.TryGetValue<string>(out var ScreenPath)&&Look.TryGetValue<string>(out var LookPath)
                &&ScreenPath.Length>0&&LookPath.Length>0){Pairs.Add((ScreenPath,LookPath));}
        }
        foreach(var (_,Full) in DccUiHudScene.SourcesOf(GameDirectory)){
            foreach(Match Found in Regex.Matches(File.ReadAllText(Full),"\"(Assets/[^\"]+\\.cgeui)\"[^;]{0,300}?\"(Assets/[^\"]+\\.cgeuitheme)\"")){Pairs.Add((Found.Groups[1].Value,Found.Groups[2].Value));}
        }
        var Left=new List<string>();
        var Assets=Path.Combine(GameDirectory,"Assets");
        if(Directory.Exists(Assets)){
            foreach(var Full in Directory.EnumerateFiles(Assets,"*.cgeui",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
                var Screen=Path.GetRelativePath(GameDirectory,Full).Replace('\\','/');
                if(!Screen.EndsWith(".cgeui",StringComparison.Ordinal)||Pairs.Any(Pair=>Pair.Screen==Screen)){continue;}
                if(File.Exists(Full+"theme")){Pairs.Add((Screen,Screen+"theme"));}
                else{Left.Add(Screen);}
            }
        }
        Alone=Left;
        return [..Pairs];
    }

    // ---- 操作 ----

    /// <summary>操作 1 つと、その割り当て。</summary>
    private sealed record Control(string Name,bool IsStick,bool IsPointerOnly,IReadOnlyList<string[]> Keys,IReadOnlyList<string[]> Negative,bool HasPad,bool HasMouse);
    private static readonly HashSet<string> LeftKeys=new("Tab Shift Control Alt Escape Space Digit1 Digit2 Digit3 Digit4 Digit5 Q W E R T A S D F G Z X C V B F1 F2 F3 F4 F5 LeftShift LeftControl LeftAlt".Split(' '),StringComparer.Ordinal);
    private static readonly HashSet<string> RightKeys=new("Backspace Enter Space Left Up Right Down Digit6 Digit7 Digit8 Digit9 Digit0 Y U I O P H J K L N M F6 F7 F8 F9 F10 F11 F12 Insert Delete Home End PageUp PageDown RightShift RightControl RightAlt".Split(' '),StringComparer.Ordinal);

    /// <summary>C# に書いた操作の割り当てを読み、キーボードだけ、ゲームパッドだけ、片手だけで遊べるかを調べる。</summary>
    private static void AuditControls(string GameDirectory,List<DccAccessibilityFinding> Findings){
        const string Check="操作";
        var Controls=new List<Control>();
        foreach(var (_,Full) in DccUiHudScene.SourcesOf(GameDirectory)){
            var Text=File.ReadAllText(Full);
            if(Text.Contains("[InputActions]",StringComparison.Ordinal)){ReadControls(Text,Controls);}
        }
        // 画面のカーソルは、キーやボタンで選ぶ操作の代わりなので数えない。
        Controls.RemoveAll(static Control=>Control.IsPointerOnly);
        if(Controls.Count==0){
            Findings.Add(new(Check,DccAccessibilityState.Unmeasured,"操作の割り当て（[InputActions]）が C# に見つからないため、調べられません。"));
            return;
        }
        Report("キーボードだけで、全部の操作ができる",Controls.Where(static Control=>Control.Keys.Count==0));
        Report("ゲームパッドだけで、全部の操作ができる",Controls.Where(static Control=>!Control.HasPad));
        var Left=Controls.Where(static Control=>!Reaches(Control,LeftKeys,HasMouse:false)).ToArray();
        var Right=Controls.Where(static Control=>!Reaches(Control,RightKeys,HasMouse:true)).ToArray();
        var Nearest=Left;
        var Hand="左手";
        if(Right.Length<Left.Length){(Nearest,Hand)=(Right,"右手");}
        Report($"{Hand}だけで、全部の操作ができる",Nearest);

        void Report(string What,IEnumerable<Control> Missing){
            var Names=Missing.Select(static Control=>Control.Name).Distinct(StringComparer.Ordinal).ToArray();
            if(Names.Length==0){
                Findings.Add(new(Check,DccAccessibilityState.Passed,What+"。"));
                return;
            }
            Findings.Add(new(Check,DccAccessibilityState.Failed,$"{What}ようにはなっていません。足りない操作：{string.Join("、",Names)}。C# の割り当てに足してください。"));
        }
    }
    private static bool Reaches(Control Control,HashSet<string> Hand,bool HasMouse){
        if(HasMouse&&Control.HasMouse){return true;}
        // 上下左右に倒す操作は、4 つのキーが全部同じ手に要る。ほかは、どれか 1 つでよい。
        if(Control.IsStick){return Control.Keys.Any(Keys=>Keys.All(Hand.Contains));}
        return Control.Keys.Any(Keys=>Keys.Any(Hand.Contains))&&(Control.Negative.Count==0||Control.Negative.Any(Keys=>Keys.Any(Hand.Contains)));
    }
    private static void ReadControls(string Text,List<Control> Controls){
        var Root=CSharpSyntaxTree.ParseText(Text).GetRoot();
        foreach(var Type in Root.DescendantNodes().OfType<StructDeclarationSyntax>().Where(static Type=>AttributesOf(Type).Any(static Found=>NameOf(Found)=="InputActions"))){
            var Fields=Type.Members.OfType<FieldDeclarationSyntax>().ToArray();
            var HasPointer=Fields.Any(static Field=>AttributesOf(Field).Any(static Found=>NameOf(Found)=="Pointer"));
            foreach(var Field in Fields){
                var Written=AttributesOf(Field).ToArray();
                string[][] KeysIn(string Name)=>[..Written.Where(Found=>NameOf(Found)==Name).Select(static Found=>Found.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Select(static Access=>Access.Name.Identifier.Text).ToArray())];
                var Keys=KeysIn("Keys");
                var HasPad=Written.Any(static Found=>NameOf(Found)=="Gamepad");
                var HasMouse=Written.Any(static Found=>NameOf(Found)=="Mouse");
                var IsPointer=Written.Any(static Found=>NameOf(Found)=="Pointer")||HasPointer&&HasMouse&&!HasPad&&Keys.Length==0;
                foreach(var Name in Field.Declaration.Variables){
                    Controls.Add(new($"{Type.Identifier.Text}.{Name.Identifier.Text}",Field.Declaration.Type.ToString().EndsWith("Stick",StringComparison.Ordinal),IsPointer,Keys,KeysIn("NegativeKeys"),HasPad,HasMouse));
                }
            }
        }
        static IEnumerable<AttributeSyntax> AttributesOf(MemberDeclarationSyntax Member)=>Member.AttributeLists.SelectMany(static List=>List.Attributes);
        static string NameOf(AttributeSyntax Attribute){
            var Name=Attribute.Name.ToString().Split('.')[^1];
            if(Name.EndsWith("Attribute",StringComparison.Ordinal)){return Name[..^"Attribute".Length];}
            return Name;
        }
    }
}
