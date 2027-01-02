using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.EditorPreview.Host;

/// <summary>
/// 違いだけで届いたコードの、行番号。.NET は、後から当てたメソッドの行を誤りの表示に書かないので、同じ違いに付いていた行の情報から補う。
/// </summary>
internal sealed class DeltaLines{
    private readonly Module Game;
    private readonly MetadataReaderProvider Provider;
    /// <summary>メソッドの番号と、行の情報の位置。違いには、当てたメソッドの分だけが、番号の順に入っている。</summary>
    private readonly Dictionary<int,MethodDebugInformationHandle> Methods=[];

    internal DeltaLines(Module Game,byte[]Symbols){
        this.Game=Game;
        this.Provider=MetadataReaderProvider.FromPortablePdbImage(ImmutableArray.Create(Symbols));
        var Reader=this.Provider.GetMetadataReader();
        var Place=0;
        foreach(var Handle in Reader.GetEditAndContinueMapEntries()){
            if(Handle.Kind==HandleKind.MethodDebugInformation){this.Methods[MetadataTokens.GetRowNumber(Handle)]=MetadataTokens.MethodDebugInformationHandle(++Place);}
        }
    }
    /// <summary>誤りの文字に、欠けた行を足す。足すものがなければ、元の文字。</summary>
    internal string Describe(Exception Error){
        var Found=new List<string>();
        for(var Now=Error;Now is not null;Now=Now.InnerException){
            foreach(var Frame in new StackTrace(Now,fNeedFileInfo:true).GetFrames()){
                if(Frame.GetFileLineNumber()==0&&Frame.GetMethod() is {}Method&&this.LineOf(Method,Frame.GetILOffset()) is {}Line){Found.Add($"   {Method.DeclaringType?.FullName}.{Method.Name} — {Line}");}
            }
        }
        if(Found.Count==0){return Error.ToString();}
        return Error+Environment.NewLine+T("直した所の行:","Fixed lines:","Líneas corregidas:","修改处的行:","고친 줄:")+Environment.NewLine+string.Join(Environment.NewLine,Found.Distinct());
    }
    private string?LineOf(MethodBase Method,int Offset){
        if(Method.Module!=this.Game||!this.Methods.TryGetValue(Method.MetadataToken&0xFFFFFF,out var Handle)){return null;}
        var Reader=this.Provider.GetMetadataReader();
        SequencePoint?Last=null;
        foreach(var Point in Reader.GetMethodDebugInformation(Handle).GetSequencePoints()){
            if(Point.Offset>Offset){break;}
            if(!Point.IsHidden){Last=Point;}
        }
        if(Last is not {}At){return null;}
        return $"{Reader.GetString(Reader.GetDocument(At.Document).Name)}:line {At.StartLine}";
    }
}
