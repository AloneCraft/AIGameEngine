# 見た目ファイル（Lv2・設計案、実装済み）

[ゲーム画面の UI へ](../lv1.md) ・ [画面ファイル](../画面ファイル/lv2.md) ・ [動きと乱数](../動きと乱数/lv2.md)

**見た目ファイル（`.cgeuitheme`）は、「どれを」「どの状態の時に」「どう見せるか」の一覧である。書いた順番で結果は変わらない。**

形式は `cge-ui-theme/2` とする。今の `cge-ui-theme/1` とは別の形なので、読み込む側は `schema` で見分ける。

## 一番外側に書ける物

| 項目 | 内容 |
| --- | --- |
| `schema` | `cge-ui-theme/2` |
| `base` | 土台にする見た目ファイルを 1 つだけ。土台がさらに別の土台を持つことはできない |
| `seed` | 乱数の種 |
| `values` | 色、寸法、字体に付けた名前。使う所では `$名前` と書く |
| `icons` | 印の名前と、絵のファイル |
| `units` | 単位の名前と、出し方。例：`"money":"¥{0}"` |
| `rules` | 部品ごとの見え方 |
| `scene` | 部品に付かない、画面全体の飾り |
| `views` | メニューごとに変わる、`scene` の姿 |
| `backdrop` | 後ろのゲーム画面の色 |
| `words` | 言葉ごとに、手で決めた字 |
| `clips` | 演出の時間割 |

ファイルの道は、シーンと同じく `Assets/` から書く。エンジンに付いてくる字体だけは `Fonts/` から書く。

