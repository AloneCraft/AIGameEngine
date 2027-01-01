using System.Text;
using System.Text.RegularExpressions;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>自然な文の読み取り。頭から順に、知っている一番長い言葉を当てていく。</summary>
internal static partial class DccAiRequestParser{
    private enum Role{Noun,Variant,Option,Color,Verb,Place,Joint,Filler}

    /// <param name="Value">種類、指定の値、色など。</param>
    private sealed record Meaning(Role Role,DccAiFeature? Feature=null,string Value="",string Key="",DccAiVerb Verb=DccAiVerb.None);

    private sealed record Word(Meaning[] Meanings);

    /// <summary>文の中で見つけた対象 1 つ。</summary>
    private sealed class Target(DccAiFeature Feature){
        internal readonly DccAiFeature Feature=Feature;
        internal readonly List<string> Variants=[];
        internal readonly Dictionary<string,string> Options=new(StringComparer.OrdinalIgnoreCase);
        /// <summary>最後の種類の後に「と」があったか。なければ、2 つ目の種類とはみなさない。</summary>
        internal bool Joined;
    }

    private static readonly Dictionary<string,Meaning[]> Dictionary_=BuildDictionary();
    private static readonly int LongestWord=Dictionary_.Keys.Max(static Key=>Key.Length);

    private static Dictionary<string,Meaning[]> BuildDictionary(){
        var Found=new Dictionary<string,List<Meaning>>(StringComparer.Ordinal);
        void Add(string Surface,Meaning Entry){
            var Key=Surface.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            if(!Found.TryGetValue(Key,out var Same)){Found.Add(Key,Same=[]);}
            Same.Add(Entry);
        }
        foreach(var Feature in DccAiFeature.All){
            foreach(var Noun in Feature.Nouns){
                var Parts=Noun.Split('=');
                Add(Parts[0],new(Role.Noun,Feature,Parts.Length>1?Parts[1]:""));
            }
            foreach(var (Value,Words) in Feature.VariantWords()){
                foreach(var Surface in Words){Add(Surface,new(Role.Variant,Feature,Value));}
            }
            foreach(var Entry in Feature.OptionWords){
                var Parts=Entry.Split('=');
                Add(Parts[0],new(Role.Option,Feature,Parts[2],Parts[1]));
            }
            foreach(var Surface in Feature.Ignored){Add(Surface,new(Role.Option,Feature));}
        }
        var Export=DccAiFeature.All.Single(static Entry=>Entry.Kind==DccAiCommandKind.TimelineExport);
        foreach(var Thing in new[]{"タイムライン","カットシーン","演出"}){
            foreach(var Verb in new[]{"書き出して","出力して"}){
                // 「演出を作って」は書き出しではないので、動詞まで続いたときだけ拾う。
                Add(Thing+"を"+Verb,new(Role.Noun,Export));
                Add(Thing+"を"+Verb,new(Role.Verb,Verb:DccAiVerb.Export));
            }
        }
        foreach(var (Verb,Words) in new[]{
            (DccAiVerb.Create,"作って,つくって,作成して,作成,生成して,生成,用意して,create,generate,make"),
            (DccAiVerb.Check,"検査して,検査,調べて,確かめて,確認して,チェックして,監査して,監査,解析して,解析,計算して,シミュレートして,シミュレーションして,check,audit,analyze,simulate"),
            (DccAiVerb.Repair,"直して,修復して,修正して,補正して,改善して,つなぎ直して,repair,fix"),
            (DccAiVerb.Shorten,"短くして,短縮して"),
            (DccAiVerb.Tune,"調整して,書き戻して,tune"),
            (DccAiVerb.Extract,"抽出して,取り出して,extract"),
            (DccAiVerb.Attach,"付けて,つけて,入れて"),
            (DccAiVerb.Export,"出力して,書き出して,export"),
            (DccAiVerb.Optimize,"軽くして,最適化して"),
            (DccAiVerb.Swap,"差し替えて,置き換えて"),
        }){
            foreach(var Surface in Words.Split(',')){Add(Surface,new(Role.Verb,Verb:Verb));}
        }
        foreach(var Surface in new[]{"追加して","add"}){
            Add(Surface,new(Role.Verb,Verb:DccAiVerb.Create));
            Add(Surface,new(Role.Place,Value:"maybe"));
        }
        foreach(var Surface in "シーンに置いて,シーンにも置いて,置いて,シーンに配置して,配置して,シーンで流して,シーンに追加して,流して".Split(',')){Add(Surface,new(Role.Place,Value:"yes"));}
        foreach(var Surface in "シーンに置かないで,シーンには置かないで,置かないで,シーンに置かずに,シーンには置かずに,置かずに,シーンに置かず,置かず,配置しないで".Split(',')){Add(Surface,new(Role.Place,Value:"no"));}
        foreach(var (Hex,Words) in new[]{
            ("#D9483B","赤い,赤色,赤,red"),("#3B7DD9","青い,青色,青,blue"),("#3FA65A","緑色,緑,green"),("#E8C33A","黄色い,黄色,yellow"),("#9A6CFF","紫色,紫,purple"),
            ("#F2F2F2","白い,白色,白,white"),("#26262B","黒い,黒色,黒,black"),("#F08A3C","オレンジ色,オレンジ,橙色,orange"),("#F08FB5","ピンク色,ピンク,桃色,pink"),
            ("#7CC8EE","水色"),("#8B8D93","灰色,グレー,gray,grey"),("#8A5A35","茶色い,茶色,brown"),
        }){
            foreach(var Surface in Words.Split(',')){Add(Surface,new(Role.Color,Value:Hex));}
        }
        foreach(var Surface in "と,や,、,・,&,そして,それから,and".Split(',')){Add(Surface,new(Role.Joint));}
        foreach(var Surface in ("の,な,を,に,で,は,も,用の,用,から,した,設定,素材,アセット,データ,セットで,まとめて,一括で,一式,新しい,新しく,新規に,新規,ゲームの,ゲームに,このゲームの,シーンに,という名前で,という名前の,という,名前で,1つ,ひとつ,一つ,"+
            "だけ,して,ください,下さい,くれますか,くれる,ほしい,欲しい,ちょうだい,お願いします,お願い,ね,よ,。,!,?,.,(,),a,an,the,new,my,some,please,of,with,for,from,named,called,in the scene,to the scene").Split(',')){Add(Surface,new(Role.Filler));}
        return Found.ToDictionary(static Entry=>Entry.Key,static Entry=>Entry.Value.ToArray(),StringComparer.Ordinal);
    }

