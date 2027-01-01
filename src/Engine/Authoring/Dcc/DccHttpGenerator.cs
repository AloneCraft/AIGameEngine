using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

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
            throw new ArgumentException("送り先の名前がありません。");
        }
        // 鍵を送るので、暗号にしない http は、この PC の中だけに限る。
        if(!Uri.TryCreate(Config.EndpointUrl,UriKind.Absolute,out var Parsed)||!(Parsed.Scheme=="https"||Parsed.Scheme=="http"&&Parsed.IsLoopback)){
            throw new ArgumentException("送り先は https:// で始まる URL を書いてください。");
        }
        // 鍵そのものを書いた人がいても、画面や記録に出さない。
        if(string.IsNullOrWhiteSpace(Config.ApiKeyEnvVar)||Config.ApiKeyEnvVar.Length>64||!Config.ApiKeyEnvVar.All(static Letter=>char.IsAsciiLetterOrDigit(Letter)||Letter=='_')){
            throw new ArgumentException("鍵の環境変数は、英字、数字、「_」の名前で書いてください。鍵そのものは書かないでください。");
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
            throw new UnauthorizedAccessException("送る内容と金額を確かめて、承認してから実行してください。");
        }
        string? ApiKey=null;
        if(!string.IsNullOrWhiteSpace(this.Config.ApiKeyEnvVar)){ApiKey=this.ReadEnv(this.Config.ApiKeyEnvVar);}
        if(string.IsNullOrWhiteSpace(ApiKey)){
            throw new InvalidOperationException($"環境変数「{this.Config.ApiKeyEnvVar}」に鍵がありません。Windows の環境変数に入れて、Studio を開き直してください。");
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
            throw new HttpRequestException($"相手のサービスが断りました（HTTP {(int)Response.StatusCode} {Response.ReasonPhrase}）。");
        }
        return await Response.Content.ReadAsByteArrayAsync(Token).ConfigureAwait(false);
    }
}
