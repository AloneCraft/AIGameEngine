using System.Text;
using System.Text.Json;
namespace CSharpGameEngine.Ui;
/// <summary>
/// JSON のファイルを、値の字だけを差し替えて直す。書き直さないので、触っていない所は 1 文字も変わらない。
/// 道は、鍵の名前（字）か、並びの番号（整数）を外から順に並べた物。
/// </summary>
public sealed class UiTextDocument {
    private readonly Stack<byte[]>Past=new();
    private readonly Stack<byte[]>Future=new();
    private byte[]Saved;
    public UiTextDocument(byte[]Utf8,string File){
        this.File=File;
        this.Saved=Utf8;
        this.Current=Utf8;
        if(this.Root() is null){ throw new ArgumentException($"{File} は JSON として読めない。",nameof(Utf8)); }
    }
    public string File { get; }
    public byte[]Current { get; private set; }
    public bool IsChanged=>!this.Current.AsSpan().SequenceEqual(this.Saved);
    public bool CanUndo=>this.Past.Count>0;
    public bool CanRedo=>this.Future.Count>0;
    public UiJsonNode?Root()=>UiJsonNode.Parse(this.Current,this.File,new UiProblems());
    /// <summary>道の先の値。無ければ <see langword="null"/>。</summary>
    public UiJsonNode?Find(params object[]Path){
        var Node=this.Root();
        foreach(var Step in Path){
            if(Node is null){ return null; }
            Node=Child(Node,Step);
        }
        return Node;
    }
    /// <summary>値を置き換える。道の途中の鍵が無ければ、足す。並びの番号が個数と同じなら、後ろへ足す。</summary>
    /// <param name="Json">値の JSON の字。</param>
    public void Set(string Json,params object[]Path){
        using(JsonDocument.Parse(Json)){ }
        var Node=this.Root()!;
        var Depth=0;
        for(;Depth<Path.Length;Depth++){
            if(Child(Node,Path[Depth]) is not { }Next){ break; }
            Node=Next;
        }
        if(Depth==Path.Length){
            this.Apply(Node.Start,Node.End,Json);
            return;
        }
        for(var Index=Path.Length-1;Index>Depth;Index--){
            if(Path[Index] is string Name){
                Json="{ "+Quoted(Name)+": "+Json+" }";
            }else{
                Json="["+Json+"]";
            }
        }
        this.Append(Node,Path[Depth],Json);
    }
    /// <summary>並びの途中に値を足す。道の最後は、足した値が入る番号。個数と同じ番号なら、後ろへ足す。</summary>
    public void Insert(string Json,params object[]Path){
        using(JsonDocument.Parse(Json)){ }
        if(Path is not [..,int Index]||this.Find(Path[..^1]) is not {Kind:JsonValueKind.Array}Owner||Index<0||Index>Owner.Items.Count){
            throw new ArgumentException("足せる場所がない。",nameof(Path));
        }
        if(Index==Owner.Items.Count){
            this.Append(Owner,Index,Json);
            return;
        }
        this.Apply(Owner.Items[Index].Start,Owner.Items[Index].Start,Json+", ");
    }
    /// <summary>鍵か、並びの値を 1 つ消す。無ければ何もしない。</summary>
    public void Remove(params object[]Path){
        if(Path.Length==0){ throw new ArgumentException("全体は消せない。",nameof(Path)); }
        if(this.Find(Path[..^1]) is not { }Owner){ return; }
        var Entries=Spans(Owner);
        var Index=IndexOf(Owner,Path[^1]);
        if(Index<0){ return; }
        if(Entries.Count==1){
            this.Apply(Owner.Start+1,Owner.End-1,"");
        }else if(Index<Entries.Count-1){
            this.Apply(Entries[Index].Start,Entries[Index+1].Start,"");
        }else{
            this.Apply(Entries[Index-1].End,Entries[Index].End,"");
        }
    }
    public void Undo(){
        if(!this.CanUndo){ return; }
        this.Future.Push(this.Current);
        this.Current=this.Past.Pop();
    }
    public void Redo(){
        if(!this.CanRedo){ return; }
        this.Past.Push(this.Current);
        this.Current=this.Future.Pop();
    }
    /// <summary>ファイルへ書く。開いた後か保存した後に、外で変わっていたら書かない。</summary>
    /// <returns>外で変わっていて書けなければ false。</returns>
    public bool Save(){
        if(!System.IO.File.Exists(this.File)||!System.IO.File.ReadAllBytes(this.File).AsSpan().SequenceEqual(this.Saved)){ return false; }
        if(this.IsChanged){ System.IO.File.WriteAllBytes(this.File,this.Current); }
        this.Saved=this.Current;
        return true;
    }
    /// <summary>別の所で作った中身へ置き換える。1 回の「元に戻す」で戻る。</summary>
    internal void Replace(byte[]Next){
        if(this.Current.AsSpan().SequenceEqual(Next)){ return; }
        this.Past.Push(this.Current);
        this.Future.Clear();
        this.Current=Next;
    }
    private void Append(UiJsonNode Owner,object Step,string Json){
        var IsObject=Owner.Kind==JsonValueKind.Object&&Step is string;
        if(!IsObject&&!(Owner.Kind==JsonValueKind.Array&&Step is int Number&&Number==Owner.Items.Count)){
            throw new ArgumentException($"{Step} は足せない。",nameof(Step));
        }
        var Entry=Json;
        if(IsObject){ Entry=Quoted((string)Step)+": "+Json; }
        var Entries=Spans(Owner);
        if(Entries.Count==0){
            var Filled="["+Entry+"]";
            if(IsObject){ Filled="{ "+Entry+" }"; }
            this.Apply(Owner.Start,Owner.End,Filled);
            return;
        }
        // 最後の値の前の空白を、そのまま区切りに使う。1 行の書き方なら空白 1 つになる。
        var Last=Entries[^1];
        var Before=Last.Start;
        while(Before>0&&this.Current[Before-1] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'){ Before--; }
        var Space=Encoding.UTF8.GetString(this.Current,Before,Last.Start-Before);
        if(!Space.Contains('\n')){ Space=" "; }
        this.Apply(Last.End,Last.End,","+Space+Entry);
    }
    private void Apply(int Start,int End,string Text){
        var Added=Encoding.UTF8.GetBytes(Text);
        if(this.Current.AsSpan(Start,End-Start).SequenceEqual(Added)){ return; }
        this.Replace([.. this.Current.AsSpan(0,Start),.. Added,.. this.Current.AsSpan(End)]);
    }
    private static UiJsonNode?Child(UiJsonNode Node,object Step){
        if(Step is string Name){ return Node.Find(Name); }
        var Index=(int)Step;
        if(Index>=0&&Index<Node.Items.Count){ return Node.Items[Index]; }
        return null;
    }
    private static List<(int Start,int End)>Spans(UiJsonNode Owner)=>Owner.Kind==JsonValueKind.Object
        ?[.. Owner.Members.Select(static Member=>(Member.Start,Member.Value.End))]
        :[.. Owner.Items.Select(static Item=>(Item.Start,Item.End))];
    private static int IndexOf(UiJsonNode Owner,object Step){
        if(Step is int Number){
            if(Number>=0&&Number<Owner.Items.Count){ return Number; }
            return -1;
        }
        for(var Index=0;Index<Owner.Members.Count;Index++){
            if(Owner.Members[Index].Name==(string)Step){ return Index; }
        }
        return -1;
    }
    private static string Quoted(string Text)=>"\""+JsonEncodedText.Encode(Text,System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping)+"\"";
}
