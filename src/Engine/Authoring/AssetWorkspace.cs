using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

public sealed record BlenderObjectReference(string Name,string Type,string? Library,bool Editable);
public sealed record ImportedAsset(string Id,string Kind,string Name,string Detail,string? AssetPath=null,bool HasSkin=false,
    int SourceIndex=-1,GeometryBoxRule? Box=null,string? PreviewImage=null,BlenderObjectReference? BlenderObject=null);
public sealed record AssetSource(string Id,string Path,ImportedAsset[] Children);
public sealed record ClipChoice(string Value,string Label);

public sealed partial class GameWorkspace{
    public Process OpenBlenderObject(string Game,AssetSource Source,ImportedAsset Item){
        if(Item.BlenderObject is not {Editable:true} Object||
            !string.Equals(Path.GetExtension(Source.Path),".blend",StringComparison.OrdinalIgnoreCase)||
            !this.ImportedAssets(Game).Any(Entry=>Entry.Id==Source.Id&&Entry.Path==Source.Path&&
                Entry.Children.Any(Child=>Child.Id==Item.Id&&Child.BlenderObject==Object))){
            throw new InvalidOperationException(T("編集可能な .blend のオブジェクトを選択してください。","Select an editable .blend object.","Selecciona un objeto .blend editable.","请选择可编辑的 .blend 对象。","편집할 수 있는 .blend 오브젝트를 선택하세요."));
        }
        if(!File.Exists(Source.Path)){throw new FileNotFoundException(T("元の .blend が見つかりません。","The source .blend was not found.","No se encuentra el .blend original.","找不到原始 .blend。","원본 .blend를 찾을 수 없습니다."),Source.Path);}
        var Start=BlenderStartInfo();
        Start.WorkingDirectory=Path.GetDirectoryName(Source.Path)!;
        foreach(var Arg in new[]{"--disable-autoexec",Source.Path,"--python-exit-code","1","--python",
            Path.Combine(this.EngineRoot,"tools","StudioAssets","open_blender_object.py"),"--",Object.Name,Item.Id}){
            Start.ArgumentList.Add(Arg);
        }
        return StartBlender(Start);
    }

    public Stream OpenImportedImage(string Game,AssetSource Source,ImportedAsset Item){
        if(Item.PreviewImage is not {} FileName||FileName!=Path.GetFileName(FileName)||
            Path.GetExtension(FileName) is not (".png" or ".jpg")||!ValidAssetId(Source.Id)){
            throw new InvalidDataException(T("画像の参照先が不正です。","The image reference is invalid.","La referencia de la imagen no es válida.","图像引用目标无效。","이미지 참조 대상이 잘못되었습니다."));
        }
        var Folder=Path.Combine(this.AssetImportDirectory(Game),Source.Id);
        var Image=Path.Combine(Folder,FileName);
        if(!PathIsOrdinary(Folder)||!PathIsOrdinary(Image)){throw new IOException(T("リンクした画像は開けません。","Linked images cannot be opened.","No se pueden abrir imágenes enlazadas.","无法打开链接的图像。","링크된 이미지는 열 수 없습니다."));}
        return File.OpenRead(Image);
    }
    public string ResolveImportedIdleClip(string Game,AssetSource Source,ImportedAsset Clip,string MeshPath){
        var Prefix="Assets/Imported/"+Source.Id+"/";
        var FileName=Path.GetFileName(MeshPath);
        if(!ValidAssetId(Source.Id)||Clip.Kind!="アニメーション"||MeshPath!=Prefix+FileName||
            Path.GetExtension(FileName)!=".glb"||Clip.Name.IndexOfAny([':','/','\\'])>=0){
            throw new InvalidOperationException(T("同じ元ファイルから取り込んだ骨格と、名前付きのアニメーションを選んでください。","Select a skeleton and a named animation imported from the same source file.","Selecciona un esqueleto y una animación con nombre importados del mismo archivo.","请选择从同一源文件导入的骨架和有名称的动画。","같은 원본 파일에서 가져온 골격과 이름 있는 애니메이션을 선택하세요."));
        }
        var Folder=Path.Combine(this.AssetImportDirectory(Game),Source.Id);
        var Input=Path.Combine(Folder,FileName);
        if(!PathIsOrdinary(Folder)||!PathIsOrdinary(Input)){throw new IOException(T("リンクした素材には適用できません。","Cannot apply to linked assets.","No se puede aplicar a recursos enlazados.","无法应用到链接的素材。","링크된 에셋에는 적용할 수 없습니다."));}
        if(!AssetGltf.Read(Input).AnimatesMesh(Clip.Name)){
            throw new InvalidOperationException(T("このクリップで動くボーンが骨格にないか、クリップ名が重複しています。","The skeleton has no bone moved by this clip, or the clip name is duplicated.","El esqueleto no tiene huesos que mueva este clip, o el nombre del clip está duplicado.","骨架中没有该片段驱动的骨骼，或片段名称重复。","골격에 이 클립이 움직이는 본이 없거나 클립 이름이 중복됩니다."));
        }
        return MeshPath+":"+Clip.Name;
    }

