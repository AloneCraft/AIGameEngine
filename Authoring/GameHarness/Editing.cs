using System.Text.Json.Nodes;
namespace AIGameEngine.Authoring;

internal sealed record 変更案(string Game,変更[] Changes);
internal sealed record 変更(string Path,string Revision,string? Text=null,項目[]? Members=null);
internal sealed record 項目(string Id,string Component,string Member,JsonNode? Before,JsonNode? After);

internal static class 編集{
    internal static object 実行(GameWorkspace Workspace,string Game,変更案 Plan,bool Apply){
        if(Plan.Game!=Game||Plan.Changes.Length==0){
            throw new InvalidDataException("対象ゲーム名が一致しないか、変更がありません。");
        }
        var Paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var Batch=new List<(Document Before,string After)>();
        foreach(var Change in Plan.Changes){
            if(Change==null||(Change.Text==null)==(Change.Members==null)){
                throw new InvalidDataException("変更ごとに text または members の一方を指定してください。");
            }
            var Path=Change.Path.Replace('\\','/');
            if(!Paths.Add(Path)){throw new InvalidDataException(Path+" の変更は 1 件にまとめてください。");}
            Document Before;
            try{
                Before=Workspace.Read(Game,Path);
            }catch(IOException E)when(Change.Revision=="new"&&E is FileNotFoundException or DirectoryNotFoundException){
                Before=new(Path,"","new");
            }
            if(Change.Revision!=Before.Revision){
                throw new IOException(Path+" の版が変わっています。現在の内容を読み直して変更案を統合してください。");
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
            throw new InvalidDataException("members は既存シーンの編集に使います。");
        }
        SceneEditing.ValidateEntityIds(Doc);
        var Seen=new HashSet<(string,string,string)>();
        foreach(var Edit in Members){
            if(Edit==null||string.IsNullOrWhiteSpace(Edit.Id)||string.IsNullOrWhiteSpace(Edit.Component)
                ||string.IsNullOrWhiteSpace(Edit.Member)||!Seen.Add((Edit.Id,Edit.Component,Edit.Member))){
                throw new InvalidDataException(Doc.Path+" の対象項目が未指定または重複しています。");
            }
        }
        foreach(var Group in Members.GroupBy(M=>M.Id)){
            var Edits=Group.Select(M=>new SceneMemberEdit(M.Component,M.Member,M.Before,M.After));
            Doc=Doc with{Text=SceneEditing.EditMembers(Doc,Group.Key,Edits)};
        }
        return Doc.Text;
    }
}
