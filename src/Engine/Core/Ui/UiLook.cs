using System.Text.Json;
using AIGameEngine.Core;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Ui;
/// <summary>見た目ファイルに書いた値 1 つ。<see cref="Location"/> は、その値を決めた行。</summary>
/// <param name="Json"><c>$名前</c> を値に直した後の JSON。</param>
/// <param name="IsValid">書き間違いなら false。値は使えない。</param>
public sealed record UiLookValue(UiJsonNode Json,SourceLocation Location,bool IsValid=true);
/// <summary><c>rules</c> の鍵。<c>種類</c>、<c>種類@段</c>、<c>種類#名前</c> と、それぞれに状態を付けた形。</summary>
/// <param name="Level">0 は「段を書いていない」、1 は最初の段、2 は 2 段目から下の全部。</param>
/// <param name="Name">空は「名前を書いていない」。</param>
public readonly record struct UiSelector(UiKind Kind,int Level,string Name,UiStates State){
    public override string ToString(){
        var Text=UiNames.Of(this.Kind);
        if(this.Level>0){Text+="@"+this.Level;}
        if(this.Name.Length>0){Text+="#"+this.Name;}
        if(this.State!=UiStates.None){Text+=":"+UiNames.Of(this.State);}
        return Text;
    }
}
/// <summary><c>rules</c> の鍵 1 つに書いた値。<paramref name="Container"/> があれば、その入れ物の <c>inside</c> に書いた物。</summary>
/// <param name="Values">値までの道と、値。例：<c>label.color</c>、<c>decor.赤の三角.fill</c>。</param>
public sealed record UiLookRule(UiSelector?Container,UiSelector Selector,SourceLocation Location,IReadOnlyDictionary<string,UiLookValue>Values);
/// <summary>見た目を当てる相手。入れ子のメニューは、親の中の行（<see cref="Row"/>）と、開いた中身（<see cref="Of"/>）の 2 つになる。</summary>
/// <param name="Containers"><c>inside</c> が当たる入れ物。内側から順に、入っているまとまりと、すぐ外のメニューまで。</param>
public sealed record UiLookTarget(UiKind Kind,int Level,string Name,IReadOnlyList<UiLookTarget>Containers){
    /// <summary>部品そのもの。メニューなら、開いた中身。</summary>
    public static UiLookTarget Of(UiPart Part){
        var Level=Part.Level;
        if(Part is {Kind:UiKind.Menu,IsOuterMenu:false}){Level++;}
        return new(Part.Kind,Level,Part.Name,ContainersOf(Part));
    }
    /// <summary>入れ子のメニューの、親の中の 1 行。</summary>
    public static UiLookTarget Row(UiPart Menu)=>new(UiKind.Item,Menu.Level,Menu.Name,ContainersOf(Menu));
    /// <summary>エンジンが作る、画面に 1 つだけの部品。</summary>
    public static UiLookTarget Made(UiKind Kind)=>new(Kind,0,"",[]);
    private static List<UiLookTarget>ContainersOf(UiPart Part){
        var Result=new List<UiLookTarget>();
        foreach(var Owner in Part.Ancestors){
            if(Owner.Kind is UiKind.Menu or UiKind.Group){Result.Add(Of(Owner));}
            if(Owner.Kind==UiKind.Menu){break;}
        }
        return Result;
    }
}
/// <summary>重ねた結果。</summary>
/// <param name="Values">値までの道と、勝った値。<c>motion</c> は入れない。</param>
/// <param name="Motions">状態ごとの <c>motion</c>。<see cref="UiStates.None"/> は、状態の無い鍵に書いた物。</param>
public sealed record UiResolvedLook(IReadOnlyDictionary<string,UiLookValue>Values,IReadOnlyDictionary<UiStates,IReadOnlyDictionary<string,UiLookValue>>Motions){
    public UiLookValue?this[string Path]=>this.Values.GetValueOrDefault(Path);
}
/// <summary>
/// 画面の見え方を書いたファイル（<c>.cgeuitheme</c>、<c>cge-ui-theme/2</c>）。「どれを」「どの状態の時に」「どう見せるか」の一覧で、書いた順番は結果に関わらない。
/// 前の形式 <c>cge-ui-theme/1</c> は断る。
/// </summary>
public sealed partial class UiLook{
    public const string Schema="cge-ui-theme/2";
    public const string Extension=".cgeuitheme";
    /// <summary>もう使えない、前の形式の名前。黙って無視せず、直し方を付けて断る。</summary>
    internal const string OldSchema="cge-ui-theme/1";
    internal static string OldMessage=>T($"前の形式 {OldSchema} は使えない。",$"The old format {OldSchema} cannot be used.",$"El formato antiguo {OldSchema} no se puede usar.",$"旧格式 {OldSchema} 无法使用。",$"이전 형식 {OldSchema}은(는) 사용할 수 없습니다.");
    internal static string OldFix=>T($"{Schema} の形に書き直す。項目ごとの移し方は、エンジンの Document/ゲーム画面のUI/前の部品から移す/lv2.md。",$"Rewrite it in the {Schema} format. See the engine document Document/ゲーム画面のUI/前の部品から移す/lv2.md.",$"Reescríbalo en el formato {Schema}. Consulte Document/ゲーム画面のUI/前の部品から移す/lv2.md.",$"请改写为 {Schema} 格式。各项迁移方法见 Document/ゲーム画面のUI/前の部品から移す/lv2.md。",$"{Schema} 형식으로 다시 작성하세요. Document/ゲーム画面のUI/前の部品から移す/lv2.md 참고.");
    /// <summary>前の形式なら、<c>schema</c> の場所。</summary>
    internal static SourceLocation?OldAt(UiJsonNode Json){
        if(Json.Find("schema") is {Kind:JsonValueKind.String,Text:OldSchema}Written){return Written.Location;}
        return null;
    }
    private readonly UiLookSheet Sheet;
    internal UiLook(string File,UiLookSheet Sheet){
        this.File=File;
        this.Sheet=Sheet;
        this.WrittenKinds=[.. Sheet.Rules.Keys.Select(static Key=>Key.Selector.Kind)];
        this.Rules=[.. Sheet.Rules.Select(static Pair=>new UiLookRule(Pair.Key.Container,Pair.Key.Selector,Pair.Value.Location,Pair.Value.Body.Values))];
    }
    public string File{get;}
    /// <summary>土台と自分を 1 つにまとめた後の、鍵ごとの値。</summary>
    public IReadOnlyList<UiLookRule>Rules{get;}
    /// <summary>
    /// 読んで調べ、土台とまとめる。書き間違いは <paramref name="Problems"/> へ全部入れる。JSON として読めない時と、別の形式の時だけ <see langword="null"/> を返す。
    /// 書き間違いがある見た目を使ってよいかは、<see cref="UiProblems.HasErrors"/> で決める。
    /// </summary>
    /// <param name="ReadBase"><c>Assets/</c> から始まる道のファイルを読む。無ければ <see langword="null"/> を返す。</param>
    public static UiLook?Read(ReadOnlyMemory<byte>Utf8,string File,Func<string,ReadOnlyMemory<byte>?>ReadBase,UiProblems Problems){
        if(UiJsonNode.Parse(Utf8,File,Problems) is not {}Json){return null;}
        if(OldAt(Json) is {}Old){
            Problems.Error(UiProblemKind.WrongSchema,Old,OldMessage,OldFix);
            return null;
        }
        if(!UiShape.IsSchema(Json,Schema,Problems)){return null;}
        return new(File,UiLookSheet.Read(Json,ReadBase,Problems));
    }
    /// <summary>印の絵のファイル。<c>icons</c> に無ければ空。</summary>
    public string Icon(string Name)=>this.Sheet.Icons.GetValueOrDefault(Name,"");
    /// <summary>単位の出し方。<c>{0}</c> に値が入る。<c>units</c> に無ければ、値だけを出す。</summary>
    public string Unit(string Name)=>this.Sheet.Units.GetValueOrDefault(Name,"{0}");
    /// <summary>相手に当たる値を全部重ねる。後の物ほど強い：状態、<c>inside</c>、入れ物の指し方、指し方の順に比べる。</summary>
    public UiResolvedLook Resolve(UiLookTarget Target,UiStates Active){
        var Best=this.BestOf(Target,Active,null);
        var Values=new Dictionary<string,UiLookValue>(StringComparer.Ordinal);
        var Motions=new Dictionary<UiStates,IReadOnlyDictionary<string,UiLookValue>>();
        foreach(var ((Motion,Path),(_,Value)) in Best){
            if(!IsMotion(Path)){
                Values.Add(Path,Value);
                continue;
            }
            if(!Motions.TryGetValue(Motion,out var Own)){Motions.Add(Motion,Own=new Dictionary<string,UiLookValue>(StringComparer.Ordinal));}
            ((Dictionary<string,UiLookValue>)Own).Add(Path,Value);
        }
        return new(Values,Motions);
    }
    /// <summary>値ごとに、一番強い書き方を選ぶ。</summary>
    /// <param name="Only">あれば、この状態の鍵に書いた物だけを見る。</param>
    private Dictionary<(UiStates Motion,string Path),(Strength Strength,UiLookValue Value)>BestOf(UiLookTarget Target,UiStates Active,UiStates?Only){
        var Best=new Dictionary<(UiStates Motion,string Path),(Strength Strength,UiLookValue Value)>();
        void Offer(UiStates Motion,string Path,Strength Strength,UiLookValue Value){
            if(!Best.TryGetValue((Motion,Path),out var Now)||Strength.CompareTo(Now.Strength)>0){Best[(Motion,Path)]=(Strength,Value);}
        }
        foreach(var (Key,Rule) in this.Sheet.Rules){
            if((Only is not null&&Key.Selector.State!=Only)||StrengthOf(Key,Target,Active) is not {}Strength){continue;}
            foreach(var (Path,Value) in Rule.Body.Values){
                if(IsMotion(Path)){
                    Offer(Key.Selector.State,Path,Strength,Value);
                    continue;
                }
                Offer(UiStates.None,Path,Strength,Value);
                if(!IsInherited(Path)){continue;}
                foreach(var Part in UiLookTable.TextParts(Target.Kind)){Offer(UiStates.None,$"{Part}.{Path}",Strength with{Written=0},Value);}
            }
        }
        return Best;
    }
    /// <summary>状態ごとに分けたままの値。弱い状態から順に重ねると、<see cref="Resolve"/> と同じになる。状態の間を動かす時に使う。</summary>
    internal UiLayers LayersOf(UiLookTarget Target){
        Dictionary<string,UiLookValue>Read(UiStates State){
            var Result=new Dictionary<string,UiLookValue>(StringComparer.Ordinal);
            foreach(var ((_,Path),(_,Value)) in this.BestOf(Target,State,State)){Result.Add(Path,Value);}
            return Result;
        }
        var Over=UiNames.States.Select(State=>(State,Values:(IReadOnlyDictionary<string,UiLookValue>)Read(State))).Where(static Item=>Item.Values.Count>0).ToArray();
        return new(Target.Kind,Read(UiStates.None),Over);
    }
    /// <summary>相手で流す時間割。書いた名前の順。</summary>
    internal IReadOnlyList<UiClip>ClipsOf(UiLookTarget Target)=>[.. this.Sheet.Clips.Where(Clip=>IsMatch(Clip.On,Target))];
    /// <summary>相手に当たる鍵のうち、一番強い物の場所。無ければ <see langword="null"/>。</summary>
    internal SourceLocation?StrongestRule(UiLookTarget Target)=>this.Matching(Target,UiStates.None).OrderByDescending(static Item=>Item.Strength).Select(static Item=>(SourceLocation?)Item.Rule.Location).FirstOrDefault();
    internal IEnumerable<(Strength Strength,UiLookSheet.Rule Rule)>Matching(UiLookTarget Target,UiStates Active){
        foreach(var (Key,Rule) in this.Sheet.Rules){
            if(StrengthOf(Key,Target,Active) is {}Strength){yield return (Strength,Rule);}
        }
    }
    internal UiLookSheet Written=>this.Sheet;
    /// <summary>その種類の鍵が 1 つでもあるか。</summary>
    internal bool HasRule(UiKind Kind)=>this.WrittenKinds.Contains(Kind);
    private readonly HashSet<UiKind>WrittenKinds;

