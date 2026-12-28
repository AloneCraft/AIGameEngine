# 前の部品から移す（Lv2・実装済み）

[ゲーム画面の UI へ](../lv1.md) ・ [画面ファイル](../画面ファイル/lv2.md) ・ [見た目ファイル](../見た目ファイル/lv2.md) ・ [操作と状態](../操作と状態/lv2.md)

**`UiKit`、`UiPanel`、`UiElement`、`TextReveal` と、`cge-ui-theme/1` のファイルは、次の版で使えなくなる。画面ファイル、見た目ファイル、`UiScreen` に置き換える。**

今の版では、使うと組み立ての時に警告が出る。動きは変わらない。

`ScreenText`、`ScreenImage`、`ScreenFade` は残る。世界の中の物に付ける名前のように、画面ファイルに書かない字と絵は、今までどおりこれで出す。

## 移す順

1. 何を出し、押すと何が起きるかを、[画面ファイル](../画面ファイル/lv2.md)（`.cgeui`）に書く。
2. 色、場所、大きさを、[見た目ファイル](../見た目ファイル/lv2.md)（`.cgeuitheme`）に書く。
3. 画面 1 枚ごとに、シーンの Entity に `UiScreen` を付ける。`Screen` と `Look` に、2 つのファイルを書く。
4. 押したキーを `UiInput` に書く System と、画面の知らせを受ける System を作る。1 つの System にまとめると、動く順が輪になる。
5. `cge ui check` で、書き間違いを調べる。

## 前の見た目ファイル

`cge-ui-theme/1` の項目は、次のように書き直す。

| 前の項目 | 今の書き方 |
| --- | --- |
| `font`、`fontSize` | 部品の `font`、`size`。`values` に名前を付けておくと、使う所で `$名前` と書ける |
| `lineHeight` | 部品の `lineHeight` |
| `padding` | 部品の `padding`。左、上、右、下で違う値も書ける |
| `text`、`dim`、`accent` | `values` に色の名前を付け、`color` で使う。使えない項目の色は `item:disabled` に書く |
| `cursor` | `icons` の `cursor` に絵を書き、`rules` に `cursor` を足す |
| `window`、`border`、`borderWidth`、`corner` | `fill` と `line`。角を欠いた窓は、`face` に枠の絵を書く |
| `gauge`、`gaugeBack` | `gauge` の `bar` の `fill` と、`gauge` の `fill` |
| `danger` | `gauge` の `low` に割合を書き、`gauge:low` に色を書く |
| `charactersPerSecond` | 画面ファイルの `text` の `reveal`。1 字の秒数なので、1 秒に 45 字なら 0.0222222222 |

前の形式のファイルがあると、組み立て（`cge ui build`）と検査（`cge ui check`）が、ファイルの名前と行、この文書の場所を警告に出す。画面ファイルに当てていれば、誤りとして止まる。

## `UiKit` と `TextReveal`

| 前の呼び方 | 今の書き方 |
| --- | --- |
| `Window` | `menu`、`group`、`text` の `face` か `fill` |
| `Text` | `text`。右へ寄せる時は、幅を決めた `group` に入れ、`align` を `end` にする |
| `List`、`UiListItem` | `menu` の中の、`repeat` を付けた `item`。1 行を Entity 1 つにする |
| `List` の行数 | `menu` の `rows` |
| `Message` と `TextReveal` | `reveal` のある `text`。途中の決定は残りを全部出し、出そろった後の決定で `action` が出る |
| `TextReveal.Restart` | 文が替われば、自動で始めから出る。同じ文を出し直す時は、`UiScreen.RevealSeconds` に 0 を書く |
| `TextReveal.Shown` で、出そろったかを見る | `UiScreen.Revealed` |
| `Gauge` | `gauge` |

- 一覧の行を先に決まった数だけ作っておき、使う分だけ `visible` を true にすると、作り直しが要らない。
- 一覧が長い時の送り方は違う。前は、選んだ行がいつも一番下に来た。今は、選んだ行が見えなくなる時にだけ、1 行ずつ送る。
- 続きがある時の印は、`icons` の `before` と `after` に絵を書くと替えられる。

## `UiPanel` と `UiElement`

| 前の部品 | 今の書き方 |
| --- | --- |
| `UiPanel` | 画面ファイル 1 枚。並べ方、間、色は、見た目ファイルの `menu` に書く |
| `Anchor`、`OffsetX`、`OffsetY` | `place`、`x`、`y` |
| `UiPanel.Visible` | `UiScreen.Open` |
| `Kind=Button` | `item` |
| `Kind=Toggle` | `toggle` |
| `Kind=Slider` | `slider`。`step` に 1 回で動く量を書く。前は、幅の 0.05 倍だった |
| `Kind=Progress` | `gauge` |
| `Kind=Text`、`Kind=Image` | `text`、`image` |
| `UiElement.Value`、`On` | ゲームのコンポーネントに値を持ち、画面ファイルから読む |
| `UiElementState.Clicked`、`Changed` | 画面の知らせを受ける System。`toggle` と `slider` は、新しい値を `値` で渡す |
| `UiTree.PointerOver` | `UiScreens.PointerOver` |

前とは次が違う。

- 画面を開くと、最初の項目を始めから選んでいる。前は、上か下を 1 回押すまで、何も選んでいなかった。
- 値を変えるのはゲームである。前は、部品が自分の値を直接書き換えていた。
- 押した結果は、同じフレームに届く。前は 1 フレーム遅れた。
- 縦に並ぶメニューの中で、ボタンだけを横に並べることはできない。矢印の向きと見た目が合わなくなるためである。

## 手本

- [`Games/灯守の旅`](../../../Games/灯守の旅/README.md)：256×240 のドット絵の画面。重ねて開く一覧、1 字ずつ出る言葉、仲間の体力。
- `Games/機能別サンプル` の展示場 19「画面の部品」：つまみ、切り替え、進み具合、ボタン。このゲームは別の Git で管理していて、エンジンの Git には入っていない。
