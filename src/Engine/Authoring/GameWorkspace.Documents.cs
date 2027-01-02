using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

public sealed partial class GameWorkspace{
    /// <summary>主になるシーンを選ぶ。レベルを、キャラクターや部品のシーンより優先する。なければ null。</summary>
    public static string? MainScene(IEnumerable<string> Files){
        var Scenes=Files.Where(static Path_=>Path_.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&Path_.EndsWith(".json",StringComparison.OrdinalIgnoreCase)).ToArray();
        return Scenes.FirstOrDefault(static Path_=>Path.GetFileName(Path_).StartsWith("Lvl_",StringComparison.OrdinalIgnoreCase))
            ??Scenes.FirstOrDefault(static Path_=>Path.GetFileName(Path_).Equals("ExampleProjectWelcome.json",StringComparison.OrdinalIgnoreCase))
            ??Scenes.FirstOrDefault(static Path_=>Path_.StartsWith("Scenes/Maps/",StringComparison.OrdinalIgnoreCase))
            ??Scenes.FirstOrDefault(static Path_=>Path_.StartsWith("Scenes/場面/",StringComparison.OrdinalIgnoreCase))
            ??Scenes.FirstOrDefault();
    }

    public Document Read(string Name,string Relative){
        var PathName=this.DocumentPath(Name,Relative);
        var Bytes=File.ReadAllBytes(PathName);
        using var Reader=new StreamReader(new MemoryStream(Bytes),Encoding.UTF8,true);
        return new(Relative,Reader.ReadToEnd(),Convert.ToHexString(SHA256.HashData(Bytes)));
    }
    /// <summary>画面の文字の改行を、元のファイルと同じ形にそろえる。</summary>
    public static string WithBreaksOf(string Original,string Text){
        var Break=Original.IndexOfAny(['\r','\n']);
        if(Break<0){return Text.ReplaceLineEndings("\n");}
        if(Original.AsSpan(Break).StartsWith("\r\n")){return Text.ReplaceLineEndings("\r\n");}
        return Text.ReplaceLineEndings(Original[Break].ToString());
    }
    public Document Save(string Name,string Relative,string Text,string Revision){
        var PathName=this.DocumentPath(Name,Relative);
        var Folder=Directory.CreateDirectory(Path.GetDirectoryName(PathName)!).FullName;
        using var Lock=WorkspaceLock.AcquireEditLock(this.Open(Name));
        string Actual="new";
        if(File.Exists(PathName)){Actual=this.Read(Name,Relative).Revision;}
        if(Actual!=Revision){throw new IOException(T("他の編集が保存されています。再読込して変更を統合してください。","Another edit has been saved. Reload and merge your changes.","Se guardó otra edición. Recargue e integre los cambios.","已保存了其他编辑。请重新载入并合并更改。","다른 편집이 저장되었습니다. 다시 읽고 변경을 합치세요."));}
        if(Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){using var Parsed=JsonDocument.Parse(Text);}
        var Temporary=Path.Combine(Folder,"."+Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllText(Temporary,Text,new UTF8Encoding(false));
            File.Move(Temporary,PathName,true);
        }finally{File.Delete(Temporary);}
        return this.Read(Name,Relative);
    }
    public void SaveRefactoring(string Name,IReadOnlyList<(Document Before,string After)> Changes){
        if(Changes.Any(Item=>!Item.Before.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))){
            throw new IOException(T("リファクタリングの対象は C# ファイルです。","Refactoring targets must be C# files.","La refactorización solo se aplica a archivos C#.","重构对象必须是 C# 文件。","리팩터링 대상은 C# 파일입니다."));
        }
        this.SaveChanges(Name,Changes);
    }
    public void SaveChanges(string Name,IReadOnlyList<(Document Before,string After)> Changes){
        using var Lease=WorkspaceLock.AcquireEditLock(this.Open(Name));
        var Staged=new List<(string Path,string Temp,string? Backup)>();
        int Applied=0;
        try{
            var Paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var Change in Changes){
                var PathName=this.DocumentPath(Name,Change.Before.Path);
                string Revision="new";
                if(File.Exists(PathName)){Revision=this.Read(Name,Change.Before.Path).Revision;}
                if(!Paths.Add(PathName)||Revision!=Change.Before.Revision){
                    throw new IOException(T("変更元のファイルが更新されています。読み直してください。 ","The source file has been updated. Reread it. ","El archivo de origen se actualizó. Vuelva a leerlo. ","源文件已更新。请重新读取。","원본 파일이 업데이트되었습니다. 다시 읽으세요. ")+Change.Before.Path);
                }
                if(PathName.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){using var Parsed=JsonDocument.Parse(Change.After);}
                Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
                var Temp=Path.Combine(Path.GetDirectoryName(PathName)!,"."+Guid.NewGuid().ToString("N"));
                string? Backup=null;
                if(Revision!="new"){Backup=Temp+".bak";}
                Staged.Add((PathName,Temp,Backup));
                File.WriteAllText(Temp,Change.After,new UTF8Encoding(false));
            }
            foreach(var FileEdit in Staged){
                if(FileEdit.Backup==null){File.Move(FileEdit.Temp,FileEdit.Path);}
                else{File.Replace(FileEdit.Temp,FileEdit.Path,FileEdit.Backup);}
                Applied++;
            }
        }catch{
            for(var Index=Applied-1;Index>=0;Index--){
                var Edit=Staged[Index];
                if(Edit.Backup==null){File.Delete(Edit.Path);}
                else{File.Move(Edit.Backup,Edit.Path,true);}
            }
            throw;
        }finally{
            foreach(var FileEdit in Staged){File.Delete(FileEdit.Temp);}
        }
        foreach(var FileEdit in Staged){if(FileEdit.Backup!=null){File.Delete(FileEdit.Backup);}}
    }
    private static bool IsDocument(string Relative)=>Relative.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)
        ||(Relative.StartsWith("Scenes/",StringComparison.OrdinalIgnoreCase)&&Relative.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
        ||IsPlanning(Relative);
    /// <summary>企画書。ゲームの「企画」フォルダーの Markdown で、ビルドにも動きにも使わない。</summary>
    internal static bool IsPlanning(string Relative)=>Relative.StartsWith("企画/",StringComparison.Ordinal)&&Relative.EndsWith(".md",StringComparison.OrdinalIgnoreCase);
    private string DocumentPath(string Name,string Relative){
        Relative=Relative.Replace('\\','/');
        var Parts=Relative.Split('/');
        if(!IsDocument(Relative)||Parts.Any(Part=>Part.Length==0||Part.StartsWith('.')||Part.TrimEnd(' ','.')!=Part||Part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            ||new[]{"bin","obj","Assets","Generated"}.Contains(Parts[0],StringComparer.OrdinalIgnoreCase)){
            throw new ArgumentException(T("ゲーム内の C#、Scenes 以下の JSON、企画 以下の Markdown のどれかを指定してください。","Specify C# in the game, JSON under Scenes, or Markdown under 企画.","Indique C# del juego, JSON bajo Scenes o Markdown bajo 企画.","请指定游戏内的 C#、Scenes 下的 JSON 或 企画 下的 Markdown。","게임 안의 C#, Scenes 아래 JSON, 企画 아래 Markdown 중 하나를 지정하세요."));
        }
        var Current=this.Open(Name);
        foreach(var Part in Parts){
            Current=Path.Combine(Current,Part);
            if(new FileInfo(Current).LinkTarget!=null){throw new IOException(T("リンク先の編集はできません。","Linked files cannot be edited.","No se pueden editar destinos de enlaces.","无法编辑链接目标。","링크 대상은 편집할 수 없습니다."));}
        }
        return Current;
    }
}
