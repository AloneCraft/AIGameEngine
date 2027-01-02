using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Editor;

/// <summary>AI と話すときに起動する道具。どちらも、MCP の呼び出しと続きのやり取りを自分で進める。</summary>
internal enum AiRunner{Codex,Claude}

/// <summary>AI の接続先。</summary>
/// <param name="KeyVariable">キーを渡す環境変数。キーが要らない接続先では null。</param>
internal sealed record AiService(string Id,string Title,Func<string>Describe,AiRunner Runner,string? KeyVariable=null,string? Address=null){
    /// <summary>今の表示言語の説明。</summary>
    internal string Detail=>this.Describe();
    internal static readonly AiService Codex=new("codex","Codex",()=>T("ChatGPT のログインを使う","Uses the ChatGPT login","Usa el inicio de sesión de ChatGPT","使用 ChatGPT 登录","ChatGPT 로그인을 사용"),AiRunner.Codex);
    internal static readonly AiService Claude=new("claude","Claude",()=>T("Claude Code のログインを使う","Uses the Claude Code login","Usa el inicio de sesión de Claude Code","使用 Claude Code 登录","Claude Code 로그인을 사용"),AiRunner.Claude);
    internal static readonly AiService OpenAi=new("openai","OpenAI",()=>T("自分の API キーを使う","Uses your own API key","Usa su propia clave de API","使用自己的 API 密钥","내 API 키를 사용"),AiRunner.Codex,"OPENAI_API_KEY","https://api.openai.com/v1");
    internal static readonly AiService Anthropic=new("anthropic","Anthropic",()=>T("自分の API キーを使う","Uses your own API key","Usa su propia clave de API","使用自己的 API 密钥","내 API 키를 사용"),AiRunner.Claude,"ANTHROPIC_API_KEY");
    internal static readonly AiService LmStudio=new("lmstudio","LM Studio",()=>T("この PC のモデルを使う","Uses a model on this PC","Usa un modelo de este PC","使用本机模型","이 PC의 모델을 사용"),AiRunner.Claude,null,"http://127.0.0.1:1234");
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
        if(!Uri.TryCreate(Address,UriKind.Absolute,out var Found)||Found.Scheme is not ("http" or "https")){throw new ArgumentException(T("つなぐ先は、https:// か http:// で始まる URL にしてください。","The endpoint must be a URL starting with https:// or http://.","La dirección debe ser una URL que empiece por https:// o http://.","连接地址须是以 https:// 或 http:// 开头的 URL。","연결 주소는 https://나 http://로 시작하는 URL이어야 합니다."));}
        if(SendsKey&&Found.Scheme=="http"&&!Found.IsLoopback){throw new ArgumentException(T("API キーを使う接続先は、https:// にしてください。http:// は、この PC の中だけで使えます。","Endpoints that use an API key must use https://. http:// works only within this PC.","Las conexiones con clave de API deben usar https://. http:// solo dentro de este PC.","使用 API 密钥的连接须为 https://。http:// 仅能在本机内使用。","API 키를 쓰는 연결은 https://여야 합니다. http://는 이 PC 안에서만 쓸 수 있습니다."));}
    }

    internal static string EffortTitle(string Effort)=>Effort switch{
        ""=>T("既定","Default","Predeterminado","默认","기본"),
        "low"=>T("低","Low","Bajo","低","낮음"),
        "medium"=>T("中","Medium","Medio","中","중간"),
        "high"=>T("高","High","Alto","高","높음"),
        "xhigh"=>T("特高","Extra high","Muy alto","特高","매우 높음"),
        "max"=>T("最大","Max","Máximo","最大","최대"),
        "ultra"=>T("極大","Ultra","Ultra","极大","극대"),
        _=>Effort,
    };
}

/// <summary>使ったトークン。入力には、前の分を再利用した数も含む。</summary>
internal readonly record struct AiUsage(long Input,long Reused,long Output){
    public static AiUsage operator+(AiUsage Left,AiUsage Right)=>new(Left.Input+Right.Input,Left.Reused+Right.Reused,Left.Output+Right.Output);
    public override string ToString()=>T($"入力 {this.Input:N0}（うち再利用 {this.Reused:N0}）・出力 {this.Output:N0}",$"Input {this.Input:N0} (reused {this.Reused:N0}) · output {this.Output:N0}",$"Entrada {this.Input:N0} (reutilizados {this.Reused:N0}) · salida {this.Output:N0}",$"输入 {this.Input:N0}（其中复用 {this.Reused:N0}）· 输出 {this.Output:N0}",$"입력 {this.Input:N0}(그중 재사용 {this.Reused:N0}) · 출력 {this.Output:N0}");
}