    /// <summary>重ねる時の強さ。左の項目から順に比べる。同じ鍵は 1 つしか無いので、同じ強さの値が 2 つ当たることは無い。</summary>
    /// <param name="Scope">0 は外側の <c>rules</c>。<c>inside</c> は 1 以上で、相手に近い入れ物ほど大きい。</param>
    /// <param name="Written">中の部品に直接書いた物は 1、部品に書いて中へ効く物は 0。</param>
    internal readonly record struct Strength(UiStates State,int Scope,int Container,int Selector,int Written):IComparable<Strength>{
        public int CompareTo(Strength Other)=>(this.State,this.Scope,this.Container,this.Selector,this.Written).CompareTo((Other.State,Other.Scope,Other.Container,Other.Selector,Other.Written));
    }
    private static Strength?StrengthOf((UiSelector?Container,UiSelector Selector)Key,UiLookTarget Target,UiStates Active){
        if(!IsMatch(Key.Selector,Target)||(Active&Key.Selector.State)!=Key.Selector.State){return null;}
        if(Key.Container is not {}Outer){return new(Key.Selector.State,0,0,Precision(Key.Selector),1);}
        for(var Index=0;Index<Target.Containers.Count;Index++){
            if(IsMatch(Outer,Target.Containers[Index])){return new(Key.Selector.State,Target.Containers.Count-Index,Precision(Outer),Precision(Key.Selector),1);}
        }
        return null;
    }
    private static bool IsMatch(UiSelector Selector,UiLookTarget Target)=>Selector.Kind==Target.Kind&&(Selector.Name.Length==0||Selector.Name==Target.Name)&&(Selector.Level==0||Selector.Level==Math.Min(Target.Level,2));
    /// <summary>種類は 0、種類@段は 1、種類#名前は 2。</summary>
    private static int Precision(UiSelector Selector){
        if(Selector.Name.Length>0){return 2;}
        return Math.Min(Selector.Level,1);
    }
    /// <summary>部品に書くと、中の字の部品の全部に効く値か。</summary>
    private static bool IsInherited(string Path)=>Path is "font" or "size" or "lineHeight" or "color" or "outline.color" or "outline.width";
    private static bool IsMotion(string Path){
        var Last=Path.LastIndexOf('.');
        return Last>0&&Path[(Last+1)..] is "time" or "ease" or "delay" or "each"&&(Path[..Last]=="motion"||Path[..Last].EndsWith(".motion",StringComparison.Ordinal));
    }
}
/// <summary>字体の、検査に要る性質。</summary>
/// <param name="Spread">輪郭の外側に持っている幅。字の大きさに対する割合。</param>
public sealed record UiFontFacts(float Spread,Func<int,bool>Has);
/// <summary>素材のファイル。中身を読める所からだけ渡す。</summary>
public interface IUiAssets{
    bool Exists(string Path);
    /// <summary>読めなければ <see langword="null"/>。</summary>
    UiFontFacts?Font(string Path);
}
