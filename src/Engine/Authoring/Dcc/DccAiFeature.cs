using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Authoring.Dcc;

/// <summary>頼み方の種類。作る機能に「直して」と言われたときなど、合わない頼みを AI へ渡すために使う。</summary>
[Flags]
internal enum DccAiVerb{
    None=0,
    Create=1,
    Check=2,
    Repair=4,
    Shorten=8,
    Tune=16,
    Extract=32,
    Attach=64,
    Export=128,
    Optimize=256,
    Swap=512,
}

/// <summary>文の指示で動かせる機能 1 つ。<c>/dcc</c> と自然な文の両方が、この表だけを見る。</summary>
internal sealed record DccAiFeature(DccAiCommandKind Kind,Func<string> Title,string[] Slash){
    /// <summary>今の表示言語の機能名。</summary>
    internal string Label=>this.Title();
    /// <summary>文の中でこの機能を指す言葉。「言葉=種類」と書くと、その種類も決まる。</summary>
    internal string[] Nouns{get;init;}=[];
    /// <summary>種類を決める言葉。「種類:言葉,言葉」。最初の物が既定。</summary>
    internal string[] Variants{get;init;}=[];
    /// <summary>「名前=値」で受け取る指定。</summary>
    internal string[] Options{get;init;}=[];
    /// <summary>指定を決める言葉。「言葉=名前=値」。</summary>
    internal string[] OptionWords{get;init;}=[];
    /// <summary>あってもなくても結果が同じ言葉。</summary>
    internal string[] Ignored{get;init;}=[];
    /// <summary>ほかの言語の <see cref="Nouns"/>。<c>Foreign</c> の付く言葉は、かなのない依頼文だけで読む。漢字が同じ言葉で日本語の読み方が変わらないようにするため。</summary>
    internal string[] ForeignNouns{get;init;}=[];
    /// <summary>ほかの言語の <see cref="Variants"/>。</summary>
    internal string[] ForeignVariants{get;init;}=[];
    /// <summary>ほかの言語の <see cref="OptionWords"/>。</summary>
    internal string[] ForeignOptionWords{get;init;}=[];
    /// <summary>ほかの言語の <see cref="Ignored"/>。</summary>
    internal string[] ForeignIgnored{get;init;}=[];
    internal DccAiVerb Verbs{get;init;}=DccAiVerb.Create;
    /// <summary>まとめて作るときに、2 つ目からの名前の後に付ける。</summary>
    internal string Suffix{get;init;}="";
    /// <summary>シーンに置ける物か。</summary>
    internal bool CanPlace{get;init;}
    /// <summary>何も言われなければ、シーンに置くか。</summary>
    internal bool PlacesByDefault{get;init;}
    /// <summary>種類がなければ何を作るか決められないので、文では種類が要る。</summary>
    internal bool NeedsVariant{get;init;}
    /// <summary>調べるだけの機能。「…チェック」のように、動詞がなくても頼みと分かる。</summary>
    internal bool IsCheck{get;init;}
    /// <summary>対象のファイルや割合などを、元の文から自分で読む機能。</summary>
    internal bool ReadsRequest{get;init;}
    /// <summary>直すように頼まれたときの種類。</summary>
    internal string RepairVariant{get;init;}="";

    internal string DefaultVariant=>this.Variants.Length==0?"":this.Variants[0].Split(':')[0];

    internal IEnumerable<(string Value,string[] Words)> VariantWords()=>Split(this.Variants);

    internal IEnumerable<(string Value,string[] Words)> ForeignVariantWords()=>Split(this.ForeignVariants);

    private static IEnumerable<(string Value,string[] Words)> Split(string[] Entries){
        foreach(var Entry in Entries){
            var Parts=Entry.Split(':',2);
            yield return (Parts[0],Parts.Length==1?[]:Parts[1].Split(','));
        }
    }

    /// <summary>種類の名前か、それを指す言葉から、決まった名前にする。</summary>
    internal string? VariantOf(string Word){
        foreach(var (Value,Words) in this.VariantWords().Concat(this.ForeignVariantWords())){
            if(Value.Equals(Word,StringComparison.OrdinalIgnoreCase)||Words.Contains(Word,StringComparer.OrdinalIgnoreCase)){return Value;}
        }
        return null;
    }

    internal string Help(){
        var Text=$"/dcc {this.Slash[0]}"+T("：",": ",": ","：",": ")+this.Label;
        if(this.Variants.Length>0){Text+=T("。種類: ",". Kinds: ",". Tipos: ","。种类: ",". 종류: ")+string.Join(T("、",", ",", ","、",", "),this.VariantWords().Select(static Entry=>Entry.Value));}
        if(this.Options.Length>0){Text+=T("。指定: ",". Options: ",". Opciones: ","。指定: ",". 지정: ")+string.Join(T("、",", ",", ","、",", "),this.Options.Select(static Name=>Name+"="));}
        return Text;
    }

