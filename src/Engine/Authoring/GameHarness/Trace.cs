using System.Security.Cryptography;
using System.Text;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>合わせ直しが要る関係。Relation は upper、implementation、body、State は stale、unrecorded、missing。</summary>
public sealed record TraceMismatch(string Path,int Line,string Relation,string Target,string State,string? Recorded,string? Current,string Message);
public sealed record TraceProblem(string Path,int Line,string Message);
public sealed record TraceVersion(string Path,string Version);
public sealed record TraceResult(bool Consistent,TraceMismatch[] Mismatches,string[][] Cycles,TraceProblem[] Problems,string[] Isolated,TraceVersion[] Versions);

internal static class 追跡{
    private const int 版の長さ=12;
    private const string 上位="上位",実装="実装",本文="本文";
    private sealed record 参照(string Path,string? Version,int Line);
    private sealed record 文書(string Path,string Version,List<参照> Upper,List<参照> Implementation,参照 Body);

    internal static TraceResult 実行(GameWorkspace Workspace,string Game){
        var Files=Workspace.Inspect(Game).Files.ToHashSet(StringComparer.Ordinal);
        var Problems=new List<TraceProblem>();
        var Documents=Files.Where(GameWorkspace.IsPlanning).Order(StringComparer.Ordinal).Select(PathName=>読む(Workspace.Read(Game,PathName),Problems))
            .ToDictionary(Doc=>Doc.Path,StringComparer.Ordinal);
        var Versions=new SortedDictionary<string,string>(Documents.ToDictionary(Item=>Item.Key,Item=>Item.Value.Version),StringComparer.Ordinal);
        string? Current(string PathName){
            if(!Versions.TryGetValue(PathName,out var Version)&&Files.Contains(PathName)){
                Versions[PathName]=Version=版(改行をそろえる(Workspace.Read(Game,PathName).Text));
            }
            return Version;
        }
        var Mismatches=new List<TraceMismatch>();
        var (Order,Cycles)=並べる(Documents);
        foreach(var Doc in Order){
            foreach(var Item in Doc.Upper){
                if(Files.Contains(Item.Path)&&!Documents.ContainsKey(Item.Path)){
                    Problems.Add(new(Doc.Path,Item.Line,T("上位には企画書を書いてください。C# とシーンは実装に書きます。 ","Write the design document as the upper level. C# and scenes go in the implementation. ","En el nivel superior escriba el documento de diseño. C# y escenas van en la implementación. ","上位请填写企划书。C# 和场景写在实现中。","상위에는 기획서를 쓰세요. C#과 씬은 구현에 씁니다. ")+Item.Path));
                    continue;
                }
                比べる(Doc,"upper",Item,Current(Item.Path),T("上位が変わりました。この文書への影響を調べてください。","The upper document changed. Check its effect on this document.","El documento superior cambió. Revise su efecto en este documento.","上位已改变。请检查对本文档的影响。","상위가 바뀌었습니다. 이 문서에 미치는 영향을 확인하세요."));
            }
            foreach(var Item in Doc.Implementation){
                if(GameWorkspace.IsPlanning(Item.Path)){
                    Problems.Add(new(Doc.Path,Item.Line,T("実装には C# かシーンを書いてください。企画書は上位に書きます。 ","Write C# or scenes in the implementation. Design documents go in the upper level. ","En la implementación escriba C# o escenas. Los documentos de diseño van en el nivel superior. ","实现中请填写 C# 或场景。企划书写在上位。","구현에는 C#이나 씬을 쓰세요. 기획서는 상위에 씁니다. ")+Item.Path));
                    continue;
                }
                比べる(Doc,"implementation",Item,Current(Item.Path),T("実装が変わりました。この文書と合っているかを調べてください。","The implementation changed. Check that it matches this document.","La implementación cambió. Compruebe que coincide con este documento.","实现已改变。请检查是否与本文档一致。","구현이 바뀌었습니다. 이 문서와 맞는지 확인하세요."));
            }
            // 実装の版だけでは、文書の側が先に変わったことが分からない。
            if(Doc.Implementation.Count>0){
                比べる(Doc,"body",Doc.Body,Doc.Version,T("この文書の本文が変わりました。実装への影響を調べてください。","The body of this document changed. Check its effect on the implementation.","El texto de este documento cambió. Revise su efecto en la implementación.","本文档正文已改变。请检查对实现的影响。","이 문서의 본문이 바뀌었습니다. 구현에 미치는 영향을 확인하세요."));
            }
        }
        var Used=Documents.Values.SelectMany(Doc=>Doc.Upper).Select(Item=>Item.Path).ToHashSet(StringComparer.Ordinal);
        var Isolated=Documents.Values.Where(Doc=>Doc.Upper.Count==0&&Doc.Implementation.Count==0&&!Used.Contains(Doc.Path)).Select(Doc=>Doc.Path).ToArray();
        return new(Mismatches.Count==0&&Cycles.Length==0&&Problems.Count==0,Mismatches.ToArray(),Cycles,
            Problems.OrderBy(Item=>Item.Path,StringComparer.Ordinal).ThenBy(Item=>Item.Line).ToArray(),Isolated,
            Versions.Select(Item=>new TraceVersion(Item.Key,Item.Value)).ToArray());

        void 比べる(文書 Doc,string Relation,参照 Item,string? Now,string Changed){
            if(Now==null){
                Mismatches.Add(new(Doc.Path,Item.Line,Relation,Item.Path,"missing",Item.Version,null,T("参照先がありません。企画書、C#、Scenes の JSON のどれかを、ゲームのフォルダーからの場所で書いてください。","The referenced item is missing. Give a design document, C# or Scenes JSON as a path relative to the game folder.","Falta la referencia. Indique un documento de diseño, C# o JSON de Scenes con su ruta desde la carpeta del juego.","找不到引用目标。请以相对游戏文件夹的路径指定企划书、C# 或 Scenes 的 JSON。","참조 대상이 없습니다. 기획서, C#, Scenes의 JSON 중 하나를 게임 폴더 기준 경로로 쓰세요.")));
            }else if(Item.Version==null){
                Mismatches.Add(new(Doc.Path,Item.Line,Relation,Item.Path,"unrecorded",null,Now,T("合わせたときの版がありません。内容が合っていることを確かめてから current の版を書いてください。","There is no agreed version. Confirm the contents match, then write the current version.","No hay versión acordada. Compruebe que el contenido coincide y escriba la versión current.","没有对齐时的版本。确认内容一致后填写 current 的版本。","맞춘 시점의 버전이 없습니다. 내용이 맞는지 확인한 뒤 current 버전을 쓰세요.")));
            }else if(!Item.Version.Equals(Now,StringComparison.OrdinalIgnoreCase)){
                Mismatches.Add(new(Doc.Path,Item.Line,Relation,Item.Path,"stale",Item.Version,Now,Changed));
            }
        }
    }