    private static DccAiParsedCommand[] ParseSentence(string Text){
        string? Name=null;
        string? Model=null;
        string? Subject=null;
        var Free=false;
        var Clean=Quoted().Replace(Text,Match=>{
            var Inside=Match.Groups.Cast<Group>().Skip(1).First(static Group=>Group.Success&&Group.Name is "a" or "b" or "c").Value.Trim();
            if(Match.Groups["look"].Success){
                Free|=Subject!=null;
                Subject=Inside;
            }else if(ModelPath().IsMatch(Inside)){
                Free|=Model!=null;
                Model=Inside;
            }else{
                Free|=Name!=null;
                Name=Inside;
            }
            // 言葉のつながりが、かっこの前後でくっつかないようにする。
            return " ";
        });
        // 名前が 2 つあると、どれに付けるのか決められない。
        if(Free||Name is ""){return [];}
        if(Split(Clean.Normalize(NormalizationForm.FormKC)) is not {} Words){return [];}
        if(Model!=null){Words.Insert(0,new([new(Role.Option,Key:"model",Value:Model)]));}
        if(Subject!=null){Words.Insert(0,new([new(Role.Option,Key:"subject",Value:Subject)]));}
        return Combine(Words,Name);
    }

    /// <summary>文を言葉に分ける。知らない言葉があれば null。</summary>
    private static List<Word>? Split(string Text){
        var Lower=Text.ToLowerInvariant();
        if(Lower.Length!=Text.Length){return null;}
        var Found=new List<Word>();
        for(var At=0;At<Text.Length;){
            if(char.IsWhiteSpace(Text[At])){
                At++;
                continue;
            }
            if(Measure(Text,At) is var (Length,Measured)&&Length>0){
                Found.Add(new(Measured));
                At+=Length;
                continue;
            }
            var Size=Math.Min(LongestWord,Text.Length-At);
            Meaning[]? Known=null;
            for(;Size>0;Size--){
                if(Dictionary_.TryGetValue(Lower.Substring(At,Size),out Known)&&IsWhole(Lower,At,Size)){break;}
                Known=null;
            }
            if(Known==null){return null;}
            Found.Add(new(Known));
            At+=Size;
        }
        return Found;
    }