    /// <summary>
    /// 移動アニメーションの欄に出すクリップの候補。取り込んだ骨格には、同じ元ファイルのクリップのうち、その骨格を動かすものを出す。
    /// 設定済みのクリップファイルと同じフォルダーの GLB も候補にする（1ファイルに1クリップの素材向け）。
    /// 取り込み素材でないメッシュは、同じフォルダーの GLB も候補にする（まだ何も設定していない部品でも選べるように）。
    /// 取り込みフォルダーにはメッシュの GLB も並ぶため、そこは同じフォルダーの候補に含めない。
    /// </summary>
    public ClipChoice[] AnimationClipChoices(string Game,string? MeshPath,IEnumerable<string> Current){
        const string Imported="Assets/Imported/";
        const int MaxFiles=500;
        var Root=Path.GetFullPath(this.GameDirectory(Game));
        var Choices=new Dictionary<string,ClipChoice>(StringComparer.Ordinal);
        if(MeshPath is {} Mesh&&Mesh.StartsWith(Imported,StringComparison.Ordinal)&&Mesh.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){
            var SourceId=Mesh[Imported.Length..].Split('/')[0];
            var Source=this.ImportedAssets(Game).FirstOrDefault(Item=>Item.Id==SourceId);
            var MeshFile=Path.GetFullPath(Path.Combine(Root,Mesh));
            if(Source!=null&&MeshFile.StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&File.Exists(MeshFile)){
                var Model=AssetGltf.Read(MeshFile);
                foreach(var Clip in Source.Children.Where(Item=>Item.Kind=="アニメーション"&&Item.Name.IndexOfAny([':','/','\\'])<0)){
                    if(Model.AnimatesMesh(Clip.Name)){Choices.TryAdd(Mesh+":"+Clip.Name,new(Mesh+":"+Clip.Name,Clip.Name));}
                }
            }
        }
        var Folders=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var Value in Current.Append(MeshPath??"").Where(Value=>!string.IsNullOrWhiteSpace(Value))){
            var FilePart=ClipFile(Value);
            var Slash=FilePart.LastIndexOf('/');
            if(Slash<=0||FilePart.StartsWith(Imported,StringComparison.Ordinal)){continue;}
            var Folder=FilePart[..Slash];
            var Full=Path.GetFullPath(Path.Combine(Root,Folder));
            if(!Full.StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||!Folders.Add(Full)||!Directory.Exists(Full)){continue;}
            foreach(var GlbFile in Directory.EnumerateFiles(Full,"*.glb").Order(StringComparer.OrdinalIgnoreCase).Take(MaxFiles)){
                var Relative=Folder+"/"+Path.GetFileName(GlbFile);
                Choices.TryAdd(Relative,new(Relative,Path.GetFileNameWithoutExtension(GlbFile)));
            }
        }
        return Choices.Values.OrderBy(Choice=>Choice.Label,StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>実行側の <c>SkeletalAssetCache.Clip</c> と同じ規則で、「ファイル:クリップ名」のファイル部分を返す。</summary>
    private static string ClipFile(string Value){
        var Separator=Value.LastIndexOf(':');
        if(Separator>1&&Separator>Value.LastIndexOfAny(['\\','/'])){return Value[..Separator];}
        return Value;
    }

    public string ApplyImportedMaterial(string Game,AssetSource Source,ImportedAsset Material,string MeshPath){
        var Root=this.AssetImportDirectory(Game);
        var Prefix="Assets/Imported/"+Source.Id+"/";
        if(!ValidAssetId(Source.Id)||!ValidAssetId(Material.Id)||Material.Kind!="マテリアル"||
            Material.SourceIndex<0||!MeshPath.StartsWith(Prefix,StringComparison.Ordinal)){
            throw new InvalidOperationException(T("同じ元ファイルから配置したメッシュとマテリアルを選んでください。","Select a mesh and a material placed from the same source file.","Selecciona una malla y un material colocados del mismo archivo.","请选择从同一源文件放置的网格和材质。","같은 원본 파일에서 배치한 메시와 머티리얼을 선택하세요."));
        }
        var Folder=Path.Combine(Root,Source.Id);
        var FileName=Path.GetFileName(MeshPath);
        if(!PathIsOrdinary(Folder)||MeshPath!=Prefix+FileName||Path.GetExtension(FileName)!=".glb"){
            throw new IOException(T("素材の参照先が不正です。","The asset reference is invalid.","La referencia del recurso no es válida.","素材引用目标无效。","에셋 참조 대상이 잘못되었습니다."));
        }
        var Input=Path.Combine(Folder,FileName);
        if(!PathIsOrdinary(Input)){throw new IOException(T("リンクした素材には適用できません。","Cannot apply to linked assets.","No se puede aplicar a recursos enlazados.","无法应用到链接的素材。","링크된 에셋에는 적용할 수 없습니다."));}
        var Variant=AssetId(FileName+":"+Material.Id)+".glb";
        var Destination=Path.Combine(Folder,Variant);
        var Stage=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
        using var Lease=new FileStream(Path.Combine(this.Open(Game),".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try{
            AssetGltf.Read(Input).WriteMaterialVariant(Stage,Material.SourceIndex);
            File.Move(Stage,Destination,overwrite:true);
            if(!File.Exists(Destination+".meta")){WriteAssetMetadata(Destination,Prefix+Variant);}
        }finally{File.Delete(Stage);}
        return Prefix+Variant;
    }

    public AssetSource[] ImportedAssets(string Game){
        var Root=this.AssetImportDirectory(Game);
        if(!Directory.Exists(Root)){return [];}
        var Sources=new List<AssetSource>();
        foreach(var Dir in Directory.EnumerateDirectories(Root).Where(PathIsOrdinary)){
            var Manifest=Path.Combine(Dir,"source.json");
            var Id=Path.GetFileName(Dir);
            if(!ValidAssetId(Id)||!File.Exists(Manifest)||!PathIsOrdinary(Manifest)){continue;}
            var Source=JsonSerializer.Deserialize<AssetSource>(File.ReadAllText(Manifest));
            if(Source==null||Source.Id!=Id||Source.Children==null){
                throw new InvalidDataException(T("取り込んだアセットの索引が不正です。 ","The imported asset index is invalid. ","El índice de recursos importados no es válido. ","导入素材的索引无效。 ","가져온 에셋의 색인이 잘못되었습니다. ")+Manifest);
            }
            Sources.Add(Source);
        }
        return Sources.OrderBy(Source=>Source.Path,StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>元ファイルが最後の取り込みより後に更新されていれば true。Studio を閉じている間の保存を見つけるために使う。</summary>
    public bool IsSourceNewerThanImport(string Game,AssetSource Source){
        if(!ValidAssetId(Source.Id)||!File.Exists(Source.Path)){return false;}
        var Manifest=Path.Combine(this.AssetImportDirectory(Game),Source.Id,"source.json");
        return File.Exists(Manifest)&&File.GetLastWriteTimeUtc(Source.Path)>File.GetLastWriteTimeUtc(Manifest);
    }

    public async Task<AssetSource> ImportAssetAsync(string Game,string SourcePath,CancellationToken Token){
        SourcePath=Path.GetFullPath(SourcePath);
        var Extension=Path.GetExtension(SourcePath).ToLowerInvariant();
        if(Extension is not (".glb" or ".gltf" or ".blend" or ".fbx")){
            throw new InvalidDataException(T("対応形式は .blend、.fbx、.glb、.gltf です。","Supported formats are .blend, .fbx, .glb and .gltf.","Los formatos admitidos son .blend, .fbx, .glb y .gltf.","支持的格式为 .blend、.fbx、.glb、.gltf。","지원 형식은 .blend, .fbx, .glb, .gltf입니다."));
        }
        var Project=this.Open(Game);
        var Root=this.AssetImportDirectory(Game);
        var SourceId=AssetId(OperatingSystem.IsWindows()?SourcePath.ToUpperInvariant():SourcePath);
        var Destination=Path.Combine(Root,SourceId);
        var Stage=Directory.CreateDirectory(Path.Combine(Project,".asset-import-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            ImportedAsset[] Extra=[];
            var ReadPath=SourcePath;
            if(Extension is ".blend" or ".fbx"){
                ReadPath=Path.Combine(Stage,"normalized.glb");
                Extra=await this.ReadBlenderAssetAsync(SourcePath,ReadPath,Stage,Token).ConfigureAwait(false);
            }
            var Model=AssetGltf.Read(ReadPath);
            var Children=Model.WriteAssets(Stage,"Assets/Imported/"+SourceId,Token,Extra).ToArray();
            var Catalog=new AssetSource(SourceId,SourcePath,Children);
            File.Delete(Path.Combine(Stage,"normalized.glb"));
            File.Delete(Path.Combine(Stage,"details.json"));
            File.WriteAllText(Path.Combine(Stage,"source.json"),JsonSerializer.Serialize(Catalog));
            Directory.CreateDirectory(Root);
            using var Lease=new FileStream(Path.Combine(Project,".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            Token.ThrowIfCancellationRequested();
            var Previous=Path.Combine(Project,".asset-backup-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(Destination)){
                if(!PathIsOrdinary(Destination)){throw new IOException(T("インポート先にリンクは使用できません。","The import destination cannot be a link.","El destino de importación no puede ser un enlace.","导入目标不能使用链接。","가져올 위치에는 링크를 사용할 수 없습니다."));}
                foreach(var Asset in Directory.EnumerateFiles(Destination).Where(PathIsOrdinary)
                    .Where(FileName=>FileName.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)||
                        FileName.EndsWith(".glb.meta",StringComparison.OrdinalIgnoreCase))){
                    var Kept=Path.Combine(Stage,Path.GetFileName(Asset));
                    if(Asset.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)){File.Copy(Asset,Kept,overwrite:true);}
                    else if(!File.Exists(Kept)){File.Copy(Asset,Kept);}
                }
                FolderMove.Run(Destination,Previous);
            }
            try{FolderMove.Run(Stage,Destination);}
            catch{
                if(Directory.Exists(Previous)){FolderMove.Run(Previous,Destination);}
                throw;
            }
            if(Directory.Exists(Previous)){Directory.Delete(Previous,true);}
            return Catalog;
        }finally{
            if(Directory.Exists(Stage)){Directory.Delete(Stage,true);}
        }
    }

    private string AssetImportDirectory(string Game){
        var Assets=Path.Combine(this.Open(Game),"Assets");
        var Imported=Path.Combine(Assets,"Imported");
        foreach(var Dir in new[]{Assets,Imported}){
            if(Directory.Exists(Dir)&&!PathIsOrdinary(Dir)){throw new IOException(T("アセットフォルダーにリンクは使用できません。","The asset folder cannot be a link.","La carpeta de recursos no puede ser un enlace.","素材文件夹不能使用链接。","에셋 폴더에는 링크를 사용할 수 없습니다."));}
        }
        return Imported;
    }

    internal static string AssetId(string Key)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Key)))[..24];
    private static bool ValidAssetId(string? Id)=>Id is {Length:24}&&Id.All(Uri.IsHexDigit);
    internal static void WriteAssetMetadata(string FileName,string RelativePath){
        var Id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(RelativePath)).AsSpan(0,16));
        File.WriteAllText(FileName+".meta",JsonSerializer.Serialize(new{schemaVersion=1,assetId=Id,
            sourceUri=RelativePath,importer="cge.gltf"}));
    }

