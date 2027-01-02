using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>名前を変えた結果。場所はゲームのフォルダーからの相対パス。</summary>
/// <param name="Updated">参照を書き換えたファイル。</param>
/// <param name="Mentions">書き換えた後も、古い名前が残っているファイル。名前を組み立てて参照している所かもしれない。</param>
/// <param name="Moved">名前を変えた全部のファイル。編集データと、そこから書き出した物は、まとめて変わる。</param>
public sealed record FileRenamed(string Path,string[] Updated,string[] Mentions,(string From,string To)[] Moved);

public sealed partial class GameWorkspace{
    private const long LargestReferrer=8*1024*1024;

    /// <summary>画面で名前を隠し、名前を変えても保つ、ファイル名の後ろの部分。編集データは「名前.種類.json」なので、種類も含む。</summary>
    internal static string NameSuffix(string FileName){
        if(KindPattern().Match(FileName) is {Success:true,Index:>0} Kind){return Kind.Value;}
        return System.IO.Path.GetExtension(FileName);
    }
    /// <summary>「v2」のような番号は種類とみなさない。</summary>
    [GeneratedRegex(@"\.([a-z]{2,}|a11y)\.json$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]private static partial Regex KindPattern();

    /// <summary>
    /// 一緒に名前を変えるファイル。道具は、編集データと同じ名前で、形や絵を隣へ書き出す。
    /// 片方だけ変えると、続きから編集したときに古い名前の物が書き出される。
    /// </summary>
    private static string[] Companions(string Root,string Folder,string FileName){
        var Stem=FileName[..^NameSuffix(FileName).Length];
        var Same=Directory.EnumerateFiles(System.IO.Path.Combine(Root,Folder))
            .Select(static PathName=>System.IO.Path.GetFileName(PathName))
            .Where(Found=>string.Equals(Found[..^NameSuffix(Found).Length],Stem,StringComparison.OrdinalIgnoreCase)&&CanRenameFile(Folder+Found))
            .ToArray();
        if(!Same.Any(static Found=>NameSuffix(Found) is {} Suffix&&KindPattern().IsMatch(Suffix)&&!Suffix.Equals(".material.json",StringComparison.OrdinalIgnoreCase))){return [];}
        return Same.Where(Found=>!string.Equals(Found,FileName,StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>ゲームの仕組みが名前で探すファイルと、道具が管理する置き場は、名前を変えない。</summary>
    internal static bool CanRenameFile(string Relative){
        var Parts=Relative.Replace('\\','/').Split('/');
        if(Parts.Any(static Part=>Part.Length==0||Part.StartsWith('.'))||Parts[0] is "bin" or "obj" or "Generated"){return false;}
        if(Relative.StartsWith("Assets/Imported/",StringComparison.OrdinalIgnoreCase)){return false;}
        var Name=Parts[^1].ToLowerInvariant();
        return Name is not ("game.json" or "global.json" or "nuget.config" or "logicalprecision.cs")
            &&System.IO.Path.GetExtension(Name) is not (".csproj" or ".slnx" or ".props" or ".targets" or ".meta");
    }

    /// <summary>
    /// ファイルの名前を変える。後ろの部分は保つ。編集データと、同じ名前の書き出した物は、まとめて変える。場所を書いて参照している文字のファイルと、隣の .meta も一緒に直す。
    /// 途中で失敗したら、元に戻す。
    /// </summary>
    public FileRenamed RenameFile(string Name,string Relative,string NewName){
        Relative=Relative.Replace('\\','/');
        if(!CanRenameFile(Relative)){throw new IOException(T("このファイルの名前は変えられません。 ","This file cannot be renamed. ","No se puede cambiar el nombre de este archivo. ","无法更改此文件的名称。","이 파일의 이름은 바꿀 수 없습니다. ")+Relative);}
        var Root=this.Open(Name);
        var Old=Inside(Root,Relative);
        if(!File.Exists(Old)){throw new FileNotFoundException(T("ファイルが見つかりません。","The file was not found.","No se encontró el archivo.","找不到文件。","파일을 찾을 수 없습니다."),Relative);}
        var FileName=System.IO.Path.GetFileName(Relative);
        var Stem=NewName.Trim();
        if(Stem.Length==0||Stem.StartsWith('.')||Stem.EndsWith('.')||Stem.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||ReservedDeviceNamePattern().IsMatch(Stem)){
            throw new ArgumentException(T("名前に使えない文字があります。 \\ / : * ? \" < > | と、先頭や末尾の「.」は使えません。","The name has unusable characters. \\ / : * ? \" < > | and a leading or trailing “.” are not allowed.","El nombre tiene caracteres no válidos. No se admiten \\ / : * ? \" < > | ni «.» al principio o al final.","名称中有不可用字符。不能使用 \\ / : * ? \" < > | 以及开头或结尾的“.”。","이름에 쓸 수 없는 문자가 있습니다. \\ / : * ? \" < > | 와 앞뒤의 ‘.’은 쓸 수 없습니다."));
        }
        var Suffix=NameSuffix(FileName);
        var Folder=Relative[..^FileName.Length];
        var Next=Folder+Stem+Suffix;
        if(Next==Relative){return new(Relative,[],[],[]);}
        var CaseOnly=string.Equals(Next,Relative,StringComparison.OrdinalIgnoreCase);
        var Group=new List<(string From,string To)>{(Relative,Next)};
        Group.AddRange(Companions(Root,Folder,FileName).Select(Found=>(Folder+Found,Folder+Stem+NameSuffix(Found))));
        foreach(var (_,To) in Group){
            var New=Inside(Root,To);
            if(!CaseOnly&&(File.Exists(New)||Directory.Exists(New)||File.Exists(New+".meta"))){throw new IOException(T("同じ名前のファイルがあります。 ","A file with the same name exists. ","Ya existe un archivo con el mismo nombre. ","存在同名文件。","같은 이름의 파일이 있습니다. ")+To[Folder.Length..]);}
        }

        using var Lease=WorkspaceLock.AcquireEditLock(Root);
        var OldStem=FileName[..^Suffix.Length];
        var Forms=Group.SelectMany(static Pair=>new[]{Pair,(From:Escaped(Pair.From),To:Escaped(Pair.To))}).Distinct().ToArray();
        var Edits=new List<(string Path,byte[] Before,byte[] After)>();
        var Updated=new List<string>();
        var Mentions=new List<string>();
        foreach(var PathName in TextFiles(Root)){
            var Before=File.ReadAllBytes(PathName);
            var Marked=Before.AsSpan().StartsWith(Encoding.UTF8.Preamble);
            string Text;
            try{
                Text=new UTF8Encoding(false,true).GetString(Before.AsSpan(Marked?3:0));
            }catch(DecoderFallbackException){continue;}
            var Changed=Text;
            foreach(var (From,To) in Forms){Changed=ReplacePath(Changed,From,To);}
            var Shown=System.IO.Path.GetRelativePath(Root,PathName).Replace('\\','/');
            if(Changed!=Text){
                byte[] After=[..(Marked?Encoding.UTF8.Preamble:[]),..Encoding.UTF8.GetBytes(Changed)];
                Edits.Add((PathName,Before,After));
                Updated.Add(Shown);
            }
            if(OldStem.Length>1&&ContainsWord(Group.Aggregate(Changed,static(Left,Pair)=>Left.Replace(Pair.To,"")),OldStem)){Mentions.Add(Shown);}
        }

        var Moves=new List<(string From,string To)>();
        foreach(var (From,To) in Group){
            var (Left,Right)=(Inside(Root,From),Inside(Root,To));
            Moves.Add((Left,Right));
            if(File.Exists(Left+".meta")){Moves.Add((Left+".meta",Right+".meta"));}
        }
        var Moved=0;
        var Written=0;
        try{
            // 中身を先に直してから動かす。.meta 自身も書き換えの対象になる。
            foreach(var Edit in Edits){
                Replace(Edit.Path,Edit.After);
                Written++;
            }
            foreach(var (From,To) in Moves){
                File.Move(From,To);
                Moved++;
            }
        }catch{
            for(var Index=Moved-1;Index>=0;Index--){File.Move(Moves[Index].To,Moves[Index].From);}
            for(var Index=Written-1;Index>=0;Index--){Replace(Edits[Index].Path,Edits[Index].Before);}
            throw;
        }
        string Renamed(string Path){
            foreach(var (From,To) in Group){
                if(Path==From){return To;}
                if(Path==From+".meta"){return To+".meta";}
            }
            return Path;
        }
        return new(Next,Updated.Select(Renamed).ToArray(),Mentions.Select(Renamed).ToArray(),Group.ToArray());
    }

    private static string Inside(string Root,string Relative){
        var Current=Root;
        foreach(var Part in Relative.Split('/')){
            if(Part is "" or "." or ".."){throw new ArgumentException(T("ゲームの中のファイルを指定してください。","Specify a file inside the game.","Indique un archivo dentro del juego.","请指定游戏内的文件。","게임 안의 파일을 지정하세요."));}
            Current=System.IO.Path.Combine(Current,Part);
            if(new FileInfo(Current).LinkTarget!=null){throw new IOException(T("リンク先の名前は変えられません。","A link target cannot be renamed.","No se puede renombrar el destino de un enlace.","无法重命名链接目标。","링크 대상의 이름은 바꿀 수 없습니다."));}
        }
        return Current;
    }
    private static void Replace(string PathName,byte[] Data){
        var Temporary=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(PathName)!,"."+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllBytes(Temporary,Data);
            File.Move(Temporary,PathName,true);
        }finally{File.Delete(Temporary);}
    }
    /// <summary>JSON が日本語を \uXXXX で書いたときの形。</summary>
    private static string Escaped(string Value)=>JsonSerializer.Serialize(Value)[1..^1];
    /// <summary>参照を探すファイル。ビルドの出力、生成物、「.」で始まる物、リンク先は見ない。</summary>
    private static IEnumerable<string> TextFiles(string Folder){
        foreach(var Entry in new DirectoryInfo(Folder).EnumerateFileSystemInfos()){
            if(Entry.Name.StartsWith('.')||(Entry.Attributes&FileAttributes.ReparsePoint)!=0){continue;}
            if(Entry is FileInfo File){
                if(File.Length<=LargestReferrer&&File.Extension.ToLowerInvariant() is ".json" or ".cs" or ".cgesurface" or ".cgeui" or ".cgeuitheme" or ".cgeplaces" or ".cgemap" or ".cgetileset" or ".cgeasset" or ".meta" or ".hlsl" or ".hlsli" or ".csproj"){
                    yield return File.FullName;
                }
            }else if(Entry.Name is not ("bin" or "obj" or "Generated")){
                foreach(var Found in TextFiles(Entry.FullName)){yield return Found;}
            }
        }
    }
    /// <summary>場所の全体が一致する所だけを置き換える。長い別の場所の一部は変えない。</summary>
    private static string ReplacePath(string Text,string From,string To){
        var Result=new StringBuilder();
        var Done=0;
        for(var At=Text.IndexOf(From,StringComparison.Ordinal);At>=0;At=Text.IndexOf(From,At+1,StringComparison.Ordinal)){
            var End=At+From.Length;
            if(At<Done||At>0&&IsPathCharacter(Text[At-1])||End<Text.Length&&IsPathCharacter(Text[End])){continue;}
            Result.Append(Text,Done,At-Done).Append(To);
            Done=End;
        }
        if(Done==0){return Text;}
        return Result.Append(Text,Done,Text.Length-Done).ToString();
    }
    private static bool IsPathCharacter(char Value)=>char.IsLetterOrDigit(Value)||Value is '_' or '-' or '/' or '.';
    private static bool ContainsWord(string Text,string Word){
        for(var At=Text.IndexOf(Word,StringComparison.Ordinal);At>=0;At=Text.IndexOf(Word,At+1,StringComparison.Ordinal)){
            var End=At+Word.Length;
            if((At==0||!char.IsLetterOrDigit(Text[At-1]))&&(End==Text.Length||!char.IsLetterOrDigit(Text[End]))){return true;}
        }
        return false;
    }
}