`base` がある時は、土台と自分を先に 1 つにまとめ、その後で[重ねる順](#重ねる順)を比べる。まとめ方は次のとおりで、どれも自分の物が勝つ。

- `rules` は、同じ鍵の中を値ごとに重ねる。`item` の `color` だけを書けば、土台の `font` と `height` は残る。
- `scene` と `views` は、同じ名前の飾りの中を値ごとに重ねる。
- `backdrop` は、値ごとに重ねる。`seed` は、自分に書いてあればそれを使う。
- `values`、`icons`、`units`、`words`、`clips` は、同じ名前の物を丸ごと置き換える。

`$名前` は、まとめた後に値へ直す。土台の `values` を 1 つ替えるだけで、土台の `rules` の色も変わる。`values` の中では `$名前` を使えない。どの名前から決まった色かを、1 回でたどれるようにするためである。

## 選び方

`rules` の鍵は、いつも次の形で書く。

```text
種類            item
種類@段         item@1（最初の段）、item@2（2 段目から下の全部）
種類#名前       item#上書き保存
どれか:状態     item:selected、item#上書き保存:disabled
```

- 段は `@1` と `@2` だけである。`@3` を許すと、`@2` と `@3` のどちらが勝つかの決まりが、もう 1 つ要る。深い所だけを変える時は、名前で指す。
- 段は、入っているメニューの深さで数える。まとまりでは増えない。どのメニューにも入っていない部品は、1 段目とする。
- 段と名前は一緒に書けない。名前だけで 1 つに決まるためである。

種類は、画面ファイルの種類に、エンジンが作る次の部品を足した物である。どれも、見た目に書かなければ出ない。

| エンジンが作る部品 | 中身 |
| --- | --- |
| `title` | 開いているメニューの名前 |
| `helpLine` | 選んでいる項目の説明。空の時は出さない。`height` を書いた時だけ、空の窓を残す |
| `back` | 戻るボタン。指とマウスだけで押す物で、選ぶ順には入らない |
| `cursor` | 選んでいる項目に付いて動く、画面に 1 つだけの印。項目の左端に、縦の中央を合わせて出す。`x` と `y` は、そこからのずれ |

`back`、`cursor` と、項目の中の `arrow` の絵は、`icons` に同じ名前で書く。書かなければ、エンジンの絵を使う。この 3 つの名前は、画面ファイルの `icon` には使えない。

`screen` とこの 4 つには、段も名前も付けられない。画面に 1 つだけの物として扱うためである（[決定](../実装と段階/lv2.md#段階-1-で決めたこと決定2026-12-24)）。

- 入れ子のメニューは 2 つの顔を持つ。親の中の 1 行は `item#ファイル`、開いた中身は `menu#ファイル` で指す。
- 「このメニューの中の項目だけ」は、`menu` か `group` の鍵の中に `inside` で書く。その入れ物の中と、中にある `group` の項目に当たる。下位メニューの中には当たらない。状態の付いた鍵には書けない。中に書ける鍵は、`menu`、`screen` とエンジンが作る部品を除く種類で、`inside` をもう 1 段入れることはできない。

```json
{ "schema": "cge-ui-theme/2", "rules": {
  "menu#開き直す": { "layout": "row", "inside": { "item": { "label": { "size": 18 } } } }
} }
```

## 部品の中

字は、`text`、`title`、`helpLine`、`back` では部品に直接書く。ほかの種類には、中の部品がある。

| 種類 | 中の部品 |
| --- | --- |
| `item`（下位を開く行も同じ） | `icon`、`label`、`access`、`shortcut`、`value`、`help`、`arrow` |
| `toggle`、`slider` | `icon`、`label`、`access`、`value`、`help`。`slider` には `bar` もある |
| `value` | `label`、`value` |
| `gauge` | `label`、`bar`、`value`。並びに入らない `loss` もある |

- `parts` に、出す物と順番を書く。並びの中に並びを入れると、その中は縦に重なる。`["icon", ["label", "help"], "value"]` なら、説明が名前の下に入る。
- `access` を `toggle` と `slider` にも入れるのは、画面ファイルで書けるのに、どのキーかを見せる所が無かったためである。
- 部品に書いた `font`、`size`、`color`、`outline` は、中の字の部品（`icon`、`arrow`、`bar`、`loss` 以外）の全部に書いたのと同じとみなす。`spacing` と `letters` は、`label` などの中に書く。その後で[重ねる順](#重ねる順)を比べ、同じ強さの時だけ、中の部品に直接書いた方が勝つ。`label` に色を書いてあっても、`item:disabled` の灰色はそれに勝つ。
- 中の部品にも `grow` を書ける。`label` に `"grow": 1` と書くと、後ろの部品は右端へ寄る。
- 中身が空の部品は、場所を取らない。

## 重ねる順

同じ値に複数の書き方が当たった時は、次を上から順に比べ、**後の物が勝つ**。

1. **状態**：無し → `low` → `on` → `open` → `hover` → `selected` → `pressed` → `disabled` → `closed`
2. **場所**：外側の `rules` → `inside`。`inside` どうしなら、項目に近い入れ物の物
3. **入れ物の指し方**：`inside` を書いた鍵の、種類 → 種類@段 → 種類#名前
4. **指し方**：種類 → 種類@段 → 種類#名前

状態を一番先に比べるので、項目に専用の色を付けても、使えない時の灰色は必ず勝つ。同じ鍵を 1 つのファイルに 2 回書くのは誤りにするので、4 つを比べれば必ず 1 つに決まる。

重ねるのは値ごとである。`label.color` だけを書けば、`label.size` は前の値が残る。次の物だけは違う。

- 並び（`[...]`）と乱数（`{"random":...}` など）は、丸ごと置き換わる。
- `motion` は、同じ状態の中だけで重ねる。閉じる動きの長さが、選ぶ動きに混ざらないようにするためである。

| 状態 | いつ | 付く種類 |
| --- | --- | --- |
| `low` | `gauge` の値が、`low` に書いた割合以下 | `gauge` |
| `on` | 入り切りが「入」 | `toggle` |
| `open` | 下位メニューを開いている行と、その行を持つメニュー | `item`、`menu` |
| `hover` | カーソルが上にある | `item`、`toggle`、`slider`、`text`、`back` |
| `selected` | 選んでいる | `item`、`toggle`、`slider`、`text` |
| `pressed` | 押している | `item`、`toggle`、`slider`、`text`、`back` |
| `disabled` | 使えない | `item`、`toggle`、`slider`、`text` |
| `closed` | 画面かメニューが閉じている。中の部品にも当たる | 全部 |

付かない種類に書くのは誤りにする。書いても、その姿になることが無いためである。

## 書かなかった値

`Look` が空の画面には、エンジンが持つ「予備の見た目」を使う（採用案）。エンジンに付いてくる字体だけで作るので、日本語は出せない。日本語のゲームは、[見本 1](#見本-1標準) を写して使う。`Look` が空の画面に日本語があれば、ビルドで知らせる。予備の見た目はまだ無い。今は `Look` が空だと何も出ず、「見た目ファイルが無い」と診断に残る（事実）。

見た目ファイルを指定した時は、予備の見た目は混ぜない。書かなかった値は、下の表の「書かなければ」になる。

画面で使う種類の鍵が 1 つも無い時は、検査が知らせる。`screen` は除く。`種類#名前` や、`inside` の中の鍵も 1 つと数える。

印と単位は、その見た目が出す物だけを `icons` と `units` に書けばよい。`parts` から `icon` を外した見た目に、印の絵は要らない。

## 書ける値

長さは、短辺が 1080 の画面での値である。[`PixelScreen`](../../../src/Runtime/Windows/Pixel2D.cs) がある画面では、1 がドット絵の画面の 1 ドットになる。どちらも、今の `ScreenText` と同じ単位である。角度は度で、時計回りを正とする。

### 並べ方

| 項目 | 値 | 書かなければ |
| --- | --- | --- |
| `layout` | `row`（横）、`column`（縦） | `column` |
| `submenu` | 下位の開き方。親のメニューに書く。[下の表](#下位メニューが出る場所) | `beside` |
| `place` | 画面の中の基準。`top-left`、`top`、`top-right`、`left`、`center`、`right`、`bottom-left`、`bottom`、`bottom-right` | 部品は並びの中。一番外側は `top-left` |
| `gap`、`padding` | 部品どうしの間、縁からの間。`padding` は `[横, 縦]` とも書ける | 0 |
| `align` | 並べる向きと直角の寄せ方。`start`、`center`、`end`、`stretch` | 入れ物は `start`、項目の中の部品は `center` |
| `width`、`height` | 大きさ。`"full"` なら、置いた所から画面の端まで | 中身に合わせる |
| `grow` | 余った場所を分け合う割合 | 0 |
| `rows` | 一度に見せる行数 | 画面に入るだけ |
| `x`、`y`、`tilt`、`scale` | 並べた後のずれ、傾き、大きさ | 0、0、0、1 |

- `x`、`y`、`tilt`、`scale` には、行ごとの並びも書ける。`"x":[0,38,-14]` なら、4 行目は先頭に戻る。
- 行が `rows` を超えたら、1 行ずつ送って見せる。続きがある側の端に、エンジンが印を出す。
- 中に押せる物がある `group` には `layout` を書けない。いつも入っているメニューと同じ向きに並べる。違う向きにすると、矢印と見た目が合わなくなるためである。押せる物が無い `group` には書ける。
- 並べる計算と押せる場所には、状態の無い値だけを使う。`selected` で `size` や `parts` を変えても、行の大きさと、ほかの行の場所は変わらない。選んだ行だけを高くする見た目は、最初の版では作れない。
- `place` の基準は、画面の切り欠きを除いた範囲である。`"full"` の面の色だけは、画面の端まで塗る。
- 字は、`width` があればその幅で折り返す。

#### 下位メニューが出る場所

下位に `place` が当たっていれば、そこに出す。無ければ、次の場所に下位の左上を合わせる。`x` と `y` は、そこからのずれである。画面からはみ出す時は、内側へ戻す。

| `submenu` | 出る場所 | 親 |
| --- | --- | --- |
| `below` | 開いた行の左下 | 見えたまま |
| `beside` | 開いた行の右上 | 見えたまま |
| `over` | 親の左上 | 見えたまま、下に隠れる |
| `replace` | 親の左上 | `open` の姿へ動き、動き終わったら描かない |

`replace` の親は `closed` にはならない。`open` の姿を書いていなければ、すぐに消える。

### 面と字

| 項目 | 値 | 書かなければ |
| --- | --- | --- |
| `fill` | 面の色 | 無し |
| `line` | 縁の `color` と `width`。`group` では区切り線になる | 無し |
| `face` | 伸ばして使う枠の絵。`source` と、伸ばさない縁の幅 `slice` | 無し |
| `points` | 四角の代わりの多角形。部品の幅と高さを 1 とする | 四角 |
| `opacity` | 濃さ | 1 |
| `show` | 出すか。押せる種類と、`menu`、`screen`、押せる物が入っている `group` には書けない。入れ物を隠すと、中の項目も隠れるため | true |
| `parts` | 中の部品の、出す物と順番 | `label`、`bar`、`value` のうち、ある物 |
| `low` | `gauge` が状態 `low` になる割合 | 無し |
| `font`、`size`、`color` | 字体、大きさ、色 | エンジンに付いてくる字体、26、白 |
| `spacing`、`outline` | 字の間、縁取りの `color` と `width` | 0、無し |
| `letters` | 1 字ごとの指定。`font`、`tilt`、`y`、`scale`、`look` | 無し |

エンジンに付いてくる字体に、日本語の字は無い。日本語を出す見た目では、`font` を必ず書く。

`look` は `plain`（字だけ）、`box`（色の付いた箱に乗せる）、`inverted`（箱と字の色を入れ替える）から選ぶ。`box` は、`color` の字を `outline` の色の箱に乗せる。`inverted` は、`outline` の色の字を `color` の箱に乗せる。`outline` が無ければ黒を使う。箱に乗せた字には、縁を付けない。

太さの指定は無い。太い字は、太い字体のファイルを選ぶ。1 種類しか太さの無い字体を計算で太らせると、画数の多い字がつぶれるためである（試作で確認）。

### 帯

`gauge` と `slider` の `bar` は今の量、`loss` は減ったばかりの分である。どちらにも `fill`、`face`、`height`、`motion` を書ける。

- `bar` は、満タンの長さの場所を取り、今の量の割合だけ左から塗る。満タンの長さは `bar` の `width` で決める。`loss` に `width` は無い。書かなければ、ほかの部品が使った残りを全部使う。
- `loss` は並べる部品ではない。`bar` と同じ場所で、今の量の端から前の量の端までを塗る。`parts` には書かず、`loss` の指定があれば出す。
- `slider` のつまみは、`bar` を今の値の所まで塗ることで表す。`slider` の `parts` から `bar` を外すのは誤りにする。マウスと指で値を変えられなくなるためである。

値が変わると、それぞれの `motion` で新しい長さへ進む。途中でまた変わったら、今の長さから進む。画面に出た時は、動かさずに今の値で出す。

```json
{ "schema": "cge-ui-theme/2", "rules": {
  "gauge#体力": { "low": 0.2, "width": 400,
    "bar": { "height": 18, "fill": "#62BE8C", "motion": { "time": 0.1 } },
    "loss": { "height": 18, "fill": "#F5F5F5", "motion": { "delay": 0.4, "time": 0.5 } } },
  "gauge#体力:low": { "bar": { "fill": { "cycle": ["#E60012", "#7A0009"], "every": 0.5 } } }
} }
```

残り 2 割で帯の色を変えるのは見え方なので、割合も見た目ファイルに書く。

### 飾り

`decor` は部品に付く飾り、`scene` は画面全体の飾りである。どちらも名前を付けて並べる。飾りは押せず、選べない。

| 項目 | 値 |
| --- | --- |
| `points` か `source` | 多角形か、絵。`decor` では部品の幅と高さを 1 とし、`scene` では `place` からの長さで書く |
| `fill`、`opacity` | 色、濃さ |
| `shift`、`tilt`、`scale` | ずれ、傾き、大きさ |
| `layer` | `back`（字より奥）か `front`（字より手前）。書かなければ `back` |
| `order` | 同じ `layer` の中の順。書かなければ 0。同じ番号が並ぶのは誤り |
| `frames` | 1 枚に並べた連番の絵。`columns`、`count`、`rate`、`loop`。`loop` は書かなければ true。false なら最後の絵で止まる |
| `clip` | 切り抜く多角形。へこみの無い形だけ |
| `children` | `clip` の中に入れる飾り |
| `jitter` | 多角形の角を、1 つずつ揺らす量 |
| `closed`、`motion` | 出ていない時の姿と、そこからの[動き](../動きと乱数/lv2.md) |

- `children` を書く飾りには、`clip` も書く。中の飾りに `place` と `layer` は書けず、入れた飾りに従う。
- `views` で変えられるのは、描く物、色、濃さ、ずれ、傾き、大きさ、切り抜き、`frames`、`jitter`、`motion` だけである。`place`、`layer`、`order`、`children`、`closed` は変えられない。
- 飾りの名前に `.` は使えない。時間割が `decor.名前` と指すためである。部品の名前に使えない字も、同じく使えない。
- `shift`、`tilt`、`scale`、`opacity` は、中に入れた物にも同じだけかかる。メニューとその中の項目でも同じである。
- 傾きと大きさの中心は、部品と絵ではその中央、多角形の飾りでは付いた部品の中央である。`scene` の多角形では、形を囲む四角の中央になる。腕を肩から回す時は、肩が中央に来るように余白を付けた絵を使う。
- 絵の透明な所は、すぐ隣の色で塗っておく。黒のままだと、拡大や傾きで縁に細い黒い線が出る。
- 切り口だけを走らせ、中の絵を止めておく時は、中の飾りの `closed` に、逆向きの `shift` と同じ `motion` を書く。
- 連番の絵は、画面を開いた時と、`source` が替わった時に 1 枚目から始める。`motion` に `delay` があれば、開いた時はその後から始める。

描く順は、`scene` の奥 → 全部の行の面と奥の飾り → 全部の行の字 → 手前の飾り → `scene` の手前、である。1 行ずつ「面、字」と描くと、隣の行の字が面に隠れる（試作で起きた）。重なって開いているメニューは、奥のメニューの分を全部描いてから、次を描く。

### 後ろの画面

`backdrop` には `saturation`（色の濃さ。0 で白黒）、`tint`（掛ける色）、`opacity`（元の画面から、どれだけ近づけるか）を書く。白黒にしてから色を掛ける順に決める。逆だと、赤く染めた画面が灰色に戻る。画面の開閉に合わせて、だんだん掛ける。染めるのは、その画面より奥にある物の全部で、体力の表示なども入る。

ゲームを止めるかは画面ファイルの `pause` が決める。見た目は、後ろの画面をどう染めるかだけを決める。

## 手で決めた字

`words` は、部品の名前ごとに、`label` か直接の字の、1 字ずつの姿を決める。

- `for` に、対象の字を書く。画面に出す字がこれと違えば使わない。翻訳や書き換えの後に、別の字へ古い指定が当たるのを防ぐ。
- `text` で、表記を替えられる。「技」を「SKILL」と見せる時に使う。元の字は残り、検査と、将来の読み上げに使う。
- `letters` は、先頭から 1 字ずつの指定である。書いた分だけが乱数より優先される。出す字より多く書くのは誤りにする。
- 画面ファイルに書いてある字と `for` が違う時は、検査が警告する。翻訳した画面では普通に起きるので、誤りにはしない。

## 見本 1：標準

[画面ファイルの見本](../画面ファイル/lv2.md#見本)に当てる。上に横長の帯、その下に縦の一覧が出る。

```json
{
  "schema": "cge-ui-theme/2",
  "values": { "紙": "#F9F9F9", "字": "#1A1A1A", "薄い字": "#5A5A5A", "選択": "#CCE4F7", "本文": "Assets/Fonts/NotoSansJP.cgefont" },
  "icons": { "file": "Assets/UI/標準/文書.png", "save": "Assets/UI/標準/保存.png" },
  "units": { "money": "{0} 円" },
  "rules": {
    "menu@1": { "layout": "row", "submenu": "below", "place": "top-left", "width": "full", "fill": "$紙" },
    "menu@2": { "layout": "column", "submenu": "beside", "align": "stretch", "padding": 4, "fill": "$紙", "line": { "color": "$薄い字", "width": 1 } },
    "item": { "height": 40, "padding": [12, 0], "font": "$本文", "size": 22, "color": "$字" },
    "item@1": { "parts": ["label", "access"] },
    "item@2": { "parts": ["icon", "label", "access", "value", "shortcut", "arrow"], "label": { "grow": 1 } },
    "item:open": { "fill": "$選択" },
    "item:selected": { "fill": "$選択" },
    "item:disabled": { "color": "$薄い字" },
    "group": { "line": { "color": "$薄い字", "width": 1 } },
    "helpLine": { "place": "bottom-left", "font": "$本文", "size": 20, "color": "$字", "fill": "$紙", "padding": 8 },
    "value#所持金": { "show": false }
  }
}
```

動きを 1 つも書いていないので、開閉も選択もすぐに切り替わる。

## 見本 2：切り抜き

同じ画面ファイルに当てる。斜めの切り口が走り、字体の混ざった字が縦に並び、選んだ瞬間に三角が伸びる。

```json
{
  "schema": "cge-ui-theme/2",
  "seed": 5,
  "values": { "黒": "#0A0A0A", "白": "#F5F5F5", "赤": "#E60012", "水色": "#27D3E8", "灰": "#808080", "本文": "Assets/Fonts/NotoSansJP-Black.cgefont" },
  "units": { "money": "¥{0}" },
  "backdrop": { "saturation": 0, "tint": "$赤" },
  "scene": {
    "切り口": {
      "layer": "back", "place": "top-left",
      "clip": [[1060, -40], [2600, -40], [2600, 1120], [720, 1120]],
      "closed": { "shift": [1900, 0] },
      "motion": { "time": 0.26, "ease": "out" },
      "children": {
        "柄": { "source": "Assets/UI/切り抜き/星.png", "order": 0, "closed": { "shift": [-1900, 0] }, "motion": { "time": 0.26, "ease": "out" } },
        "人物": { "source": "Assets/UI/切り抜き/人物.png", "order": 1, "shift": [1100, 40], "closed": { "shift": [-400, 40] }, "motion": { "time": 0.26, "ease": "out" } }
      }
    }
  },
  "views": {
    "ファイル": { "人物": { "shift": [1000, 90], "tilt": -5, "scale": 1.1, "motion": { "time": 0.35, "ease": "smooth" } } }
  },
  "rules": {
    "menu": { "submenu": "replace", "place": "left", "gap": 4 },
    "menu:open": { "opacity": 0, "shift": [-80, 0], "motion": { "time": 0.08 } },
    "item": {
      "height": 92, "x": [320, 358, 306, 372, 340], "tilt": { "random": [-4, 3] }, "parts": ["label"],
      "font": "$本文", "size": 72, "color": "$白", "outline": { "color": "$黒", "width": 8 },
      "label": {
        "letters": {
          "font": { "pick": ["Assets/Fonts/飾り太.cgefont", "Assets/Fonts/飾り筆.cgefont", "$本文"] },
          "tilt": { "random": [-9, 9] }, "scale": { "random": [0.85, 1.2] }, "look": { "pick": ["plain", "plain", "inverted"] }
        }
      }
    },
    "item:selected": {
      "color": "$水色",
      "decor": {
        "水色の三角": { "order": 0, "fill": "$水色", "points": [[-0.12, 0.5], [1.05, -0.1], [0.9, 1.0]], "jitter": { "random": [-0.03, 0.03], "every": 0.08 } },
        "赤の三角": { "order": 1, "fill": "$赤", "points": [[1.12, 0.4], [0.1, 0.0], [0.2, 1.1]], "jitter": { "random": [-0.03, 0.03], "every": 0.11 } }
      }
    },
    "item:disabled": { "color": "$灰" },
    "item:closed": { "opacity": 0, "motion": { "delay": 0.3 } },
    "item@2:closed": { "shift": [120, 0], "motion": { "time": 0.08, "delay": 0 } },
    "group": { "gap": 4 },
    "helpLine": { "place": "bottom-right", "font": "$本文", "size": 30, "color": "$白", "fill": "$黒", "padding": 10 },
    "value#所持金": { "place": "top-right", "gap": 12, "font": "$本文", "size": 44, "color": "$白", "outline": { "color": "$黒", "width": 5 }, "label": { "size": 24, "outline": { "width": 3 } } }
  },
  "words": {
    "設定": { "for": "設定", "text": "CONFIG", "letters": [{ "scale": 1.3, "tilt": -6 }, { "look": "inverted" }] }
  },
  "clips": {
    "出た瞬間の赤": {
      "on": "item@1:opened", "length": 0.34,
      "tracks": [{ "target": "label", "property": "color", "keys": [[0, null], [0.3, "$赤"], [0.32, null]], "ease": "step" }]
    },
    "選んだ瞬間": {
      "on": "item:selected", "length": 0.1, "sound": "Assets/UI/切り抜き/選ぶ.wav",
      "tracks": [
        { "target": "decor.水色の三角", "property": "points", "keys": [[0, [[-0.9, 0.7], [1.05, -0.1], [0.9, 1.0]]], [0.1, null]], "ease": "out" },
        { "target": "label", "property": "color", "keys": [[0, "$赤"], [0.1, null]] }
      ]
    }
  }
}
```

絵、字体、効果音のファイル名は仮である。この 2 つの見本は、`Cge ui check` が誤り無しで通る。[試験](../../../tests/画面UIのテスト/UiCommandSpec.cs)が、この文書の JSON と試験の見本が同じかも確かめる。まだ画面には出していない。
