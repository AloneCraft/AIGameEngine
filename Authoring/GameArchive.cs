using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace AIGameEngine.Authoring;

internal static partial class GameArchive {
    private const long SizeLimit=4L*1024*1024*1024-1;
    private static readonly HashSet<string> Excluded=new(StringComparer.OrdinalIgnoreCase){".git",".vs",".cge","bin","obj",".aige.local.props",".authoring.lock",".dcc-cache",".dcc-local-media"};

    internal static void Pack(string ProjectDirectory,Stream Destination,CancellationToken Token=default){
        if(string.IsNullOrWhiteSpace(ProjectDirectory)||!Directory.Exists(ProjectDirectory)){
            throw new DirectoryNotFoundException("プロジェクトフォルダーが見つかりません。");
        }
        ArgumentNullException.ThrowIfNull(Destination);
        var FullRoot=Path.GetFullPath(ProjectDirectory).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        var RootName=Path.GetFileName(FullRoot);
        if(InvalidSegment(RootName)){
            throw new InvalidDataException("プロジェクトフォルダー名が不正です。");
        }
        var Files=new List<(string FullPath,string EntryName)>();
        CollectFiles(FullRoot,FullRoot,RootName,Files,Token);
        Files.Sort(static (Left,Right)=>StringComparer.Ordinal.Compare(Left.EntryName,Right.EntryName));
        using var Archive=new ZipArchive(Destination,ZipArchiveMode.Create,leaveOpen:true);
        foreach(var (FullPath,EntryName) in Files){
            Token.ThrowIfCancellationRequested();
            var Entry=Archive.CreateEntry(EntryName,CompressionLevel.Optimal);
            using var Input=new FileStream(FullPath,FileMode.Open,FileAccess.Read,FileShare.Read);
            using var Output=Entry.Open();
            Input.CopyTo(Output);
        }
    }

    private static void CollectFiles(string FullRoot,string CurrentDirectory,string RootName,List<(string FullPath,string EntryName)> Files,CancellationToken Token){
        Token.ThrowIfCancellationRequested();
        foreach(var Entry in Directory.EnumerateFileSystemEntries(CurrentDirectory)){
            Token.ThrowIfCancellationRequested();
            var Attributes=File.GetAttributes(Entry);
            if((Attributes&FileAttributes.ReparsePoint)!=0){
                continue;
            }
            var Relative=Path.GetRelativePath(FullRoot,Entry).Replace('\\','/');
            var Segments=Relative.Split('/');
            if(IsExcludedPath(Segments)){
                continue;
            }
            if((Attributes&FileAttributes.Directory)!=0){
                CollectFiles(FullRoot,Entry,RootName,Files,Token);
            }else{
                Files.Add((Entry,RootName+"/"+Relative));
            }
        }
    }

    private static bool IsExcludedPath(ReadOnlySpan<string> Segments){
        for(var Index=0;Index<Segments.Length;Index++){
            if(Excluded.Contains(Segments[Index])){
                return true;
            }
        }
        if(Segments.Length>=2&&string.Equals(Segments[0],"Assets",StringComparison.OrdinalIgnoreCase)&&string.Equals(Segments[1],"Baked",StringComparison.OrdinalIgnoreCase)){
            return true;
        }
        return false;
    }

    internal static string Extract(Stream Source,string Stage,CancellationToken Token,IProgress<int>? Progress){
        if(!Source.CanSeek||Source.Length>SizeLimit){throw new InvalidDataException("ZIP は 4 GiB 未満にしてください。");}
        using var Archive=new ZipArchive(Source,ZipArchiveMode.Read,leaveOpen:true);
        if(Archive.Entries.Count is 0 or >65_534){throw new InvalidDataException("ZIP のファイル数が範囲外です。");}
        var Items=new List<(ZipArchiveEntry Entry,string Path)>();
        var Paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? Root=null;
        string? Project=null;
        long Total=0;
        foreach(var Entry in Archive.Entries){
            Token.ThrowIfCancellationRequested();
            var IsDirectory=Entry.FullName.EndsWith('/');
            var PathName=IsDirectory?Entry.FullName[..^1]:Entry.FullName;
            var Segments=PathName.Split('/');
            if(PathName.Length>512||Segments.Length>24||Segments.Any(InvalidSegment)
                ||((Entry.ExternalAttributes>>16)&0xf000)==0xa000){
                throw new InvalidDataException("ZIP に安全に展開できない項目があります。");
            }
            Root??=Segments[0];
            if(Root!=Segments[0]||!IsDirectory&&Segments.Length<2){throw new InvalidDataException("ZIP の先頭にプロジェクトフォルダーを一つ配置してください。");}
            if(IsDirectory||IsExcludedPath(Segments.AsSpan(1))){continue;}
            var Relative=Path.Combine(Segments[1..]);
            if(!Paths.Add(Relative.Normalize(NormalizationForm.FormC))){throw new InvalidDataException("ZIP に同じ名前のファイルが含まれています。");}
            if(Entry.Length>SizeLimit-Total||Entry.Length>1024*1024&&Entry.Length/1000>Entry.CompressedLength){
                throw new InvalidDataException("ZIP は展開サイズまたは圧縮率の上限を超えています。");
            }
            Total+=Entry.Length;
            if(Segments.Length==2&&Segments[1].EndsWith(".csproj",StringComparison.OrdinalIgnoreCase)){
                if(Project!=null){throw new InvalidDataException("ルート直下の .csproj は一つにしてください。");}
                Project=Path.GetFileNameWithoutExtension(Segments[1]);
            }
            Items.Add((Entry,Relative));
        }
        if(Project==null||!Paths.Contains("game.json")){throw new InvalidDataException("ZIP には .csproj と game.json が必要です。");}
        var Buffer=new byte[64*1024];
        long Written=0;
        int Percent=-1;
        foreach(var (Entry,Relative) in Items){
            var Target=Path.GetFullPath(Path.Combine(Stage,Relative));
            if(!Target.StartsWith(Stage+Path.DirectorySeparatorChar,StringComparison.Ordinal)){
                throw new InvalidDataException("ZIP 内のパスが展開先フォルダーの外を指しています。");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            using var Input=Entry.Open();
            using var Output=new FileStream(Target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            long Remaining=Entry.Length;
            while(true){
                Token.ThrowIfCancellationRequested();
                var Read=Input.Read(Buffer);
                if(Read==0){break;}
                if(Read>Remaining){throw new InvalidDataException("ZIP に記載された展開サイズを超えました。");}
                Output.Write(Buffer.AsSpan(0,Read));
                Remaining-=Read;
                Written+=Read;
                var Next=(int)(100*Written/Total);
                if(Next!=Percent){Percent=Next;Progress?.Report(Percent);}
            }
            if(Remaining!=0){throw new InvalidDataException("ZIP の内容が途中で途切れています。");}
        }
        return Project;
    }

    private static bool InvalidSegment(string Name)=>Name.Length==0||Name is "." or ".."||Name.EndsWith(' ')||Name.EndsWith('.')
        ||Name.Any(C=>char.IsControl(C)||"<>:\"\\|?*".Contains(C))||ReservedName().IsMatch(Name);

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex ReservedName();
}