    /// <summary>上位を先に並べ、循環を集める。</summary>
    private static (List<文書> Order,string[][] Cycles) 並べる(Dictionary<string,文書> Documents){
        var Order=new List<文書>();
        var Cycles=new List<string[]>();
        var Done=new HashSet<string>(StringComparer.Ordinal);
        var Trail=new List<string>();
        void Visit(文書 Doc){
            if(Done.Contains(Doc.Path)){return;}
            var Start=Trail.IndexOf(Doc.Path);
            if(Start>=0){Cycles.Add([..Trail.Skip(Start)]);return;}
            Trail.Add(Doc.Path);
            foreach(var Item in Doc.Upper){
                if(Documents.TryGetValue(Item.Path,out var Upper)){Visit(Upper);}
            }
            Trail.RemoveAt(Trail.Count-1);
            Done.Add(Doc.Path);
            Order.Add(Doc);
        }
        foreach(var Doc in Documents.Values){Visit(Doc);}
        return (Order,Cycles.ToArray());
    }

    /// <summary>先頭の欄から関係を読む。版は、関係の欄を除いた残りから作る。</summary>
    private static 文書 読む(Document Doc,List<TraceProblem> Problems){
        var Text=改行をそろえる(Doc.Text);
        var Lines=Text.Split('\n');
        var Upper=new List<参照>();
        var Implementation=new List<参照>();
        var Body=new 参照(Doc.Path,null,1);
        var End=-1;
        if(Lines[0].TrimEnd()=="---"){
            End=Array.FindIndex(Lines,1,Line=>Line.TrimEnd()=="---");
            if(End<0){Report(1,T("先頭の欄を閉じる --- がありません。","The closing --- of the front matter is missing.","Falta el --- que cierra el encabezado.","缺少结束开头栏目的 ---。","머리 항목을 닫는 ---가 없습니다."));}
        }
        var Rest=new List<string>();
        var Keys=new HashSet<string>(StringComparer.Ordinal);
        string? Key=null;
        for(var Index=1;Index<End;Index++){
            var Line=Lines[Index].TrimEnd();
            var Number=Index+1;
            if(Line.Length==0){continue;}
            var Colon=Line.AsSpan().IndexOfAny(':','：');
            var Related=Key is 上位 or 実装 or 本文;
            if(Line[0]=='#'){
                Rest.Add(Line);
            }else if(!char.IsWhiteSpace(Line[0])&&Line[0]!='-'){
                if(Colon<1){Key=null;Rest.Add(Line);Report(Number,T("「名前: 値」の形で書いてください。 ","Write it as “name: value”. ","Escríbalo como «nombre: valor». ","请按“名称: 值”的格式书写。","‘이름: 값’ 형식으로 쓰세요. ")+Line);continue;}
                Key=Line[..Colon].Trim();
                var Value=Line[(Colon+1)..].Trim();
                if(!Keys.Add(Key)){Report(Number,T("同じ欄が 2 つあります。 ","The same field appears twice. ","Hay dos campos iguales. ","有两个相同的栏目。","같은 항목이 2개 있습니다. ")+Key);}
                if(Key==本文){
                    if(Value.Length>0){Body=new(Doc.Path,版を読む(Value,Number),Number);}
                    else{Body=new(Doc.Path,null,Number);}
                }else if(Key is 上位 or 実装){
                    if(Value.Length>0){Report(Number,T("関係は、次の行から「  - 場所 @ 版」の形で 1 件ずつ書いてください。","Write each relation on the following lines as “  - path @ version”. ","Escriba cada relación en las líneas siguientes como «  - ruta @ versión». ","关系请从下一行起按“  - 路径 @ 版本”逐条书写。","관계는 다음 줄부터 ‘  - 경로 @ 버전’ 형식으로 하나씩 쓰세요. "));}
                }else{
                    Rest.Add(Line);
                }
            }else if(!Related){
                Rest.Add(Line);
                if(Key==null){Report(Number,T("どの欄の値か分かりません。 ","Cannot tell which field this value belongs to. ","No se sabe a qué campo pertenece el valor. ","无法判断该值属于哪个栏目。","어느 항목의 값인지 알 수 없습니다. ")+Line.Trim());}
            }else if(Key==本文||Line.TrimStart()[0]!='-'){
                Report(Number,T("関係は「  - 場所 @ 版」の形で書いてください。 ","Write relations as “  - path @ version”. ","Escriba las relaciones como «  - ruta @ versión». ","关系请按“  - 路径 @ 版本”书写。","관계는 ‘  - 경로 @ 버전’ 형식으로 쓰세요. ")+Line.Trim());
            }else{
                var Item=Line.TrimStart()[1..].Trim();
                var At=Item.LastIndexOf(" @ ",StringComparison.Ordinal);
                string? Written=null;
                if(At>=0){Written=Item[(At+3)..].Trim();Item=Item[..At];}
                var PathName=Item.Trim().Replace('\\','/');
                var Items=Implementation;
                if(Key==上位){Items=Upper;}
                if(PathName.Length==0||Items.Any(Known=>Known.Path==PathName)){
                    Report(Number,T("場所がないか、同じ場所が 2 回書かれています。 ","The path is missing or written twice. ","Falta la ruta o está repetida. ","缺少路径，或同一路径写了 2 次。","경로가 없거나 같은 경로가 2번 쓰였습니다. ")+PathName);
                    continue;
                }
                string? Recorded=null;
                if(Written!=null){Recorded=版を読む(Written,Number);}
                Items.Add(new(PathName,Recorded,Number));
            }
        }
        var Content=string.Join('\n',Lines.Skip(End+1)).TrimStart('\n');
        if(Rest.Count>0){Content="---\n"+string.Join('\n',Rest)+"\n---\n"+Content;}
        return new(Doc.Path,版(Content),Upper,Implementation,Body);

        void Report(int Line,string Message)=>Problems.Add(new(Doc.Path,Line,Message));
        string? 版を読む(string Value,int Line){
            if(Value.Length==版の長さ&&Value.All(char.IsAsciiHexDigit)){return Value;}
            Report(Line,T($"版には、trace が返す {版の長さ} 桁の値を書いてください。context の revision とは別のものです。 ",$"For the version, write the {版の長さ}-digit value returned by trace. It differs from the context revision. ",$"Como versión, escriba el valor de {版の長さ} dígitos que devuelve trace. Es distinto de la revisión de context. ",$"版本请填写 trace 返回的 {版の長さ} 位值。它与 context 的 revision 不同。",$"버전에는 trace가 돌려주는 {版の長さ}자리 값을 쓰세요. context의 revision과는 다릅니다. ")+Value);
            return null;
        }
    }

    // git の改行の変換や BOM の有無だけで、古くなったと扱わない。
    private static string 改行をそろえる(string Text)=>Text.TrimStart('\uFEFF').ReplaceLineEndings("\n");
    private static string 版(string Text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text)))[..版の長さ];
}
