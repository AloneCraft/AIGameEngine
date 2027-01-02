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
internal sealed record DccAiFeature(DccAiCommandKind Kind,string Label,string[] Slash){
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

    internal IEnumerable<(string Value,string[] Words)> VariantWords(){
        foreach(var Entry in this.Variants){
            var Parts=Entry.Split(':',2);
            yield return (Parts[0],Parts.Length==1?[]:Parts[1].Split(','));
        }
    }

    /// <summary>種類の名前か、それを指す言葉から、決まった名前にする。</summary>
    internal string? VariantOf(string Word){
        foreach(var (Value,Words) in this.VariantWords()){
            if(Value.Equals(Word,StringComparison.OrdinalIgnoreCase)||Words.Contains(Word,StringComparer.OrdinalIgnoreCase)){return Value;}
        }
        return null;
    }

    internal string Help(){
        var Text=$"/dcc {this.Slash[0]}：{this.Label}";
        if(this.Variants.Length>0){Text+=T("。種類: ",". Kinds: ",". Tipos: ","。种类: ",". 종류: ")+string.Join(T("、",", ",", ","、",", "),this.VariantWords().Select(static Entry=>Entry.Value));}
        if(this.Options.Length>0){Text+=T("。指定: ",". Options: ",". Opciones: ","。指定: ",". 지정: ")+string.Join(T("、",", ",", ","、",", "),this.Options.Select(static Name=>Name+"="));}
        return Text;
    }

