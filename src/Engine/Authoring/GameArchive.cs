using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

internal static partial class GameArchive{
    private const long SizeLimit=4L*1024*1024*1024-1;
    private static readonly HashSet<string> Excluded=new(StringComparer.OrdinalIgnoreCase){".git",".vs",".cge","bin","obj",".aige.local.props",".authoring.lock",".dcc-cache",".dcc-local-media"};

    internal static void Pack(string ProjectDirectory,Stream Destination,CancellationToken Token=default){
        if(string.IsNullOrWhiteSpace(ProjectDirectory)||!Directory.Exists(ProjectDirectory)){
            throw new DirectoryNotFoundException(T("プロジェクトフォルダーが見つかりません。","The project folder was not found.","No se encontró la carpeta del proyecto.","找不到项目文件夹。","프로젝트 폴더를 찾을 수 없습니다."));
        }
        ArgumentNullException.ThrowIfNull(Destination);
        var FullRoot=Path.GetFullPath(ProjectDirectory).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        var RootName=Path.GetFileName(FullRoot);
        if(InvalidSegment(RootName)){
            throw new InvalidDataException(T("プロジェクトフォルダー名が不正です。","The project folder name is invalid.","El nombre de la carpeta del proyecto no es válido.","项目文件夹名称无效。","프로젝트 폴더 이름이 잘못되었습니다."));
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
        if(!Source.CanSeek||Source.Length>SizeLimit){throw new InvalidDataException(T("ZIP は 4 GiB 未満にしてください。","The ZIP must be smaller than 4 GiB.","El ZIP debe ser menor de 4 GiB.","ZIP 必须小于 4 GiB。","ZIP은 4 GiB 미만이어야 합니다."));}
        using var Archive=new ZipArchive(Source,ZipArchiveMode.Read,leaveOpen:true);
        if(Archive.Entries.Count is 0 or >65_534){throw new InvalidDataException(T("ZIP のファイル数が範囲外です。","The number of files in the ZIP is out of range.","El número de archivos del ZIP está fuera de rango.","ZIP 中的文件数超出范围。","ZIP의 파일 수가 범위를 벗어났습니다."));}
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
                throw new InvalidDataException(T("ZIP に安全に展開できない項目があります。","The ZIP contains items that cannot be extracted safely.","El ZIP contiene elementos que no se pueden extraer con seguridad.","ZIP 中有无法安全解压的项目。","ZIP에 안전하게 풀 수 없는 항목이 있습니다."));
            }
            Root??=Segments[0];
            if(Root!=Segments[0]||!IsDirectory&&Segments.Length<2){throw new InvalidDataException(T("ZIP の先頭にプロジェクトフォルダーを一つ配置してください。","Put a single project folder at the top of the ZIP.","Ponga una sola carpeta de proyecto en la raíz del ZIP.","请在 ZIP 顶层放置一个项目文件夹。","ZIP 맨 위에 프로젝트 폴더를 하나만 두세요."));}
            if(IsDirectory||IsExcludedPath(Segments.AsSpan(1))){continue;}
            var Relative=Path.Combine(Segments[1..]);
            if(!Paths.Add(Relative.Normalize(NormalizationForm.FormC))){throw new InvalidDataException(T("ZIP に同じ名前のファイルが含まれています。","The ZIP contains files with the same name.","El ZIP contiene archivos con el mismo nombre.","ZIP 中含有同名文件。","ZIP에 같은 이름의 파일이 있습니다."));}
            if(Entry.Length>SizeLimit-Total||Entry.Length>1024*1024&&Entry.Length/1000>Entry.CompressedLength){
                throw new InvalidDataException(T("ZIP は展開サイズまたは圧縮率の上限を超えています。","The ZIP exceeds the limit for extracted size or compression ratio.","El ZIP supera el límite de tamaño extraído o de compresión.","ZIP 超过了解压大小或压缩率上限。","ZIP이 압축 해제 크기 또는 압축률 한도를 넘었습니다."));
            }
            Total+=Entry.Length;
            if(Segments.Length==2&&Segments[1].EndsWith(".csproj",StringComparison.OrdinalIgnoreCase)){
                if(Project!=null){throw new InvalidDataException(T("ルート直下の .csproj は一つにしてください。","There must be only one .csproj directly in the root.","Solo debe haber un .csproj en la raíz.","根目录下的 .csproj 只能有一个。","루트 바로 아래의 .csproj는 하나여야 합니다."));}
                Project=Path.GetFileNameWithoutExtension(Segments[1]);
            }
            Items.Add((Entry,Relative));
        }
        if(Project==null||!Paths.Contains("game.json")){throw new InvalidDataException(T("ZIP には .csproj と game.json が必要です。","The ZIP needs a .csproj and game.json.","El ZIP necesita un .csproj y game.json.","ZIP 需要包含 .csproj 和 game.json。","ZIP에는 .csproj와 game.json이 필요합니다."));}
        var Buffer=new byte[64*1024];
        long Written=0;
        int Percent=-1;
        foreach(var (Entry,Relative) in Items){
            var Target=Path.GetFullPath(Path.Combine(Stage,Relative));
            if(!Target.StartsWith(Stage+Path.DirectorySeparatorChar,StringComparison.Ordinal)){
                throw new InvalidDataException(T("ZIP 内のパスが展開先フォルダーの外を指しています。","A path in the ZIP points outside the destination folder.","Una ruta del ZIP apunta fuera de la carpeta de destino.","ZIP 内的路径指向了解压目标文件夹之外。","ZIP 안의 경로가 대상 폴더 밖을 가리킵니다."));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            using var Input=Entry.Open();
            using var Output=new FileStream(Target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            long Remaining=Entry.Length;
            while(true){
                Token.ThrowIfCancellationRequested();
                var Read=Input.Read(Buffer);
                if(Read==0){break;}
                if(Read>Remaining){throw new InvalidDataException(T("ZIP に記載された展開サイズを超えました。","The extracted size stated in the ZIP was exceeded.","Se superó el tamaño de extracción indicado en el ZIP.","超过了 ZIP 中记录的解压大小。","ZIP에 적힌 압축 해제 크기를 넘었습니다."));}
                Output.Write(Buffer.AsSpan(0,Read));
                Remaining-=Read;
                Written+=Read;
                var Next=(int)(100*Written/Total);
                if(Next!=Percent){Percent=Next;Progress?.Report(Percent);}
            }
            if(Remaining!=0){throw new InvalidDataException(T("ZIP の内容が途中で途切れています。","The ZIP contents are cut off partway.","El contenido del ZIP está truncado.","ZIP 内容中途中断。","ZIP 내용이 중간에 끊겼습니다."));}
        }
        return Project;
    }

    private static bool InvalidSegment(string Name)=>Name.Length==0||Name is "." or ".."||Name.EndsWith(' ')||Name.EndsWith('.')
        ||Name.Any(C=>char.IsControl(C)||"<>:\"\\|?*".Contains(C))||ReservedName().IsMatch(Name);

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex ReservedName();
}
