using AIGameEngine.Authoring.Dcc;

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
            this.ShowDccAiReply(Request,Commands[0].Problem.Length>0?Commands[0].Problem:"使える指示の一覧です。\n"+DccAiCommandService.DescribeCommands(),"道具への指示の説明を出しました");
            return true;
        }
        if(this.Game is not {} GameName){
            this.Status.Text="道具に頼む前に、ゲームを開いてください";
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
                        this.RecordDccHistory("AI",$"AI: 世界観の取り出し ({Result.SourceImage})","AI",
                            new Dictionary<string,string>{["Kind"]="InspirationStyle",["AssetName"]=Result.AssetName,["LastAsset"]=Result.StyleRelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.ReleasePackage:{
                        var Result=this.AuditReleaseByAi(GameName,Request);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI","AI: 公開の前の検査","AI",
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
                        this.RecordDccHistory("AI",$"AI: バランスの計算 ({Result.AssetName})","AI",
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
                            this.RecordDccHistory("AI",$"AI: モデルを軽くした ({Result.SourcePath})","AI",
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
                Failures.Add($"{DccAiCommandService.LabelOf(Parsed.Kind)}: {Error.Message}"+(Left.Length>0?$"（途中まで作った {string.Join("、",Left)} を片付けられませんでした）":""));
            }
        }
        this.ShowDccAiResults(Request,Replies,Failures,PromptId);
        return true;
    }
}
