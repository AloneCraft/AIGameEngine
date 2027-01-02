using System.Text.Encodings.Web;
using System.Text.Json;
using AIGameEngine.Core;
using AIGameEngine.Rendering;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Ui.Cli;
/// <summary><c>Cge ui check</c>：画面ファイルと見た目ファイルの書き間違いを調べ、JSON を 1 つ返す。</summary>
internal static class UiCommand{
    internal static string Usage=>T(
        """
            使い方: Cge ui check <画面.cgeui か 見た目.cgeuitheme>... [--project <ゲームのフォルダー>]
              渡した見た目を、渡した画面の全部に当てて調べる。どの画面にも無い名前だけを誤りにするので、同じ見た目を使う画面は一緒に渡す。
              --project を付けると、Assets/ の絵、音、字体のファイルがあるかと、使う字が字体にあるかも調べる。
              結果は JSON。誤りが無ければ 0、あれば 1、引数の誤りは 2 で終わる。
            Cge ui explain <画面.cgeui> <見た目.cgeuitheme> <部品の名前> <値の道> [--state <状態,...>] [--project <ゲームのフォルダー>]
              値がどのファイルの何行目から来たかを、重ねる順に並べる。負けた値も出す。値の道は color、label.color、decor.名前.points など。
              状態は open、hover、selected、pressed、disabled、closed、on、low。結果は JSON。
            Cge ui build <一覧のファイル> <印のファイル>
              ゲームのビルドが使う。場面の UiScreen に書いた組で調べ、ビルドの誤りの形で書き出す。
            """,
        """
            Usage: Cge ui check <screen.cgeui or look.cgeuitheme>... [--project <game folder>]
              Applies all given looks to all given screens and checks them. Only names that are in none of the screens are errors, so pass screens that share a look together.
              With --project it also checks that image, sound and font files exist under Assets/ and that the characters used are in the fonts.
              The result is JSON. Exits with 0 if there are no errors, 1 if there are, 2 for bad arguments.
            Cge ui explain <screen.cgeui> <look.cgeuitheme> <component name> <value path> [--state <state,...>] [--project <game folder>]
              Lists which line of which file a value came from, in the order applied. Overridden values are shown too. Value paths are color, label.color, decor.name.points and so on.
              States are open, hover, selected, pressed, disabled, closed, on and low. The result is JSON.
            Cge ui build <list file> <stamp file>
              Used by the game build. Checks the pairs written in the scene's UiScreen and writes them out as build errors.
            """,
        """
            Uso: Cge ui check <pantalla.cgeui o apariencia.cgeuitheme>... [--project <carpeta del juego>]
              Aplica todas las apariencias dadas a todas las pantallas y las revisa. Solo son errores los nombres que no están en ninguna pantalla, así que pase juntas las pantallas que comparten apariencia.
              Con --project comprueba además que existan en Assets/ los archivos de imagen, sonido y fuente, y que las fuentes tengan los caracteres usados.
              El resultado es JSON. Termina con 0 si no hay errores, 1 si los hay y 2 si los argumentos son erróneos.
            Cge ui explain <pantalla.cgeui> <apariencia.cgeuitheme> <nombre del componente> <ruta del valor> [--state <estado,...>] [--project <carpeta del juego>]
              Enumera de qué línea de qué archivo procede un valor, en el orden de aplicación. También muestra los valores sustituidos. Rutas de valor: color, label.color, decor.nombre.points, etc.
              Los estados son open, hover, selected, pressed, disabled, closed, on y low. El resultado es JSON.
            Cge ui build <archivo de lista> <archivo de marca>
              Lo usa la compilación del juego. Revisa los pares escritos en el UiScreen de la escena y los escribe como errores de compilación.
            """,
        """
            用法: Cge ui check <界面.cgeui 或 外观.cgeuitheme>... [--project <游戏文件夹>]
              将传入的外观应用到传入的全部界面并检查。只有任何界面中都没有的名称才算错误，因此使用同一外观的界面请一起传入。
              加上 --project 时，还会检查 Assets/ 中的图片、声音、字体文件是否存在，以及所用字符是否在字体中。
              结果为 JSON。无错误返回 0，有错误返回 1，参数错误返回 2。
            Cge ui explain <界面.cgeui> <外观.cgeuitheme> <组件名称> <值路径> [--state <状态,...>] [--project <游戏文件夹>]
              按叠加顺序列出值来自哪个文件的第几行，被覆盖的值也会列出。值路径如 color、label.color、decor.名称.points 等。
              状态有 open、hover、selected、pressed、disabled、closed、on、low。结果为 JSON。
            Cge ui build <列表文件> <标记文件>
              供游戏构建使用。按场景中 UiScreen 写的组合检查，并按构建错误的格式输出。
            """,
        """
            사용법: Cge ui check <화면.cgeui 또는 모양.cgeuitheme>... [--project <게임 폴더>]
              넘긴 모양을 넘긴 화면 전부에 적용해 검사합니다. 어느 화면에도 없는 이름만 오류로 하므로, 같은 모양을 쓰는 화면은 함께 넘기세요.
              --project를 붙이면 Assets/의 그림·소리·글꼴 파일이 있는지, 사용하는 글자가 글꼴에 있는지도 검사합니다.
              결과는 JSON입니다. 오류가 없으면 0, 있으면 1, 인수 오류는 2로 끝납니다.
            Cge ui explain <화면.cgeui> <모양.cgeuitheme> <컴포넌트 이름> <값 경로> [--state <상태,...>] [--project <게임 폴더>]
              값이 어느 파일의 몇 번째 줄에서 왔는지 겹치는 순서대로 나열합니다. 덮인 값도 출력합니다. 값 경로는 color, label.color, decor.이름.points 등입니다.
              상태는 open, hover, selected, pressed, disabled, closed, on, low입니다. 결과는 JSON입니다.
            Cge ui build <목록 파일> <표시 파일>
              게임 빌드가 사용합니다. 씬의 UiScreen에 쓴 조합으로 검사해 빌드 오류 형식으로 출력합니다.
            """);
    private static readonly JsonWriterOptions Format=new(){Indented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,NewLine="\n"};

