using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AIGameEngine.Authoring;

/// <summary>整理で変えたのに、ゲームの試験で全分岐の通過を確認できなかった行。Side は after（整理の後の行）か before（整理で消した行）。</summary>
public sealed record UntestedLines(string Path,int Line,int LastLine,string Side,string Text);
/// <param name="Measured">試験が通った行を、整理の前後とも記録できたか。false なら Untested は空で、通っていない行があるかは分からない。</param>
public sealed record RefactorCoverage(bool Measured,UntestedLines[] Untested,int Omitted);

/// <summary>1 ファイルの、試験が通った行と、動く行なのに通らなかった行。</summary>
internal sealed record 通った行(int[] Hit,int[] Missed,int[]? Branches=null);

internal static class 整理の範囲{
    /// <summary>行の並びを比べる表の大きさの上限。超えるほど大きく変わったファイルは、間の行をすべて変えた行とみなす。</summary>
    private const long 表の上限=25_000_000;
    private const int 文字数=120;

    /// <param name="Keys">空白とコメントを除いた、行ごとのコード。コードのない行は空。</param>
    /// <param name="Runs">文や初期値など、動く部分のある行。先頭の行を 1 とする。</param>
    private sealed record コード(string[] Texts,string[] Keys,HashSet<int> Runs);

    /// <summary>dotnet test が残した記録から、ゲームのフォルダーの中のファイルだけを読む。一つもなければ null。</summary>
    internal static Dictionary<string,通った行>? 読む(string Root,IEnumerable<string> Files){
        var Found=new Dictionary<string,Dictionary<int,状態>>();
        foreach(var Item in Files.SelectMany(PathName=>XDocument.Load(PathName).Descendants("class"))){
            var Relative=Path.GetRelativePath(Root,(string)Item.Attribute("filename")!).Replace('\\','/');
            if(Relative.StartsWith("../",StringComparison.Ordinal)||Path.IsPathRooted(Relative)){continue;}
            if(!Found.TryGetValue(Relative,out var Lines)){Found[Relative]=Lines=[];}
            foreach(var Line in Item.Descendants("line")){
                var Number=(int)Line.Attribute("number")!;
                var Result=判定(Line);
                if(!Lines.TryGetValue(Number,out var Previous)||Result>Previous){Lines[Number]=Result;}
            }
        }
        if(Found.Count==0){return null;}
        return Found.ToDictionary(Item=>Item.Key,Item=>まとめる(Item.Value));
    }

    // 分岐の記録を単純な行ヒットより優先する。部分記録同士から通った経路の重複は判定できない。
    private enum 状態{未実行,実行,一部,全分岐}

    private static 状態 判定(XElement Line){
        var Hit=(long)Line.Attribute("hits")!>0;
        var Coverage=(string?)Line.Attribute("condition-coverage");
        if(Coverage==null&&(bool?)Line.Attribute("branch")!=true){
            if(Hit){return 状態.実行;}
            return 状態.未実行;
        }
        if(!Hit||Coverage==null){return 状態.一部;}
        var Start=Coverage.IndexOf('(');
        if(Start<0||!Coverage.EndsWith(')')){return 状態.一部;}
        var Counts=Coverage[(Start+1)..^1].Split('/');
        if(Counts.Length==2&&int.TryParse(Counts[0],out var Seen)&&int.TryParse(Counts[1],out var Total)&&Seen>0&&Seen==Total){return 状態.全分岐;}
        return 状態.一部;
    }

    internal static Dictionary<string,通った行> 合わせる(IEnumerable<Dictionary<string,通った行>> Tests)=>Tests.SelectMany(Item=>Item).GroupBy(Item=>Item.Key).ToDictionary(Group=>Group.Key,Group=>{
        var Hit=new HashSet<int>();
        var All=new HashSet<int>();
        var Branches=new HashSet<int>();
        var Complete=new HashSet<int>();
        foreach(var (_,Lines) in Group){
            Hit.UnionWith(Lines.Hit);
            All.UnionWith(Lines.Missed);
            All.UnionWith(Lines.Hit);
            Branches.UnionWith(Lines.Branches??[]);
            Complete.UnionWith(Lines.Hit.Intersect(Lines.Branches??[]));
        }
        Hit.ExceptWith(Branches);
        Hit.UnionWith(Complete);
        return new 通った行([..Hit.Order()],[..All.Except(Hit).Order()],[..Branches.Order()]);
    });

    private static 通った行 まとめる(Dictionary<int,状態> Lines)=>
        new([..Lines.Where(Item=>Item.Value is 状態.実行 or 状態.全分岐).Select(Item=>Item.Key).Order()],
            [..Lines.Where(Item=>Item.Value is 状態.未実行 or 状態.一部).Select(Item=>Item.Key).Order()],
            [..Lines.Where(Item=>Item.Value>=状態.一部).Select(Item=>Item.Key).Order()]);

