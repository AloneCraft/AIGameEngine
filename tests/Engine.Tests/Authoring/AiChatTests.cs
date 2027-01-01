using System.Diagnostics;
using AIGameEngine.Editor;

namespace AIGameEngine.Authoring.Tests;

public sealed class AiChatTests{
    private static ProcessStartInfo Prepare(AiService Service,string Model="",string Effort="",string Address="",string? Key=null)=>
        AiChat.Prepare(new(new(Service,Model,Effort,Address),Key,new("E:/engine","E:/games/.ai-review-x",null),"ゲーム","依頼"),"ai.exe",["Studio.Desktop.dll","--mcp"]);

    [Fact,Trait("Category","Unit")]public void Prepare_(){
        {
            //Codex では、利用者の設定を読ませず、道具の呼び出しを許す
            var Info=Prepare(AiService.Codex,"gpt-x","low");
            Assert.Contains("--ignore-user-config",Info.ArgumentList);
            Assert.Contains("mcp_servers.aigameengine.default_tools_approval_mode=\"approve\"",Info.ArgumentList);
            Assert.Contains("model_reasoning_effort=\"low\"",Info.ArgumentList);
            Assert.Equal("gpt-x",Info.ArgumentList[Info.ArgumentList.IndexOf("--model")+1]);
            Assert.DoesNotContain(Info.ArgumentList,static Item=>Item.Contains("model_provider",StringComparison.Ordinal));
        }
        {
            //API キーは環境変数だけで渡し、引数には出さない
            var OpenAi=Prepare(AiService.OpenAi,Key:"test-key-1");
            Assert.DoesNotContain(OpenAi.ArgumentList,static Item=>Item.Contains("test-key-1",StringComparison.Ordinal));
            Assert.Contains("test-key-1",OpenAi.Environment.Values);
            //「OpenAI」という名前だと、Codex が中身を圧縮し、互換サービスが読めない
            Assert.DoesNotContain(OpenAi.ArgumentList,static Item=>Item.Contains("name=\"OpenAI\"",StringComparison.Ordinal));
            Assert.Contains("model_providers.studio.base_url=\"https://api.openai.com/v1\"",OpenAi.ArgumentList);
            var Anthropic=Prepare(AiService.Anthropic,Key:"test-key-2");
            Assert.DoesNotContain(Anthropic.ArgumentList,static Item=>Item.Contains("test-key-2",StringComparison.Ordinal));
            Assert.Equal("test-key-2",Anthropic.Environment["ANTHROPIC_API_KEY"]);
        }
        {
            //ログインで使う Claude には、キーを渡さない
            var Info=Prepare(AiService.Claude,"opus","high");
            Assert.False(Info.Environment.ContainsKey("ANTHROPIC_API_KEY"));
            Assert.Equal("high",Info.ArgumentList[Info.ArgumentList.IndexOf("--effort")+1]);
        }
        {
            //LM Studio では、つなぐ先を変え、考える深さは渡さない
            var Info=Prepare(AiService.LmStudio,"local","high","http://127.0.0.1:9/");
            Assert.Equal("http://127.0.0.1:9",Info.Environment["ANTHROPIC_BASE_URL"]);
            Assert.DoesNotContain("--effort",Info.ArgumentList);
        }
        {
            //ほかの接続先へ、作者の Claude のログインを渡さない
            Environment.SetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN","test-login");
            try{
                foreach(var Service in new[]{AiService.LmStudio,AiService.Anthropic}){
                    var Info=Prepare(Service,"m",Key:"k");
                    Assert.DoesNotContain("test-login",Info.Environment.Values);
                    Assert.StartsWith(Path.Combine("E:/games/.ai-review-x"),Info.Environment["CLAUDE_CONFIG_DIR"],StringComparison.Ordinal);
                }
                Assert.Contains("test-login",Prepare(AiService.Claude).Environment.Values);
            }finally{Environment.SetEnvironmentVariable("CLAUDE_CODE_OAUTH_TOKEN",null);}
        }
    }

