namespace AIGameEngine.Editor;

/// <summary>AI と話すときに起動する道具。どちらも、MCP の呼び出しと続きのやり取りを自分で進める。</summary>
internal enum AiRunner{Codex,Claude}

/// <summary>AI の接続先。</summary>
/// <param name="KeyVariable">キーを渡す環境変数。キーが要らない接続先では null。</param>
internal sealed record AiService(string Id,string Title,string Detail,AiRunner Runner,string? KeyVariable=null,string? Address=null){
    internal static readonly AiService Codex=new("codex","Codex","ChatGPT のログインを使う",AiRunner.Codex);
    internal static readonly AiService Claude=new("claude","Claude","Claude Code のログインを使う",AiRunner.Claude);
    internal static readonly AiService OpenAi=new("openai","OpenAI","自分の API キーを使う",AiRunner.Codex,"OPENAI_API_KEY","https://api.openai.com/v1");
    internal static readonly AiService Anthropic=new("anthropic","Anthropic","自分の API キーを使う",AiRunner.Claude,"ANTHROPIC_API_KEY");
    internal static readonly AiService LmStudio=new("lmstudio","LM Studio","この PC のモデルを使う",AiRunner.Claude,null,"http://127.0.0.1:1234");
    internal static readonly AiService[] All=[Codex,Claude,OpenAi,Anthropic,LmStudio];
    internal static AiService Find(string? Id)=>All.FirstOrDefault(Item=>Item.Id==Id)??Codex;

    /// <summary>考える深さを選べるか。手元のモデルには、共通の段がない。</summary>
    internal bool HasEffort=>this!=LmStudio;
}

/// <summary>接続先と、そこで使うモデルと考える深さ。空なら、接続先の既定に任せる。</summary>
internal sealed record AiConnection(AiService Service,string Model="",string Effort="",string Address=""){
    internal string Root=>(this.Address.Length>0?this.Address:this.Service.Address??"").TrimEnd('/');

    /// <summary>つなぐ先として使えるか。キーを、暗号化しない通信で外へ送らせない。</summary>
    internal static void CheckAddress(string Address,bool SendsKey){
        if(!Uri.TryCreate(Address,UriKind.Absolute,out var Found)||Found.Scheme is not ("http" or "https")){throw new ArgumentException("つなぐ先は、https:// か http:// で始まる URL にしてください。");}
        if(SendsKey&&Found.Scheme=="http"&&!Found.IsLoopback){throw new ArgumentException("API キーを使う接続先は、https:// にしてください。http:// は、この PC の中だけで使えます。");}
    }

    internal static string EffortTitle(string Effort)=>Effort switch{
        ""=>"既定",
        "low"=>"低",
        "medium"=>"中",
        "high"=>"高",
        "xhigh"=>"特高",
        "max"=>"最大",
        "ultra"=>"極大",
        _=>Effort,
    };
}

/// <summary>使ったトークン。入力には、前の分を再利用した数も含む。</summary>
internal readonly record struct AiUsage(long Input,long Reused,long Output){
    public static AiUsage operator+(AiUsage Left,AiUsage Right)=>new(Left.Input+Right.Input,Left.Reused+Right.Reused,Left.Output+Right.Output);
    public override string ToString()=>$"入力 {this.Input:N0}（うち再利用 {this.Reused:N0}）・出力 {this.Output:N0}";
}
