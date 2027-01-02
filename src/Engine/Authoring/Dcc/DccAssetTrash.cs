using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="Path">ゲームのフォルダーから見た、元の場所。</param>
/// <param name="After">書き換えた後の中身の印。移しただけなら空。</param>
public sealed record DccTrashFile(string Path,string After="");

/// <summary>1 回の片付けの記録。</summary>
/// <param name="Id">退避の中のフォルダーの名前。記録のない古い退避は空。</param>
/// <param name="Reason">何のための退避か。</param>
public sealed record DccTrashBatch(string Id,string Time,string Reason,IReadOnlyList<DccTrashFile> Files);

/// <param name="Kept">戻さなかった物と、その理由。</param>
public sealed record DccTrashRestoreResult(IReadOnlyList<string> Restored,IReadOnlyList<string> Kept,string Summary);

/// <summary>
/// 素材を消さずに片付ける。<c>.aige-trash/日時/</c> へ元と同じ並びで移し、何を移したかを残す。
/// 前の退避には触らない。戻すとき、元の場所に別の物があれば、どちらも残す。
/// </summary>
public static class DccAssetTrash{
    public const string FolderName=".aige-trash";
    private const string RecordName="記録.json";
    private static readonly JsonSerializerOptions Readable=new(){WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    /// <summary>未使用の素材を移す。移す直前に調べ直し、未使用でなくなった物が混ざっていれば、何も移さない。</summary>
    public static DccTrashBatch MoveUnused(string GameDirectory,IReadOnlyList<string> RelativePaths){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(RelativePaths);
        if(RelativePaths.Count==0){throw new InvalidOperationException(T("移す素材を選んでください。","Select the assets to move.","Selecciona los recursos que quieres mover.","请选择要移动的资源。","옮길 에셋을 선택하세요."));}
        var Unused=new HashSet<string>(DccAssetDependencyAnalyzer.Scan(GameDirectory).UnusedAssets,StringComparer.OrdinalIgnoreCase);
        foreach(var Path_ in RelativePaths){
            if(!Unused.Contains(Path_)){throw new InvalidOperationException(T($"「{Path_}」は未使用ではありません。調べ直してください。何も移していません。",$"“{Path_}” is not unused. Inspect again. Nothing was moved.",$"“{Path_}” no está sin usar. Vuelve a analizar. No se movió nada.",$"“{Path_}”并非未使用。请重新检查。未移动任何内容。",$"'{Path_}'은(는) 미사용이 아닙니다. 다시 조사하세요. 아무것도 옮기지 않았습니다."));}
        }
        // 付属のファイルは、元の素材と離さない
        var Files=RelativePaths.Concat(Unused.Where(Item=>DccAssetDependencyAnalyzer.OwnerOf(Item) is {} Owner&&RelativePaths.Contains(Owner,StringComparer.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).Select(static Item=>new DccTrashFile(Item)).ToArray();
        var (Batch,Folder)=Begin(GameDirectory,T("未使用の素材を移した","Moved unused assets","Recursos sin usar movidos","已移走未使用的素材","사용하지 않는 소재를 옮김"),Files);
        foreach(var File_ in Files){
            var To=Path.Combine(Folder,File_.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(To)!);
            File.Move(Path.Combine(GameDirectory,File_.Path),To,overwrite:false);
        }
        return Batch;
    }

    /// <summary>切れた参照を、同じ名前の素材へつなぎ直す。書き換える前のファイルを残す。</summary>
    /// <returns>直した参照の数と、控えの記録。直す物がなければ記録は null。</returns>
    public static (int Repaired,DccTrashBatch? Batch) Repair(string GameDirectory,IReadOnlyList<DccBrokenReference> References){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentNullException.ThrowIfNull(References);
        var Changed=new List<(string Path,byte[] Before,byte[] After)>();
        var Repaired=0;
        foreach(var Group in References.Where(static Item=>Item.CanRepair).GroupBy(static Item=>Item.SourceRelativePath,StringComparer.OrdinalIgnoreCase)){
            var Full=Path.Combine(GameDirectory,Group.Key);
            if(!File.Exists(Full)){continue;}
            var Before=File.ReadAllBytes(Full);
            var Text=Encoding.UTF8.GetString(Before);
            var Next=Text;
            foreach(var Item in Group){
                var Written=Regex.Replace(Next,Regex.Escape(Item.MissingRelativePath)+@"(?![\w.])",Item.SuggestedRepairPath!.Replace("$","$$",StringComparison.Ordinal));
                if(Written==Next){continue;}
                Next=Written;
                Repaired++;
            }
            if(Next!=Text){Changed.Add((Group.Key,Before,Encoding.UTF8.GetBytes(Next)));}
        }
        if(Changed.Count==0){return (0,null);}
        var (Batch,Folder)=Begin(GameDirectory,T("切れた参照を直す前の控え","Backup before fixing broken references","Copia antes de reparar referencias rotas","修复失效引用前的备份","끊어진 참조를 고치기 전의 백업"),[..Changed.Select(static Item=>new DccTrashFile(Item.Path,Stamp(Item.After)))]);
        foreach(var (Path_,Before,After) in Changed){
            var To=Path.Combine(Folder,Path_);
            Directory.CreateDirectory(Path.GetDirectoryName(To)!);
            File.WriteAllBytes(To,Before);
            File.WriteAllBytes(Path.Combine(GameDirectory,Path_),After);
        }
        return (Repaired,Batch);
    }

    /// <summary>まだ戻せる退避。新しい順。</summary>
    public static IReadOnlyList<DccTrashBatch> List(string GameDirectory){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        var Root=Path.Combine(GameDirectory,FolderName);
        if(!Directory.Exists(Root)){return [];}
        var Result=new List<DccTrashBatch>();
        foreach(var Folder in Directory.EnumerateDirectories(Root).OrderDescending(StringComparer.Ordinal)){
            var Record=Path.Combine(Folder,RecordName);
            if(!File.Exists(Record)){continue;}
            DccTrashBatch? Batch;
            try{
                Batch=JsonSerializer.Deserialize<DccTrashBatch>(File.ReadAllText(Record),Readable);
            }catch(JsonException){
                Batch=null;
            }
            Batch??=new("","","",FilesIn(Folder));
            Batch=Batch with{Id=Path.GetFileName(Folder),Files=[..Batch.Files.Where(Item=>IsInside(Item.Path)&&File.Exists(Path.Combine(Folder,Item.Path)))]};
            if(Batch.Files.Count>0){Result.Add(Batch);}
        }
        // 前の版は、日時で分けず、記録も残さなかった
        var Old=Directory.Exists(Path.Combine(Root,"Assets"))?Directory.EnumerateFiles(Path.Combine(Root,"Assets"),"*",SearchOption.AllDirectories).Select(Item=>new DccTrashFile(Path.GetRelativePath(Root,Item).Replace('\\','/'))).ToArray():[];
        if(Old.Length>0){Result.Add(new("","",T("前の版が移した素材（記録なし）","Assets moved by an earlier version (no record)","Recursos movidos por una versión anterior (sin registro)","旧版本移动的资源（无记录）","이전 버전이 옮긴 에셋(기록 없음)"),Old));}
        return Result;
    }

    /// <summary>退避した物を、元の場所へ戻す。</summary>
    public static DccTrashRestoreResult Restore(string GameDirectory,string BatchId){
        var Batch=List(GameDirectory).FirstOrDefault(Item=>Item.Id==BatchId)??throw new InvalidOperationException(T("その退避は見つかりません。","That stashed batch was not found.","No se encontró ese lote apartado.","找不到该暂存项。","해당 보관 항목을 찾을 수 없습니다."));
        var Folder=Path.Combine(GameDirectory,FolderName,BatchId);
        var Restored=new List<string>();
        var Kept=new List<string>();
        foreach(var Item in Batch.Files){
            var (From,To)=(Path.Combine(Folder,Item.Path),Path.Combine(GameDirectory,Item.Path));
            if(Item.After.Length>0&&File.Exists(To)){
                if(Stamp(File.ReadAllBytes(To))!=Item.After){
                    Kept.Add(Item.Path+T("：直した後に、また書き換えてある",": changed again after it was fixed",": se volvió a modificar después de corregirlo","：修复后又被改写",": 고친 뒤에 다시 수정됨"));
                    continue;
                }
                File.Move(From,To,overwrite:true);
            }else if(File.Exists(To)){
                Kept.Add(Item.Path+T("：元の場所に、別のファイルがある",": another file is at the original location",": hay otro archivo en la ubicación original","：原位置有其他文件",": 원래 위치에 다른 파일이 있음"));
                continue;
            }else{
                Directory.CreateDirectory(Path.GetDirectoryName(To)!);
                File.Move(From,To,overwrite:false);
            }
            Restored.Add(Item.Path);
        }
        if(Kept.Count==0){RemoveEmpty(Folder,IsOld:BatchId.Length==0);}
        var Summary=T($"{Restored.Count} 個を元へ戻しました。",$"Restored {Restored.Count} items.",$"Se restauraron {Restored.Count} elementos.",$"已还原 {Restored.Count} 个。",$"{Restored.Count}개를 되돌렸습니다.");
        if(Kept.Count>0){Summary+=T($"{Kept.Count} 個は退避に残しました（{Kept[0]}）。",$"{Kept.Count} items remain stashed ({Kept[0]}).",$"{Kept.Count} elementos siguen apartados ({Kept[0]}).",$"{Kept.Count} 个仍保留在暂存中（{Kept[0]}）。",$"{Kept.Count}개는 보관에 남겼습니다({Kept[0]}).");}
        return new(Restored,Kept,Summary);
    }

    /// <summary>記録を先に書く。途中で止まっても、どこへ何を移したかが分かる。</summary>
    private static (DccTrashBatch Batch,string Folder) Begin(string GameDirectory,string Reason,IReadOnlyList<DccTrashFile> Files){
        var Now=DateTime.Now;
        var Root=Directory.CreateDirectory(Path.Combine(GameDirectory,FolderName)).FullName;
        var Id=Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
        for(var Number=2;Directory.Exists(Path.Combine(Root,Id));Number++){Id=Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Number.ToString("00",CultureInfo.InvariantCulture);}
        var Folder=Directory.CreateDirectory(Path.Combine(Root,Id)).FullName;
        var Batch=new DccTrashBatch(Id,Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture),Reason,Files);
        File.WriteAllText(Path.Combine(Folder,RecordName),JsonSerializer.Serialize(Batch,Readable)+"\n",new UTF8Encoding(false));
        return (Batch,Folder);
    }

    private static DccTrashFile[] FilesIn(string Folder)=>[..Directory.EnumerateFiles(Folder,"*",SearchOption.AllDirectories)
        .Select(Item=>Path.GetRelativePath(Folder,Item).Replace('\\','/')).Where(static Item=>Item!=RecordName).Select(static Item=>new DccTrashFile(Item))];

    /// <summary>記録を手で直してあっても、ゲームの外へは戻さない。</summary>
    private static bool IsInside(string RelativePath)=>!Path.IsPathRooted(RelativePath)&&!RelativePath.Split('/','\\').Contains("..");

    private static void RemoveEmpty(string Folder,bool IsOld){
        if(IsOld){Folder=Path.Combine(Folder,"Assets");}
        if(FilesIn(Folder).Length>0){return;}
        Directory.Delete(Folder,recursive:true);
    }

    private static string Stamp(byte[] Bytes)=>Convert.ToHexStringLower(SHA256.HashData(Bytes));
}
