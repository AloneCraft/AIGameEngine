namespace AIGameEngine.Cge.ShaderGraph.Hlsl;
public readonly record struct HlslDefine(string Name,string?Value){
    public override string ToString(){
        if(this.Value is null){
            return this.Name;
        }else{
            return$"{this.Name}={this.Value}";
        }
    }
}
