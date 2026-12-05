using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
namespace AIGameEngine.Studio.Probe;
internal static class LanguageProbe{
    internal static async Task Run(WorkspaceOptions Options){
        const string Name="Studio Test";
        const string PathName="Source/Assist.cs";
        const string Text="namespace StudioProbe;\nclass Rover { public int Speed; public int Move(int step) => Speed + step; }\nclass Driver { int Read(Rover rover) => rover.Speed; Logical.Vector3 Position; }\n";
        var Workspace=Options.Open();
        var Doc=Workspace.Save(Name,PathName,Text,"new");
        var Other=Workspace.Save(Name,"Source/Other.cs","namespace StudioProbe; class Other { int Read(Rover value) => value.Speed; }","new");
        var Root=Workspace.GameDirectory(Name);
        var Uri=CSharpSession.UriOf(Path.Combine(Root,PathName));
        using var Lifetime=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var Client=new CSharpSession(Root,Console.Error.WriteLine);
        await Client.Ready.WaitAsync(Lifetime.Token);
        var Id=new{uri=Uri};
        await Client.Notify("textDocument/didOpen",new{textDocument=new{uri=Uri,languageId="csharp",version=1,text=Text}});
        async Task<JsonElement>Query(string Method,object Parameters)=>await Client.Request(Method,Parameters,Lifetime.Token);
        int At=Text.IndexOf("rover.Speed",StringComparison.Ordinal)+"rover.".Length;
        var Results=await Query("textDocument/completion",new{textDocument=Id,position=CSharpSession.Position(Text,At),
            context=new{triggerKind=2,triggerCharacter="."}});
        JsonElement Items;
        if(Results.ValueKind==JsonValueKind.Array){
            Items=Results;
        }else{
            Items=Results.GetProperty("items");
        }
        if(!Items.EnumerateArray().Any(I=>I.GetProperty("label").GetString()=="Speed")){throw new InvalidDataException("メンバー補完に Speed がありません。");}
        var Logical=await Query("textDocument/completion",new{textDocument=Id,position=CSharpSession.Position(Text,Text.IndexOf("Logical.Vector3",StringComparison.Ordinal)+8)});
        JsonElement Types;
        if(Logical.ValueKind==JsonValueKind.Array){
            Types=Logical;
        }else{
            Types=Logical.GetProperty("items");
        }
        if(!Types.EnumerateArray().Any(I=>I.GetProperty("label").GetString()=="Vector3")){
            var Detail=await Query("textDocument/diagnostic",new{textDocument=Id});
            throw new InvalidDataException("Logical.Vector3: "+string.Join(", ",Types.EnumerateArray().Take(8).Select(I=>I.GetProperty("label").GetString()))+" / "+string.Join(" / ",Detail.GetProperty("items").EnumerateArray().Take(8).Select(I=>I.GetProperty("message").GetString())));
        }
        Console.WriteLine("ローカル変数とゲーム SDK の型補完が成功");
        var Cursor=CSharpSession.Position(Text,At+2);
        var Definition=await Query("textDocument/definition",new{textDocument=Id,position=Cursor});
        if(!Definition.GetRawText().Contains("Assist.cs")){throw new InvalidDataException("定義位置を解決できません。");}
        var References=await Query("textDocument/references",new{textDocument=Id,position=Cursor,context=new{includeDeclaration=true}});
        if(!References.GetRawText().Contains("Other.cs")){throw new InvalidDataException("別ファイルの使用箇所を解決できません。");}
        var Rename=await Query("textDocument/rename",new{textDocument=Id,position=Cursor,newName="TravelSpeed"});
        var Changes=new Dictionary<string,JsonElement>();
        if(Rename.TryGetProperty("documentChanges",out var DocumentChanges)){
            foreach(var Change in DocumentChanges.EnumerateArray()){
                Changes[Path.GetFileName(new Uri(Change.GetProperty("textDocument").GetProperty("uri").GetString()!).LocalPath)]=Change.GetProperty("edits");
            }
        }else{
            foreach(var Change in Rename.GetProperty("changes").EnumerateObject()){Changes[Path.GetFileName(new Uri(Change.Name).LocalPath)]=Change.Value;}
        }
        var Renamed=CSharpSession.Edit(Doc.Text,Changes["Assist.cs"].EnumerateArray());
        var RenamedOther=CSharpSession.Edit(Other.Text,Changes["Other.cs"].EnumerateArray());
        if(Renamed!=Doc.Text.Replace("Speed","TravelSpeed")||RenamedOther!=Other.Text.Replace("Speed","TravelSpeed")){throw new InvalidDataException("リネーム後の宣言と参照が一致しません。 "+Rename.GetRawText());}
        Console.WriteLine("定義、使用箇所、複数ファイルのリネームが成功");
        const string Broken="namespace StudioProbe; class InMemory { StringBuilder buffer = new(); }";
        await Client.Notify("textDocument/didChange",new{textDocument=new{uri=Uri,version=2},contentChanges=new[]{new{text=Broken}}});
        JsonElement Issues;
        if(Client.PullDiagnostics){
            Issues=(await Query("textDocument/diagnostic",new{textDocument=Id})).GetProperty("items");
        }else{
            while(!Client.Diagnostics.TryGetValue(Uri,out Issues)||!Issues.GetRawText().Contains("CS0246")){await Task.Delay(100,Lifetime.Token);}
        }
        var Issue=Issues.EnumerateArray().First(I=>I.GetRawText().Contains("CS0246"));
        var Fixes=await Query("textDocument/codeAction",new{textDocument=Id,range=Issue.GetProperty("range"),context=new{diagnostics=new[]{Issue}}});
        var Fix=Fixes.EnumerateArray().First(I=>I.GetProperty("title").GetString()!.Contains("using System.Text",StringComparison.Ordinal));
        if(!Fix.TryGetProperty("edit",out var Edit)){Fix=await Query("codeAction/resolve",Fix);Edit=Fix.GetProperty("edit");}
        JsonElement FixEdits;
        if(Edit.TryGetProperty("documentChanges",out var FixDocs)){
            FixEdits=FixDocs[0].GetProperty("edits");
        }else{
            FixEdits=Edit.GetProperty("changes").EnumerateObject().Single().Value;
        }
        var FixedText=CSharpSession.Edit(Broken,FixEdits.EnumerateArray());
        if(!FixedText.Contains("using System.Text;")||Workspace.Read(Name,PathName)!=Doc){throw new InvalidDataException("未保存コードの検査・修正に失敗しました。 "+FixedText+" "+Edit.GetRawText());}
        var New=Workspace.Save(Name,Other.Path,Other.Text+"// MCP edit",Other.Revision);
        try{
            Workspace.SaveRefactoring(Name,[(Doc,"unexpected"),(Other,"unexpected")]);
            throw new InvalidDataException("競合を見逃しました。");
        }catch(IOException)when(Workspace.Read(Name,Doc.Path)==Doc&&Workspace.Read(Name,Other.Path)==New){}
        Workspace.SaveRefactoring(Name,[(Doc,Doc.Text.Replace("Speed","TravelSpeed")),(New,New.Text.Replace("Speed","TravelSpeed"))]);
        if(!Workspace.Read(Name,Doc.Path).Text.Contains("TravelSpeed")||!Workspace.Read(Name,Other.Path).Text.Contains("TravelSpeed")){throw new InvalidDataException();}
        Console.WriteLine("未保存コードの診断、using のクイックフィックス、競合時の一括変更中止と正常時の適用が成功");
    }
}
