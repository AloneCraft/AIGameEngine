namespace AIGameEngine.Cge.ShaderGraph.Hlsl;
public enum HlslDiagnosticSeverity{
    Info,
    Warning,
    Error,
}
public sealed record HlslDiagnostic(
    string FileName,
    int Line,
    int Column,
    HlslDiagnosticSeverity Severity,
    string Message){
    public override string ToString(){
        if(this.Line>0){
            return$"{this.FileName}({this.Line},{this.Column}): {this.Severity}: {this.Message}";
        }else{
            return$"{this.FileName}: {this.Severity}: {this.Message}";
        }
    }
}