    /// <returns>誤りが無ければ 0、あれば 1、引数の誤りは 2。</returns>
    internal static int Run(string[]Arguments,TextWriter Output,TextWriter Error){
        if(Arguments is ["build",var List,var Stamp]&&File.Exists(List)){return UiBuildCheck.Run(List,Stamp,Output);}
        if(Arguments is ["explain",..]){return Explain(Arguments,Output,Error);}
        string?Project=null;
        var Files=new List<string>();
        var Wrong="";
        if(Arguments.Length==0||Arguments[0]!="check"){Wrong=T("check か、build、一覧のファイル、印のファイルの順に書く。","Write check, or build, the list file and the stamp file, in that order.","Escriba check, o bien build, el archivo de lista y el archivo de marca, en ese orden.","请写 check，或按 build、列表文件、标记文件的顺序书写。","check 또는 build, 목록 파일, 표시 파일 순서로 쓰세요.");}
        for(var Index=1;Index<Arguments.Length&&Wrong.Length==0;Index++){
            if(Arguments[Index]=="--project"){
                Index++;
                if(Index<Arguments.Length&&Directory.Exists(Arguments[Index])){Project=Arguments[Index];}
                else{Wrong=T("--project の後に、ゲームのフォルダーを書く。","Write the game folder after --project.","Escriba la carpeta del juego después de --project.","请在 --project 后写游戏文件夹。","--project 뒤에 게임 폴더를 쓰세요.");}
            }else if(Path.GetExtension(Arguments[Index]) is UiScreenDocument.Extension or UiLook.Extension){
                Files.Add(Arguments[Index]);
            }else{
                Wrong=T($"分からない引数「{Arguments[Index]}」。",$"Unknown argument \"{Arguments[Index]}\".",$"Argumento desconocido «{Arguments[Index]}».",$"无法识别的参数“{Arguments[Index]}”。",$"알 수 없는 인수 \"{Arguments[Index]}\".");
            }
        }
        if(Wrong.Length==0&&Files.Count==0){Wrong=T("調べるファイルが無い。","There are no files to check.","No hay archivos que revisar.","没有要检查的文件。","검사할 파일이 없습니다.");}
        if(Wrong.Length>0){
            Error.WriteLine(Wrong);
            Error.WriteLine(Usage);
            return 2;
        }
        return Check(Files,Project,Output);
    }

