using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>AI の会話からの指示の実行と、結果の表示。</summary>
public sealed partial class StudioPage{
    /// <summary>作る指示を 1 つ実行し、履歴に残す。シーンには、手で置くときと同じ道で置く。</summary>
    private string RunDccAiCreate(string GameName,DccAiParsedCommand Parsed,string Request,string PromptId){
        if(Parsed.Kind==DccAiCommandKind.TimelineExport&&Parsed.AssetName.Length==0){
            if(Parsed.Options?.Count>0){throw new InvalidOperationException("長さは、保存した演出の名前を「」で書いたときだけ指定できます。");}
            // 名前がなければ、今開いている演出を動画にする。結果はタイムラインに出る。
            this.SetCenter(Center.Timeline);
            this.WriteTimelineVideo();
            return "開いている演出の動画を書き出しています。進み具合と結果は、タイムラインに出ます。";
        }
        var Made=DccAiCommandService.RunCreate(this.Workspace,GameName,Parsed,this.OpenSceneFor(Parsed.AssetName))
            ??throw new InvalidOperationException("この指示は、まだ会話から実行できません。");
        this.RefreshFilesIfOpen();
        if(Parsed.Kind==DccAiCommandKind.UiHud){this.InvalidateGameScreens();}
        this.RecordDccHistory("AI",$"AI: {DccAiCommandService.LabelOf(Parsed.Kind)} ({Parsed.AssetName})","AI",
            new Dictionary<string,string>{["Kind"]=Parsed.Kind.ToString(),["AssetName"]=Parsed.AssetName,["LastAsset"]=Made.AssetPath,["Prompt"]=Request},AiPromptId:PromptId);
        return Made.Summary;
    }

    /// <summary>道具の履歴を、会話の指示で動かす。</summary>
    private bool TryMoveDccHistory(string Request,DccAiCommandKind Kind){
        try{
            var History=this.OpenDccHistory();
            History.Settle();
            var (Plan,What,Nothing)=Kind switch{
                DccAiCommandKind.Undo=>(History.PlanUndo(this),"履歴を 1 つ元に戻しました","これより前の、道具の履歴はありません。シーンの編集は、上の「元に戻す」で戻せます。"),
                DccAiCommandKind.Redo=>(History.PlanRedo(this),"履歴を 1 つやり直しました",""),
                _=>(History.PlanUndoAi(this),"AI の変更を取り消しました","取り消せる AI の変更はありません。")
            };
            if(Plan==null){
                // 「やり直して」は、直前の返事への不満かもしれない。やり直せる記録がなければ AI に渡す。
                if(Nothing.Length==0&&!Request.StartsWith('/')){return false;}
                this.ShowDccAiReply(Request,Nothing.Length>0?Nothing:"やり直せる、道具の履歴はありません。","戻していません");
                return true;
            }
            var HandEdits=Plan.Items.Count(static Item=>Item.HandEdit.Has);
            var Text=this.RunDccRestore(Plan,What);
            if(HandEdits>0){Text+="。手で直した物も戻すときは、ツールの「履歴」の画面から選んでください。";}
            this.ShowDccAiReply(Request,Text,Text);
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.ShowDccAiFailure(Request,Error.Message);
        }
        return true;
    }

    /// <summary>できた物と、できなかった物を並べて出す。</summary>
    private void ShowDccAiResults(string Request,List<string> Replies,List<string> Failures,string PromptId){
        var Failed=string.Join("\n- ",Failures);
        if(Failures.Count==0){
            var Done=Replies.Count==1?Replies[0]:$"一括実行完了（{Replies.Count} 件 · 履歴 ID {PromptId}）:\n- "+string.Join("\n- ",Replies);
            this.ShowDccAiReply(Request,Done,Replies.Count==1?Replies[0]:$"{Replies.Count} 件を全部終えました");
            return;
        }
        if(Replies.Count==0){
            this.ShowDccAiFailure(Request,Failures.Count==1?Failures[0]:$"{Failures.Count} 件とも失敗しました。\n- "+Failed);
            return;
        }
        this.ShowDccAiFailure(Request,$"{Replies.Count} 件はできて、{Failures.Count} 件は失敗しました（履歴 ID {PromptId}）。\nできた物:\n- {string.Join("\n- ",Replies)}\n失敗した物:\n- {Failed}");
    }

    /// <summary>AI が作業コピーで変えた物を取り込み、後で「AI 案を取消」で戻せるように、履歴へ 1 つの記録として残す。</summary>
    private void ApplyAiReview(GameChangeReview Review,(Document Before,string After)[] Documents,AssetChange[] Assets,string Request){
        var History=this.OpenDccHistory();
        History.Settle();
        var PromptId=this.NextAiPromptHistoryId();
        foreach(var PathName in Documents.Select(static Change=>Change.Before.Path).Concat(Assets.Select(static Change=>Change.Path))){
            DccFileLog.BeforeWrite(Path.Combine(this.CurrentGameDirectory(),PathName));
        }
        Review.Apply(Documents,Assets);
        var Title=Request.ReplaceLineEndings(" ");
        if(Title.Length>40){Title=Title[..40]+"…";}
        this.RecordDccHistory("AI","AI: "+Title,"AI",new Dictionary<string,string>{["Kind"]="Chat",["Prompt"]=Request},AiPromptId:PromptId);
    }

    private void ShowDccAiReply(string Request,string Reply,string StatusText){
        this.History.Text+=$"あなた　{Request}\n\nAI（道具）　{Reply}\n\n";
        this.Prompt.Text="";
        this.Status.Text=StatusText;
        this.Feedback("saved",this.StatusPanel);
    }

    /// <summary>直してもう一度送れるように、書いた文は残す。</summary>
    private void ShowDccAiFailure(string Request,string Reason){
        this.History.Text+=$"あなた　{Request}\n\nAI（道具のエラー）　{Reason}\n\n";
        this.ShowError(new InvalidOperationException(Reason));
    }
}
