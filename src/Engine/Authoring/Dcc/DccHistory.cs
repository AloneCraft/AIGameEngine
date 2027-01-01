using System.Globalization;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 1 つのゲームの道具の履歴。分岐の木（<see cref="DccHistoryTree"/>）、変えたファイルの中身の置き場、戻す処理をまとめる。
/// <para>
/// 木は <c>.cge/dcc-history.json</c>、中身は <c>.cge/dcc-history/objects</c> に置く。どちらも Git には入らない。
/// </para>
/// </summary>
internal sealed partial class DccHistory{
    internal const string Folder=".cge/dcc-history";
    /// <summary>中身を置き場に置き、印だけを状態に持つ項目の名前。</summary>
    internal const string StoredTextKey="SequenceRef";
    private const string FileName=".cge/dcc-history.json";
    private const string OutsideFolder=Folder+"/outside";
    private static readonly JsonSerializerOptions Readable=new(){WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    private readonly DccFileLog Log;
    private bool CanSave=true;

    internal string GameDirectory{get;}
    internal DccHistoryTree Tree{get;private set;}
    internal DccHistoryStore Store=>this.Log.Store;
    /// <summary>これより多い記録は、古い方から落とす。</summary>
    internal int MaxNodes{get;init;}=200;
    /// <summary>控えがこれを超えたら、古い記録から落とす。</summary>
    internal long MaxStoreBytes{get;init;}=1L<<30;
    /// <summary>開いたとき、保存したときに起きた、人に知らせること。読むと消える。</summary>
    private readonly List<string> Notices=[];

    private DccHistory(string GameDirectory,DccFileLog Log,DccHistoryTree Tree){
        this.GameDirectory=GameDirectory;
        this.Log=Log;
        this.Tree=Tree;
    }

    /// <summary>そのゲームの履歴を読み、道具の書き込みを控え始める。履歴がなければ <paramref name="Initial"/> から始める。</summary>
    internal static DccHistory Open(string GameDirectory,Func<DccProjectState> Initial,int MaxNodes=200,long MaxStoreBytes=1L<<30){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        var Log=DccFileLog.For(GameDirectory);
        var FullPath=Path.Combine(GameDirectory,FileName);
        DccHistoryTree? Tree=null;
        string? Notice=null;
        var CanSave=true;
        if(System.IO.File.Exists(FullPath)){
            try{Tree=DccHistoryTree.ReadJson(System.IO.File.ReadAllText(FullPath));}
            catch(Exception Error)when(Error is InvalidDataException or JsonException){
                var Kept=SetAside(FullPath);
                Notice=Kept==null
                    ?"履歴のファイルが壊れていて読めません。別名で残せないので、上書きしないよう、この後の履歴は保存しません。"
                    :$"履歴のファイルが壊れていて読めないため、「{Kept}」に名前を変えて残し、新しい履歴を始めました。";
                CanSave=Kept!=null;
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
                Notice="履歴のファイルを開けません。前の履歴を消さないよう、この後の履歴は保存しません。"+Error.Message;
                CanSave=false;
            }
        }
        var History=new DccHistory(GameDirectory,Log,Tree??new(Initial(),"始まり")){MaxNodes=MaxNodes,MaxStoreBytes=MaxStoreBytes,CanSave=CanSave};
        if(Notice!=null){History.Notices.Add(Notice);}
        History.MoveOldTexts();
        History.AbsorbOutside();
        return History;
    }

    /// <summary>人に知らせることを取り出す。</summary>
    internal string? TakeNotice(){
        if(this.Notices.Count==0){return null;}
        var Text=string.Join(" ",this.Notices);
        this.Notices.Clear();
        return Text;
    }

    private static string? SetAside(string FullPath){
        // 名前の最後を .json にしないので、次に読むときに、もう一度拾わない。
        var Name=Path.GetFileName(FullPath)+".壊れた控え-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture);
        try{
            System.IO.File.Move(FullPath,Path.Combine(Path.GetDirectoryName(FullPath)!,Name));
            return Path.GetDirectoryName(FileName)!.Replace('\\','/')+"/"+Name;
        }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){return null;}
    }

    /// <summary>前の版は、演出の中身を記録のたびに木へ書いていた。置き場へ移す。</summary>
    private void MoveOldTexts(){
        foreach(var Node in this.Tree.Nodes.Values){
            foreach(var Entries in Node.State.Sections.Values){
                if(Entries.Remove("SequenceJson",out var Text)){Entries[StoredTextKey]=this.Store.PutText(Text);}
            }
        }
    }

    /// <summary>道具が書いて、まだ記録していないファイルがあるか。</summary>
    internal bool HasPending=>this.Log.HasPending;

    /// <summary>道具が画面のシーンを変えたとき、前後の文を記録に入れる。</summary>
    internal void TextEdited(string RelativePath,string Before,string After)=>this.Log.TextEdited(RelativePath,Before,After);

    /// <summary>前の記録から後に道具が変えたファイルを、1 つの記録にまとめる。</summary>
    internal string Commit(string Label,string Actor,Action<DccProjectState> Mutate,string? AiPromptId=null){
        this.AbsorbOutside();
        return this.Add(Label,Actor,Mutate,this.Log.Take(),AiPromptId);
    }

