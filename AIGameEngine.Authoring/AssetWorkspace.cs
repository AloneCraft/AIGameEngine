using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Engine.Core.Audio;
namespace AIGameEngine.Authoring;
public sealed record BlenderObjectReference(string Name,string Type,string?Library,bool Editable);
public sealed record ImportedAsset(string Id,string Kind,string Name,string Detail,string?AssetPath=null,bool HasSkin=false,
    int SourceIndex=-1,GeometryBoxRule?Box=null,string?PreviewImage=null,BlenderObjectReference?BlenderObject=null,
    string?AnimationModelPath=null){
    public const string AudioKind="オーディオ";
}
public sealed record AssetSource(string Id,string Path,ImportedAsset[]Children);
public sealed record ClipChoice(string Value,string Label);
public sealed partial class GameWorkspace{
    public Process OpenBlenderObject(string Game,AssetSource Source,ImportedAsset Item){
        if(Item.BlenderObject is not{Editable:true}Object||
            !string.Equals(Path.GetExtension(Source.Path),".blend",StringComparison.OrdinalIgnoreCase)||
            !ImportedAssets(Game).Any(Entry=>Entry.Id==Source.Id&&Entry.Path==Source.Path&&
                Entry.Children.Any(Child=>Child.Id==Item.Id&&Child.BlenderObject==Object))){
            throw new InvalidOperationException("編集可能な .blend のオブジェクトを選択してください。");
        }
        if(!File.Exists(Source.Path)){throw new FileNotFoundException("元の .blend が見つかりません。",Source.Path);}
        var Start=BlenderStartInfo();
        Start.WorkingDirectory=Path.GetDirectoryName(Source.Path)!;
        foreach(var Arg in new[]{"--disable-autoexec",Source.Path,"--python-exit-code","1","--python",
            Path.Combine(this.EngineRoot,"Scripts","StudioAssets","open_blender_object.py"),"--",Object.Name,Item.Id}){
            Start.ArgumentList.Add(Arg);
        }
        return StartBlender(Start);
    }
    public Stream OpenImportedImage(string Game,AssetSource Source,ImportedAsset Item){
        if(Item.PreviewImage is not{}FileName||FileName!=Path.GetFileName(FileName)||
            Path.GetExtension(FileName)is not(".png"or".jpg")||!ValidAssetId(Source.Id)){
            throw new InvalidDataException("画像の参照先が不正です。");
        }
        var Folder=Path.Combine(AssetImportDirectory(Game),Source.Id);
        var Image=Path.Combine(Folder,FileName);
        if(!PathIsOrdinary(Folder)||!PathIsOrdinary(Image)){throw new IOException("リンクした画像は開けません。");}
        return File.OpenRead(Image);
    }
    public string ResolveImportedAudio(string Game,AssetSource Source,ImportedAsset Item){
        if(!ValidAssetId(Source.Id)||Item.Kind!=ImportedAsset.AudioKind||Item.AssetPath!=$"Assets/Imported/{Source.Id}/sound.wav"){
            throw new InvalidDataException("WAV 素材の参照先が不正です。");
        }
        var Folder=Path.Combine(AssetImportDirectory(Game),Source.Id);
        var FileName=Path.Combine(Folder,"sound.wav");
        if(!PathIsOrdinary(Folder)||!PathIsOrdinary(FileName)){throw new IOException("リンクした WAV は開けません。");}
        return FileName;
    }
    public string ResolveImportedIdleClip(string Game,AssetSource Source,ImportedAsset Clip,string MeshPath){
        var Prefix="Assets/Imported/"+Source.Id+"/";
        if(!ValidAssetId(Source.Id)||Clip.Kind!="アニメーション"||Clip.Name.IndexOfAny([':','/','\\'])>=0){
            throw new InvalidOperationException("名前付きのアニメーションを選んでください。");
        }
        var Target=ReadImportedModel(MeshPath);
        if(MeshPath.StartsWith(Prefix,StringComparison.Ordinal)&&Target.AnimatesMesh(Clip.Name)){
            return MeshPath+":"+Clip.Name;
        }
        var Motion=Clip.AnimationModelPath;
        if(Target.HasSkinnedMesh&&Target.HasHumanoidMapping&&
            Motion==Prefix+AssetId("humanoid-clips")+".glb"){
            var Donor=ReadImportedModel(Motion);
            if(Donor.HasHumanoidMapping&&Donor.HasAnimation(Clip.Name)){return Motion+":"+Clip.Name;}
        }
        throw new InvalidOperationException("クリップと対象モデルの骨格を対応付けられません。");
        AssetGltf ReadImportedModel(string Reference){
            var Parts=Reference.Split('/');
            if(Parts.Length!=4||Parts[0]!="Assets"||Parts[1]!="Imported"||!ValidAssetId(Parts[2])||
                Parts[3]!=Path.GetFileName(Parts[3])||!Parts[3].EndsWith(".glb",StringComparison.Ordinal)||
                Parts[3].IndexOfAny(Path.GetInvalidFileNameChars())>=0){
                throw new InvalidOperationException("アセット一覧から取り込んだモデルを選んでください。");
            }
            var Folder=Path.Combine(AssetImportDirectory(Game),Parts[2]);
            var FileName=Path.Combine(Folder,Parts[3]);
            if(!PathIsOrdinary(Folder)||!PathIsOrdinary(FileName)){throw new IOException("リンクした素材には適用できません。");}
            return AssetGltf.Read(FileName);
        }
    }
    /// <summary>
    /// 移動アニメーションの欄に出すクリップの候補。取り込んだ骨格には、同じ元ファイルのクリップのうち、その骨格を動かすものを出す。
    /// 設定済みのクリップファイルと同じフォルダーの GLB も候補にする（1ファイルに1クリップの素材向け）。
    /// 取り込みフォルダーにはメッシュの GLB も並ぶため、そこは同じフォルダーの候補に含めない。
    /// </summary>
    public ClipChoice[]AnimationClipChoices(string Game,string?MeshPath,IEnumerable<string>Current){
        const string Imported="Assets/Imported/";
        const int MaxFiles=500;
        var Root=Path.GetFullPath(this.GameDirectory(Game));
        var Choices=new Dictionary<string,ClipChoice>(StringComparer.Ordinal);
        if(MeshPath is{}Mesh&&Mesh.StartsWith(Imported,StringComparison.Ordinal)&&Mesh.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)){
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
        foreach(var Value in Current.Where(Value=>!string.IsNullOrWhiteSpace(Value))){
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
        var Root=AssetImportDirectory(Game);
        var Prefix="Assets/Imported/"+Source.Id+"/";
        if(!ValidAssetId(Source.Id)||!ValidAssetId(Material.Id)||Material.Kind!="マテリアル"||
            Material.SourceIndex<0||!MeshPath.StartsWith(Prefix,StringComparison.Ordinal)){
            throw new InvalidOperationException("同じ元ファイルから配置したメッシュとマテリアルを選んでください。");
        }
        var Folder=Path.Combine(Root,Source.Id);
        var FileName=Path.GetFileName(MeshPath);
        if(!PathIsOrdinary(Folder)||MeshPath!=Prefix+FileName||Path.GetExtension(FileName)!=".glb"){
            throw new IOException("素材の参照先が不正です。");
        }
        var Materials=Source.Children.Where(Item=>Item.Kind=="マテリアル").Select(Item=>Item.Id).ToArray();
        var Original=Source.Children.Select(Item=>Item.AssetPath).OfType<string>()
            .Where(PathName=>PathName.StartsWith(Prefix,StringComparison.Ordinal)&&Path.GetExtension(PathName)==".glb")
            .Select(PathName=>Path.GetFileName(PathName)).Distinct(StringComparer.Ordinal)
            .FirstOrDefault(Name=>Name==FileName||Materials.Any(MaterialId=>MaterialVariantFileName(Name,MaterialId)==FileName));
        var Input=Path.Combine(Folder,Original??FileName);
        if(!PathIsOrdinary(Input)){throw new IOException("リンクした素材には適用できません。");}
        var Variant=MaterialVariantFileName(Original??FileName,Material.Id);
        var Destination=Path.Combine(Folder,Variant);
        var Stage=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
        using var Lease=new FileStream(Path.Combine(Open(Game),".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try{
            var Mesh=AssetGltf.Read(Input);
            if(Original==null&&Mesh.UsesMaterial(Material.SourceIndex)){return MeshPath;}
            Mesh.WriteMaterialVariant(Stage,Material.SourceIndex);
            File.Move(Stage,Destination,overwrite:true);
            WriteAssetMetadata(Destination,Prefix+Variant);
        }finally{File.Delete(Stage);}
        return Prefix+Variant;
    }
    internal static string MaterialVariantFileName(string MeshFileName,string MaterialId)=>AssetId(MeshFileName+":"+MaterialId)+".glb";
    public AssetSource[]ImportedAssets(string Game){
        var Root=AssetImportDirectory(Game);
        if(!Directory.Exists(Root)){return[];}
        var Sources=new List<AssetSource>();
        foreach(var Dir in Directory.EnumerateDirectories(Root).Where(PathIsOrdinary)){
            var Manifest=Path.Combine(Dir,"source.json");
            var Id=Path.GetFileName(Dir);
            if(!ValidAssetId(Id)||!File.Exists(Manifest)||!PathIsOrdinary(Manifest)){continue;}
            var Source=JsonSerializer.Deserialize<AssetSource>(File.ReadAllText(Manifest));
            if(Source==null||Source.Id!=Id||Source.Children==null){
                throw new InvalidDataException("取り込んだアセットの索引が不正です。 "+Manifest);
            }
            Sources.Add(Source);
        }
        return Sources.OrderBy(Source=>Source.Path,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    /// <summary>元ファイルが最後の取り込みより後に更新されていれば true。Studio を閉じている間の保存を見つけるために使う。</summary>
    public bool IsSourceNewerThanImport(string Game,AssetSource Source){
        if(!ValidAssetId(Source.Id)||!File.Exists(Source.Path)){return false;}
        var Manifest=Path.Combine(AssetImportDirectory(Game),Source.Id,"source.json");
        return File.Exists(Manifest)&&File.GetLastWriteTimeUtc(Source.Path)>File.GetLastWriteTimeUtc(Manifest);
    }
    public Task<AssetSource>ImportAssetAsync(string Game,string SourcePath,CancellationToken Token)=>
        ImportAssetAsync(Game,SourcePath,null,Token);
    public Task<AssetSource>ReplaceAssetSourceAsync(string Game,AssetSource Previous,string SourcePath,CancellationToken Token)=>
        ImportAssetAsync(Game,SourcePath,Previous,Token);
    private async Task<AssetSource>ImportAssetAsync(string Game,string SourcePath,AssetSource?Replace,CancellationToken Token){
        SourcePath=Path.GetFullPath(SourcePath);
        var Extension=Path.GetExtension(SourcePath).ToLowerInvariant();
        if(Extension is not(".glb"or".gltf"or".blend"or".fbx"or".vrm"or".wav")){
            throw new InvalidDataException("対応形式は .blend、.fbx、.glb、.gltf、.vrm、.wav です。");
        }
        var Project=Open(Game);
        var Root=AssetImportDirectory(Game);
        StringComparison PathComparison;
        if(OperatingSystem.IsWindows()){
            PathComparison=StringComparison.OrdinalIgnoreCase;
        }else{
            PathComparison=StringComparison.Ordinal;
        }
        var Sources=ImportedAssets(Game);
        var Existing=Sources.FirstOrDefault(Item=>Item.Path.Equals(SourcePath,PathComparison));
        if(Replace!=null){
            if(!Sources.Any(Item=>Item.Id==Replace.Id&&Item.Path.Equals(Replace.Path,PathComparison))){
                throw new IOException("元ファイルの登録先が変更されています。素材一覧を更新してください。");
            }
            if(Existing!=null&&Existing.Id!=Replace.Id){
                throw new InvalidOperationException("このファイルは別の素材として登録済みです。 "+SourcePath);
            }
        }
        var Registered=Replace??Existing;
        var SourceId=Registered?.Id;
        if(SourceId==null){
            string 照合するパス;
            if(OperatingSystem.IsWindows()){
                照合するパス=SourcePath.ToUpperInvariant();
            }else{
                照合するパス=SourcePath;
            }
            SourceId=AssetId(照合するパス);
        }
        if(Registered==null&&Sources.Any(Item=>Item.Id==SourceId)){SourceId=AssetId(Guid.NewGuid().ToString("N"));}
        var Destination=Path.Combine(Root,SourceId);
        var Stage=Directory.CreateDirectory(Path.Combine(Project,".asset-import-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            ImportedAsset[]Extra=[];
            var ReadPath=SourcePath;
            if(Extension is".blend"or".fbx"){
                ReadPath=Path.Combine(Stage,"normalized.glb");
                Extra=await ReadBlenderAssetAsync(SourcePath,ReadPath,Stage,Token).ConfigureAwait(false);
            }
            var RelativeFolder="Assets/Imported/"+SourceId;
            var Manifest=Path.Combine(Destination,"source.json");
            AssetSource?Prior=null;
            string?PriorJson=null;
            if(File.Exists(Manifest)){
                if(!PathIsOrdinary(Destination)||!PathIsOrdinary(Manifest)){throw new IOException("アセット索引にリンクは使用できません。");}
                PriorJson=File.ReadAllText(Manifest);
                Prior=JsonSerializer.Deserialize<AssetSource>(PriorJson);
            }
            if(Registered?.Id!=Prior?.Id||!string.Equals(Registered?.Path,Prior?.Path,PathComparison)){
                throw new IOException("取り込み中に素材の登録が変わりました。素材一覧を更新してください。");
            }
            ImportedAsset[]Children;
            if(Extension==".wav"){
                Children=new[]{await ImportAudioAsync(ReadPath,Stage,RelativeFolder,Token).ConfigureAwait(false)};
            }else{
                Children=AssetGltf.Read(ReadPath).WriteAssets(Stage,RelativeFolder,Token,Extra,Prior).ToArray();
            }
            var Catalog=new AssetSource(SourceId,SourcePath,Children);
            File.Delete(Path.Combine(Stage,"normalized.glb"));
            File.Delete(Path.Combine(Stage,"details.json"));
            File.WriteAllText(Path.Combine(Stage,"source.json"),JsonSerializer.Serialize(Catalog));
            Directory.CreateDirectory(Root);
            using var Lease=new FileStream(Path.Combine(Project,".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            Token.ThrowIfCancellationRequested();
            string?選んだ値;
            if(File.Exists(Manifest)){
                選んだ値=File.ReadAllText(Manifest);
            }else{
                選んだ値=null;
            }
            if(選んだ値!=PriorJson||
                ImportedAssets(Game).Any(Item=>Item.Id!=SourceId&&Item.Path.Equals(SourcePath,PathComparison))){
                throw new IOException("取り込み中に素材の登録が変わりました。素材一覧を更新してください。");
            }
            var Previous=Path.Combine(Project,".asset-backup-"+Guid.NewGuid().ToString("N"));
            if(Directory.Exists(Destination)){
                if(!PathIsOrdinary(Destination)){throw new IOException("インポート先にリンクは使用できません。");}
                RefreshMaterialVariants(Catalog,Destination,Stage,Token);
                foreach(var Asset in Directory.EnumerateFiles(Destination).Where(PathIsOrdinary)
                    .Where(FileName=>FileName.EndsWith(".glb",StringComparison.OrdinalIgnoreCase)||
                        FileName.EndsWith(".glb.meta",StringComparison.OrdinalIgnoreCase))){
                    var Kept=Path.Combine(Stage,Path.GetFileName(Asset));
                    if(Asset.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)){
                        WriteAssetMetadata(Kept[..^5],"Assets/Imported/"+SourceId+"/"+Path.GetFileName(Asset)[..^5],Asset);
                    }else if(!File.Exists(Kept)){File.Copy(Asset,Kept);}
                }
                Directory.Move(Destination,Previous);
            }
            try{Directory.Move(Stage,Destination);}catch{
                if(Directory.Exists(Previous)){Directory.Move(Previous,Destination);}
                throw;
            }
            if(Directory.Exists(Previous)){Directory.Delete(Previous,true);}
            return Catalog;
        }finally{
            if(Directory.Exists(Stage)){Directory.Delete(Stage,true);}
        }
    }
    private static void RefreshMaterialVariants(AssetSource Catalog,string Destination,string Stage,CancellationToken Token){
        var Materials=Catalog.Children.Where(Item=>Item.Kind=="マテリアル"&&Item.SourceIndex>=0).ToArray();
        if(Materials.Length==0){return;}
        var Existing=Directory.EnumerateFiles(Destination,"*.glb").Where(PathIsOrdinary)
            .Select(File=>Path.GetFileName(File)).Where(Name=>!File.Exists(Path.Combine(Stage,Name))).ToHashSet(StringComparer.Ordinal);
        if(Existing.Count==0){return;}
        var Meshes=Catalog.Children.Select(Item=>Item.AssetPath).OfType<string>().Where(Name=>Path.GetExtension(Name)==".glb")
            .Select(Name=>Path.GetFileName(Name)).Distinct(StringComparer.Ordinal);
        foreach(var MeshName in Meshes){
            AssetGltf?Mesh=null;
            foreach(var Material in Materials){
                Token.ThrowIfCancellationRequested();
                var Name=MaterialVariantFileName(MeshName,Material.Id);
                if(!Existing.Remove(Name)){continue;}
                Mesh??=AssetGltf.Read(Path.Combine(Stage,MeshName));
                Mesh.WriteMaterialVariant(Path.Combine(Stage,Name),Material.SourceIndex);
                if(Existing.Count==0){return;}
            }
        }
    }
    private static async Task<ImportedAsset>ImportAudioAsync(string Source,string Stage,string RelativeFolder,CancellationToken Token){
        var Bytes=await File.ReadAllBytesAsync(Source,Token).ConfigureAwait(false);
        if(!WavReader.TryRead(Bytes,out var Clip,out var Error)||Clip==null){
            throw new InvalidDataException("WAV を読み込めません。 "+Error);
        }
        await File.WriteAllBytesAsync(Path.Combine(Stage,"sound.wav"),Bytes,Token).ConfigureAwait(false);
        var Seconds=(double)Clip.Samples.Length/Clip.Channels/Clip.SampleRate;
        var Detail=FormattableString.Invariant($"{Seconds:0.###} 秒 · {Clip.SampleRate} Hz · {Clip.Channels} ch");
        return new(AssetId("sound"),ImportedAsset.AudioKind,Path.GetFileNameWithoutExtension(Source),Detail,RelativeFolder+"/sound.wav");
    }
    private string AssetImportDirectory(string Game){
        var Assets=Path.Combine(Open(Game),"Assets");
        var Imported=Path.Combine(Assets,"Imported");
        foreach(var Dir in new[]{Assets,Imported}){
            if(Directory.Exists(Dir)&&!PathIsOrdinary(Dir)){throw new IOException("アセットフォルダーにリンクは使用できません。");}
        }
        return Imported;
    }
    internal static string AssetId(string Key)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Key)))[..24];
    private static bool ValidAssetId(string?Id)=>Id is{Length:24}&&Id.All(Uri.IsHexDigit);
    internal static void WriteAssetMetadata(string FileName,string RelativePath,string?Previous=null){
        var Id=new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(RelativePath)).AsSpan(0,16));
        var Destination=FileName+".meta";
        var Existing=new FileInfo(Previous??Destination);
        var Legacy=JsonSerializer.Serialize(new{schemaVersion=1,assetId=Id,sourceUri=RelativePath,importer="cge.gltf"});
        // 元ファイルからの再取り込みでは、旧 Studio が生成した既定メタデータだけを更新する。
        if(Existing.Exists&&(Existing.Length!=Encoding.UTF8.GetByteCount(Legacy)||File.ReadAllText(Existing.FullName)!=Legacy)){
            if(Previous!=null){File.Copy(Previous,Destination,overwrite:true);}
            return;
        }
        File.WriteAllText(Destination,JsonSerializer.Serialize(new{schemaVersion=1,assetId=Id,
            sourceUri=RelativePath,importer="cge.gltf",options=new Dictionary<string,string>()}));
    }
    private static ProcessStartInfo BlenderStartInfo()=>new(Environment.GetEnvironmentVariable("AIGE_BLENDER")??"blender"){
        UseShellExecute=false
    };
    private static Process StartBlender(ProcessStartInfo Start){
        try{return Process.Start(Start)??throw new IOException("Blender を起動できません。");}catch(System.ComponentModel.Win32Exception Error){
            throw new IOException("Blender が見つかりません。PATH または AIGE_BLENDER に実行ファイルを設定してください。",Error);
        }
    }
    private async Task<ImportedAsset[]>ReadBlenderAssetAsync(string Source,string Output,string Stage,CancellationToken Token){
        var Start=BlenderStartInfo();
        Start.CreateNoWindow=true;
        Start.RedirectStandardError=true;
        Start.RedirectStandardOutput=true;
        Start.WorkingDirectory=Stage;
        foreach(var Arg in new[]{"--background","--factory-startup","--disable-autoexec","--python-exit-code","1","--python",
            Path.Combine(this.EngineRoot,"Scripts","StudioAssets","read_blender.py"),"--",Source,Output,Path.Combine(Stage,"details.json")}){
            Start.ArgumentList.Add(Arg);
        }
        using(var Blender=StartBlender(Start)){
            var Stdout=Blender.StandardOutput.ReadToEndAsync();
            var Stderr=Blender.StandardError.ReadToEndAsync();
            try{await Blender.WaitForExitAsync(Token).ConfigureAwait(false);}catch(OperationCanceledException){
                if(!Blender.HasExited){Blender.Kill(entireProcessTree:true);}
                await Blender.WaitForExitAsync().ConfigureAwait(false);
                throw;
            }
            var Log=await Stdout.ConfigureAwait(false)+Environment.NewLine+await Stderr.ConfigureAwait(false);
            if(Blender.ExitCode!=0||!File.Exists(Output)){
                throw new InvalidDataException("Blender の読み取りに失敗しました。"+Environment.NewLine+Log[^Math.Min(Log.Length,3000)..]);
            }
        }
        return JsonSerializer.Deserialize<ImportedAsset[]>(File.ReadAllText(Path.Combine(Stage,"details.json")))??[];
    }
}