    [Fact,Trait("Category","Unit")]public void TopSetting(){
        string[] Lines=["# 説明","model = \"gpt-x\"  # 既定","[profiles.a]","effort = \"low\""];
        Assert.Equal("gpt-x",AiChat.TopSetting(Lines,"model"));
        //見出しの中の設定は読まない
        Assert.Equal("",AiChat.TopSetting(Lines,"effort"));
    }

    [Fact,Trait("Category","Unit")]public void CodexModels(){
        var Found=AiChat.CodexModels("""{"models":[{"slug":"a","display_name":"A","visibility":"list","supported_reasoning_levels":[{"effort":"low"},{"effort":"ultra"}]},{"slug":"b","display_name":"B","visibility":"hide","supported_reasoning_levels":[]}]}""");
        var Only=Assert.Single(Found);
        Assert.Equal(("a","A"),(Only.Id,Only.Title));
        Assert.Equal(["low","ultra"],Only.Efforts);
    }

    [Fact,Trait("Category","Unit")]public void CheckAddress(){
        AiConnection.CheckAddress("https://example.com/v1",true);
        AiConnection.CheckAddress("http://127.0.0.1:1234",true);
        AiConnection.CheckAddress("http://192.168.0.2:1234",false);
        //キーを、暗号化しない通信で外へ送らない
        Assert.Throws<ArgumentException>(static()=>AiConnection.CheckAddress("http://example.com",true));
        Assert.Throws<ArgumentException>(static()=>AiConnection.CheckAddress("",false));
        Assert.Throws<ArgumentException>(static()=>AiConnection.CheckAddress("file:///c:/x",false));
    }
}