    /// <summary>英数字の言葉は、前後が英数字でないときだけ一致とみなす。search の中の arch は拾わない。</summary>
    private static bool IsWhole(string Text,int At,int Size){
        if(char.IsAsciiLetterOrDigit(Text[At])&&At>0&&char.IsAsciiLetterOrDigit(Text[At-1])){return false;}
        var End=At+Size;
        return !(char.IsAsciiLetterOrDigit(Text[End-1])&&End<Text.Length&&char.IsAsciiLetterOrDigit(Text[End]));
    }

    /// <summary>数と単位、色、ファイルの場所。</summary>
    private static (int Length,Meaning[] Meanings) Measure(string Text,int At){
        static Meaning Option(string Key,string Value)=>new(Role.Option,Key:Key,Value:Value);
        if(Text[At]=='#'&&HexColor().Match(Text,At) is {Success:true} Hex){return (Hex.Length,[new(Role.Color,Value:Hex.Value)]);}
        if(ModelInText().Match(Text,At) is {Success:true} File_){return (File_.Length,[Option("model",File_.Value),Option("ask","")]);}
        if(!char.IsAsciiDigit(Text[At])||At>0&&char.IsAsciiLetterOrDigit(Text[At-1])){return (0,[]);}
        if(Bpm().Match(Text,At) is {Success:true} Speed){return (Speed.Length,[Option("bpm",Speed.Groups[1].Value)]);}
        if(Square().Match(Text,At) is {Success:true} Sides&&Sides.Groups[1].Value==Sides.Groups[2].Value){return (Sides.Length,[Option("size",Sides.Groups[1].Value),Option("grid",Sides.Groups[1].Value)]);}
        if(Amount().Match(Text,At) is not {Success:true} Unit){return (0,[]);}
        var Number=Unit.Groups[1].Value;
        return (Unit.Length,Unit.Groups[2].Value.ToLowerInvariant() switch{
            "秒" or "秒間"=>[Option("seconds",Number)],
            "倍"=>[Option("scale",Number)],
            "部屋"=>[Option("rooms",Number)],
            "マス"=>[Option("grid",Number)],
            "ドット" or "px" or "ピクセル"=>[Option("size",Number)],
            "m" or "メートル"=>[Option("height",Number)],
            _=>[Option("ask","")]
        });
    }

    private static DccAiParsedCommand[] Combine(List<Word> Words,string? Name){
        var Targets=new List<Target>();
        var Waiting=new List<Word>();
        var Verbs=DccAiVerb.None;
        var Place="";
        foreach(var Word in Words){
            var IsUsed=false;
            foreach(var Entry in Word.Meanings){
                if(Entry.Role==Role.Verb){
                    Verbs|=Entry.Verb;
                    IsUsed=true;
                }else if(Entry.Role==Role.Place){
                    if(Entry.Value!="maybe"){
                        if(Place.Length>0&&Place!=Entry.Value){return [];}
                        Place=Entry.Value;
                    }else if(Place.Length==0){Place="maybe";}
                    IsUsed=true;
                }
            }
            if(Word.Meanings.FirstOrDefault(static Entry=>Entry.Role==Role.Noun) is not {} Noun){
                if(!IsUsed){Waiting.Add(Word);}
                continue;
            }
            // 前に付いた言葉は、次の対象の物。合わなければ、1 つ前の対象の物。
            var Next=Targets.Find(Entry=>Entry.Feature==Noun.Feature)??new(Noun.Feature!);
            if(!Settle(Waiting,Next,Targets.LastOrDefault())||Noun.Value.Length>0&&!AddVariant(Next,Noun.Value)){return [];}
            Waiting.Clear();
            if(!Targets.Contains(Next)){Targets.Add(Next);}
        }
        if(Targets.Count==0||!Settle(Waiting,null,Targets[^1])){return [];}
        return Build(Targets,Verbs,Place,Name);
    }

    /// <summary>対象に付いた言葉を割り当てる。どちらの対象にも合わない言葉があれば false。</summary>
    private static bool Settle(List<Word> Waiting,Target? Next,Target? Previous){
        foreach(var Word in Waiting){
            if(Word.Meanings.Any(static Entry=>Entry.Role==Role.Joint)){
                if(Next!=null){Next.Joined=true;}
                if(Previous!=null){Previous.Joined=true;}
                continue;
            }
            var Used=Next!=null&&Take(Next,Word)||Previous!=null&&Take(Previous,Word);
            if(Used is false&&!Word.Meanings.Any(static Entry=>Entry.Role==Role.Filler)){return false;}
        }
        return true;
    }