    private static int Explain(string[]Arguments,TextWriter Output,TextWriter Error){
        int Refuse(string What){
            Error.WriteLine(What);
            Error.WriteLine(Usage);
            return 2;
        }
        string?Project=null;
        var Active=UiStates.None;
        var Words=new List<string>();
        for(var Index=1;Index<Arguments.Length;Index++){
            if(Arguments[Index]=="--project"){
                if(++Index>=Arguments.Length||!Directory.Exists(Arguments[Index])){return Refuse(T("--project の後に、ゲームのフォルダーを書く。","Write the game folder after --project.","Escriba la carpeta del juego después de --project.","请在 --project 后写游戏文件夹。","--project 뒤에 게임 폴더를 쓰세요."));}
                Project=Arguments[Index];
            }else if(Arguments[Index]=="--state"){
                if(++Index>=Arguments.Length){return Refuse(T("--state の後に、状態を書く。","Write a state after --state.","Escriba un estado después de --state.","请在 --state 后写状态。","--state 뒤에 상태를 쓰세요."));}
                foreach(var Name in Arguments[Index].Split(',')){
                    if(!Enum.TryParse<UiStates>(Name,true,out var State)){return Refuse(T($"知らない状態「{Name}」。",$"Unknown state \"{Name}\".",$"Estado desconocido «{Name}».",$"未知的状态“{Name}”。",$"알 수 없는 상태 \"{Name}\"."));}
                    Active|=State;
                }
            }else{
                Words.Add(Arguments[Index]);
            }
        }
        if(Words is not [var ScreenFile,var LookFile,var PartName,var Path_]){return Refuse(T("画面、見た目、部品の名前、値の道の順に書く。","Write the screen, the look, the component name and the value path, in that order.","Escriba la pantalla, la apariencia, el nombre del componente y la ruta del valor, en ese orden.","请按界面、外观、组件名称、值路径的顺序书写。","화면, 모양, 컴포넌트 이름, 값 경로 순서로 쓰세요."));}
        var Problems=new UiProblems();
        UiScreenDocument?Screen=null;
        UiLook?Look=null;
        if(ReadFile(ScreenFile) is {}ScreenBytes){Screen=UiScreenDocument.Read(ScreenBytes,ScreenFile,Problems);}
        if(ReadFile(LookFile) is {}LookBytes){Look=UiLook.Read(LookBytes,LookFile,Base=>ReadFile(Path.Combine(Project??ProjectOf(LookFile),Base)),Problems);}
        if(Screen is null||Look is null){return Refuse(T("画面か見た目のファイルを読めない。先に ui check で調べる。","Cannot read the screen or look file. Check it first with ui check.","No se puede leer el archivo de pantalla o de apariencia. Revíselo antes con ui check.","无法读取界面或外观文件。请先用 ui check 检查。","화면 또는 모양 파일을 읽을 수 없습니다. 먼저 ui check로 검사하세요."));}
        if(Screen.Find(PartName) is not {}Part){return Refuse(T($"画面に、部品「{PartName}」が無い。",$"The screen has no component \"{PartName}\".",$"La pantalla no tiene el componente «{PartName}».",$"界面中没有组件“{PartName}”。",$"화면에 \"{PartName}\" 컴포넌트가 없습니다."));}
        var Listed=Look.Explain(UiLookTarget.Of(Part),Active,Path_);
        using var Buffer=new MemoryStream();
        using(var Json=new Utf8JsonWriter(Buffer,Format)){
            Json.WriteStartObject();
            Json.WriteBoolean("ok",true);
            Json.WriteString("command","ui explain");
            Json.WriteString("part",PartName);
            Json.WriteString("path",Path_);
            Json.WriteStartArray("values");
            foreach(var Item in Listed){
                Json.WriteStartObject();
                Json.WriteString("step",Item.Step);
                Json.WriteString("key",Item.Key);
                Json.WriteString("file",Item.Location.FilePath);
                Json.WriteNumber("line",Item.Location.Line);
                Json.WriteString("value",Item.Value);
                Json.WriteBoolean("wins",Item.Wins);
                Json.WriteEndObject();
            }
            Json.WriteEndArray();
            Json.WriteEndObject();
        }
        Output.WriteLine(System.Text.Encoding.UTF8.GetString(Buffer.ToArray()));
        return 0;
    }

