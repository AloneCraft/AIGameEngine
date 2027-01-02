using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static AIGameEngine.Contracts.UiText;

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
        Findings.Add(new(T("3D の場面","3D scene","Escena 3D","3D 场景","3D 장면"),DccAccessibilityState.Unmeasured,T("敵と味方の色の見分け、効果や画面の光の点滅は、ゲームを動かさないと測れません。試遊で確かめてください。","Telling enemy and ally colors apart, and flashing from effects or the screen, cannot be measured without running the game. Check by playtesting.","Distinguir los colores de enemigos y aliados y los destellos de efectos o pantalla no se puede medir sin ejecutar el juego. Compruébalo jugando.","敌我颜色的区分、特效和画面的闪烁，不运行游戏无法测量。请通过试玩确认。","적과 아군의 색 구분, 효과나 화면의 점멸은 게임을 실행해야 측정할 수 있습니다. 플레이로 확인하세요.")));
        Findings.Add(new(T("音の情報","Sound cues","Información sonora","声音信息","소리 정보"),DccAccessibilityState.Unmeasured,T("音だけで知らせている事があるかは、調べられません。字幕や印でも分かるか、試遊で確かめてください。","Whether anything is conveyed by sound alone cannot be checked. Verify by playtesting that subtitles or marks also convey it.","No se puede comprobar si algo se avisa solo con sonido. Comprueba jugando que también se entienda con subtítulos o marcas.","无法检查是否有仅靠声音传达的信息。请通过试玩确认字幕或标记也能让人明白。","소리로만 알리는 것이 있는지는 확인할 수 없습니다. 자막이나 표시로도 알 수 있는지 플레이로 확인하세요.")));
        return new(Findings,Lowest);
    }

    private static void AuditScreens(string GameDirectory,DccUiHudFiles Files,List<DccAccessibilityFinding> Findings,ref float? Lowest){
        var Pairs=ScreensOf(GameDirectory,out var Alone);
        var Canvas=DccUiHudScene.CanvasOf(GameDirectory);
        foreach(var (Screen,Look) in Pairs){AuditScreen(Files,Canvas,Screen,Look,Findings,ref Lowest);}
        foreach(var Screen in Alone){Findings.Add(new(T("画面","Screen","Pantalla","画面","화면"),DccAccessibilityState.Unmeasured,T($"「{Screen}」は、どの見た目と組で使うのか分からないため、調べていません。",$"“{Screen}” was not checked because the look it pairs with is unknown.",$"«{Screen}» no se revisó porque no se sabe con qué aspecto se usa.",$"不知道“{Screen}”与哪个外观配套使用，因此未检查。",$"‘{Screen}’은(는) 어떤 모양과 함께 쓰는지 알 수 없어 확인하지 않았습니다."),Screen));}
        if(Pairs.Count==0&&Alone.Count==0){Findings.Add(new(T("画面","Screen","Pantalla","画面","화면"),DccAccessibilityState.Unmeasured,T("ゲームに画面（.cgeui）がありません。C# で直接描く画面は調べられません。","The game has no screens (.cgeui). Screens drawn directly in C# cannot be checked.","El juego no tiene pantallas (.cgeui). Las pantallas dibujadas directamente en C# no se pueden revisar.","游戏中没有画面（.cgeui）。无法检查用 C# 直接绘制的画面。","게임에 화면(.cgeui)이 없습니다. C#으로 직접 그리는 화면은 확인할 수 없습니다.")));}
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
        string Check=T("操作","Controls","Controles","操作","조작");
        var Controls=new List<Control>();
        foreach(var (_,Full) in DccUiHudScene.SourcesOf(GameDirectory)){
            var Text=File.ReadAllText(Full);
            if(Text.Contains("[InputActions]",StringComparison.Ordinal)){ReadControls(Text,Controls);}
        }
        // 画面のカーソルは、キーやボタンで選ぶ操作の代わりなので数えない。
        Controls.RemoveAll(static Control=>Control.IsPointerOnly);
        if(Controls.Count==0){
            Findings.Add(new(Check,DccAccessibilityState.Unmeasured,T("操作の割り当て（[InputActions]）が C# に見つからないため、調べられません。","Cannot check: no input bindings ([InputActions]) were found in C#.","No se puede revisar: no se encuentran asignaciones de controles ([InputActions]) en C#.","在 C# 中找不到操作分配（[InputActions]），无法检查。","C#에서 조작 할당([InputActions])을 찾을 수 없어 확인할 수 없습니다.")));
            return;
        }
        Report(T("キーボードだけで、全部の操作ができる","Everything can be done with the keyboard alone","Todo se puede hacer solo con el teclado","仅用键盘即可完成全部操作","키보드만으로 모든 조작을 할 수 있음"),Controls.Where(static Control=>Control.Keys.Count==0));
        Report(T("ゲームパッドだけで、全部の操作ができる","Everything can be done with the gamepad alone","Todo se puede hacer solo con el mando","仅用手柄即可完成全部操作","게임패드만으로 모든 조작을 할 수 있음"),Controls.Where(static Control=>!Control.HasPad));
        var Left=Controls.Where(static Control=>!Reaches(Control,LeftKeys,HasMouse:false)).ToArray();
        var Right=Controls.Where(static Control=>!Reaches(Control,RightKeys,HasMouse:true)).ToArray();
        var Nearest=Left;
        var Hand=T("左手","left hand","mano izquierda","左手","왼손");
        if(Right.Length<Left.Length){(Nearest,Hand)=(Right,T("右手","right hand","mano derecha","右手","오른손"));}
        Report(T($"{Hand}だけで、全部の操作ができる",$"Everything can be done with the {Hand} alone",$"Todo se puede hacer solo con la {Hand}",$"仅用{Hand}即可完成全部操作",$"{Hand}만으로 모든 조작을 할 수 있음"),Nearest);

        void Report(string What,IEnumerable<Control> Missing){
            var Names=Missing.Select(static Control=>Control.Name).Distinct(StringComparer.Ordinal).ToArray();
            if(Names.Length==0){
                Findings.Add(new(Check,DccAccessibilityState.Passed,What+T("。",".",".","。",".")));
                return;
            }
            Findings.Add(new(Check,DccAccessibilityState.Failed,T($"{What}ようにはなっていません。足りない操作：{string.Join("、",Names)}。C# の割り当てに足してください。",$"Not met: {What}. Missing controls: {string.Join(", ",Names)}. Add them to the C# bindings.",$"No se cumple: {What}. Controles que faltan: {string.Join(", ",Names)}. Añádelos a las asignaciones en C#.",$"未满足：{What}。缺少的操作：{string.Join("、",Names)}。请添加到 C# 的分配中。",$"충족하지 않음: {What}. 부족한 조작: {string.Join(", ",Names)}. C# 할당에 추가하세요.")));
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
