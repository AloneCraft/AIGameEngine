using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>AI の会話からの指示の実行と、結果の表示。</summary>
public sealed partial class StudioPage{
    /// <summary>作る指示を 1 つ実行し、履歴に残す。シーンには、手で置くときと同じ道で置く。</summary>
    private string RunDccAiCreate(string GameName,DccAiParsedCommand Parsed,string Request,string PromptId){
        if(Parsed.Kind==DccAiCommandKind.TimelineExport&&Parsed.AssetName.Length==0){
            if(Parsed.Options?.Count>0){throw new InvalidOperationException(T("長さは、保存した演出の名前を「」で書いたときだけ指定できます。","A length can be given only when the saved sequence name is written in 「」.","La duración solo puede indicarse si escribes el nombre de la secuencia guardada entre 「」.","只有用「」写出已保存演出的名称时才能指定长度。","길이는 저장한 연출 이름을 「」로 썼을 때만 지정할 수 있습니다."));}
            // 名前がなければ、今開いている演出を動画にする。結果はタイムラインに出る。
            this.SetCenter(Center.Timeline);
            this.WriteTimelineVideo();
            return T("開いている演出の動画を書き出しています。進み具合と結果は、タイムラインに出ます。","Exporting video of the open sequence. Progress and result appear on the timeline.","Exportando el vídeo de la secuencia abierta. El progreso y resultado aparecen en la línea de tiempo.","正在导出当前演出的视频。进度和结果显示在时间轴上。","열린 연출의 동영상을 내보내는 중입니다. 진행 상황과 결과는 타임라인에 나옵니다.");
        }
        var Made=DccAiCommandService.RunCreate(this.Workspace,GameName,Parsed,this.OpenSceneFor(Parsed.AssetName))
            ??throw new InvalidOperationException(T("この指示は、まだ会話から実行できません。","This instruction cannot be run from chat yet.","Esta instrucción aún no se puede ejecutar desde el chat.","此指令还不能从对话中执行。","이 지시는 아직 대화에서 실행할 수 없습니다."));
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
                DccAiCommandKind.Undo=>(History.PlanUndo(this),T("履歴を 1 つ元に戻しました","Undid one history step","Se deshizo un paso del historial","已撤销一步历史","기록을 하나 되돌렸습니다"),T("これより前の、道具の履歴はありません。シーンの編集は、上の「元に戻す」で戻せます。","There is no earlier tool history. Undo scene edits with \"Undo\" above.","No hay más historial de herramientas. Las ediciones de escena se deshacen con «Deshacer» arriba.","没有更早的工具历史。场景编辑可用上方“撤销”恢复。","이보다 앞선 도구 기록이 없습니다. 씬 편집은 위의 \"되돌리기\"로 되돌릴 수 있습니다.")),
                DccAiCommandKind.Redo=>(History.PlanRedo(this),T("履歴を 1 つやり直しました","Redid one history step","Se rehízo un paso del historial","已重做一步历史","기록을 하나 다시 실행했습니다"),""),
                _=>(History.PlanUndoAi(this),T("AI の変更を取り消しました","AI changes undone","Cambios de la IA deshechos","已撤销 AI 的更改","AI의 변경을 취소했습니다"),T("取り消せる AI の変更はありません。","There are no AI changes to undo.","No hay cambios de la IA que deshacer.","没有可撤销的 AI 更改。","취소할 AI 변경이 없습니다."))
            };
            if(Plan==null){
                // 「やり直して」は、直前の返事への不満かもしれない。やり直せる記録がなければ AI に渡す。
                if(Nothing.Length==0&&!Request.StartsWith('/')){return false;}
                this.ShowDccAiReply(Request,Nothing.Length>0?Nothing:T("やり直せる、道具の履歴はありません。","There is no tool history to redo.","No hay historial de herramientas que rehacer.","没有可重做的工具历史。","다시 실행할 도구 기록이 없습니다."),T("戻していません","Not undone","No se deshizo","未撤销","되돌리지 않았습니다"));
                return true;
            }
            var HandEdits=Plan.Items.Count(static Item=>Item.HandEdit.Has);
            var Text=this.RunDccRestore(Plan,What);
            if(HandEdits>0){Text+=T("。手で直した物も戻すときは、ツールの「履歴」の画面から選んでください。",". To also undo hand edits, choose from the tool's \"History\" screen.",". Para deshacer también cambios manuales, elígelo en la pantalla «Historial».","。如要同时撤销手动修改，请在工具的“历史”画面中选择。",". 직접 고친 것도 되돌리려면 도구의 \"기록\" 화면에서 선택하세요.");}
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
            var Done=Replies.Count==1?Replies[0]:T($"一括実行完了（{Replies.Count} 件 · 履歴 ID {PromptId}）:\n- ",$"Batch complete ({Replies.Count} · history ID {PromptId}):\n- ",$"Lote terminado ({Replies.Count} · ID de historial {PromptId}):\n- ",$"批量执行完成（{Replies.Count} 项 · 历史 ID {PromptId}）：\n- ",$"일괄 실행 완료({Replies.Count}건 · 기록 ID {PromptId}):\n- ")+string.Join("\n- ",Replies);
            this.ShowDccAiReply(Request,Done,Replies.Count==1?Replies[0]:T($"{Replies.Count} 件を全部終えました",$"All {Replies.Count} done",$"Las {Replies.Count} terminadas",$"{Replies.Count} 项全部完成",$"{Replies.Count}건을 모두 마쳤습니다"));
            return;
        }
        if(Replies.Count==0){
            this.ShowDccAiFailure(Request,Failures.Count==1?Failures[0]:T($"{Failures.Count} 件とも失敗しました。\n- ",$"All {Failures.Count} failed.\n- ",$"Fallaron las {Failures.Count}.\n- ",$"{Failures.Count} 项全部失败。\n- ",$"{Failures.Count}건 모두 실패했습니다.\n- ")+Failed);
            return;
        }
        this.ShowDccAiFailure(Request,T($"{Replies.Count} 件はできて、{Failures.Count} 件は失敗しました（履歴 ID {PromptId}）。\nできた物:\n- {string.Join("\n- ",Replies)}\n失敗した物:\n- {Failed}",$"{Replies.Count} succeeded, {Failures.Count} failed (history ID {PromptId}).\nDone:\n- {string.Join("\n- ",Replies)}\nFailed:\n- {Failed}",$"{Replies.Count} correctas, {Failures.Count} fallidas (ID de historial {PromptId}).\nHechas:\n- {string.Join("\n- ",Replies)}\nFallidas:\n- {Failed}",$"{Replies.Count} 项成功，{Failures.Count} 项失败（历史 ID {PromptId}）。\n已完成：\n- {string.Join("\n- ",Replies)}\n失败：\n- {Failed}",$"{Replies.Count}건 성공, {Failures.Count}건 실패(기록 ID {PromptId}).\n완료:\n- {string.Join("\n- ",Replies)}\n실패:\n- {Failed}"));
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
        this.AddTalk(T($"あなた　{Request}\n\nAI（道具）　{Reply}\n\n",$"You　{Request}\n\nAI (tool)　{Reply}\n\n",$"Tú　{Request}\n\nIA (herramienta)　{Reply}\n\n",$"你　{Request}\n\nAI（工具）　{Reply}\n\n",$"나　{Request}\n\nAI(도구)　{Reply}\n\n"));
        this.Prompt.Text="";
        this.Status.Text=StatusText;
        this.Feedback("saved",this.StatusPanel);
    }

    /// <summary>直してもう一度送れるように、書いた文は残す。</summary>
    private void ShowDccAiFailure(string Request,string Reason){
        this.AddTalk(T($"あなた　{Request}\n\nAI（道具のエラー）　{Reason}\n\n",$"You　{Request}\n\nAI (tool error)　{Reason}\n\n",$"Tú　{Request}\n\nIA (error de herramienta)　{Reason}\n\n",$"你　{Request}\n\nAI（工具错误）　{Reason}\n\n",$"나　{Request}\n\nAI(도구 오류)　{Reason}\n\n"));
        this.ShowError(new InvalidOperationException(Reason));
    }
}