    internal static UntestedLines[] 調べる(IReadOnlyDictionary<string,string> Before,IReadOnlyDictionary<string,string> After,
        IReadOnlyDictionary<string,通った行> OldLines,IReadOnlyDictionary<string,通った行> NewLines){
        var Found=new List<UntestedLines>();
        foreach(var Name in Before.Keys.Union(After.Keys).Order(StringComparer.Ordinal)){
            var (Was,Now)=(Before.GetValueOrDefault(Name,""),After.GetValueOrDefault(Name,""));
            if(Was==Now){continue;}
            var (Old,New)=(分ける(Was),分ける(Now));
            foreach(var (Removed,Added) in 違うところ(Old.Keys,New.Keys)){
                var Untested=通っていない(Added,New,NewLines.GetValueOrDefault(Name));
                var Side="after";
                var Code=New;
                if(Untested.Length==0){
                    //書き換えた行は整理の後の行で示す。消しただけの行と、試験が通るようになった行は、前の行で示す
                    Untested=通っていない(Removed,Old,OldLines.GetValueOrDefault(Name));
                    Side="before";
                    Code=Old;
                }
                for(var At=0;At<Untested.Length;){
                    var First=At++;
                    while(At<Untested.Length&&Untested[At]==Untested[At-1]+1){At++;}
                    var Text=Code.Texts[Untested[First]-1].Trim();
                    if(Text.Length>文字数){Text=Text[..文字数]+"…";}
                    Found.Add(new(Name,Untested[First],Untested[At-1],Side,Text));
                }
            }
        }
        return [..Found];
    }

    private static int[] 通っていない(int[] Changed,コード Code,通った行? Lines){
        var Missed=Code.Runs;
        if(Lines!=null){Missed=[..Lines.Missed];}
        //括弧だけの行は、中の行で示す
        return [..Changed.Where(Line=>Missed.Contains(Line)&&Code.Keys[Line-1].Any(char.IsLetterOrDigit))];
    }

    private static コード 分ける(string Text){
        var Tree=CSharpSyntaxTree.ParseText(Text,標準ルール.読み方);
        var Lines=Tree.GetText().Lines;
        var Keys=new string[Lines.Count];
        Array.Fill(Keys,"");
        foreach(var Token in Tree.GetRoot().DescendantTokens()){
            var Span=Token.Span;
            //生文字列のように行をまたぐ語は、行ごとに分ける
            for(var At=Lines.IndexOf(Span.Start);At<Lines.Count&&Lines[At].Start<Span.End;At++){
                if(Lines[At].Span.Intersection(Span) is {} Part){Keys[At]+=Tree.GetText().ToString(Part)+" ";}
            }
        }
        var Runs=new HashSet<int>();
        foreach(var Node in Tree.GetRoot().DescendantNodes()){
            if(Node is not (StatementSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax or ConstructorInitializerSyntax)||Node is BlockSyntax or LocalFunctionStatementSyntax){continue;}
            for(var At=Lines.IndexOf(Node.SpanStart);At<=Lines.IndexOf(Node.Span.End);At++){Runs.Add(At+1);}
        }
        return new([..Lines.Select(Line=>Line.ToString())],Keys,Runs);
    }

    /// <summary>変わっていない行に挟まれた、消した行と足した行の組。コードのない行は飛ばす。</summary>
    private static IEnumerable<(int[] Removed,int[] Added)> 違うところ(string[] Old,string[] New){
        var A=Enumerable.Range(1,Old.Length).Where(Line=>Old[Line-1]!="").ToArray();
        var B=Enumerable.Range(1,New.Length).Where(Line=>New[Line-1]!="").ToArray();
        bool Same(int X,int Y)=>Old[A[X]-1]==New[B[Y]-1];
        var Head=0;
        while(Head<A.Length&&Head<B.Length&&Same(Head,Head)){Head++;}
        var (EndA,EndB)=(A.Length,B.Length);
        while(EndA>Head&&EndB>Head&&Same(EndA-1,EndB-1)){EndA--;EndB--;}
        var (Height,Width)=(EndA-Head,EndB-Head);
        if((long)Height*Width>表の上限){
            yield return (A[Head..EndA],B[Head..EndB]);
            yield break;
        }
        //残りの行どうしで、そろえられる行の最も多い数
        var Longest=new int[Height+1,Width+1];
        for(var X=Height-1;X>=0;X--){
            for(var Y=Width-1;Y>=0;Y--){
                if(Same(Head+X,Head+Y)){Longest[X,Y]=Longest[X+1,Y+1]+1;}
                else{Longest[X,Y]=Math.Max(Longest[X+1,Y],Longest[X,Y+1]);}
            }
        }
        for(int X=0,Y=0;X<Height||Y<Width;){
            var (StartX,StartY)=(X,Y);
            while((X<Height||Y<Width)&&!(X<Height&&Y<Width&&Same(Head+X,Head+Y))){
                if(Y==Width||X<Height&&Longest[X+1,Y]>=Longest[X,Y+1]){X++;}else{Y++;}
            }
            if(X>StartX||Y>StartY){yield return (A[(Head+StartX)..(Head+X)],B[(Head+StartY)..(Head+Y)]);}
            while(X<Height&&Y<Width&&Same(Head+X,Head+Y)){X++;Y++;}
        }
    }
}
