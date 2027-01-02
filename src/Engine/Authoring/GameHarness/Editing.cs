using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring;

internal sealed record 変更案(string Game,変更[] Changes);
internal sealed record 変更(string Path,string Revision,string? Text=null,項目[]? Members=null);
internal sealed record 項目(string Id,string Component,string Member,JsonNode? Before,JsonNode? After);

internal static class 編集{
    internal static object 実行(GameWorkspace Workspace,string Game,変更案 Plan,bool Apply){
        if(Plan.Game!=Game||Plan.Changes.Length==0){
            throw new InvalidDataException(T("対象ゲーム名が一致しないか、変更がありません。","The target game name does not match, or there are no changes.","El nombre del juego no coincide o no hay cambios.","目标游戏名称不一致，或没有任何更改。","대상 게임 이름이 일치하지 않거나 변경이 없습니다."));
        }
        var Paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var Batch=new List<(Document Before,string After)>();
        foreach(var Change in Plan.Changes){
            if(Change==null||(Change.Text==null)==(Change.Members==null)){
                throw new InvalidDataException(T("変更ごとに text または members の一方を指定してください。","Specify either text or members for each change.","Indique text o members en cada cambio.","每项更改请指定 text 或 members 之一。","변경마다 text나 members 중 하나를 지정하세요."));
            }
            var Path=Change.Path.Replace('\\','/');
            if(!Paths.Add(Path)){throw new InvalidDataException(Path+T(" の変更は 1 件にまとめてください。",": combine changes into one.",": reúna los cambios en uno solo.","的更改请合并为 1 项。","의 변경은 하나로 합치세요."));}
            Document Before;
            try{
                Before=Workspace.Read(Game,Path);
            }catch(IOException E)when(Change.Revision=="new"&&E is FileNotFoundException or DirectoryNotFoundException){
                Before=new(Path,"","new");
            }
            if(Change.Revision!=Before.Revision){
                throw new IOException(Path+T(" の版が変わっています。現在の内容を読み直して変更案を統合してください。"," has a different version. Reread the current content and merge your change."," tiene otra versión. Vuelva a leer el contenido actual e integre el cambio.","的版本已改变。请重新读取当前内容并合并更改方案。","의 버전이 바뀌었습니다. 현재 내용을 다시 읽고 변경안을 합치세요."));
            }
            var After=Change.Text??項目変更(Before,Change.Members!);
            if(ChangeDescription.IsScene(Path)){
                SceneEditing.ValidateEntityIds(Before with{Text=After});
            }
            if(Before.Text!=After||Before.Revision=="new"){Batch.Add((Before,After));}
        }
        var Diffs=Batch.Select(C=>new{
            C.Before.Path,C.Before.Revision,Diff=ChangeDescription.Describe(C.Before,C.After)
        }).ToArray();
        // 表示後に作者の保存があっても、SaveChanges が書き込みロック下で全ファイルの版を再確認する。
        if(Apply&&Batch.Count>0){Workspace.SaveChanges(Game,Batch);}
        return new{Game,Applied=Apply&&Batch.Count>0,Changes=Diffs};
    }

    private static string 項目変更(Document Doc,項目[] Members){
        if(!ChangeDescription.IsScene(Doc.Path)||Doc.Revision=="new"||Members.Length==0){
            throw new InvalidDataException(T("members は既存シーンの編集に使います。","members is used to edit existing scenes.","members se usa para editar escenas existentes.","members 用于编辑现有场景。","members는 기존 씬 편집에 씁니다."));
        }
        SceneEditing.ValidateEntityIds(Doc);
        var Seen=new HashSet<(string,string,string)>();
        foreach(var Edit in Members){
            if(Edit==null||string.IsNullOrWhiteSpace(Edit.Id)||string.IsNullOrWhiteSpace(Edit.Component)
                ||string.IsNullOrWhiteSpace(Edit.Member)||!Seen.Add((Edit.Id,Edit.Component,Edit.Member))){
                throw new InvalidDataException(Doc.Path+T(" の対象項目が未指定または重複しています。",": target item is missing or duplicated.",": el elemento de destino falta o está repetido.","的目标项目未指定或重复。","의 대상 항목이 지정되지 않았거나 중복되었습니다."));
            }
        }
        foreach(var Group in Members.GroupBy(M=>M.Id)){
            var Edits=Group.Select(M=>new SceneMemberEdit(M.Component,M.Member,M.Before,M.After));
            Doc=Doc with{Text=SceneEditing.EditMembers(Doc,Group.Key,Edits)};
        }
        return Doc.Text;
    }
}
