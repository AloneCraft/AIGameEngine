using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Runtime.Loader;
using AIGameEngine.Contracts;

namespace AIGameEngine.EditorPreview.Host;

/// <summary>
/// 1 つの版のゲーム。ゲームの dll だけを、解放できる枠に入れる。エンジンの dll は一度だけ読んで、次の版でも使う。
/// どちらもメモリへ写してから読むので、動いている間もビルドで置き換えられる。
/// </summary>
internal sealed class GameAssemblies{
    private static readonly Lock Gate=new();
    private static readonly List<WeakReference> Ended=[];
    private static EngineContext?Shared;
    private readonly GameContext Context;
    private readonly EngineContext Engine;
    internal Assembly Game{get;}

    /// <summary>ゲームと、その参照先。部品の型を名前で探すために使う。</summary>
    internal IEnumerable<Assembly>All=>this.Context.Assemblies.Concat(this.Engine.Assemblies);

    /// <summary>使い終えて片付けを頼んだのに、まだ残っている版の数。</summary>
    internal static int Unreleased{
        get{
            lock(Gate){
                Ended.RemoveAll(static Old=>!Old.IsAlive);
                return Ended.Count;
            }
        }
    }

    private GameAssemblies(GameContext Context,EngineContext Engine,byte[]Assembly,byte[]Symbols){
        this.Context=Context;
        this.Engine=Engine;
        this.Game=Context.LoadFromStream(new MemoryStream(Assembly,writable:false),Symbols.Length>0?new MemoryStream(Symbols,writable:false):null);
    }

    internal static GameAssemblies Load(RenderPreviewRuntimeView View,string AssemblyPath){
        if(View.CodeName.Length==0){
            var (Assembly,Symbols)=ReadFiles(AssemblyPath);
            return Load(AssemblyPath,Assembly,Symbols);
        }
        using var Memory=MemoryMappedFile.OpenExisting(View.CodeName,MemoryMappedFileRights.Read);
        using var Code=Memory.CreateViewStream(0,(long)View.AssemblyLength+View.SymbolsLength,MemoryMappedFileAccess.Read);
        var (Made,MadeSymbols)=(new byte[View.AssemblyLength],new byte[View.SymbolsLength]);
        Code.ReadExactly(Made);
        Code.ReadExactly(MadeSymbols);
        return Load(AssemblyPath,Made,MadeSymbols);
    }
    internal static (byte[]Assembly,byte[]Symbols)ReadFiles(string AssemblyPath){
        var Symbols=Path.ChangeExtension(AssemblyPath,".pdb");
        return (File.ReadAllBytes(AssemblyPath),File.Exists(Symbols)?File.ReadAllBytes(Symbols):[]);
    }
    /// <param name="AssemblyPath">ビルドしたゲームの dll。参照する dll を、この隣から読む。</param>
    internal static GameAssemblies Load(string AssemblyPath,byte[]Assembly,byte[]Symbols,bool Collectible=true){
        var Engine=EngineFor(AssemblyPath);
        GameContext Context=new(Engine,Collectible);
        try{return new(Context,Engine,Assembly,Symbols);}
        catch{
            if(Collectible){Context.Unload();}
            throw;
        }
    }

    /// <summary>エンジンの dll が替わっていたら、このプロセスでは続けられない。1 つのプロセスに 2 つの版を残さないためである。</summary>
    private static EngineContext EngineFor(string AssemblyPath){
        var Folder=Path.GetDirectoryName(AssemblyPath)!;
        lock(Gate){
            var Version=EngineContext.VersionOf(Folder,Path.GetFileName(AssemblyPath));
            if(Shared is null){return Shared=new(Folder,Version);}
            return Shared.Version==Version
                ?Shared
                :throw new InvalidOperationException("The engine assemblies changed; restart the preview host.");
        }
    }

    /// <summary>ゲームが届く前に、参照する dll を読んでおく。</summary>
    internal static void Prepare(string AssemblyPath)=>EngineFor(AssemblyPath).ReadAll();