    private static ProcessStartInfo BlenderStartInfo()=>new(Environment.GetEnvironmentVariable("AIGE_BLENDER")??"blender"){
        UseShellExecute=false
    };

    private static Process StartBlender(ProcessStartInfo Start){
        try{return Process.Start(Start)??throw new IOException(T("Blender を起動できません。","Cannot start Blender.","No se puede iniciar Blender.","无法启动 Blender。","Blender를 실행할 수 없습니다."));}
        catch(System.ComponentModel.Win32Exception Error){
            throw new IOException(T("Blender が見つかりません。PATH または AIGE_BLENDER に実行ファイルを設定してください。","Blender was not found. Set the executable in PATH or AIGE_BLENDER.","No se encuentra Blender. Indica el ejecutable en PATH o AIGE_BLENDER.","找不到 Blender。请在 PATH 或 AIGE_BLENDER 中设置可执行文件。","Blender를 찾을 수 없습니다. PATH 또는 AIGE_BLENDER에 실행 파일을 설정하세요."),Error);
        }
    }

    private async Task<ImportedAsset[]> ReadBlenderAssetAsync(string Source,string Output,string Stage,CancellationToken Token){
        var Start=BlenderStartInfo();
        Start.CreateNoWindow=true;
        Start.RedirectStandardError=true;
        Start.RedirectStandardOutput=true;
        Start.WorkingDirectory=Stage;
        foreach(var Arg in new[]{"--background","--factory-startup","--disable-autoexec","--python-exit-code","1","--python",
            Path.Combine(this.EngineRoot,"tools","StudioAssets","read_blender.py"),"--",Source,Output,Path.Combine(Stage,"details.json")}){
            Start.ArgumentList.Add(Arg);
        }
        using(var Blender=StartBlender(Start)){
            using var Stopping=Blender.KillWith(Token);
            var Stdout=Blender.StandardOutput.ReadToEndAsync();
            var Stderr=Blender.StandardError.ReadToEndAsync();
            try{await Blender.WaitForExitAsync(Token).ConfigureAwait(false);}
            catch(OperationCanceledException){
                if(!Blender.HasExited){Blender.Kill(entireProcessTree:true);}
                await Blender.WaitForExitAsync().ConfigureAwait(false);
                throw;
            }
            var Log=await Stdout.ConfigureAwait(false)+Environment.NewLine+await Stderr.ConfigureAwait(false);
            if(Blender.ExitCode!=0||!File.Exists(Output)){
                throw new InvalidDataException(T("Blender の読み取りに失敗しました。","Reading with Blender failed.","Falló la lectura con Blender.","Blender 读取失败。","Blender 읽기에 실패했습니다.")+Environment.NewLine+Log[^Math.Min(Log.Length,3000)..]);
            }
        }
        return JsonSerializer.Deserialize<ImportedAsset[]>(File.ReadAllText(Path.Combine(Stage,"details.json")))??[];
    }
}
