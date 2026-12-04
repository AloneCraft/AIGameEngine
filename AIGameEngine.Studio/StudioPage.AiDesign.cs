using System.Text.Json;
using AIGameEngine.Authoring;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private readonly List<(string Request,string Answer)> AiDesignConversation=[];
    private string? AiDesignGame;

    private async void DiscussAiDesign(object Sender,RoutedEventArgs Args){
        var Request=this.Prompt.Text.Trim();
        if(Request.Length==0||this.AiSceneRequest!=null||this.Reviewing){return;}
        if(Request.Length>4000){this.Status.Text="指示は4000文字以内で入力してください。";return;}
        var Game=this.Game;
        if(this.AiDesignGame!=Game){
            this.AiDesignConversation.Clear();
            this.AiDesignGame=Game;
        }
        using var Lifetime=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);
        this.AiSceneRequest=Lifetime;
        this.SetAiRequestButtons(true);
        this.AppendAiSceneHistory("企画相談　"+Request);
        try{
            var Context=JsonSerializer.Serialize(new{
                project=Game,
                scene=this.OpenScenePath,
                history=this.AiDesignConversation.Select(Turn=>new{Turn.Request,Turn.Answer}),
                request=Request
            });
            var Instructions="""
                AIGameEngine Studio でゲームとソフトウェアの設計を相談する相手です。
                作成や編集はせず、ファイルと外部ツールを使用せず、日本語のプレーンテキストで答えてください。
                JSON はこの会話のデータであり、request が今回の依頼です。
                全体設計では幅優先で、体験・コアループ・レベル・入力・ルール・UI・アセット・技術・検証を浅く一巡してください。
                レベル設計では、プレイヤーの導線、開始地点、目印、課題、報酬、出口と、最初に試す配置を扱ってください。
                確定事項、検証を要する仮説、未決事項を区別してください。新しい発想は仮説として記録し、次の小さな実験で扱ってください。
                「N人で作る」「N人で開発する」は制作チームの人数として扱ってください。プレイ人数と協力・対戦の有無は依頼に明示されたときに確定します。
                実装方法は開発人数と工程に合わせて選び、担当と受入条件を具体化してください。
                判断に必要な情報が不足している場合は、一番影響の大きい質問を一つだけ聞いてください。
                シーン配置に進める場合は、確認済みの範囲で、次に「シーンのプランを作成」へ渡せる短い指示を示してください。
                回答は3500文字以内。
                """;
            IAiScenePlanner Planner=CodexScenePlanner.FromEnvironment();
            var Answer=await Planner.ProposeAsync(Instructions+"\n"+Context,null,Lifetime.Token);
            Lifetime.Token.ThrowIfCancellationRequested();
            if(this.Game!=Game){throw new IOException("相談中にプロジェクトが切り替わりました。");}
            if(Answer.Length>4000){throw new InvalidDataException("企画相談の応答が長すぎます。");}
            this.AiDesignConversation.Add((Request,Answer));
            if(this.AiDesignConversation.Count>6){this.AiDesignConversation.RemoveAt(0);}
            this.AppendAiSceneHistory("AI　"+Answer);
            if(this.Prompt.Text.Trim()==Request){this.Prompt.Text="";}
            this.Status.Text="企画相談の応答を受信しました。";
        }catch(OperationCanceledException) when(Lifetime.IsCancellationRequested){
            this.Status.Text="AI の企画相談を取り消しました。";
            this.AppendAiSceneHistory(this.Status.Text);
        }catch(Exception Error){
            this.ShowError(Error);
            this.AppendAiSceneHistory("企画相談に失敗しました。 "+Error.Message);
        }finally{
            this.AiSceneRequest=null;
            this.SetAiRequestButtons(false);
        }
    }

    private void SetAiRequestButtons(bool Busy){
        this.ProposeAiSceneButton.IsEnabled=!Busy;
        this.DiscussAiDesignButton.IsEnabled=!Busy;
        this.SendPromptButton.IsEnabled=!Busy;
        this.CancelAiSceneButton.IsEnabled=Busy;
    }
}