    internal void Unload(){
        lock(Gate){Ended.Add(new WeakReference(this.Context));}
        this.Context.Unload();
        // 描画を待たせないように、少し後で片付ける。型の情報は、何回かの回収を経て消える。
        _=Task.Run(static async()=>{
            for(var Round=0;Round<8&&Unreleased>0;Round++){
                await Task.Delay(400);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        });
    }

    private sealed class GameContext(EngineContext Engine,bool Collectible):AssemblyLoadContext("AIGameEngine.RuntimeView",Collectible){
        protected override Assembly?Load(AssemblyName Name)=>Engine.Find(Name);
        protected override nint LoadUnmanagedDll(string Name)=>Engine.FindUnmanaged(Name) is {}Found?this.LoadUnmanagedDllFromPath(Found):0;
    }

    private sealed class EngineContext(string Folder,string Version):AssemblyLoadContext("AIGameEngine.Engine"){
        /// <summary>これより大きな dll は、OS の部品への窓口。ビルドで替わらないので、写さずに読む。</summary>
        private const long CopyLimit=4<<20;
        internal string Version{get;}=Version;

        /// <summary>置いてある dll の名前と中身の版。時刻は、同じ中身を写し直しただけでも変わるので使わない。</summary>
        internal static string VersionOf(string Folder,string GameFile)=>string.Join('\n',Directory.EnumerateFiles(Folder,"*.dll")
            .Where(File=>!string.Equals(Path.GetFileName(File),GameFile,StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).Select(Identity).Prepend(Folder));
        private static string Identity(string File){
            using var Stream=System.IO.File.OpenRead(File);
            using var Image=new System.Reflection.PortableExecutable.PEReader(Stream);
            if(!Image.HasMetadata){return $"{File} {Stream.Length}";}
            var Reader=System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(Image);
            return $"{File} {Reader.GetGuid(Reader.GetModuleDefinition().Mvid)}";
        }
        private static bool HasManagedMetadata(string File){
            using var Stream=System.IO.File.OpenRead(File);
            using var Image=new System.Reflection.PortableExecutable.PEReader(Stream);
            return Image.HasMetadata;
        }
        internal Assembly?Find(AssemblyName Name){
            var ContractsAssembly=typeof(IRuntimePreviewBridge).Assembly;
            if(string.Equals(Name.Name,ContractsAssembly.GetName().Name,StringComparison.OrdinalIgnoreCase)){
                return ContractsAssembly;
            }
            // 同じ dll を 2 度読むと、同じ名前の別の型になる。
            lock(this){return this.Assemblies.FirstOrDefault(Loaded=>Loaded.GetName().Name==Name.Name)??this.Read(Name);}
        }
        internal void ReadAll(){
            foreach(var File in Directory.EnumerateFiles(Folder,"*.dll")){
                if(this.Version.Contains(File+" ",StringComparison.Ordinal)&&HasManagedMetadata(File)){this.Find(new AssemblyName(Path.GetFileNameWithoutExtension(File)));}
            }
        }
        private Assembly?Read(AssemblyName Name){
            var Candidate=Path.Combine(Folder,Name.Name+".dll");
            if(!File.Exists(Candidate)||!HasManagedMetadata(Candidate)){return null;}
            // Engine.dll と CodeAnalysis.dll は 4MB を超えるが、ビルドで置き換わるのでロックしないようメモリへ写して読む。
            var AlwaysCopy=string.Equals(Name.Name,"Engine",StringComparison.OrdinalIgnoreCase)
                ||string.Equals(Name.Name,"CodeAnalysis",StringComparison.OrdinalIgnoreCase);
            if(!AlwaysCopy&&new FileInfo(Candidate).Length>CopyLimit){return this.LoadFromAssemblyPath(Candidate);}
            var Symbols=Path.ChangeExtension(Candidate,".pdb");
            return this.LoadFromStream(new MemoryStream(File.ReadAllBytes(Candidate)),File.Exists(Symbols)?new MemoryStream(File.ReadAllBytes(Symbols)):null);
        }
        internal string?FindUnmanaged(string Name){
            var Candidate=Path.Combine(Folder,Name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)?Name:Name+".dll");
            return File.Exists(Candidate)?Candidate:null;
        }
        protected override Assembly?Load(AssemblyName Name)=>this.Find(Name);
        protected override nint LoadUnmanagedDll(string Name)=>this.FindUnmanaged(Name) is {}Found?this.LoadUnmanagedDllFromPath(Found):0;
    }
}