    internal static readonly DccAiFeature[] All=[
        new(DccAiCommandKind.Geometry,static()=>T("粘土の形","Clay shape","Forma de arcilla","黏土造型","점토 모양"),["model","geo","mesh","geometry"]){
            ForeignNouns=["modelo 3d","columna=pillar","columna de piedra=pillar","pilar=pillar","pilar de piedra=pillar","arco=arch","arco de piedra=arch","arcilla","forma de arcilla","3d模型","立体模型","黏土","黏土造型","石头柱子=pillar","柱子=pillar","圆柱=pillar","拱门=arch","石拱门=arch","점토","점토 모양","3d 모델","입체 모델","돌기둥=pillar","기둥=pillar","원기둥=pillar","아치=arch","돌 아치=arch"],ForeignVariants=["smooth_union:unión suave,fusionado,平滑融合,融合形状,부드러운 결합","pillar:columna,pilar,柱子,기둥","arch:arco,拱门,아치","box:caja,bloque,cubo,箱子,方块,立方体,상자,블록,정육면체","sphere:esfera,bola,球体,구,공","hollow_box:hollow box,caja hueca,空心箱子,空心盒子,속이 빈 상자"],
            Nouns=["石柱=pillar","柱=pillar","円柱=pillar","石のアーチ=arch","アーチ=arch","3dモデル","立体モデル","粘土","粘土の形","pillar=pillar","stone pillar=pillar","arch=arch","stone arch=arch","3d model"],
            Variants=["smooth_union:なめらかな合体,溶けた形","pillar:柱","arch:アーチ","box:箱,ブロック,立方体,cube","sphere:球,ボール","hollow_box:中空の箱"],
            Options=["scale","blend"],CanPlace=true,PlacesByDefault=true,NeedsVariant=true,Suffix="_model"},
        new(DccAiCommandKind.Material,static()=>T("材質","Material","Material","材质","재질"),["mat","material","shader"]){
            ForeignNouns=["materiales","材质","着色器","재질","머티리얼","셰이더"],ForeignVariants=["Stone:piedra,roca,石头,石材,岩石,돌,석재,바위","Metal:metálico,metálica,hierro,acero,金属,钢铁,铁,钢,금속,메탈,철,강철","Wood:madera,木头,木材,木纹,나무,목재","Grass:hierba,césped,musgo,草地,青苔,풀,잔디,이끼","Sand:arena,沙子,沙,모래","Dirt:tierra,barro,泥土,흙,진흙","Gold:oro,dorado,黄金,金色,금,황금"],
            Nouns=["材質","マテリアル","シェーダー","material"],
            Variants=["Stone:石,石材,岩,stone","Metal:金属,メタル,鉄,鋼,metal,iron,steel","Wood:木,木材,木目,wood","Grass:草,芝,苔,grass","Sand:砂,sand","Dirt:土,泥,dirt","Gold:金,黄金,gold"],
            Options=["color","roughness","metallic","toon"],Suffix="_mat"},
        new(DccAiCommandKind.ShaderGraph,static()=>T("ノードの材質","Node material","Material de nodos","节点材质","노드 재질"),["shadergraph","nodegraph","sgraph"]){
            ForeignNouns=["grafo de shaders","nodo de shader","material de nodos","shader de holograma=hologram","shader de lava=lava","shader de agua=water","shader toon=toon","water shader=water","toon shader=toon","着色器节点","着色器图","节点着色器","节点材质","全息着色器=hologram","熔岩着色器=lava","水面着色器=water","卡通着色器=toon","셰이더 노드","셰이더 그래프","노드 셰이더","노드 재질","홀로그램 셰이더=hologram","용암 셰이더=lava","수면 셰이더=water","툰 셰이더=toon"],ForeignVariants=["hologram:holograma,全息,홀로그램","lava:岩浆,熔岩,용암,마그마","water:agua,ondas,水波,波纹,물,물결,파문","toon:estilo anime,卡通,动画风,툰,애니메이션풍"],
            Nouns=["シェーダーノード","シェーダーグラフ","ノードシェーダー","ノードの材質","ホログラムシェーダー=hologram","溶岩シェーダー=lava","水面シェーダー=water","トゥーンシェーダー=toon","shader graph","shader node","lava shader=lava","hologram shader=hologram"],
            Variants=["hologram:ホログラム","lava:溶岩,マグマ,magma","water:水面,波紋,水","toon:トゥーン,アニメ調"],Suffix="_shader"},
        new(DccAiCommandKind.PostProcess,static()=>T("画面の仕上げ","Screen finish","Acabado de pantalla","画面后处理","화면 마감"),["postprocess","post","lut"]){
            ForeignNouns=["posprocesado","posprocesamiento","acabado de pantalla","efecto de posprocesado","后处理","画面后处理","后期特效","포스트 프로세스","후처리","포스트 이펙트","화면 마감","crt retro=retro","retro crt=retro","复古crt=retro","레트로 crt=retro"],ForeignVariants=["cinematic:cinematográfico,cinematográfica,电影风,电影感,영화풍,시네마틱","cyber:ciberpunk,neón,赛博,霓虹,사이버,네온","retro:复古,扫描线,显像管,레트로,스캔라인,브라운관","warm:cálido,cálida,fantasía,暖色,奇幻,따뜻한 색,난색,판타지"],
            Nouns=["ポストプロセス","ポスト処理","ポストエフェクト","画面の仕上げ","レトロcrt=retro","post process","postprocess"],
            Variants=["cinematic:映画風,シネマ風,シネマティック","cyber:サイバー,ネオン,neon","retro:レトロ,crt,スキャンライン,ブラウン管","warm:暖色,ファンタジー"],
            CanPlace=true,PlacesByDefault=true,Suffix="_post"},
        new(DccAiCommandKind.Localization,static()=>T("言葉の表","Text table","Tabla de textos","词表","단어표"),["locale","l10n","i18n"]){
            ForeignNouns=["localización","multilingüe","tabla de textos","diccionario de traducción","tabla de traducción","本地化","多语言","多语言支持","翻译词典","翻译表","词表","현지화","다국어","다국어 지원","번역 사전","번역표","단어표"],ForeignVariants=[":table only,solo la tabla,只要表,표만","autofix:acortar,缩短,단축"],
            Nouns=["ローカライズ","多言語","多言語対応","翻訳辞書","翻訳の表","言葉の表","localization"],Verbs=DccAiVerb.Create|DccAiVerb.Shorten,RepairVariant="autofix",
            Variants=[":表だけ","autofix:短縮"],CanPlace=true,PlacesByDefault=true,Suffix="_strings"},
        new(DccAiCommandKind.SeamlessTexture,static()=>T("背景の絵","Background image","Imagen de fondo","背景图","배경 그림"),["texture","tile","normal","9slice"]){
            ForeignNouns=["textura","textura sin costuras","textura repetible","mapa de normales","marco de ui=nineslice","textura de adoquines=stone","贴图","纹理","无缝贴图","无缝纹理","平铺贴图","法线贴图","ui边框=nineslice","石板路贴图=stone","텍스처","심리스 텍스처","타일 텍스처","노멀 맵","ui 테두리=nineslice","돌바닥 텍스처=stone"],ForeignVariants=["stone:piedra,adoquín,adoquines,ladrillo,roca,石头,石板路,石材,砖,岩石,돌,돌바닥,석재,벽돌,바위","wood:madera,veta,tabla,木纹,木材,木头,木板,나무,목재,나뭇결,판자","grass:hierba,pradera,césped,草地,草坪,풀,초원,잔디","nineslice:marco,九宫格,边框,테두리,프레임"],ForeignIgnored=["seamless","sin costuras","repetible","无缝","平铺","심리스","이음새 없는","타일"],
            Nouns=["テクスチャ","シームレステクスチャ","タイルテクスチャ","法線マップ","ui枠=nineslice","石畳テクスチャ=stone","seamless texture","tile texture","normal map","9-slice texture=nineslice"],
            Variants=["stone:石,石畳,石材,レンガ,岩","wood:木目,木材,木,板","grass:草原,草,芝","nineslice:9-slice,9スライス,9slice,枠"],
            Options=["size"],Ignored=["シームレスな","シームレス","タイル"],NeedsVariant=true,Suffix="_tile"},
        new(DccAiCommandKind.Sprite,static()=>T("ドット絵","Pixel art","Pixel art","像素画","도트 그림"),["sprite","pixel"]){
            ForeignNouns=["pixelart","arte pixelado","imagen de icono","icon image","像素画","像素图","精灵图","图标","도트 그림","도트","스프라이트","아이콘 이미지","픽셀 아트"],ForeignVariants=["gem:gema,joya,宝石,보석,젬","heart:corazón,心形,爱心,하트","sword:espada,剑,검,칼","shield:escudo,盾,盾牌,방패","potion:poción,药水,回复药,포션,회복약,물약"],
            Nouns=["ドット絵","スプライト","アイコン画像","sprite","pixel art"],
            Variants=["gem:宝石,ジェム","heart:ハート","sword:剣,ソード","shield:盾,シールド","potion:薬,ポーション,回復薬"],
            Options=["color","size"],CanPlace=true,PlacesByDefault=true,NeedsVariant=true,Suffix="_sprite"},
        new(DccAiCommandKind.WorldTerrain,static()=>T("地形","Terrain","Terreno","地形","지형"),["terrain","world"]){
            ForeignNouns=["terreno","escenario de pradera","terreno de pradera","grassland stage","草原关卡","草原地形","草原场景","지형","초원 스테이지","초원 지형"],ForeignVariants=["valley:valley,grassland,river,road,hill,valle,pradera,colina,camino,río,arroyo,sendero,山谷,草原,丘陵,道路,河流,河,小路,小溪,계곡,초원,언덕,길,강,오솔길,개울"],ForeignIgnored=["with","con","带有","有","있는"],
            Nouns=["地形","草原ステージ","草原の地形","草原のステージ","terrain"],Variants=["valley:谷,草原,丘,道,川,小道,小川"],Options=["grid"],Ignored=["のある"],
            CanPlace=true,PlacesByDefault=true,Suffix="_terrain"},
        new(DccAiCommandKind.DungeonLayout,static()=>T("建築・ダンジョン","Buildings / dungeon","Edificios / mazmorra","建筑·地牢","건축·던전"),["dungeon","arch","building"]){
            ForeignNouns=["mazmorra","arquitectura procedural","diseño de interiores","gran salón del castillo=castle","地牢","地下城","室内布局","程序化建筑","城堡大厅=castle","던전","실내 레이아웃","절차적 건축","성의 대전당=castle","성 대연회장=castle"],ForeignVariants=["stone_dungeon:stone,underground,piedra,subterráneo,subterránea,石头,石造,地下,돌,석조,지하","castle:castle,castillo,城堡,大厅,성,대전당","village:village,house,aldea,pueblo,casa,村庄,民居,마을,민가","temple:temple,ruins,templo,ruinas,神庙,遗迹,신전,유적"],
            Nouns=["ダンジョン","城の大広間=castle","室内レイアウト","プロシージャル建築","dungeon","castle hall=castle"],
            Variants=["stone_dungeon:石,石造り,地下","castle:城,大広間,城内","village:民家,村","temple:神殿,遺跡"],
            Options=["rooms"],CanPlace=true,PlacesByDefault=true,Suffix="_dungeon"},
        new(DccAiCommandKind.CharacterRig,static()=>T("自動で骨を付ける","Auto-rig","Añadir huesos automáticamente","自动绑定骨骼","뼈대 자동 생성"),["rig","bones","skeleton"]){
            ForeignNouns=["skeleton","huesos","esqueleto","骨骼","骨架","绑定骨骼","뼈","뼈대","본","스켈레톤","리그"],ForeignIgnored=["model","character","auto","modelo","personaje","automático","模型","角色","自动","모델","캐릭터","자동"],
            Nouns=["骨","ボーン","スケルトン","リグ","rig","bones"],Verbs=DccAiVerb.Create|DccAiVerb.Attach,
            Options=["model","height"],Ignored=["モデル","キャラクター","キャラ","自動"],CanPlace=true,Suffix="_rig"},
        new(DccAiCommandKind.LocomotionGraph,static()=>T("動きと足音","Movement and footsteps","Movimiento y pasos","动作与脚步声","움직임과 발소리"),["motion","locomotion"]){
            ForeignNouns=["motion transition","idle and walk","transiciones de movimiento","reposo y caminar","ajustes de pasos","locomoción","动作过渡","待机和行走","脚步声设置","移动动画","모션 전환","대기와 걷기","발소리 설정","로코모션"],ForeignVariants=["Stone:stone,piedra,adoquines,石头,石板路,岩石,돌,돌바닥,바위","Metal:metal,metálico,hierro,金属,铁,铁板,금속,철,철판","Grass:grass,hierba,césped,pradera,草地,草原,풀,잔디,초원"],
            Nouns=["モーション遷移","待機と歩き","待機と歩きのモーション","足音設定","ロコモーション","locomotion"],
            Variants=["Stone:石,石畳,岩","Metal:金属,鉄,鉄板","Grass:草,草原,芝"],Options=["model"],CanPlace=true,Suffix="_motion"},
        new(DccAiCommandKind.CharacterLook,static()=>T("見た目と揺れ物","Looks and swaying parts","Aspecto y elementos colgantes","外观与摆动物","외형과 흔들리는 부분"),["look","outfit","spring"]){
            ForeignNouns=["outfit change","cambio de ropa","física de capa","换装","摆动物","表情变形","披风物理","옷 갈아입히기","의상 교체","흔들리는 물체","표정 모프","망토 물리"],ForeignVariants=["Knight:knight,caballero,espadachín,骑士,剑士,기사,검사","Mage:mage,wizard,mago,maga,hechicero,法师,魔法师,巫师,마법사,마술사","Ranger:ranger,archer,arquero,arquera,cazador,游侠,弓箭手,猎人,레인저,궁수,사냥꾼"],
            Nouns=["着せ替え","揺れ物","表情モーフ","マント物理","character look","spring bone"],
            Variants=["Knight:騎士,ナイト,剣士","Mage:魔法使い,メイジ,魔術師","Ranger:レンジャー,弓使い,狩人"],Options=["model"],CanPlace=true,Suffix="_look"},
        new(DccAiCommandKind.Music,static()=>T("曲","Music","Música","乐曲","곡"),["music","audio","bgm"]){
            ForeignNouns=["song","música","canción","音乐","乐曲","歌曲","음악","곡","배경음악"],ForeignVariants=["bright:bright,happy,cheerful,alegre,animado,animada,明亮,欢快,开朗,밝은,즐거운,명랑한","calm:calm,quiet,relaxed,tranquilo,tranquila,calmado,calmada,relajante,平静,安静,舒缓,조용한,평온한,차분한","tense:tense,ominous,tenso,tensa,inquietante,紧张,紧张感,不安,Boss战,긴장감,긴장,불온한,보스전","dark:dark,oscuro,oscura,阴暗,黑暗,어두운","battle:battle,combat,batalla,combate,战斗,전투,배틀","epic:epic,épico,épica,壮大,史诗,웅장한,장대한"],
            Nouns=["bgm","音楽","曲","music"],
            Variants=["bright:明るい,楽しい,陽気な","calm:静かな,穏やかな,落ち着いた,夜","tense:緊張感,緊張,不穏な,ボス戦,ボス","dark:暗い","battle:戦闘,バトル,戦闘中","epic:壮大な,壮大"],
            Options=["bpm","seconds"],CanPlace=true,Suffix="_bgm"},
        new(DccAiCommandKind.AdaptiveAudio,static()=>T("場面で変わる曲","Scene-adaptive music","Música según escena","随场面变化的音乐","장면에 따라 바뀌는 곡"),["adaptive","reverb"]){
            ForeignNouns=["dynamic bgm","dynamic music","bgm dinámico","bgm adaptativo","música adaptativa","música dinámica","audio espacial","reverberación","动态bgm","动态音乐","自适应音乐","空间音频","混响","동적 bgm","동적인 곡","적응형 음악","공간 음향","리버브"],ForeignVariants=["combat:combat,battle,combate,batalla,战斗,전투,배틀","explore:exploration,exploración,explorar,探索,탐험,탐색","pinch:pinch,boss,apuro,peligro,jefe,危机,首领战,위기,보스,보스전"],ForeignOptionWords=["cave=reverb=cave","cueva=reverb=cave","洞穴=reverb=cave","동굴=reverb=cave","forest=reverb=forest","bosque=reverb=forest","森林=reverb=forest","숲=reverb=forest","cathedral=reverb=cathedral","church=reverb=cathedral","catedral=reverb=cathedral","iglesia=reverb=cathedral","大教堂=reverb=cathedral","教堂=reverb=cathedral","대성당=reverb=cathedral","교회=reverb=cathedral","outdoor=reverb=field","exterior=reverb=field","aire libre=reverb=field","户外=reverb=field","野外=reverb=field","야외=reverb=field"],
            Nouns=["動的bgm","動的な曲","場面で変わる曲","空間音響","立体リバーブ","リバーブ","adaptive bgm","adaptive audio"],
            Variants=["combat:戦闘,バトル","explore:探索","pinch:ピンチ,ボス,ボス戦"],Options=["bpm","reverb","source"],
            OptionWords=["洞窟=reverb=cave","森=reverb=forest","大聖堂=reverb=cathedral","教会=reverb=cathedral","屋外=reverb=field","野外=reverb=field"],CanPlace=true,Suffix="_adaptive"},
        new(DccAiCommandKind.Vfx,static()=>T("効果","Effect","Efecto","特效","효과"),["vfx","effect","destruction","fluid"]){
            ForeignNouns=["effect","particles","water splash=water_splash","efecto","efecto visual","partículas","salpicadura de agua=water_splash","特效","粒子","粒子特效","水花=water_splash","이펙트","파티클","효과","물보라=water_splash"],ForeignVariants=["fire:flame,fuego,llama,explosión,火焰,火,爆炸,燃烧,불,불꽃,화염,폭발","blue_magic:magia,magia azul,llama azul,魔法,蓝色魔法,蓝色火焰,마법,푸른 마법,파란 불꽃","slash:slash,tajo,corte,斩击,剑击,참격,베기","stone_shatter:destruction,destrucción,escombros,破坏,碎石,碎片,粉碎,파괴,돌 파편,파편","metal_crash:metal crash,destrucción de metal,金属破坏,金属碎片,금속 파괴,금속 파편","water_splash:water,fluid,agua,fluido,水流,流体,물,수류,유체"],
            Nouns=["エフェクト","パーティクル","水しぶき=water_splash","vfx","particle effect"],
            Variants=["fire:炎,火,爆発,炎上,fire,explosion","blue_magic:魔法,青い魔法,青い炎,青い魔法の炎,魔法の炎,magic,blue magic","slash:斬撃,剣撃","stone_shatter:破壊,石の破壊,石の破片,破片,砕け散る,shatter","metal_crash:金属の破壊,金属の破片,鉄の破壊","water_splash:水,水流,流体,water splash"],
            Options=["color","intensity"],CanPlace=true,PlacesByDefault=true,NeedsVariant=true,Suffix="_vfx"},
        new(DccAiCommandKind.GameFeel,static()=>T("手触り","Game feel","Sensación de juego","手感","손맛"),["feel","hitstop","shake"]){
            ForeignNouns=["screen shake","pausa de impacto","temblor de pantalla","sensación de juego","顿帧","屏幕震动","画面震动","游戏手感","打击感","히트스톱","화면 흔들림","화면 셰이크","게임 필","타격감","손맛"],ForeignVariants=["heavy_slash:heavy,heavy slash,greatsword,tajo pesado,pesado,espadón,重击,重斩,大剑,묵직한,강한 베기,대검","light_combo:light combo,combo,combo ligero,ligero,连击,轻击,연타,콤보,가벼운","boss_impact:boss,jefe,首领,보스","explosion:explosión,爆炸,폭발"],
            Nouns=["ヒットストップ","画面シェイク","画面の揺れ","ゲームフィール","手触り演出","game feel","hitstop","camera shake"],
            Variants=["heavy_slash:重い,重斬撃,大剣","light_combo:連撃,軽い,コンボ","boss_impact:ボス","explosion:爆発"],Suffix="_feel"},
        new(DccAiCommandKind.LookdevPreset,static()=>T("天候と光","Weather and light","Clima y luz","天气和光照","날씨와 빛"),["lookdev","sky","weather"]){
            ForeignNouns=["weather","time of day","sky","clima","hora del día","aspecto del cielo","atardecer=sunset","noche lluviosa=rainy","天气","时间段","天空外观","黄昏=sunset","雨夜=rainy","날씨","시간대","하늘 모습","석양=sunset","비 오는 밤=rainy"],ForeignVariants=["sunset:sunset,evening,atardecer,ocaso,傍晚,晚霞,黄昏,저녁,노을,해질녘","morning:morning,mañana,amanecer,早晨,清晨,아침","noon:noon,sunny,mediodía,soleado,中午,白天,晴天,낮,한낮,맑은","rainy:rain,night,rainy,lluvia,lluvioso,lluviosa,noche,雨天,雨,夜晚,비,비 오는,밤"],
            Nouns=["ルックデブ","天候","時間帯","夕景=sunset","雨夜=rainy","空の見た目","lookdev"],
            Variants=["sunset:夕方,夕焼け,夕暮れ","morning:朝","noon:昼,昼間,晴れ","rainy:雨,雨の夜,夜"],CanPlace=true,PlacesByDefault=true,Suffix="_sky"},
        new(DccAiCommandKind.CinematicCamera,static()=>T("カメラワーク","Camera work","Cámara","运镜","카메라 워크"),["camera","camrail","framing"]){
            ForeignNouns=["camera work","trabajo de cámara","riel de cámara","movimiento de cámara","cámara cinematográfica","cámara de diálogo=dialogue","cámara de grúa=crane","运镜","镜头运动","摄像机轨道","对话镜头=dialogue","摇臂镜头=crane","카메라 워크","카메라워크","카메라 레일","카메라 움직임","대화 카메라=dialogue","크레인 카메라=crane"],ForeignVariants=["orbit:orbit,órbita,orbital,alrededor,环绕,绕拍,선회,궤도","crane:crane,grúa,contrapicado,摇臂,仰角,仰视,크레인,앙각,올려다보는","dialogue:over the shoulder,por encima del hombro,diálogo,过肩,对话,어깨너머,대화","dolly:dolly,panorámica,travelling,推轨,全景,横移,달리,파노라마,횡이동"],
            Nouns=["カメラワーク","シネマティックカメラワーク","カメラレール","カメラの動き","会話カメラ=dialogue","クレーンカメラ=crane","cinematic camera","camera rail"],
            Variants=["orbit:周回,回り込み,回り込む","crane:クレーン,仰角,見上げる","dialogue:肩越し,会話","dolly:ドリー,パノラマ,横移動"],
            Options=["subject"],CanPlace=true,PlacesByDefault=true,Suffix="_cam"},
        new(DccAiCommandKind.DialogueCutscene,static()=>T("会話カットシーン","Dialogue cutscene","Escena de diálogo","对话过场","대화 컷신"),["dialogue","script"]){
            ForeignNouns=["dialogue scene","cinemática de diálogo","escena de diálogo","escena de conversación","对话过场","对话场景","会话场景","对话剧情","대화 컷신","대화 장면","대화 씬","회화극"],ForeignVariants=["hero_sage:hero and sage,héroe,sabio,héroe y sabio,勇者,贤者,勇者和贤者,용사,현자,용사와 현자","boss_confront:boss,demon lord,jefe,rey demonio,首领,魔王,勇者和魔王,보스,마왕,용사와 마왕"],
            Nouns=["会話カットシーン","会話シーン","対話シーン","会話劇","dialogue cutscene"],
            Variants=["hero_sage:勇者,賢者,勇者と賢者,賢者と勇者","boss_confront:ボス,魔王,勇者と魔王,魔王と勇者"],CanPlace=true,PlacesByDefault=true,Suffix="_talk"},
        new(DccAiCommandKind.TimelineExport,static()=>T("時間割の書き出し","Timeline export","Exportación de la línea de tiempo","时间轴导出","타임라인 내보내기"),["timeline","export","video"]){
            ForeignNouns=["movie","timeline video","vídeo","video de la línea de tiempo","video de la cinemática","视频","时间轴视频","过场动画视频","동영상","영상","타임라인 영상","컷신 영상","연출 영상"],
            Nouns=["動画","タイムラインの動画","カットシーンの動画","演出の動画","video"],Options=["seconds"],Verbs=DccAiVerb.Create|DccAiVerb.Export,CanPlace=true,PlacesByDefault=true},
        new(DccAiCommandKind.UiHud,static()=>T("ゲームの画面","Game screen","Pantalla de juego","游戏画面","게임 화면"),["ui","hud"]){
            ForeignNouns=["game ui","interfaz del juego","pantalla de título=title","pantalla de inventario=inventory","ventana de diálogo=dialogue","inventory screen=inventory","dialogue window=dialogue","游戏ui","游戏界面","标题画面=title","标题界面=title","物品栏界面=inventory","背包界面=inventory","对话窗口=dialogue","게임 ui","타이틀 화면=title","인벤토리 화면=inventory","소지품 화면=inventory","대화창=dialogue"],ForeignVariants=["action_hud:action,acción,动作,액션","title:título,标题,타이틀","inventory:inventario,物品栏,背包,道具,인벤토리,소지품","dialogue:diálogo,conversación,对话,대화"],
            Nouns=["hud","ゲームui","タイトル画面=title","タイトルの画面=title","インベントリ画面=inventory","持ち物画面=inventory","会話ウィンドウ=dialogue","action hud=action_hud","title screen=title"],
            Variants=["action_hud:アクション","title:タイトル","inventory:インベントリ,持ち物","dialogue:会話"],CanPlace=true,PlacesByDefault=true,Suffix="_ui"},
        new(DccAiCommandKind.AccessibilityAudit,static()=>T("見やすさの検査","Readability check","Revisión de legibilidad","易读性检查","보기 편의 검사"),["a11y","accessibility","colorblind"]){
            ForeignNouns=["color vision","contrast","accesibilidad","legibilidad","daltonismo","contraste","fotosensibilidad","无障碍","可读性","色觉","色盲支持","光敏","对比度","접근성","가독성","색각","색각 지원","광과민","대비"],ForeignVariants=[":check,revisión,检查,검사","autofix:fix,corrección,修复,수정"],
            Nouns=["アクセシビリティ","見やすさ","色覚","色覚対応","光過敏","wcag","コントラスト","accessibility"],
            Variants=[":検査","autofix:修正"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Repair,RepairVariant="autofix",IsCheck=true},
        new(DccAiCommandKind.AssetDependencies,static()=>T("素材のつながりの検査","Asset link check","Revisión de enlaces entre recursos","素材关联检查","소재 연결 검사"),["deps","dependency","cleanup"]){
            ForeignNouns=["unused assets","grafo de dependencias","referencias rotas","recursos sin usar","依赖图","引用丢失","损坏的引用","未使用素材","未使用的素材","의존 그래프","의존성 그래프","깨진 참조","끊어진 참조","미사용 소재","사용하지 않는 소재"],ForeignVariants=[":check,revisión,检查,검사","repair:repair,reparación,修复,복구"],
            Nouns=["依存グラフ","参照切れ","切れた参照","未使用素材","使っていない素材","dependency graph","broken references"],
            Variants=[":検査","repair:修復"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Repair,RepairVariant="repair",IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.StyleAudit,static()=>T("世界観の検査","World style check","Revisión del estilo del mundo","世界观检查","세계관 검사"),["style","audit"]){
            ForeignNouns=["style check","revisión de estilo","auditoría de estilo","世界观检查","世界观审核","风格检查","세계관 체크","세계관 검사","세계관 감사","스타일 체크","스타일 검사"],
            Nouns=["世界観チェック","世界観の検査","世界観監査","スタイルチェック","style audit"],Verbs=DccAiVerb.Create|DccAiVerb.Check,IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.InspirationStyle,static()=>T("絵から世界観を取り出す","Extract a style from a picture","Extraer estilo de una imagen","从图片提取世界观","그림에서 세계관 추출"),["inspire","concept"]){
            ForeignNouns=["world view","style from image","imagen conceptual","arte conceptual","inspiración","estilo del mundo","概念图","概念画","世界观","灵感","컨셉 이미지","컨셉 아트","세계관","영감"],ForeignVariants=["FantasyForest:forest,fantasy,bosque,fantasía,森林,奇幻,숲,판타지","CyberNeon:cyber,neon,ciber,neón,赛博,霓虹,사이버,네온","WarmDesert:desert,desierto,沙漠,사막","MoonlitRuins:moonlit,ruins,luz de luna,ruinas,月夜,遗迹,달밤,유적"],ForeignIgnored=["image","picture","imagen","dibujo","图片","画","그림","이미지"],
            Nouns=["コンセプト画像","コンセプトアート","世界観","インスピレーション","concept art"],
            Variants=["FantasyForest:森,ファンタジー","CyberNeon:サイバー,ネオン","WarmDesert:砂漠","MoonlitRuins:月夜,遺跡"],Ignored=["画像","絵"],Verbs=DccAiVerb.Extract,ReadsRequest=true},
        new(DccAiCommandKind.OptimizeReport,static()=>T("モデルを軽くする","Optimize model","Aligerar modelo","模型减面","모델 경량화"),["optimize","opt"]){
            ForeignNouns=["model optimization","informe de optimización","optimización de modelos","优化报告","模型优化","自动优化报告","최적화 보고서","최적화 리포트","모델 최적화"],
            Nouns=["自動最適化レポート","最適化レポート","モデルの最適化","optimize report"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Optimize|DccAiVerb.Swap,IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.GameBalance,static()=>T("バランスの計算","Balance calculation","Cálculo de equilibrio","平衡计算","밸런스 계산"),["balance","sim","battle"]){
            ForeignNouns=["win rate","equilibrio del juego","curva de dificultad","batalla simulada","tasa de victorias","游戏平衡","难度曲线","模拟战斗","胜率","게임 밸런스","난이도 곡선","모의 전투","승률"],ForeignVariants=["standard:normal,estándar,标准,普通,표준,보통","hardcore:hard,difficult,difícil,困难,高难度,어려운,하드","casual:easy,fácil,简单,休闲,쉬운,캐주얼"],
            Nouns=["ゲームバランス","難易度カーブ","模擬バトル","勝率","game balance","difficulty curve"],
            Variants=["standard:標準,普通","hardcore:ハード,高難度,難しい","casual:カジュアル,易しい,やさしい"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Tune,IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.QuestGraph,static()=>T("クエストの流れ","Quest flow","Flujo de misiones","任务流程","퀘스트 흐름"),["quest","narrative","story"]){
            ForeignNouns=["ramificación de misiones","grafo de misiones","flujo de misiones","historia ramificada","任务分支","任务图","任务流程","分支剧情","结局分支","퀘스트 분기","퀘스트 그래프","퀘스트 흐름","분기 시나리오","엔딩 분기"],ForeignVariants=["main_quest:main,principal,主线,메인,본편","branch_mystery:mystery,deducción,misterio,acertijo,推理,谜题,解谜,추리,수수께끼"],
            Nouns=["クエスト分岐","クエストグラフ","クエストの流れ","分岐シナリオ","エンディング分岐","quest graph","branching story"],
            Variants=["main_quest:メイン,本筋","branch_mystery:推理,謎,謎解き"],Suffix="_quest"},
        new(DccAiCommandKind.BossPattern,static()=>T("ボスの行動","Boss behavior","Comportamiento del jefe","首领行为","보스 행동"),["boss","barrage","enemyai"]){
            ForeignNouns=["ia del jefe","comportamiento del jefe","patrón del jefe","patrón de balas=bullet_witch","首领ai","首领行为","Boss行为","首领行动模式","弹幕模式=bullet_witch","阶段转换","보스 ai","보스 행동","보스의 행동","보스 행동 패턴","탄막 패턴=bullet_witch","페이즈 전환"],ForeignVariants=["dragon_knight:dragon knight,dragon,caballero dragón,dragón,龙骑士,龙,용기사,드래곤","bullet_witch:bullet,witch,balas,bruja,弹幕,魔女,탄막,마녀"],
            Nouns=["ボスai","ボス行動","ボスの行動","ボスの行動パターン","弾幕パターン=bullet_witch","フェーズ遷移","boss pattern","boss ai"],
            Variants=["dragon_knight:竜騎士,ドラゴン","bullet_witch:弾幕,魔女"],Suffix="_boss"},
        new(DccAiCommandKind.LevelFlow,static()=>T("動線の検査","Movement route check","Revisión de recorridos","动线检查","동선 검사"),["navmesh","flow","heatmap"]){
            ForeignNouns=["heatmap","flujo del nivel","mapa de navegación","mapa de calor","动线","动线分析","导航网格","热力图","동선","동선 분석","내비메시","히트맵"],
            Nouns=["動線","動線解析","ナビメッシュ","ヒートマップ","level flow","navmesh"],Verbs=DccAiVerb.Create|DccAiVerb.Check,IsCheck=true,Options=["goal"]},
        new(DccAiCommandKind.FoliageStudio,static()=>T("植生","Vegetation","Vegetación","植被","식생"),["foliage","tree","plant"]){
            ForeignNouns=["tree","bush=bush","vegetación","árbol","cerezo=sakura","pino=pine","roble=oak","arbusto=bush","植被","树木","树","樱花树=sakura","松树=pine","橡树=oak","灌木=bush","식생","수목","벚나무=sakura","소나무=pine","떡갈나무=oak","관목=bush","덤불=bush"],ForeignVariants=["oak:oak,roble,frondoso,橡树,阔叶树,떡갈나무,활엽수","sakura:sakura,cherry,cerezo,樱花,樱,벚나무,벚꽃","pine:pine,conifer,pino,conífera,松树,针叶树,소나무,침엽수","bush:bush,shrub,arbusto,matorral,灌木,树丛,관목,덤불"],ForeignIgnored=["swaying in the wind","que se mece con el viento","随风摇摆","随风摆动","바람에 흔들리는","tree","árbol","树","나무"],
            Nouns=["植生","樹木","桜の木=sakura","松の木=pine","樫の木=oak","低木=bush","茂み=bush","foliage","sakura tree=sakura","oak tree=oak","pine tree=pine"],
            Variants=["oak:樫,広葉樹","sakura:桜","pine:松,針葉樹","bush:低木,茂み"],Ignored=["風揺れ","風に揺れる","木"],CanPlace=true,PlacesByDefault=true,Suffix="_tree"},
        new(DccAiCommandKind.ReleasePackage,static()=>T("公開の前の検査","Pre-release audit","Auditoría previa","发布前检查","공개 전 검사"),["release","trailer","promo"]){
            ForeignNouns=["store thumbnail","tráiler","paquete de publicidad","auditoría de lanzamiento","auditoría previa","预告片","宣传包","发布审核","发布前检查","商店缩略图","트레일러","홍보 패키지","릴리스 감사","공개 전 검사","스토어 섬네일"],
            Nouns=["トレイラー","広報パッケージ","リリース監査","公開前の検査","公開の前の検査","ストアサムネ","release package","promo trailer"],
            Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Export,IsCheck=true,ReadsRequest=true},
    ];

    internal static DccAiFeature? BySlash(string Word)=>All.FirstOrDefault(Entry=>Entry.Slash.Contains(Word,StringComparer.OrdinalIgnoreCase));
}
