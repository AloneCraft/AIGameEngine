using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.Studio;

/// <summary>
/// Studio 右パネル AI チャットからの DCC 自然言語／<c>/dcc</c> コマンド実行ブリッジ。
/// <see cref="DccAiCommandService"/> を MCP と共有し、単発・複数アセット一括生成および Undo/Redo/AI 案取消を即時反映する。
/// </summary>
public sealed partial class StudioPage{
    private bool TryHandleDccAiPrompt(string Request){
        var Commands=DccAiCommandService.TryParseNaturalCommands(Request);
        if(Commands.Count==0){return false;}
        if(this.Game is not { } GameName){
            this.Status.Text="DCC AI 操作を行うには先にゲームを開いてください";
            return true;
        }

        var Replies=new List<string>(Commands.Count);
        var PromptId=this.NextAiPromptHistoryId();
        try{
            foreach(var Parsed in Commands){
                switch(Parsed.Kind){
                    case DccAiCommandKind.Undo:{
                        var Tree=this.EnsureDccHistory();
                        if(Tree.Undo()){
                            var Active=Tree.Nodes[Tree.CurrentNodeId];
                            this.ApplyHistoryStateToStudio(Tree.CurrentState,Active.NodeId,Active.Label);
                            this.HistoryWorkspace?.RefreshFromHost();
                            Replies.Add($"履歴を 1 つ元に戻しました → {Active.NodeId}（{Active.Label}）");
                        }else{
                            Replies.Add("これ以上元に戻せる履歴がありません。");
                        }
                        break;
                    }
                    case DccAiCommandKind.Redo:{
                        var Tree=this.EnsureDccHistory();
                        if(Tree.Redo()){
                            var Active=Tree.Nodes[Tree.CurrentNodeId];
                            this.ApplyHistoryStateToStudio(Tree.CurrentState,Active.NodeId,Active.Label);
                            this.HistoryWorkspace?.RefreshFromHost();
                            Replies.Add($"履歴を 1 つやり直しました → {Active.NodeId}（{Active.Label}）");
                        }else{
                            Replies.Add("やり直せる履歴がありません。");
                        }
                        break;
                    }
                    case DccAiCommandKind.UndoAi:{
                        var Tree=this.EnsureDccHistory();
                        var ActiveBefore=Tree.Nodes[Tree.CurrentNodeId];
                        if(ActiveBefore.AiPromptId is { } TargetPid&&Tree.UndoAiPrompt(TargetPid)){
                            var Active=Tree.Nodes[Tree.CurrentNodeId];
                            this.ApplyHistoryStateToStudio(Tree.CurrentState,Active.NodeId,Active.Label);
                            this.HistoryWorkspace?.RefreshFromHost();
                            Replies.Add($"AI 変更（{TargetPid}）を一括で取り消しました → {Active.NodeId}（{Active.Label}）");
                        }else{
                            Replies.Add("現在の履歴ノードは AI 変更ではありません。");
                        }
                        break;
                    }
                    case DccAiCommandKind.Geometry:{
                        var ScenePath=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
                        var Result=DccAiCommandService.GenerateGeometry(
                            this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,
                            Scale:1.0f,Blend:0.22f,PlaceInScene:Parsed.PlaceInScene,ScenePath:ScenePath);
                        this.RefreshFilesIfOpen();
                        if(Result.ScenePath!=null&&Result.PlacedNodeId!=null){
                            var UpdatedDoc=this.Workspace.Read(GameName,Result.ScenePath);
                            if(this.Current?.Path==Result.ScenePath){
                                this.Display(UpdatedDoc);
                            }
                            this.RefreshSceneViewport(UpdatedDoc,Reload:true);
                        }
                        this.RecordDccHistory("AI",$"AI: Geometry ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="Geometry",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.Material:{
                        var (R,G,B)=DccAiCommandService.ParseHexColor(Parsed.ColorHex);
                        var IsMetal=string.Equals(Parsed.Variant,"Metal",StringComparison.OrdinalIgnoreCase);
                        var Result=DccAiCommandService.GenerateMaterial(
                            this.Workspace,GameName,Parsed.AssetName,
                            Red:R/255f,Green:G/255f,Blue:B/255f,
                            Roughness:IsMetal?0.25f:0.68f,Metallic:IsMetal?0.90f:0.05f,
                            PhysicsTag:IsMetal?"Metal":"Stone",AudioTag:IsMetal?"Metal":"Stone");
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Material ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="Material",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.Sprite:{
                        var Result=DccAiCommandService.GenerateSprite(
                            this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,Parsed.ColorHex??"#9A6CFF",Size:16);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Sprite ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="Sprite",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.Music:{
                        var Bpm=Parsed.NumberValue>0?Parsed.NumberValue:120;
                        var Result=DccAiCommandService.GenerateMusic(
                            this.Workspace,GameName,Parsed.AssetName,Bpm,Parsed.Variant,Seconds:2.0f);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Music ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="Music",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.Vfx:{
                        var Result=DccAiCommandService.GenerateVfx(
                            this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,Parsed.ColorHex,Intensity:2.2f);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Vfx ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="Vfx",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.WorldTerrain:{
                        var ScenePath=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
                        var Result=DccAiCommandService.GenerateWorldTerrain(
                            this.Workspace,GameName,Parsed.AssetName,GridSize:20,PlaceInScene:Parsed.PlaceInScene,ScenePath:ScenePath);
                        this.RefreshFilesIfOpen();
                        if(ScenePath!=null&&Parsed.PlaceInScene){
                            var UpdatedDoc=this.Workspace.Read(GameName,ScenePath);
                            if(this.Current?.Path==ScenePath){
                                this.Display(UpdatedDoc);
                            }
                            this.RefreshSceneViewport(UpdatedDoc,Reload:true);
                        }
                        this.RecordDccHistory("AI",$"AI: WorldTerrain ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="WorldTerrain",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.DialogueCutscene:{
                        var Result=DccAiCommandService.GenerateDialogueCutscene(
                            this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Dialogue ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="DialogueCutscene",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.SequenceRelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.LocomotionGraph:{
                        var Result=DccAiCommandService.GenerateLocomotionGraph(
                            this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Locomotion ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="LocomotionGraph",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.LookdevPreset:{
                        var Result=DccAiCommandService.GenerateLookdevPreset(
                            this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.NavigationPreview?.ApplyLookdevPreview(Result.SunIntensity);
                        this.RecordDccHistory("AI",$"AI: Lookdev ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="LookdevPreset",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.RelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.InspirationStyle:{
                        var Result=DccAiCommandService.ExtractInspirationStyle(
                            this.Workspace,GameName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Inspiration ({Parsed.Variant})","AI",
                            new Dictionary<string,string>{["Kind"]="InspirationStyle",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.StyleRelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.UiHud:{
                        var Result=DccAiCommandService.GenerateUiHud(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: UiHud ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="UiHud",["LastAsset"]=Result.UiRelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.CharacterLook:{
                        var Result=DccAiCommandService.GenerateCharacterLook(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: CharacterLook ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="CharacterLook",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.GameFeel:{
                        var Result=DccAiCommandService.GenerateGameFeel(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: GameFeel ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="GameFeel",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.DungeonLayout:{
                        var ScenePath=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
                        var Result=DccAiCommandService.GenerateDungeonLayout(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,4,Parsed.PlaceInScene,ScenePath);
                        this.RefreshFilesIfOpen();
                        if(ScenePath!=null&&Parsed.PlaceInScene){
                            var UpdatedDoc=this.Workspace.Read(GameName,ScenePath);
                            if(this.Current?.Path==ScenePath){this.Display(UpdatedDoc);}
                            this.RefreshSceneViewport(UpdatedDoc,Reload:true);
                        }
                        this.RecordDccHistory("AI",$"AI: Dungeon ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="DungeonLayout",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.AdaptiveAudio:{
                        var Result=DccAiCommandService.GenerateAdaptiveAudio(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: AdaptiveAudio ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="AdaptiveAudio",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.ReleasePackage:{
                        var Result=DccAiCommandService.GenerateReleasePackage(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: ReleasePackage ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="ReleasePackage",["OutputDir"]=Result.OutputDirectory,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.ShaderGraph:{
                        var Result=DccAiCommandService.GenerateShaderGraph(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: ShaderGraph ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="ShaderGraph",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.PostProcess:{
                        var Result=DccAiCommandService.GeneratePostProcess(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: PostProcess ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="PostProcess",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.Localization:{
                        var Result=DccAiCommandService.GenerateLocalization(this.Workspace,GameName,Parsed.AssetName,AutoFixOverflow:true);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: Localization ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="Localization",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.SeamlessTexture:{
                        var Result=DccAiCommandService.GenerateSeamlessTexture(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: SeamlessTexture ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="SeamlessTexture",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.AssetDependencies:{
                        var Result=DccAiCommandService.AuditAssetDependencies(this.Workspace,GameName,RepairBroken:true);
                        this.RefreshFilesIfOpen();
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.GameBalance:{
                        var Result=DccAiCommandService.SimulateGameBalance(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: GameBalance ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="GameBalance",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.QuestGraph:{
                        var Result=DccAiCommandService.GenerateQuestGraph(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: QuestGraph ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="QuestGraph",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.BossPattern:{
                        var Result=DccAiCommandService.GenerateBossPattern(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: BossPattern ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="BossPattern",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.LevelFlow:{
                        var Result=DccAiCommandService.AnalyzeLevelFlow(this.Workspace,GameName,Parsed.AssetName);
                        this.RefreshFilesIfOpen();
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.CinematicCamera:{
                        var Result=DccAiCommandService.GenerateCinematicCamera(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.RecordDccHistory("AI",$"AI: CinematicCamera ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="CinematicCamera",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.FoliageStudio:{
                        var ScenePath=this.OpenScenePath??this.LibraryFiles.FirstOrDefault(IsScenePath);
                        var Result=DccAiCommandService.GenerateFoliage(this.Workspace,GameName,Parsed.AssetName,Parsed.Variant,Parsed.PlaceInScene,ScenePath);
                        this.RefreshFilesIfOpen();
                        if(ScenePath!=null&&Parsed.PlaceInScene){
                            var UpdatedDoc=this.Workspace.Read(GameName,ScenePath);
                            if(this.Current?.Path==ScenePath){this.Display(UpdatedDoc);}
                            this.RefreshSceneViewport(UpdatedDoc,Reload:true);
                        }
                        this.RecordDccHistory("AI",$"AI: Foliage ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="FoliageStudio",["LastAsset"]=Result.RelativePath,["Prompt"]=Request},AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.AccessibilityAudit:{
                        var Result=DccAiCommandService.AuditAccessibility(this.Workspace,GameName,Parsed.AssetName);
                        this.RefreshFilesIfOpen();
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.TimelineExport:{
                        var Result=DccAiCommandService.ExportTimelineSequence(
                            this.Workspace,GameName,Parsed.AssetName,LengthTicks:90,Fps:15,RenderMode:Parsed.Variant);
                        this.RefreshFilesIfOpen();
                        this.SetCenter(Center.Timeline);
                        this.TimelineSummary.Text=Result.Summary;
                        this.RecordDccHistory("AI",$"AI: TimelineExport ({Parsed.AssetName})","AI",
                            new Dictionary<string,string>{["Kind"]="TimelineExport",["AssetName"]=Parsed.AssetName,["LastAsset"]=Result.SequenceRelativePath,["Prompt"]=Request},
                            AiPromptId:PromptId);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.StyleAudit:{
                        var Result=DccAiCommandService.AuditStyle(Parsed.AssetName,Parsed.Variant);
                        Replies.Add(Result.Summary);
                        break;
                    }
                    case DccAiCommandKind.OptimizeReport:{
                        var Result=DccAiCommandService.OptimizeGeometryReport(Parsed.Variant);
                        Replies.Add(Result.Summary);
                        break;
                    }
                }
            }

            if(Replies.Count==0){return false;}
            var CombinedReply=Replies.Count==1
                ?Replies[0]
                :$"一括実行完了（{Replies.Count} 件 · 履歴 ID {PromptId}）:\n- "+string.Join("\n- ",Replies);
            this.History.Text+=$"あなた　{Request}\n\nAI（DCC）　{CombinedReply}\n\n";
            this.Prompt.Text="";
            this.Status.Text=Replies.Count==1?Replies[0]:$"AI 一括処理完了（{Replies.Count} 件）";
            this.Feedback("saved",this.StatusPanel);
        }catch(global::System.Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){
            this.History.Text+=$"あなた　{Request}\n\nAI（DCC エラー）　{Error.Message}\n\n";
            this.ShowError(Error);
        }
        return true;
    }
}
