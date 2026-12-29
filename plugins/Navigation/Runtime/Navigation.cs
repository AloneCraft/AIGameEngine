using System.Runtime.InteropServices;
using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Navigation;
/// <summary>
/// 読み込んだナビメッシュを持つサービス(ADR-0079/M0106)。System の引数に<c>Navigator</c>と書くと、同じゲームの全 System が同じ 1 つを受ける。
/// ナビメッシュは<see cref="NavMeshBounds"/>を持つ Entity が現れたときに読まれる(<c>NavigationLoad</c>)。
/// </summary>
[EngineService]
public sealed class Navigator {
    /// <summary><c>1</c>のとき、ナビメッシュを読まない(歩く者は直線で歩く)。ナビメッシュの有無での挙動の比較に使う。</summary>
    public const string DisableVariable="CGE_NAVIGATION_DISABLED";
    private readonly Dictionary<string,NavMesh>Meshes=new(StringComparer.Ordinal);
    private readonly List<NavMesh>Order=[];
    private List<NavPassage>Passages=[];
    private List<NavPassage>Gathered=[];
    /// <summary>近道を渡したときの、ナビメッシュの数。後から読んだナビメッシュにも渡すために覚える。</summary>
    private int Linked;
    internal void Put(in NavPassage Passage)=>this.Gathered.Add(Passage);
    internal void CommitLinks(){
        if(this.Linked!=this.Order.Count||!CollectionsMarshal.AsSpan(this.Gathered).SequenceEqual(CollectionsMarshal.AsSpan(this.Passages))){
            this.Linked=this.Order.Count;
            foreach(var Mesh in this.Order){ Mesh.SetPassages(CollectionsMarshal.AsSpan(this.Gathered)); }
            (this.Passages,this.Gathered)=(this.Gathered,this.Passages);
        }
        this.Gathered.Clear();
    }
    /// <summary>読み込み済みのナビメッシュの数。</summary>
    public int Count=>this.Order.Count;
    /// <summary>
    /// <c>Assets/Navigation/&lt;Id&gt;.cgenav</c>を読む。同じ<paramref name="Id"/>は 1 度だけ読む。ファイルが無い、または壊れていれば false と理由。
    /// </summary>
    public bool Load(string Id,out string Problem){
        Problem=string.Empty;
        if(this.Meshes.ContainsKey(Id)){ return true; }
        if(Environment.GetEnvironmentVariable(DisableVariable)=="1"){
            Problem=$"Navigation is switched off by {DisableVariable}=1; characters walk in straight lines.";
            return false;
        }
        byte[]Bytes;
        var Path=ContentRoot.Resolve(NavigationDefaults.Folder+"/"+Id+NavigationDefaults.Extension);
        try {
            if(RuntimePlatformRegistry.Current.IsPortable){
                Path="Cge.Navigation."+Id+NavigationDefaults.Extension;
                using var Embedded=RuntimeResourceLoader.OpenEmbedded(Path,typeof(Navigator).Assembly);
                if(Embedded is null){ throw new FileNotFoundException("Missing navigation mesh resource: "+Path); }
                using var Stream=new MemoryStream();
                Embedded.CopyTo(Stream);
                Bytes=Stream.ToArray();
            }else{
                Bytes=File.ReadAllBytes(Path);
            }
        }
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
            Problem=$"The navigation mesh file could not be read: {Error.Message}";
            return false;
        }
        if(!NavMesh.TryRead(Bytes,out var Mesh,out var Reason)){
            Problem=$"{Path}: {Reason}";
            return false;
        }
        this.Meshes[Id]=Mesh!;
        this.Order.Add(Mesh!);
        return true;
    }
    /// <summary>読み込み済みのナビメッシュを直接足す(テストと、ファイルを介さない使い方のため)。</summary>
    public void Add(string Id,NavMesh Mesh){
        if(this.Meshes.TryAdd(Id,Mesh)){ this.Order.Add(Mesh); }
    }
    /// <summary>
    /// 足の位置<paramref name="Start"/>から<paramref name="Goal"/>への経路。出発点が近くにあるナビメッシュ(読み込んだ順に最初のもの)で探す。どれにも無ければ false。
    /// </summary>
    public bool TryFindRoute(Logical.Vector3 Start,Logical.Vector3 Goal,out NavRoute Route){
        foreach(var Mesh in this.Order){
            if(Mesh.TryFindRoute(Start,Goal,out Route)){ return true; }
        }
        Route=new NavRoute([],false);
        return false;
    }
}