    internal static readonly DccAiFeature[] All=[
        new(DccAiCommandKind.Geometry,"粘土の形",["model","geo","mesh","geometry"]){
            Nouns=["石柱=pillar","柱=pillar","円柱=pillar","石のアーチ=arch","アーチ=arch","3dモデル","立体モデル","粘土","粘土の形","pillar=pillar","stone pillar=pillar","arch=arch","stone arch=arch","3d model"],
            Variants=["smooth_union:なめらかな合体,溶けた形","pillar:柱","arch:アーチ","box:箱,ブロック,立方体,cube","sphere:球,ボール","hollow_box:中空の箱"],
            Options=["scale","blend"],CanPlace=true,PlacesByDefault=true,NeedsVariant=true,Suffix="_model"},
        new(DccAiCommandKind.Material,"材質",["mat","material","shader"]){
            Nouns=["材質","マテリアル","シェーダー","material"],
            Variants=["Stone:石,石材,岩,stone","Metal:金属,メタル,鉄,鋼,metal,iron,steel","Wood:木,木材,木目,wood","Grass:草,芝,苔,grass","Sand:砂,sand","Dirt:土,泥,dirt","Gold:金,黄金,gold"],
            Options=["color","roughness","metallic","toon"],Suffix="_mat"},
        new(DccAiCommandKind.ShaderGraph,"ノードの材質",["shadergraph","nodegraph","sgraph"]){
            Nouns=["シェーダーノード","シェーダーグラフ","ノードシェーダー","ノードの材質","ホログラムシェーダー=hologram","溶岩シェーダー=lava","水面シェーダー=water","トゥーンシェーダー=toon","shader graph","shader node","lava shader=lava","hologram shader=hologram"],
            Variants=["hologram:ホログラム","lava:溶岩,マグマ,magma","water:水面,波紋,水","toon:トゥーン,アニメ調"],Suffix="_shader"},
        new(DccAiCommandKind.PostProcess,"画面の仕上げ",["postprocess","post","lut"]){
            Nouns=["ポストプロセス","ポスト処理","ポストエフェクト","画面の仕上げ","レトロcrt=retro","post process","postprocess"],
            Variants=["cinematic:映画風,シネマ風,シネマティック","cyber:サイバー,ネオン,neon","retro:レトロ,crt,スキャンライン,ブラウン管","warm:暖色,ファンタジー"],
            CanPlace=true,PlacesByDefault=true,Suffix="_post"},
        new(DccAiCommandKind.Localization,"言葉の表",["locale","l10n","i18n"]){
            Nouns=["ローカライズ","多言語","多言語対応","翻訳辞書","翻訳の表","言葉の表","localization"],Verbs=DccAiVerb.Create|DccAiVerb.Shorten,RepairVariant="autofix",
            Variants=[":表だけ","autofix:短縮"],CanPlace=true,PlacesByDefault=true,Suffix="_strings"},
        new(DccAiCommandKind.SeamlessTexture,"背景の絵",["texture","tile","normal","9slice"]){
            Nouns=["テクスチャ","シームレステクスチャ","タイルテクスチャ","法線マップ","ui枠=nineslice","石畳テクスチャ=stone","seamless texture","tile texture","normal map","9-slice texture=nineslice"],
            Variants=["stone:石,石畳,石材,レンガ,岩","wood:木目,木材,木,板","grass:草原,草,芝","nineslice:9-slice,9スライス,9slice,枠"],
            Options=["size"],Ignored=["シームレスな","シームレス","タイル"],NeedsVariant=true,Suffix="_tile"},
        new(DccAiCommandKind.Sprite,"ドット絵",["sprite","pixel"]){
            Nouns=["ドット絵","スプライト","アイコン画像","sprite","pixel art"],
            Variants=["gem:宝石,ジェム","heart:ハート","sword:剣,ソード","shield:盾,シールド","potion:薬,ポーション,回復薬"],
            Options=["color","size"],CanPlace=true,PlacesByDefault=true,NeedsVariant=true,Suffix="_sprite"},
        new(DccAiCommandKind.WorldTerrain,"地形",["terrain","world"]){
            Nouns=["地形","草原ステージ","草原の地形","草原のステージ","terrain"],Variants=["valley:谷,草原,丘,道,川,小道,小川"],Options=["grid"],Ignored=["のある"],
            CanPlace=true,PlacesByDefault=true,Suffix="_terrain"},
        new(DccAiCommandKind.DungeonLayout,"建築・ダンジョン",["dungeon","arch","building"]){
            Nouns=["ダンジョン","城の大広間=castle","室内レイアウト","プロシージャル建築","dungeon","castle hall=castle"],
            Variants=["stone_dungeon:石,石造り,地下","castle:城,大広間,城内","village:民家,村","temple:神殿,遺跡"],
            Options=["rooms"],CanPlace=true,PlacesByDefault=true,Suffix="_dungeon"},
        new(DccAiCommandKind.CharacterRig,"自動で骨を付ける",["rig","bones","skeleton"]){
            Nouns=["骨","ボーン","スケルトン","リグ","rig","bones"],Verbs=DccAiVerb.Create|DccAiVerb.Attach,
            Options=["model","height"],Ignored=["モデル","キャラクター","キャラ","自動"],CanPlace=true,Suffix="_rig"},
        new(DccAiCommandKind.LocomotionGraph,"動きと足音",["motion","locomotion"]){
            Nouns=["モーション遷移","待機と歩き","待機と歩きのモーション","足音設定","ロコモーション","locomotion"],
            Variants=["Stone:石,石畳,岩","Metal:金属,鉄,鉄板","Grass:草,草原,芝"],Options=["model"],CanPlace=true,Suffix="_motion"},
        new(DccAiCommandKind.CharacterLook,"見た目と揺れ物",["look","outfit","spring"]){
            Nouns=["着せ替え","揺れ物","表情モーフ","マント物理","character look","spring bone"],
            Variants=["Knight:騎士,ナイト,剣士","Mage:魔法使い,メイジ,魔術師","Ranger:レンジャー,弓使い,狩人"],Options=["model"],CanPlace=true,Suffix="_look"},
        new(DccAiCommandKind.Music,"曲",["music","audio","bgm"]){
            Nouns=["bgm","音楽","曲","music"],
            Variants=["bright:明るい,楽しい,陽気な","calm:静かな,穏やかな,落ち着いた,夜","tense:緊張感,緊張,不穏な,ボス戦,ボス","dark:暗い","battle:戦闘,バトル,戦闘中","epic:壮大な,壮大"],
            Options=["bpm","seconds"],CanPlace=true,Suffix="_bgm"},
        new(DccAiCommandKind.AdaptiveAudio,"場面で変わる曲",["adaptive","reverb"]){
            Nouns=["動的bgm","動的な曲","場面で変わる曲","空間音響","立体リバーブ","リバーブ","adaptive bgm","adaptive audio"],
            Variants=["combat:戦闘,バトル","explore:探索","pinch:ピンチ,ボス,ボス戦"],Options=["bpm","reverb","source"],
            OptionWords=["洞窟=reverb=cave","森=reverb=forest","大聖堂=reverb=cathedral","教会=reverb=cathedral","屋外=reverb=field","野外=reverb=field"],CanPlace=true,Suffix="_adaptive"},
        new(DccAiCommandKind.Vfx,"効果",["vfx","effect","destruction","fluid"]){
            Nouns=["エフェクト","パーティクル","水しぶき=water_splash","vfx","particle effect"],
            Variants=["fire:炎,火,爆発,炎上,fire,explosion","blue_magic:魔法,青い魔法,青い炎,青い魔法の炎,魔法の炎,magic,blue magic","slash:斬撃,剣撃","stone_shatter:破壊,石の破壊,石の破片,破片,砕け散る,shatter","metal_crash:金属の破壊,金属の破片,鉄の破壊","water_splash:水,水流,流体,water splash"],
            Options=["color","intensity"],CanPlace=true,PlacesByDefault=true,NeedsVariant=true,Suffix="_vfx"},
        new(DccAiCommandKind.GameFeel,"手触り",["feel","hitstop","shake"]){
            Nouns=["ヒットストップ","画面シェイク","画面の揺れ","ゲームフィール","手触り演出","game feel","hitstop","camera shake"],
            Variants=["heavy_slash:重い,重斬撃,大剣","light_combo:連撃,軽い,コンボ","boss_impact:ボス","explosion:爆発"],Suffix="_feel"},
        new(DccAiCommandKind.LookdevPreset,"天候と光",["lookdev","sky","weather"]){
            Nouns=["ルックデブ","天候","時間帯","夕景=sunset","雨夜=rainy","空の見た目","lookdev"],
            Variants=["sunset:夕方,夕焼け,夕暮れ","morning:朝","noon:昼,昼間,晴れ","rainy:雨,雨の夜,夜"],CanPlace=true,PlacesByDefault=true,Suffix="_sky"},
        new(DccAiCommandKind.CinematicCamera,"カメラワーク",["camera","camrail","framing"]){
            Nouns=["カメラワーク","シネマティックカメラワーク","カメラレール","カメラの動き","会話カメラ=dialogue","クレーンカメラ=crane","cinematic camera","camera rail"],
            Variants=["orbit:周回,回り込み,回り込む","crane:クレーン,仰角,見上げる","dialogue:肩越し,会話","dolly:ドリー,パノラマ,横移動"],
            Options=["subject"],CanPlace=true,PlacesByDefault=true,Suffix="_cam"},
        new(DccAiCommandKind.DialogueCutscene,"会話カットシーン",["dialogue","script"]){
            Nouns=["会話カットシーン","会話シーン","対話シーン","会話劇","dialogue cutscene"],
            Variants=["hero_sage:勇者,賢者,勇者と賢者,賢者と勇者","boss_confront:ボス,魔王,勇者と魔王,魔王と勇者"],CanPlace=true,PlacesByDefault=true,Suffix="_talk"},
        new(DccAiCommandKind.TimelineExport,"時間割の書き出し",["timeline","export","video"]){
            Nouns=["動画","タイムラインの動画","カットシーンの動画","演出の動画","video"],Options=["seconds"],Verbs=DccAiVerb.Create|DccAiVerb.Export,CanPlace=true,PlacesByDefault=true},
        new(DccAiCommandKind.UiHud,"ゲームの画面",["ui","hud"]){
            Nouns=["hud","ゲームui","タイトル画面=title","タイトルの画面=title","インベントリ画面=inventory","持ち物画面=inventory","会話ウィンドウ=dialogue","action hud=action_hud","title screen=title"],
            Variants=["action_hud:アクション","title:タイトル","inventory:インベントリ,持ち物","dialogue:会話"],CanPlace=true,PlacesByDefault=true,Suffix="_ui"},
        new(DccAiCommandKind.AccessibilityAudit,"見やすさの検査",["a11y","accessibility","colorblind"]){
            Nouns=["アクセシビリティ","見やすさ","色覚","色覚対応","光過敏","wcag","コントラスト","accessibility"],
            Variants=[":検査","autofix:修正"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Repair,RepairVariant="autofix",IsCheck=true},
        new(DccAiCommandKind.AssetDependencies,"素材のつながりの検査",["deps","dependency","cleanup"]){
            Nouns=["依存グラフ","参照切れ","切れた参照","未使用素材","使っていない素材","dependency graph","broken references"],
            Variants=[":検査","repair:修復"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Repair,RepairVariant="repair",IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.StyleAudit,"世界観の検査",["style","audit"]){
            Nouns=["世界観チェック","世界観の検査","世界観監査","スタイルチェック","style audit"],Verbs=DccAiVerb.Create|DccAiVerb.Check,IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.InspirationStyle,"絵から世界観を取り出す",["inspire","concept"]){
            Nouns=["コンセプト画像","コンセプトアート","世界観","インスピレーション","concept art"],
            Variants=["FantasyForest:森,ファンタジー","CyberNeon:サイバー,ネオン","WarmDesert:砂漠","MoonlitRuins:月夜,遺跡"],Ignored=["画像","絵"],Verbs=DccAiVerb.Extract,ReadsRequest=true},
        new(DccAiCommandKind.OptimizeReport,"モデルを軽くする",["optimize","opt"]){
            Nouns=["自動最適化レポート","最適化レポート","モデルの最適化","optimize report"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Optimize|DccAiVerb.Swap,IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.GameBalance,"バランスの計算",["balance","sim","battle"]){
            Nouns=["ゲームバランス","難易度カーブ","模擬バトル","勝率","game balance","difficulty curve"],
            Variants=["standard:標準,普通","hardcore:ハード,高難度,難しい","casual:カジュアル,易しい,やさしい"],Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Tune,IsCheck=true,ReadsRequest=true},
        new(DccAiCommandKind.QuestGraph,"クエストの流れ",["quest","narrative","story"]){
            Nouns=["クエスト分岐","クエストグラフ","クエストの流れ","分岐シナリオ","エンディング分岐","quest graph","branching story"],
            Variants=["main_quest:メイン,本筋","branch_mystery:推理,謎,謎解き"],Suffix="_quest"},
        new(DccAiCommandKind.BossPattern,"ボスの行動",["boss","barrage","enemyai"]){
            Nouns=["ボスai","ボス行動","ボスの行動","ボスの行動パターン","弾幕パターン=bullet_witch","フェーズ遷移","boss pattern","boss ai"],
            Variants=["dragon_knight:竜騎士,ドラゴン","bullet_witch:弾幕,魔女"],Suffix="_boss"},
        new(DccAiCommandKind.LevelFlow,"動線の検査",["navmesh","flow","heatmap"]){
            Nouns=["動線","動線解析","ナビメッシュ","ヒートマップ","level flow","navmesh"],Verbs=DccAiVerb.Create|DccAiVerb.Check,IsCheck=true,Options=["goal"]},
        new(DccAiCommandKind.FoliageStudio,"植生",["foliage","tree","plant"]){
            Nouns=["植生","樹木","桜の木=sakura","松の木=pine","樫の木=oak","低木=bush","茂み=bush","foliage","sakura tree=sakura","oak tree=oak","pine tree=pine"],
            Variants=["oak:樫,広葉樹","sakura:桜","pine:松,針葉樹","bush:低木,茂み"],Ignored=["風揺れ","風に揺れる","木"],CanPlace=true,PlacesByDefault=true,Suffix="_tree"},
        new(DccAiCommandKind.ReleasePackage,"公開の前の検査",["release","trailer","promo"]){
            Nouns=["トレイラー","広報パッケージ","リリース監査","公開前の検査","公開の前の検査","ストアサムネ","release package","promo trailer"],
            Verbs=DccAiVerb.Create|DccAiVerb.Check|DccAiVerb.Export,IsCheck=true,ReadsRequest=true},
    ];

    internal static DccAiFeature? BySlash(string Word)=>All.FirstOrDefault(Entry=>Entry.Slash.Contains(Word,StringComparer.OrdinalIgnoreCase));
}