    private string Add(string Label,string Actor,Action<DccProjectState> Mutate,IEnumerable<DccFileChange> Changes,string? AiPromptId=null,string? Cancels=null){
        var NodeId=this.Tree.Commit(Label,Actor,Mutate,AiPromptId,Changes,Cancels);
        this.Trim();
        this.Save();
        return NodeId;
    }

    /// <summary>まだ使っていない、AI の指示の番号。</summary>
    internal string NextPromptId(){
        var Number=this.Tree.NextNumber;
        while(this.Tree.Nodes.Values.Any(Node=>Node.AiPromptId=="ai-"+Number)){Number++;}
        return "ai-"+Number;
    }

    /// <summary>木をファイルに書く。書けなければ知らせに残す。</summary>
    internal void Save(){
        if(!this.CanSave){return;}
        try{this.Tree.SaveToFile(Path.Combine(this.GameDirectory,FileName));}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.Notices.Add("履歴を保存できませんでした。"+Error.Message);}
    }

    /// <summary>上限を超えた分だけ、古い記録と、使わなくなった控えを消す。</summary>
    private void Trim(){
        while(this.Tree.Nodes.Count>this.MaxNodes&&this.Tree.DropOldest()){}
        if(this.Store.TotalBytes<=this.MaxStoreBytes){return;}
        this.Store.KeepOnly(this.UsedStamps());
        while(this.Store.TotalBytes>this.MaxStoreBytes&&this.Tree.Nodes.Count>1){
            // 1 件ずつ控えを数え直すと遅いので、1 割ずつ落とす。
            var Dropped=0;
            while(Dropped<Math.Max(1,this.Tree.Nodes.Count/10)&&this.Tree.DropOldest()){Dropped++;}
            if(Dropped==0){return;}
            this.Store.KeepOnly(this.UsedStamps());
        }
    }

    private HashSet<string> UsedStamps(){
        var Used=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Node in this.Tree.Nodes.Values){
            foreach(var Change in Node.Changes){
                if(Change.Before!=null){Used.Add(Change.Before);}
                if(Change.After!=null){Used.Add(Change.After);}
            }
            foreach(var Entries in Node.State.Sections.Values){
                if(Entries.TryGetValue(StoredTextKey,out var Stamp)){Used.Add(Stamp);}
            }
        }
        return Used;
    }

    private sealed record OutsideRecord(string Label,DateTimeOffset At,DccFileChange[] Changes);

    /// <summary>画面の外で動く道具（MCP）の書き込みを控え始める。画面を長く開かず控えがたまり過ぎていたら、大きさに関わらず中身は控えない。</summary>
    internal static void WatchOutside(string GameDirectory){
        var Store=DccFileLog.For(GameDirectory).Store;
        if(Store.TotalBytes>1L<<30){Store.MaxFileBytes=-1;}
    }

    /// <summary>
    /// 画面の外で動く道具（MCP）が変えたファイルを、後で画面の履歴に入れるために残す。変えた物がなければ何もしない。
    /// </summary>
    internal static void LeaveForStudio(string GameDirectory,string Label){
        var Log=DccFileLog.For(GameDirectory);
        var Changes=Log.Take();
        if(Changes.Length==0){return;}
        var Target=Path.Combine(GameDirectory,OutsideFolder,DateTime.UtcNow.Ticks.ToString("D19",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N")+".json");
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        System.IO.File.WriteAllText(Target+".tmp",JsonSerializer.Serialize(new OutsideRecord(Label,DateTimeOffset.Now,Changes),Readable)+"\n");
        System.IO.File.Move(Target+".tmp",Target);
    }

    /// <summary>画面の外の道具が残した記録を、履歴に入れる。</summary>
    /// <returns>入れた件数。</returns>
    internal int AbsorbOutside(){
        var Waiting=new DirectoryInfo(Path.Combine(this.GameDirectory,OutsideFolder));
        if(!this.CanSave||!Waiting.Exists){return 0;}
        var Added=0;
        foreach(var Item in Waiting.GetFiles("*.json").OrderBy(static Item=>Item.Name,StringComparer.Ordinal)){
            try{
                var Record=JsonSerializer.Deserialize<OutsideRecord>(System.IO.File.ReadAllText(Item.FullName),Readable);
                if(Record?.Changes==null||Record.Changes.Any(static Change=>Change?.Path==null||!DccFileLog.IsTracked(Change.Path))){throw new InvalidDataException();}
                // 先に消す。消せない物を入れると、次に開いたときに 2 つになる。
                Item.Delete();
                this.Store.Recount();
                this.Add(Record.Label??"画面の外の道具","AI",static _=>{},Record.Changes,this.NextPromptId());
                Added++;
            }catch(Exception Error)when(Error is InvalidDataException or JsonException){
                SetAside(Item.FullName);
                this.Notices.Add("画面の外の道具が残した記録が壊れていて、履歴に入れられませんでした。");
            }catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){
                this.Notices.Add("画面の外の道具が残した記録を読めませんでした。"+Error.Message);
                break;
            }
        }
        return Added;
    }
}