public sealed class AiTranscriptTests{
    [Fact,Trait("Category","Unit")]public void Read(){
        {
            //Codex の出力
            var Steps=new List<AiStep>();
            var Transcript=new AiTranscript(AiRunner.Codex,Steps.Add);
            Transcript.Read("起動のお知らせ");
            Transcript.Read("""{"type":"item.started","item":{"id":"1","type":"mcp_tool_call","tool":"studio_move_view","arguments":{"up":1}}}""");
            Transcript.Read("""{"type":"item.completed","item":{"id":"1","type":"mcp_tool_call","tool":"studio_move_view","result":{"content":[{"type":"text","text":"{\"a\":\"\\u3042\"}"},{"type":"image"}]},"error":null,"status":"completed"}}""");
            Transcript.Read("""{"type":"item.completed","item":{"id":"2","type":"mcp_tool_call","tool":"x","result":null,"error":{"message":"断った"},"status":"failed"}}""");
            Transcript.Read("""{"type":"item.completed","item":{"id":"3","type":"agent_message","text":"動かしました"}}""");
            Transcript.Read("""{"type":"turn.completed","usage":{"input_tokens":100,"cached_input_tokens":40,"output_tokens":7}}""");
            Assert.Equal([new AiStep.Called("1","studio_move_view","""{"up":1}"""),new AiStep.Answered("1",true,"{\"a\":\"あ\"}\n（image）"),new AiStep.Answered("2",false,"断った"),new AiStep.Said("動かしました")],Steps);
            Assert.Equal(new AiUsage(100,40,7),Transcript.Usage);
            Assert.Equal("動かしました",Transcript.Text);
            Transcript.Read("""{"type":"turn.failed","error":{"message":"上限"}}""");
            Assert.Equal("上限",Transcript.Failure);
        }
        {
            //Claude Code の出力。再利用した分も入力に数える
            var Steps=new List<AiStep>();
            var Transcript=new AiTranscript(AiRunner.Claude,Steps.Add);
            Transcript.Read("""{"type":"assistant","message":{"content":[{"type":"tool_use","id":"t","name":"mcp__aigameengine__studio_get_view","input":{}},{"type":"text","text":"見ます"}]}}""");
            Transcript.Read("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t","is_error":true,"content":"だめ"}]}}""");
            Transcript.Read("""{"type":"result","is_error":false,"result":"見ます","usage":{"input_tokens":3,"cache_creation_input_tokens":10,"cache_read_input_tokens":20,"output_tokens":5}}""");
            Assert.Equal([new AiStep.Called("t","studio_get_view","{}"),new AiStep.Said("見ます"),new AiStep.Answered("t",false,"だめ")],Steps);
            Assert.Equal(new AiUsage(33,20,5),Transcript.Usage);
            Assert.Null(Transcript.Failure);
        }
    }
}

public sealed class AiKeyStoreTests{
    [Fact,Trait("Category","Unit")]public void Save(){
        if(!OperatingSystem.IsWindows()){return;}
        var Name="test-"+Guid.NewGuid().ToString("N");
        try{
            Assert.Null(AiKeyStore.ReadSaved(Name));
            AiKeyStore.Save(Name,"見本の値");
            Assert.Equal("見本の値",AiKeyStore.ReadSaved(Name));
        }finally{AiKeyStore.Delete(Name);}
        Assert.Null(AiKeyStore.ReadSaved(Name));
        //無い物を消しても失敗しない
        AiKeyStore.Delete(Name);
    }
}

public sealed class McpEntryTests{
    [Fact,Trait("Category","Unit")]public void TellKinds(){
        using var Schema=System.Text.Json.JsonDocument.Parse("""{"type":"object","properties":{"name":{"type":"string"},"plan":true,"request":{"description":"d"},"value":{"description":"v"}}}""");
        var Given=AIGameEngine.Mcp.McpEntry.TellKinds(Schema.RootElement).GetProperty("properties");
        Assert.Equal("string",Given.GetProperty("name").GetProperty("type").GetString());
        Assert.Equal("object",Given.GetProperty("plan").GetProperty("type").GetString());
        Assert.Equal("d",Given.GetProperty("request").GetProperty("description").GetString());
        Assert.Equal("object",Given.GetProperty("request").GetProperty("type").GetString());
        Assert.Equal(6,Given.GetProperty("value").GetProperty("type").GetArrayLength());
    }
}

public sealed class AiGuardTests{
    [Fact,Trait("Category","Unit")]public void NeedsAuthor(){
        //消す、捨てる、閉じる操作は、絵か言葉で見分ける
        foreach(var (Icon,Label) in new[]{("trash","何かの操作"),("bin","ごみ箱へ"),("close","案を捨てる"),("close","終了"),("","今の並びで上書き"),("close","声を外す"),("mic","マイクで録音する"),("forward","破棄して切り替える")}){
            Assert.True(AiGuard.NeedsAuthor(Icon,Label),Label);
        }
        //何度でもやり直せる操作は、止めない
        foreach(var (Icon,Label) in new[]{("undo","元に戻す"),("save","保存"),("run","実行"),("cube","軽い表示"),("plus","空の物を追加")}){
            Assert.False(AiGuard.NeedsAuthor(Icon,Label),Label);
        }
        Assert.False(AiGuard.NeedsAuthor(null,"次へ"));
    }
}

public sealed class AiGuideStepTests{
    [Fact,Trait("Category","Unit")]public void Parse(){
        var (Title,Steps)=AiGuideStep.Parse(["保存のしかた","保存","ここを押す","","3D 画面で右ドラッグする"]);
        Assert.Equal("保存のしかた",Title);
        Assert.Equal([new("保存","ここを押す"),new("","3D 画面で右ドラッグする")],Steps);
        //手順がない、組になっていない、説明がない
        Assert.Throws<ArgumentException>(static()=>AiGuideStep.Parse(["題"]));
        Assert.Throws<ArgumentException>(static()=>AiGuideStep.Parse(["題","保存"]));
        Assert.Throws<ArgumentException>(static()=>AiGuideStep.Parse(["題","保存"," "]));
    }
}
