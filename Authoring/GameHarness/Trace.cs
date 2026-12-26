using System.Security.Cryptography;
using System.Text;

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
                    Problems.Add(new(Doc.Path,Item.Line,"上位には企画書を書いてください。C# とシーンは実装に書きます。 "+Item.Path));
                    continue;
                }
                比べる(Doc,"upper",Item,Current(Item.Path),"上位が変わりました。この文書への影響を調べてください。");
            }
            foreach(var Item in Doc.Implementation){
                if(GameWorkspace.IsPlanning(Item.Path)){
                    Problems.Add(new(Doc.Path,Item.Line,"実装には C# かシーンを書いてください。企画書は上位に書きます。 "+Item.Path));
                    continue;
                }
                比べる(Doc,"implementation",Item,Current(Item.Path),"実装が変わりました。この文書と合っているかを調べてください。");
            }
            // 実装の版だけでは、文書の側が先に変わったことが分からない。
            if(Doc.Implementation.Count>0){
                比べる(Doc,"body",Doc.Body,Doc.Version,"この文書の本文が変わりました。実装への影響を調べてください。");
            }
        }
        var Used=Documents.Values.SelectMany(Doc=>Doc.Upper).Select(Item=>Item.Path).ToHashSet(StringComparer.Ordinal);
        var Isolated=Documents.Values.Where(Doc=>Doc.Upper.Count==0&&Doc.Implementation.Count==0&&!Used.Contains(Doc.Path)).Select(Doc=>Doc.Path).ToArray();
        return new(Mismatches.Count==0&&Cycles.Length==0&&Problems.Count==0,Mismatches.ToArray(),Cycles,
            Problems.OrderBy(Item=>Item.Path,StringComparer.Ordinal).ThenBy(Item=>Item.Line).ToArray(),Isolated,
            Versions.Select(Item=>new TraceVersion(Item.Key,Item.Value)).ToArray());

        void 比べる(文書 Doc,string Relation,参照 Item,string? Now,string Changed){
            if(Now==null){
                Mismatches.Add(new(Doc.Path,Item.Line,Relation,Item.Path,"missing",Item.Version,null,"参照先がありません。企画書、C#、Scenes の JSON のどれかを、ゲームのフォルダーからの場所で書いてください。"));
            }else if(Item.Version==null){
                Mismatches.Add(new(Doc.Path,Item.Line,Relation,Item.Path,"unrecorded",null,Now,"合わせたときの版がありません。内容が合っていることを確かめてから current の版を書いてください。"));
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
            if(End<0){Report(1,"先頭の欄を閉じる --- がありません。");}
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
                if(Colon<1){Key=null;Rest.Add(Line);Report(Number,"「名前: 値」の形で書いてください。 "+Line);continue;}
                Key=Line[..Colon].Trim();
                var Value=Line[(Colon+1)..].Trim();
                if(!Keys.Add(Key)){Report(Number,"同じ欄が 2 つあります。 "+Key);}
                if(Key==本文){
                    if(Value.Length>0){Body=new(Doc.Path,版を読む(Value,Number),Number);}
                    else{Body=new(Doc.Path,null,Number);}
                }else if(Key is 上位 or 実装){
                    if(Value.Length>0){Report(Number,"関係は、次の行から「  - 場所 @ 版」の形で 1 件ずつ書いてください。");}
                }else{
                    Rest.Add(Line);
                }
            }else if(!Related){
                Rest.Add(Line);
                if(Key==null){Report(Number,"どの欄の値か分かりません。 "+Line.Trim());}
            }else if(Key==本文||Line.TrimStart()[0]!='-'){
                Report(Number,"関係は「  - 場所 @ 版」の形で書いてください。 "+Line.Trim());
            }else{
                var Item=Line.TrimStart()[1..].Trim();
                var At=Item.LastIndexOf(" @ ",StringComparison.Ordinal);
                string? Written=null;
                if(At>=0){Written=Item[(At+3)..].Trim();Item=Item[..At];}
                var PathName=Item.Trim().Replace('\\','/');
                var Items=Implementation;
                if(Key==上位){Items=Upper;}
                if(PathName.Length==0||Items.Any(Known=>Known.Path==PathName)){
                    Report(Number,"場所がないか、同じ場所が 2 回書かれています。 "+PathName);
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
            Report(Line,$"版には、trace が返す {版の長さ} 桁の値を書いてください。context の revision とは別のものです。 "+Value);
            return null;
        }
    }

    // git の改行の変換や BOM の有無だけで、古くなったと扱わない。
    private static string 改行をそろえる(string Text)=>Text.TrimStart('\uFEFF').ReplaceLineEndings("\n");
    private static string 版(string Text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text)))[..版の長さ];
}
