using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

// JSON の補完と検査。補完は、文書の "$schema" が指すファイル（場面なら .cge/scene.schema.json）を使う。
public sealed partial class StudioPage{
    private (string Path,DateTime Written,JsonDocument Document)?JsonSchema;

    private JsonDocument?SchemaOf(string Text){
        var Tokens=JsonText.Tokens(Text);
        var Reference="";
        for(var Index=0;Index+2<Tokens.Count;Index++){
            if(Tokens[Index].Kind==JsonTokenKind.String&&JsonText.Unquote(Text,Tokens[Index])=="$schema"&&Tokens[Index+2].Kind==JsonTokenKind.String){
                Reference=JsonText.Unquote(Text,Tokens[Index+2]);
                break;
            }
        }
        if(this.Game==null||this.Current==null||Reference.Length==0||Reference.Contains("://",StringComparison.Ordinal)){return null;}
        var File=Path.GetFullPath(Reference,Path.GetDirectoryName(Path.Combine(this.Workspace.GameDirectory(this.Game),this.Current.Path))!);
        if(!System.IO.File.Exists(File)){return null;}
        var Written=System.IO.File.GetLastWriteTimeUtc(File);
        if(this.JsonSchema is{} Known&&Known.Path==File&&Known.Written==Written){return Known.Document;}
        var Document=JsonDocument.Parse(System.IO.File.ReadAllText(File));
        this.JsonSchema?.Document.Dispose();
        this.JsonSchema=(File,Written,Document);
        return Document;
    }

    /// <param name="Typing">入力中の自動表示。書きかけの語がないときと、候補がないときは、何も出さない。</param>
    private void CompleteJson(bool Typing=false){
        var Text=this.Code.Text;
        var Cursor=Math.Clamp(this.Code.SelectionStart,0,Text.Length);
        var Schema=this.SchemaOf(Text);
        if(Schema==null){if(!Typing){this.Status.Text=T("この JSON には、補完に使う定義がありません。\"$schema\" がないか、ゲームをまだ組み立てていません。","This JSON has no schema for completion. It lacks \"$schema\" or the game has not been built yet.","Este JSON no tiene definición para autocompletar: falta \"$schema\" o el juego aún no se ha compilado.","此 JSON 没有用于补全的定义。缺少 \"$schema\"，或游戏尚未构建。","이 JSON에는 자동 완성용 정의가 없습니다. \"$schema\"가 없거나 게임을 아직 빌드하지 않았습니다.");}return;}
        var Found=JsonCompletion.Find(Text,Cursor,Schema.RootElement);
        var Typed=Text[Found.Start..Math.Max(Found.Start,Cursor)].TrimStart('"');
        var Matching=Found.Items.Where(Item=>Item.Label.Contains(Typed,StringComparison.OrdinalIgnoreCase)).Take(100).ToArray();
        if(Typing&&(Found.Start>=Cursor||Matching.Length==0)){return;}
        this.Present(Matching
            .Select(Item=>new Choice(Item.Label,()=>{
                if(this.Code.Text!=Text){return Task.CompletedTask;}
                this.Code.Text=Text[..Found.Start]+Item.Insert+Text[Found.End..];
                this.Code.Select(Found.Start+Item.Insert.Length,0);
                this.Code.Focus(FocusState.Programmatic);
                return Task.CompletedTask;
            },_=>Task.FromResult(Item.Detail))));
    }

    private void InspectJson(){
        var Problem=JsonText.Check(this.Code.Text);
        if(Problem==null){this.Status.Text=T("コード検査 · JSON の構文エラーはありません。","Code check · no JSON syntax errors.","Revisión de código · sin errores de sintaxis JSON.","代码检查 · 没有 JSON 语法错误。","코드 검사 · JSON 구문 오류가 없습니다.");return;}
        this.Code.Focus(FocusState.Programmatic);
        this.Code.Select(Math.Min(Problem.Offset,this.Code.Text.Length),0);
        this.TellProblem(Problem);
    }
}
