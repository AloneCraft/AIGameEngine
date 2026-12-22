using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

/// <summary>
/// 部品の 1 つの値の編集中の状態。シーンに書かれていない値は C# の既定値として見せ、変えたときに初めて書く。
/// 変えていない数は、元のシーンの文字のまま残す。
/// </summary>
public sealed class MemberValue {
    private JsonNode? Original;
    private bool Written;
    private JsonNode? Current;
    private bool Present;

    public MemberValue(FieldMember Member,JsonNode? Original,bool Written){
        this.Member=Member;
        this.Original=Original;
        this.Written=Written;
        this.Current=Original?.DeepClone();
        this.Present=Written;
    }

    public FieldMember Member{get;}
    /// <summary>シーンに書く値かどうか。偽なら C# の既定値を使う。</summary>
    public bool IsWritten=>this.Present;

    /// <summary>値を読む。<paramref name="Path"/> が空なら全体。分からなければ null。</summary>
    public JsonNode? Read(params string[] Path)=>At(this.Present?this.Current:this.Member.Default,Path);
    public JsonNode? Default(params string[] Path)=>At(this.Member.Default,Path);

    /// <summary>既定値と違うか。既定値が分からないときは、シーンに書かれていれば真。</summary>
    public bool IsChanged(params string[] Path){
        if(!this.Present){return false;}
        var Known=this.Default(Path);
        if(Known==null){return this.Read(Path)!=null;}
        return !JsonNode.DeepEquals(Known,this.Read(Path));
    }

    public void Write(JsonNode? Value,params string[] Path){
        if(Path.Length==0){
            this.Current=Value;
            this.Present=true;
            return;
        }
        if(!this.Present){
            this.Current=this.Member.Default?.DeepClone();
            this.Present=true;
        }
        this.Current=this.Current switch{
            JsonObject or JsonArray=>this.Current,
            _=>new JsonObject(),
        };
        var Owner=this.Current;
        foreach(var Key in Path.SkipLast(1)){
            if(At(Owner,[Key]) is JsonObject or JsonArray){
                Owner=At(Owner,[Key])!;
            }else{
                var Made=new JsonObject();
                Put(Owner!,Key,Made);
                Owner=Made;
            }
        }
        Put(Owner!,Path[^1],Value);
    }

    /// <summary>既定値に戻す。全体が既定値と同じになったら、シーンから取り除く。</summary>
    public void Reset(params string[] Path){
        if(Path.Length==0||this.Member.Default==null){
            this.Present=false;
            this.Current=null;
            return;
        }
        this.Write(this.Default(Path)?.DeepClone(),Path);
        if(!this.IsChanged()){this.Reset();}
    }

    /// <summary>入力を取り消すための控え。</summary>
    public (bool Written,JsonNode? Value) Save()=>(this.Present,this.Current?.DeepClone());
    public void Restore((bool Written,JsonNode? Value) Saved){
        this.Present=Saved.Written;
        this.Current=Saved.Value?.DeepClone();
    }

    /// <summary>今の値をシーンに書き終えたとき、変更の比べ元を今の値にする。</summary>
    public void Accept(){
        this.Original=this.Current?.DeepClone();
        this.Written=this.Present;
    }

    /// <summary>シーンへ書く変更。元と同じなら null。</summary>
    public SceneMemberEdit? Edit(string Component){
        if(!this.Present){
            if(!this.Written){return null;}
            return new(Component,this.Member.Name,this.Original,null,Remove:true);
        }
        if(this.Written&&JsonNode.DeepEquals(this.Original,this.Current)){return null;}
        return new(Component,this.Member.Name,this.Original,this.Current?.DeepClone());
    }

    private static JsonNode? At(JsonNode? Node,string[] Path){
        foreach(var Key in Path){
            Node=Node switch{
                JsonObject Object=>Object[Key],
                JsonArray List when int.TryParse(Key,out var Index)&&Index>=0&&Index<List.Count=>List[Index],
                _=>null,
            };
        }
        return Node;
    }
    private static void Put(JsonNode Owner,string Key,JsonNode? Value){
        if(Owner is JsonArray List){List[int.Parse(Key,System.Globalization.CultureInfo.InvariantCulture)]=Value;}
        else{Owner.AsObject()[Key]=Value;}
    }
}
