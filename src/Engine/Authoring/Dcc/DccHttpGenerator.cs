using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 外部生成 HTTP API の接続設定。API キー本体は保持せず、環境変数名だけを参照する。
/// </summary>
public sealed record DccHttpGeneratorConfig(
    string ProviderName,
    string EndpointUrl,
    string ModelName,
    string ApiKeyEnvVar="AIGE_EXTERNAL_AI_KEY");

/// <summary>
/// <see cref="DccExternalGeneratorGateway"/> の承認ゲート越しに呼び出す実 HTTP API プロバイダー。
/// OpenAI 互換（JSON POST）または任意の REST 生成エンドポイントへ接続し、認証キーはメモリ上のみで使用する。
/// </summary>
public sealed class DccHttpExternalGenerator:IExternalGenerator {
    private readonly DccHttpGeneratorConfig Config;
    private readonly HttpClient Client;
    private readonly Func<string,string?> ReadEnv;

    public string ProviderName=>this.Config.ProviderName;

    public DccHttpExternalGenerator(DccHttpGeneratorConfig Config,HttpClient? Client=null,Func<string,string?>? ReadEnv=null){
        ArgumentNullException.ThrowIfNull(Config);
        if(string.IsNullOrWhiteSpace(Config.ProviderName)){
            throw new ArgumentException(T("送り先の名前がありません。","The destination has no name.","El destino no tiene nombre.","发送目标没有名称。","보낼 곳의 이름이 없습니다."));
        }
        // 鍵を送るので、暗号にしない http は、この PC の中だけに限る。
        if(!Uri.TryCreate(Config.EndpointUrl,UriKind.Absolute,out var Parsed)||!(Parsed.Scheme=="https"||Parsed.Scheme=="http"&&Parsed.IsLoopback)){
            throw new ArgumentException(T("送り先は https:// で始まる URL を書いてください。","Enter a destination URL starting with https://.","Escribe una URL de destino que empiece por https://.","发送目标请填写以 https:// 开头的 URL。","보낼 곳은 https://로 시작하는 URL을 적으세요."));
        }
        // 鍵そのものを書いた人がいても、画面や記録に出さない。
        if(string.IsNullOrWhiteSpace(Config.ApiKeyEnvVar)||Config.ApiKeyEnvVar.Length>64||!Config.ApiKeyEnvVar.All(static Letter=>char.IsAsciiLetterOrDigit(Letter)||Letter=='_')){
            throw new ArgumentException(T("鍵の環境変数は、英字、数字、「_」の名前で書いてください。鍵そのものは書かないでください。","Enter the key’s environment variable name using letters, digits, and “_”. Do not enter the key itself.","Escribe el nombre de la variable de entorno de la clave con letras, dígitos y “_”. No escribas la clave.","密钥的环境变量请用字母、数字和“_”组成的名称。请勿填写密钥本身。","키의 환경 변수는 영문자, 숫자, '_'로 된 이름을 적으세요. 키 자체는 적지 마세요."));
        }
        this.Config=Config;
        this.Client=Client??new HttpClient{Timeout=TimeSpan.FromMinutes(5)};
        this.ReadEnv=ReadEnv??Environment.GetEnvironmentVariable;
    }

    public byte[] Generate(DccExternalGenerationRequest Request)=>this.GenerateAsync(Request,CancellationToken.None).GetAwaiter().GetResult();

    /// <returns>受け取った応答。画像の場所だけが返ったときは、そこから受け取った中身。</returns>
    public async Task<byte[]> GenerateAsync(DccExternalGenerationRequest Request,CancellationToken Token){
        ArgumentNullException.ThrowIfNull(Request);
        if(!Request.AuthorApproved){
            throw new UnauthorizedAccessException(T("送る内容と金額を確かめて、承認してから実行してください。","Check what will be sent and the cost, approve, then run.","Revisa lo que se enviará y el coste, apruébalo y ejecuta.","请确认发送内容和金额，批准后再执行。","보낼 내용과 금액을 확인하고 승인한 뒤 실행하세요."));
        }
        string? ApiKey=null;
        if(!string.IsNullOrWhiteSpace(this.Config.ApiKeyEnvVar)){ApiKey=this.ReadEnv(this.Config.ApiKeyEnvVar);}
        if(string.IsNullOrWhiteSpace(ApiKey)){
            throw new InvalidOperationException(T($"環境変数「{this.Config.ApiKeyEnvVar}」に鍵がありません。Windows の環境変数に入れて、Studio を開き直してください。",$"The environment variable “{this.Config.ApiKeyEnvVar}” has no key. Set it in Windows environment variables and reopen Studio.",$"La variable de entorno “{this.Config.ApiKeyEnvVar}” no tiene clave. Añádela en las variables de entorno de Windows y vuelve a abrir Studio.",$"环境变量“{this.Config.ApiKeyEnvVar}”中没有密钥。请在 Windows 环境变量中设置后重新打开 Studio。",$"환경 변수 '{this.Config.ApiKeyEnvVar}'에 키가 없습니다. Windows 환경 변수에 넣고 Studio를 다시 여세요."));
        }
        var Model=Request.ModelName;
        if(string.IsNullOrWhiteSpace(Model)){Model=this.Config.ModelName;}
        // 許諾や金額はこちらの控えで、相手の知らない項目を送ると断られることがあるため、送らない。
        var BodyJson=JsonSerializer.Serialize(new{model=Model,prompt=Request.Prompt});

        using var HttpReq=new HttpRequestMessage(HttpMethod.Post,this.Config.EndpointUrl){
            Content=new StringContent(BodyJson,Encoding.UTF8,"application/json")
        };
        HttpReq.Headers.Authorization=new AuthenticationHeaderValue("Bearer",ApiKey);
        var Bytes=await this.ReceiveAsync(HttpReq,Token).ConfigureAwait(false);
        if(DccGeneratedMedia.Read(Bytes).Count>0||DccGeneratedMedia.LinkIn(Bytes) is not {} Link){return Bytes;}
        // 受け取り先は別の会社のこともあるので、鍵は付けない。
        using var Follow=new HttpRequestMessage(HttpMethod.Get,Link);
        return await this.ReceiveAsync(Follow,Token).ConfigureAwait(false);
    }
    private async Task<byte[]> ReceiveAsync(HttpRequestMessage Message,CancellationToken Token){
        using var Response=await this.Client.SendAsync(Message,Token).ConfigureAwait(false);
        if(!Response.IsSuccessStatusCode){
            // 応答の中身には秘密が入ることがあるため、番号だけを伝える。
            throw new HttpRequestException(T($"相手のサービスが断りました（HTTP {(int)Response.StatusCode} {Response.ReasonPhrase}）。",$"The service refused (HTTP {(int)Response.StatusCode} {Response.ReasonPhrase}).",$"El servicio rechazó la solicitud (HTTP {(int)Response.StatusCode} {Response.ReasonPhrase}).",$"对方服务拒绝了请求（HTTP {(int)Response.StatusCode} {Response.ReasonPhrase}）。",$"상대 서비스가 거부했습니다(HTTP {(int)Response.StatusCode} {Response.ReasonPhrase})."));
        }
        return await Response.Content.ReadAsByteArrayAsync(Token).ConfigureAwait(false);
    }
}
