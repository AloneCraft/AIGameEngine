using System.Collections;
namespace AIGameEngine.Engine.Core;
public sealed class DiagnosticBag:IReadOnlyCollection<Diagnostic>{
    private List<Diagnostic>?Items;
    private bool HasErrorsValue;
    public int Count=>this.Items?.Count??0;
    public bool HasErrors=>this.HasErrorsValue;
    public void Add(Diagnostic Diagnostic){
        this.Items??=[];
        this.Items.Add(Diagnostic);
        if(Diagnostic.Severity==DiagnosticSeverity.Error){
            this.HasErrorsValue=true;
        }
    }
    public IEnumerator<Diagnostic>GetEnumerator(){
        if(this.Items is null){
            return((IEnumerable<Diagnostic>)Array.Empty<Diagnostic>()).GetEnumerator();
        }else{
            return this.Items.GetEnumerator();
        }
    }
    IEnumerator IEnumerable.GetEnumerator()=>this.GetEnumerator();
}