    private static bool Take(Target Owner,Word Word){
        foreach(var Entry in Word.Meanings){
            if(Entry.Feature!=null&&Entry.Feature!=Owner.Feature){continue;}
            if(Entry.Role==Role.Variant){return AddVariant(Owner,Entry.Value);}
            var Key=Entry.Key;
            if(Entry.Role==Role.Color){Key="color";}
            else if(Entry.Role!=Role.Option){continue;}
            if(Entry.Feature!=null&&Key.Length==0){return true;}
            if(Key=="ask"||Key=="model"&&Owner.Feature.ReadsRequest){
                if(Owner.Feature.ReadsRequest){return true;}
                continue;
            }
            if(!Owner.Feature.Options.Contains(Key)||Owner.Options.TryGetValue(Key,out var Old)&&Old!=Entry.Value){continue;}
            Owner.Options[Key]=Entry.Value;
            return true;
        }
        return false;
    }

    /// <summary>「剣と盾」なら 2 つ。「静かな戦闘の」のように、つながずに違う種類が重なれば、決められないので false。</summary>
    private static bool AddVariant(Target Owner,string Value){
        if(Owner.Variants.Contains(Value)){return true;}
        if(Owner.Variants.Count>0&&!Owner.Joined){return false;}
        Owner.Variants.Add(Value);
        Owner.Joined=false;
        return true;
    }

    private static DccAiParsedCommand[] Build(List<Target> Targets,DccAiVerb Verbs,string Place,string? Name){
        var Accepted=Targets.Aggregate(DccAiVerb.None,static (All,Entry)=>All|Entry.Feature.Verbs);
        if((Verbs&~Accepted)!=0){return [];}
        if(Place is "yes" or "no"&&!Targets.Any(static Entry=>Entry.Feature.CanPlace)){return [];}
        var Commands=new List<DccAiParsedCommand>();
        foreach(var Entry in Targets){
            var Feature=Entry.Feature;
            if((Verbs&Feature.Verbs)==0&&!(Verbs==0&&Feature.IsCheck)){return [];}
            if(Entry.Variants.Count==0){
                if(Feature.NeedsVariant){return [];}
                var IsRepair=Feature.RepairVariant.Length>0&&(Verbs&(DccAiVerb.Repair|DccAiVerb.Shorten))!=0;
                Entry.Variants.Add(IsRepair?Feature.RepairVariant:Feature.DefaultVariant);
            }
            foreach(var Variant in Entry.Variants){
                var Title=Name??DefaultName(Feature,Variant);
                if(Name==null&&Feature.Kind==DccAiCommandKind.TimelineExport){Title="";}
                else if(Name!=null&&Commands.Count>0){Title+=Commands.Any(Made=>Made.Kind==Feature.Kind)?"_"+Variant:Feature.Suffix;}
                var IsPlaced=Feature.CanPlace&&(Place is "yes" or "maybe"||Feature.PlacesByDefault&&Place!="no");
                Commands.Add(new(Feature.Kind,Title,Variant,IsPlaced,Entry.Options.GetValueOrDefault("color"),Entry.Options));
            }
        }
        return [..Commands];
    }

    [GeneratedRegex("(?:「(?<a>[^「」]{1,80})」|『(?<b>[^『』]{1,80})』|\"(?<c>[^\"]{1,80})\")(?<look>を(?:写す|映す|撮る|追う))?")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\.(?:glb|gltf)$",RegexOptions.IgnoreCase)]
    private static partial Regex ModelPath();

    [GeneratedRegex(@"\G(?:Assets/|[A-Za-z0-9_\-]+)[^\s「」、。]*?\.(?:glb|gltf|png|jpg|jpeg|webp|bmp)(?![a-z])",RegexOptions.IgnoreCase)]
    private static partial Regex ModelInText();

    [GeneratedRegex(@"\G(\d{1,3})\s*[x×*]\s*(\d{1,3})\s*(?:ドット|px|ピクセル|マス|点)?",RegexOptions.IgnoreCase)]
    private static partial Regex Square();

    [GeneratedRegex(@"\G(\d{1,4}(?:\.\d+)?)\s*(?:つの)?(秒間|秒|倍|部屋|マス|ドット|px(?![a-z])|ピクセル|メートル|m(?![a-z])|fps|%|パーセント)",RegexOptions.IgnoreCase)]
    private static partial Regex Amount();
}
