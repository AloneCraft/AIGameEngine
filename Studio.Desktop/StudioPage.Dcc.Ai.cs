using AIGameEngine.Authoring.Dcc;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// AI の会話に書かれた、道具への指示を実行する。読み取りと作成は <see cref="DccAiCommandService"/> が行い、MCP と同じ結果になる。
/// </summary>
public sealed partial class StudioPage{
    /// <returns>道具への指示として扱ったか。普通の依頼なら false で、AI に渡す。</returns>
    private bool TryHandleDccAiPrompt(string Request){
        var Commands=DccAiCommandService.TryParseNaturalCommands(Request);
        if(Commands.Count==0){return false;}
        if(Commands[0].Kind==DccAiCommandKind.Help){
            this.ShowDccAiReply(Request,Commands[0].Problem.Length>0?Commands[0].Problem:T("使える指示の一覧です。\n","Available instructions:\n","Instrucciones disponibles:\n","可用指令一览：\n","쓸 수 있는 지시 목록:\n")+DccAiCommandService.DescribeCommands(),T("道具への指示の説明を出しました","Showed the tool instruction help","Ayuda de instrucciones mostrada","已显示工具指令说明","도구 지시 설명을 표시했습니다"));
            return true;
        }
        if(this.Game is not {} GameName){
            this.Status.Text=T("道具に頼む前に、ゲームを開いてください","Open a game before asking the tools","Abra un juego antes de pedir a las herramientas","使用工具前请打开游戏","도구에 부탁하기 전에 게임을 여세요");
            return true;
        }
        if(Commands[0].Kind is DccAiCommandKind.Undo or DccAiCommandKind.Redo or DccAiCommandKind.UndoAi){return this.TryMoveDccHistory(Request,Commands[0].Kind);}

        var Replies=new List<string>(Commands.Count);
        var Failures=new List<string>();
        this.OpenDccHistory().Settle();
        var PromptId=this.NextAiPromptHistoryId();
        foreach(var Parsed in Commands){
            try{
                if(Parsed.Problem.Length>0){throw new InvalidOperationException(Parsed.Problem);}
                switch(Parsed.Kind){
                    case DccAiCommandKind.InspirationStyle:{
                        var Result=this.ExtractStyleByAi(GameName,Request);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",T($"AI: 世界観の取り出し ({Result.SourceImage})",$"AI: extracted the world style ({Result.SourceImage})",$"IA: estilo del mundo extraído ({Result.SourceImage})",$"AI: 提取世界观 ({Result.SourceImage})",$"AI: 세계관 추출 ({Result.SourceImage})"),"AI",
                            new Dictionary<string,string>{["Kind"]="InspirationStyle",["AssetName"]=Result.AssetName,["LastAsset"]=Result.StyleRelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.ReleasePackage:{
                        var Result=this.AuditReleaseByAi(GameName,Request);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",T("AI: 公開の前の検査","AI: pre-release check","IA: revisión previa al lanzamiento","AI: 发布前检查","AI: 공개 전 검사"),"AI",
                            new Dictionary<string,string>{["Kind"]="ReleasePackage",["LastAsset"]=Result.AuditReportPath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.AssetDependencies:{
                        Replies.Add(this.AuditAssetsByAi(GameName,Request));
                        break;
                    }
                    case DccAiCommandKind.GameBalance:{
                        var Result=this.SimulateBalanceByAi(GameName,Request,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",T($"AI: バランスの計算 ({Result.AssetName})",$"AI: balance calculation ({Result.AssetName})",$"IA: cálculo de equilibrio ({Result.AssetName})",$"AI: 平衡计算 ({Result.AssetName})",$"AI: 밸런스 계산 ({Result.AssetName})"),"AI",
                            new Dictionary<string,string>{["Kind"]="GameBalance",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.QuestGraph:{
                        var Result=DccAiCommandService.GenerateQuestGraph(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,Parsed.PlaceInScene,OpenScene:this.OpenSceneFor(Parsed.AssetName));
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: QuestGraph ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="QuestGraph",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.BossPattern:{
                        var Result=DccAiCommandService.GenerateBossPattern(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,PlaceInScene:Parsed.PlaceInScene,OpenScene:this.OpenSceneFor(Parsed.AssetName));
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: BossPattern ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="BossPattern",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.LevelFlow:{
                        var Result=DccAiCommandService.AnalyzeLevelFlow(this.Workspace,GameName,Parsed.AssetName,GoalName:FlowGoalOf(Parsed.Variant),SceneText:this.ReadOpenScene());
                        this.RefreshFilesIfOpen();
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.FoliageStudio:{
                        var Result=DccAiCommandService.GenerateFoliage(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,Parsed.PlaceInScene,OpenScene:this.OpenSceneFor(Parsed.AssetName));
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Foliage ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="FoliageStudio",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.AccessibilityAudit:{
                        var Result=DccAiCommandService.AuditAccessibility(this.Workspace,GameName,AutoRemediate:Parsed.Variant=="autofix");
                        this.RefreshFilesIfOpen();
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.StyleAudit:{
                        Replies.Add(DccAiCommandService.AuditStyle(this.Workspace,GameName,this.StyleNameIn(Request)).Summary);
                        break;
                    }
                    case DccAiCommandKind.OptimizeReport:{
                        var Result=this.OptimizeModelByAi(GameName,Request);
                        if(Result.ModelPath.Length>0){
                            this.RefreshFilesIfOpen();
                            this.RecordDccHistory("AI",T($"AI: モデルを軽くした ({Result.SourcePath})",$"AI: made the model lighter ({Result.SourcePath})",$"IA: modelo aligerado ({Result.SourcePath})",$"AI: 模型减面 ({Result.SourcePath})",$"AI: 모델 경량화 ({Result.SourcePath})"),"AI",
                                new Dictionary<string,string>{["Kind"]="OptimizeReport",["LastAsset"]=Result.ModelPath,["Prompt"]=Request},AiPromptId:PromptId);
                        }
                        Replies.Add(Result.Summary);
                        break;
                    }
                    default:{
                        Replies.Add(this.RunDccAiCreate(GameName,Parsed,Request,PromptId));
                        break;
                    }
                }
            }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
                // 1 件の失敗で、残りをやめない。失敗した物が途中まで書いたファイルは残さない。
                var Left=this.OpenDccHistory().RevertPending();
                this.RefreshFilesIfOpen();
                var Names=string.Join(T("、",", ",", ","、",", "),Left);
                Failures.Add($"{DccAiCommandService.LabelOf(Parsed.Kind)}: {Error.Message}"+(Left.Length>0?T($"（途中まで作った {Names} を片付けられませんでした）",$" (could not remove partially created {Names})",$" (no se pudo limpiar lo creado a medias: {Names})",$"（未能清理做到一半的 {Names}）",$"(만들다 만 {Names}을(를) 치우지 못했습니다)"):""));
            }
        }
        this.ShowDccAiResults(Request,Replies,Failures,PromptId);
        return true;
    }
}