    private static int Check(List<string>Files,string?Project,TextWriter Output){
        var Problems=new UiProblems();
        var Screens=new List<UiScreenDocument>();
        var Looks=new List<UiLook>();
        var AllRead=true;
        foreach(var File in Files.Distinct()){
            if(ReadFile(File) is not {}Bytes){
                Problems.Error(UiProblemKind.MissingFile,new(File,1,1),T($"ファイル \"{File}\" を読めない。",$"Cannot read file \"{File}\".",$"No se puede leer el archivo \"{File}\".",$"无法读取文件 \"{File}\"。",$"파일 \"{File}\"을(를) 읽을 수 없습니다."),T("道と、読む権限を確かめる。","Check the path and the read permission.","Compruebe la ruta y el permiso de lectura.","请确认路径和读取权限。","경로와 읽기 권한을 확인하세요."));
                AllRead=false;
            }else if(Path.GetExtension(File)==UiScreenDocument.Extension){
                if(UiScreenDocument.Read(Bytes,File,Problems) is {}Screen){Screens.Add(Screen);}
                else{AllRead=false;}
            }else if(UiLook.Read(Bytes,File,Base=>ReadFile(Path.Combine(Project??ProjectOf(File),Base)),Problems) is {}Look){
                Looks.Add(Look);
            }
        }
        var NotChecked=new List<string>{T("型、項目、イベントの名前が C# にあるか（ゲームのビルドが調べる）","Whether type, member and event names exist in C# (checked by the game build)","Si existen en C# los nombres de tipos, miembros y eventos (lo comprueba la compilación del juego)","类型、项目、事件的名称是否存在于 C#（由游戏构建检查）","형식·항목·이벤트 이름이 C#에 있는지(게임 빌드가 검사)"),T("言葉の表（@ で始まる字）と、ゲーム中に決まる字","String tables (text starting with @) and text decided during play","Tablas de textos (texto que empieza por @) y texto que se decide durante el juego","文字表（以 @ 开头的文字）以及游戏中决定的文字","문구 표(@로 시작하는 글자)와 게임 중에 정해지는 글자")};
        IUiAssets?Assets=null;
        if(Project is not null){Assets=new UiFolderAssets(Path=>System.IO.Path.Combine(Project,Path));}
        else{NotChecked.Add(T("絵、音、字体のファイルがあるかと、使う字が字体にあるか（--project を付けると調べる）","Whether image, sound and font files exist, and whether the characters used are in the fonts (checked with --project)","Si existen los archivos de imagen, sonido y fuente, y si los caracteres usados están en las fuentes (se comprueba con --project)","图片、声音、字体文件是否存在，以及所用字符是否在字体中（加 --project 才检查）","그림·소리·글꼴 파일이 있는지, 사용하는 글자가 글꼴에 있는지(--project를 붙이면 검사)"));}
        // 読めない画面があると、その画面にある名前まで「無い」と言ってしまう。
        var Paired=Screens;
        if(!AllRead){Paired=[];}
        if(Looks.Count==0||Paired.Count==0){NotChecked.Add(T("画面と見た目の組（両方が読めた時だけ調べる）","Screen and look pairs (checked only when both could be read)","Pares de pantalla y apariencia (solo si se pudieron leer ambos)","界面与外观的组合（仅当两者都能读取时检查）","화면과 모양의 조합(둘 다 읽을 수 있을 때만 검사)"));}
        foreach(var Look in Looks){UiLookCheck.Check(Look,Paired,Assets,Problems);}
        Write(Problems,Screens.Count,Looks.Count,Looks.Count*Paired.Count,NotChecked,Output);
        if(Problems.HasErrors){return 1;}
        return 0;
    }

    internal static ReadOnlyMemory<byte>?ReadFile(string File){
        try{return System.IO.File.ReadAllBytes(File);}
        catch(Exception Failure) when(Failure is IOException or UnauthorizedAccessException){return null;}
    }
    /// <summary>ファイルの道の中の <c>Assets</c> を入れているフォルダー。無ければ、ファイルと同じフォルダー。</summary>
    private static string ProjectOf(string File){
        var Folder=new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(File))!);
        for(var Now=Folder;Now is not null;Now=Now.Parent){
            if(Now is {Name:"Assets",Parent:{}Project}){return Project.FullName;}
        }
        return Folder.FullName;
    }

    private static void Write(UiProblems Problems,int Screens,int Looks,int Pairs,List<string>NotChecked,TextWriter Output){
        using var Buffer=new MemoryStream();
        using(var Json=new Utf8JsonWriter(Buffer,Format)){
            Json.WriteStartObject();
            Json.WriteBoolean("ok",!Problems.HasErrors);
            Json.WriteString("command","ui check");
            Json.WriteNumber("screens",Screens);
            Json.WriteNumber("looks",Looks);
            Json.WriteNumber("pairs",Pairs);
            Json.WriteStartArray("problems");
            foreach(var Problem in Problems.Items){
                Json.WriteStartObject();
                Json.WriteString("severity",Problem.Severity.ToString());
                Json.WriteString("kind",Problem.Kind.ToString());
                Json.WriteString("file",Problem.Location.FilePath);
                Json.WriteNumber("line",Problem.Location.Line);
                Json.WriteNumber("column",Problem.Location.Column);
                Json.WriteString("message",Problem.Message);
                Json.WriteString("fix",Problem.Fix);
                Json.WriteEndObject();
            }
            Json.WriteEndArray();
            Json.WriteStartArray("notChecked");
            foreach(var Item in NotChecked){Json.WriteStringValue(Item);}
            Json.WriteEndArray();
            Json.WriteEndObject();
        }
        Output.WriteLine(System.Text.Encoding.UTF8.GetString(Buffer.ToArray()));
    }
}
