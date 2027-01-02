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

    private static readonly Dictionary<string,Meaning[]> Dictionary_=BuildDictionary(false);
    /// <summary>日本語の言葉に、ほかの言語の言葉を足した物。かなのない依頼文だけに使う。</summary>
    private static readonly Dictionary<string,Meaning[]> ForeignDictionary=BuildDictionary(true);
    private static readonly int LongestWord=ForeignDictionary.Keys.Max(static Key=>Key.Length);

    private static Dictionary<string,Meaning[]> BuildDictionary(bool WithForeign){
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
        if(WithForeign){AddForeign(Add);}
        return Found.ToDictionary(static Entry=>Entry.Key,static Entry=>Entry.Value.ToArray(),StringComparer.Ordinal);
    }

    /// <summary>対象に結び付かない、ほかの言語の言葉。</summary>
    private static void AddForeign(Action<string,Meaning> Add){
        void Register(string List,Meaning Entry){
            foreach(var Surface in List.Split(',')){Add(Surface,Entry);}
        }
        foreach(var Feature in DccAiFeature.All){
            foreach(var Noun in Feature.ForeignNouns){
                var Parts=Noun.Split('=');
                Add(Parts[0],new(Role.Noun,Feature,Parts.Length>1?Parts[1]:""));
            }
            foreach(var (Value,Words) in Feature.ForeignVariantWords()){
                foreach(var Surface in Words){Add(Surface,new(Role.Variant,Feature,Value));}
            }
            foreach(var Entry in Feature.ForeignOptionWords){
                var Parts=Entry.Split('=');
                Add(Parts[0],new(Role.Option,Feature,Parts[2],Parts[1]));
            }
            foreach(var Surface in Feature.ForeignIgnored){Add(Surface,new(Role.Option,Feature));}
        }
        var Export=DccAiFeature.All.Single(static Entry=>Entry.Kind==DccAiCommandKind.TimelineExport);
        // 「演出を書き出して」と同じく、相手と動詞が続いたときだけ拾う。
        foreach(var Surface in "export the timeline,export the cutscene,exporta la línea de tiempo,exporta la cinemática,导出时间轴,导出过场,导出演出,타임라인을 내보내,타임라인 내보내,컷신을 내보내,연출을 내보내".Split(',')){
            Add(Surface,new(Role.Noun,Export));
            Add(Surface,new(Role.Verb,Verb:DccAiVerb.Export));
        }
        Register("crea,crear,créame,genera,generar,haz,hazme,做,做个,制作,创建,创造,帮我做,만들어,만들기,만들,생성해,생성,제작해,제작",new(Role.Verb,Verb:DccAiVerb.Create));
        Register("revisa,revisar,comprueba,comprobar,verifica,verificar,analiza,analizar,calcula,calcular,simula,simular,audita,检查,检查一下,检测,审核,分析,计算,模拟,查看,검사해,검사,확인해,점검해,감사해,분석해,계산해,시뮬레이션해,조사해",new(Role.Verb,Verb:DccAiVerb.Check));
        Register("repara,reparar,arregla,arreglar,corrige,corregir,修复,修好,修正,改善,고쳐,고치고,수정해,복구해,개선해",new(Role.Verb,Verb:DccAiVerb.Repair));
        Register("shorten,acorta,acortar,缩短,줄여,단축해",new(Role.Verb,Verb:DccAiVerb.Shorten));
        Register("ajusta,ajustar,调整,写回,조정해,되써",new(Role.Verb,Verb:DccAiVerb.Tune));
        Register("extrae,extraer,提取,抽取,추출해,추출,뽑아",new(Role.Verb,Verb:DccAiVerb.Extract));
        Register("attach,añádele,ponle,加上,装上,添上,绑定,붙여,넣어",new(Role.Verb,Verb:DccAiVerb.Attach));
        Register("exporta,exportar,导出,输出,내보내,출력해",new(Role.Verb,Verb:DccAiVerb.Export));
        Register("optimize,optimiza,optimizar,aligera,aligerar,优化,减面,减轻,최적화해,가볍게 해,경량화해",new(Role.Verb,Verb:DccAiVerb.Optimize));
        Register("replace,swap,sustituye,reemplaza,替换,换掉,교체해,바꿔",new(Role.Verb,Verb:DccAiVerb.Swap));
        foreach(var Surface in "añade,agrega,添加,추가해".Split(',')){
            Add(Surface,new(Role.Verb,Verb:DccAiVerb.Create));
            Add(Surface,new(Role.Place,Value:"maybe"));
        }
        Register("place it in the scene,put it in the scene,place it,ponlo en la escena,ponla en la escena,colócalo en la escena,colócala en la escena,reprodúcelo en la escena,放到场景里,放到场景中,放入场景,放进场景,放置到场景中,放置,在场景中播放,播放,씬에 배치해,씬에 놓아,씬에 넣어,배치해,씬에서 재생해,재생해",new(Role.Place,Value:"yes"));
        Register("don't place it in the scene,don't place it,without placing it,sin ponerlo en la escena,no lo pongas en la escena,no la pongas en la escena,sin colocarlo,不要放到场景里,不要放进场景,不放到场景里,不要放置,不放置,씬에 배치하지 마,씬에 놓지 마,씬에 넣지 마,배치하지 마,배치하지 말고",new(Role.Place,Value:"no"));
        Register("rojo,roja,红色,红,빨간색,빨간,빨강",new(Role.Color,Value:"#D9483B"));
        Register("azul,蓝色,蓝,파란색,파란,파랑,푸른",new(Role.Color,Value:"#3B7DD9"));
        Register("verde,绿色,녹색,초록색,초록",new(Role.Color,Value:"#3FA65A"));
        Register("amarillo,amarilla,黄色,노란색,노란,노랑",new(Role.Color,Value:"#E8C33A"));
        Register("morado,morada,violeta,púrpura,紫色,보라색,보라",new(Role.Color,Value:"#9A6CFF"));
        Register("blanco,blanca,白色,흰색,흰,하얀",new(Role.Color,Value:"#F2F2F2"));
        Register("negro,negra,黑色,검은색,검은,검정",new(Role.Color,Value:"#26262B"));
        Register("naranja,橙色,주황색,주황",new(Role.Color,Value:"#F08A3C"));
        Register("rosa,粉色,粉红色,분홍색,분홍,핑크색,핑크",new(Role.Color,Value:"#F08FB5"));
        Register("light blue,celeste,azul claro,天蓝色,浅蓝色,하늘색",new(Role.Color,Value:"#7CC8EE"));
        Register("gris,灰色,회색",new(Role.Color,Value:"#8B8D93"));
        Register("marrón,棕色,褐色,갈색",new(Role.Color,Value:"#8A5A35"));
        Register("y,和,与,以及,还有,然后,그리고,와,과,하고,랑,이랑",new(Role.Joint));
        // 冠詞、前置詞、助詞、依頼の言い回し。
        Register("一个,一根,一座,一把,一张,一首,一段,一扇,一棵,一块,一条,一套,一面,一间,一片,一只,一幅,it,me,el,la,los,las,lo,un,una,unos,unas,de,del,para,con,en,mi,mis,por favor,nuevo,nueva,llamado,llamada,con el nombre,que se llame,en la escena,a la escena,para el juego,del juego,quiero,necesito,algunos,recursos,datos,ajustes,juntos,píxeles,pixels,casillas,tamaño,color,de color,¿,¡,的,地,了,一个,一份,一套,一下,一些,个,帮我,给我,请,请帮我,吧,呢,我,用,用的,用于,为,给,把,在,中,里,在场景里,名为,叫做,设置,素材,资源,数据,一起,全部,新,新的,新建,这个游戏的,游戏的,只,要,想要,需要,像素,格,大小,颜色,의,을,를,은,는,이,가,에,에서,로,으로,용,용의,좀,줘,주세요,해,해줘,해 줘,해주세요,해 주세요,하나,한 개,새,새로,새로운,내,게임의,게임에,이 게임의,씬에,이라는 이름으로,라는 이름으로,이라는,라는,이름으로,설정,에셋,데이터,세트로,함께,한꺼번에,색,색의,크기,크기의,픽셀,칸",new(Role.Filler));
    }

    private static DccAiParsedCommand[] ParseSentence(string Text){
        var IsForeign=!Kana().IsMatch(AnyQuote().Replace(Text," "));
        // 「」を使わない言語の引用符は、かなのない文だけで名前の印にする。
        if(IsForeign){Text=Text.Replace('“','「').Replace('”','」').Replace('«','「').Replace('»','」');}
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
        if(Split(Clean.Normalize(NormalizationForm.FormKC),IsForeign) is not {} Words){return [];}
        if(Model!=null){Words.Insert(0,new([new(Role.Option,Key:"model",Value:Model)]));}
        if(Subject!=null){Words.Insert(0,new([new(Role.Option,Key:"subject",Value:Subject)]));}
        return Combine(Words,Name);
    }

    /// <summary>文を言葉に分ける。知らない言葉があれば null。</summary>
    private static List<Word>? Split(string Text,bool IsForeign){
        var Vocabulary=IsForeign?ForeignDictionary:Dictionary_;
        var Lower=Text.ToLowerInvariant();
        if(Lower.Length!=Text.Length){return null;}
        var Found=new List<Word>();
        for(var At=0;At<Text.Length;){
            if(char.IsWhiteSpace(Text[At])){
                At++;
                continue;
            }
            if(Measure(Text,At,IsForeign) is var (Length,Measured)&&Length>0){
                Found.Add(new(Measured));
                At+=Length;
                continue;
            }
            var Size=Math.Min(LongestWord,Text.Length-At);
            Meaning[]? Known=null;
            for(;Size>0;Size--){
                if(Vocabulary.TryGetValue(Lower.Substring(At,Size),out Known)&&IsWhole(Lower,At,Size)){break;}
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
        if(IsLatin(Text[At])&&At>0&&IsLatin(Text[At-1])){return false;}
        var End=At+Size;
        return !(IsLatin(Text[End-1])&&End<Text.Length&&IsLatin(Text[End]));
    }

    /// <summary>英数字と、アクセントの付いたラテン文字。</summary>
    private static bool IsLatin(char Value)=>char.IsAsciiLetterOrDigit(Value)||Value is >='\u00C0' and <='\u024F'&&char.IsLetter(Value);

    /// <summary>数と単位、色、ファイルの場所。</summary>
    private static (int Length,Meaning[] Meanings) Measure(string Text,int At,bool IsForeign){
        static Meaning Option(string Key,string Value)=>new(Role.Option,Key:Key,Value:Value);
        if(Text[At]=='#'&&HexColor().Match(Text,At) is {Success:true} Hex){return (Hex.Length,[new(Role.Color,Value:Hex.Value)]);}
        if(ModelInText().Match(Text,At) is {Success:true} File_){return (File_.Length,[Option("model",File_.Value),Option("ask","")]);}
        if(!char.IsAsciiDigit(Text[At])||At>0&&char.IsAsciiLetterOrDigit(Text[At-1])){return (0,[]);}
        if(Bpm().Match(Text,At) is {Success:true} Speed){return (Speed.Length,[Option("bpm",Speed.Groups[1].Value)]);}
        if(Square().Match(Text,At) is {Success:true} Sides&&Sides.Groups[1].Value==Sides.Groups[2].Value){return (Sides.Length,[Option("size",Sides.Groups[1].Value),Option("grid",Sides.Groups[1].Value)]);}
        var Unit=IsForeign?ForeignAmount().Match(Text,At):Match.Empty;
        if(!Unit.Success){Unit=Amount().Match(Text,At);}
        if(!Unit.Success){return (0,[]);}
        var Number=Unit.Groups[1].Value;
        return (Unit.Length,Unit.Groups[2].Value.ToLowerInvariant() switch{
            "秒" or "秒間" or "秒钟" or "초" or "segundo" or "segundos" or "second" or "seconds"=>[Option("seconds",Number)],
            "倍" or "배" or "veces" or "times"=>[Option("scale",Number)],
            "部屋" or "房间" or "방" or "sala" or "salas" or "habitaciones" or "room" or "rooms"=>[Option("rooms",Number)],
            "マス" or "格" or "칸" or "casillas" or "cells"=>[Option("grid",Number)],
            "ドット" or "px" or "ピクセル" or "像素" or "픽셀" or "píxeles" or "pixel" or "pixels"=>[Option("size",Number)],
            "m" or "メートル" or "米" or "미터" or "metro" or "metros" or "meter" or "meters"=>[Option("height",Number)],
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

    [GeneratedRegex("(?<look>(?:拍摄|跟拍|对准|looking at|following|filming|enfocando a|siguiendo a|filmando a)\\s*)?(?:「(?<a>[^「」]{1,80})」|『(?<b>[^『』]{1,80})』|\"(?<c>[^\"]{1,80})\")(?<look>を(?:写す|映す|撮る|追う)|\\s*[을를]?\\s*(?:비추는|찍는|따라가는))?",RegexOptions.IgnoreCase)]
    private static partial Regex Quoted();

    [GeneratedRegex("[\u3041-\u30FA\uFF66-\uFF9F]")]
    private static partial Regex Kana();

    [GeneratedRegex("「[^「」]*」|『[^『』]*』|\"[^\"]*\"|“[^“”]*”|«[^«»]*»")]
    private static partial Regex AnyQuote();

    [GeneratedRegex(@"\.(?:glb|gltf)$",RegexOptions.IgnoreCase)]
    private static partial Regex ModelPath();

    [GeneratedRegex(@"\G(?:Assets/|[A-Za-z0-9_\-]+)[^\s「」、。]*?\.(?:glb|gltf|png|jpg|jpeg|webp|bmp)(?![a-z])",RegexOptions.IgnoreCase)]
    private static partial Regex ModelInText();

    [GeneratedRegex(@"\G(\d{1,3})\s*[x×*]\s*(\d{1,3})\s*(?:ドット|px|ピクセル|マス|点)?",RegexOptions.IgnoreCase)]
    private static partial Regex Square();

    [GeneratedRegex(@"\G(\d{1,4}(?:\.\d+)?)\s*(?:つの)?(秒間|秒|倍|部屋|マス|ドット|px(?![a-z])|ピクセル|メートル|m(?![a-z])|fps|%|パーセント)",RegexOptions.IgnoreCase)]
    private static partial Regex Amount();

    [GeneratedRegex(@"\G(\d{1,4}(?:\.\d+)?)\s*(?:(?:个|個|개의|개)\s*)?(秒钟|秒|초|segundos?|seconds?(?![a-z])|倍|배|veces|times(?![a-z])|房间|방|salas?|habitaciones|rooms?(?![a-z])|格|칸|casillas|cells(?![a-z])|像素|픽셀|píxeles|pixels?(?![a-z])|米|미터|metros?|meters?(?![a-z]))",RegexOptions.IgnoreCase)]
    private static partial Regex ForeignAmount();
}
