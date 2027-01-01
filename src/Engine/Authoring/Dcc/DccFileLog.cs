using System.Collections.Concurrent;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 1 つのゲームで、道具が書いたファイルの前の中身を控えておく所。次の記録を取るときに、前後の組としてまとめて渡す。
/// </summary>
internal sealed class DccFileLog{
    private static readonly ConcurrentDictionary<string,DccFileLog> Watched=new(StringComparer.OrdinalIgnoreCase);
    private readonly string Root;
    internal DccHistoryStore Store{get;}
    private readonly Lock Gate=new();
    /// <summary>書く前の中身。画面のシーンのように、ファイルにまだ書いていない物は、後の中身も持つ。</summary>
    private readonly Dictionary<string,(string? Before,string? After,bool HasAfter)> Pending=new(StringComparer.OrdinalIgnoreCase);

    private DccFileLog(string Root){
        this.Root=Root;
        this.Store=new(Path.Combine(Root,DccHistory.Folder,"objects"));
    }

    /// <summary>そのゲームのフォルダーへの書き込みを、控え始める。既に控えていれば、続きを使う。</summary>
    internal static DccFileLog For(string GameDirectory)=>Watched.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(GameDirectory)),static Root=>new(Root));

    /// <summary>画面の外で動く道具が、そのゲームを控えているか。</summary>
    internal static bool IsWatching(string GameDirectory)=>Watched.ContainsKey(Path.TrimEndingDirectorySeparator(Path.GetFullPath(GameDirectory)));

    /// <summary>ファイルを書く、移す、消す直前に呼ぶ。履歴を使っていないゲームと、履歴で戻さない場所では何もしない。</summary>
    internal static void BeforeWrite(string FullPath){
        if(Watched.IsEmpty||string.IsNullOrEmpty(FullPath)){return;}
        var Full=Path.GetFullPath(FullPath);
        foreach(var (Root,Log) in Watched){
            if(Full.Length>Root.Length+1&&Full.StartsWith(Root,StringComparison.OrdinalIgnoreCase)&&Full[Root.Length]==Path.DirectorySeparatorChar){
                Log.Remember(Full[(Root.Length+1)..].Replace('\\','/'),Full);
                return;
            }
        }
    }

    /// <summary>履歴で戻す場所か。書き出した動画やビルドの結果、「.」で始まる場所は戻さない。</summary>
    internal static bool IsTracked(string RelativePath){
        if(Path.IsPathRooted(RelativePath)||RelativePath.Contains(':',StringComparison.Ordinal)){return false;}
        var Parts=RelativePath.Split('/','\\');
        if(Parts.Any(static Part=>Part.Length==0||Part[0]=='.')){return false;}
        return Parts.Length==1||!(Parts[0].Equals("Exports",StringComparison.OrdinalIgnoreCase)||Parts[0].Equals("bin",StringComparison.OrdinalIgnoreCase)||Parts[0].Equals("obj",StringComparison.OrdinalIgnoreCase));
    }

    private void Remember(string RelativePath,string FullPath){
        if(!IsTracked(RelativePath)){return;}
        lock(this.Gate){
            if(this.Pending.TryGetValue(RelativePath,out var Known)){
                // 画面で変えた後に、ファイルにも書く。後の中身はファイルから取る。
                this.Pending[RelativePath]=(Known.Before,null,false);
                return;
            }
            this.Pending.Add(RelativePath,(this.PutFile(FullPath),null,false));
        }
    }

    /// <summary>画面で開いているシーンを変えた。ファイルにはまだ書いていないので、前後の文を受け取る。</summary>
    internal void TextEdited(string RelativePath,string Before,string After){
        lock(this.Gate){
            var First=this.Pending.TryGetValue(RelativePath,out var Known)?Known.Before:this.Store.PutText(Before);
            this.Pending[RelativePath]=(First,this.Store.PutText(After),true);
        }
    }

    internal bool HasPending{
        get{
            lock(this.Gate){return this.Pending.Count>0;}
        }
    }

    /// <summary>前の記録から後に変わった物を取り出す。</summary>
    internal DccFileChange[] Take(){
        lock(this.Gate){
            var Changes=new List<DccFileChange>();
            foreach(var (RelativePath,Entry) in this.Pending.OrderBy(static Item=>Item.Key,StringComparer.Ordinal)){
                var After=Entry.After;
                if(!Entry.HasAfter){After=this.PutFile(Path.Combine(this.Root,RelativePath));}
                if(After!=Entry.Before){Changes.Add(new(RelativePath,Entry.Before,After));}
            }
            this.Pending.Clear();
            return [..Changes];
        }
    }

    /// <summary>置き場に書けないときも、道具の保存は続ける。その物は「控えがない」と表示される。</summary>
    private string? PutFile(string FullPath){
        try{return this.Store.PutFile(FullPath);}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return DccHistoryStore.StampOf(FullPath);}
    }
}
