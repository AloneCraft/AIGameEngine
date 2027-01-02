# 三面図からのキャラクター制作（Lv2）

[外部ツール連携へ](../lv1.md) ・ [Blender との連携](../Blender/lv2.md) ・ [AI 用のスキル](../../../.agents/skills/aige-character-model/SKILL.md)

Tポーズの三面図から、形、UV、テクスチャ、骨、重みまでを作者の PC の中だけで作る。Blender のほかに必要なソフトはない。

## 流れ

| 段 | すること | 出るもの |
| --- | --- | --- |
| 切り分け | 背景を抜き、向きごとに同じ高さへそろえ、関節の位置を推定する | `views`、`landmarks.png`、`character.json` |
| 形 | 渡されたモデルを読む。なければ輪郭から下書きを起こす | |
| 整理 | 向き、身長、足元をそろえ、面を並べ直す | |
| 色 | UV を開き、絵を写す。輪郭の線は除く | 影のない色のテクスチャ |
| 骨 | UE マネキンと同じ名前の骨を入れ、重みを付ける | |
| 検査 | 数を測り、4 方向と 2 つの姿勢を描く | `report.json`、`check.png` |
| 書き出し | | `out` の GLB と `.blend` |

白い体を白い紙に描いた絵でも、輪郭の線が閉じていれば切り抜ける。背景は、絵のふちからたどれる所だけを抜くためである。

## 設定（`character.json`）

| 項目 | 意味 | 初期値 |
| --- | --- | --- |
| `height` | 身長（m） | 1.6 |
| `side_facing` | 横の絵が向く側（`left` か `right`） | つま先から推定 |
| `mesh` | 使うモデル。空なら下書き。作業フォルダーからの相対パスも書ける | 空 |
| `mesh_turn` | 上から見て左回りに回す角度 | 0 |
| `retopology` | `quad`（四角い面）、`decimate`（面を減らす）、`keep`（そのまま） | `quad` |
| `triangles` | 三角形の上限の目安 | 20000 |
| `texture` | `project`（絵を写す）、`keep`（元の材質を使う） | `project` |
| `texture_size` | テクスチャの一辺 | 2048 |
| `outline_pixels` | 絵のふちから除く幅。絵の高さを 1024 とした画素 | 6 |
| `colors` | 塗りの色数。0 なら減らさない | 0 |
| `front_angle` | 正面の絵を使う範囲（45〜80 度） | 60 |
| `rest_from` | 静止姿勢を合わせる相手の GLB | 空 |
| `extra_bones` | 足す骨。`name`、`parent`、`head`、`tail`（m、上が Z、手前が −Y） | なし |
| `landmarks` | 関節の位置。`views/front.png` の画素 | 推定 |

## 静止姿勢を合わせる理由

エンジンの[動きの移し替え](../../../src/Engine/Runtime.Core/Animation/SkeletonRetarget.cs)は、静止姿勢からの回転を移す。Tポーズのままマネキンの動きを移すと、マネキンの腕が下がっている角度だけ、腕がずれる。`rest_from` にマネキンの GLB を書くと、書き出す GLB の腕と脚をその向きにそろえる。`.blend` は絵と同じ Tポーズのまま残す。

腕が 45 度下がった骨組みで試した結果、合わせないときのずれは 45 度、合わせたときは 0 度だった。

## 手元で使える、画像から 3D を作る AI

条件は 2026 年 12 月に公式の説明で確かめた。**どれもこの流れでは未検証である。**

| 候補 | 必要な GPU のメモリ | 条件 |
| --- | --- | --- |
| [Hunyuan3D-2](https://github.com/Tencent/Hunyuan3D-2)（複数の絵を入れる版がある） | 形だけで 6 GB、色も含めて 16 GB | [規約](https://github.com/Tencent/Hunyuan3D-2/blob/main/LICENSE)が、EU、英国、韓国での生成物の利用も認めていない。世界で配るゲームには使わない |
| [TRELLIS.2](https://github.com/microsoft/TRELLIS.2) | 24 GB 以上 | MIT。公式の動作確認は Linux だけ。一部の部品は別の利用条件 |

色はこの道具が三面図から写すので、AI には形だけを作らせればよい。

## 確かめること

`tools/CharacterModel/selftest.py` は、試験用の絵を描いて最後まで作り、次を確かめる。

- 正しい絵で、骨の数、左右、前後、身長、色が合い、問題が出ない。
- 外で作った形を、向き、大きさ、浮いたごみがある状態から直せる。静止姿勢の腕が相手と合う。
- 横を向いた形、体の外の関節、穴のある形、足りない絵を見つける。

Blender 4.5 と 5.3 の Python 版で、Linux の上で全件合格した。Windows の Blender と、実際の作品の三面図ではまだ試していない。出した GLB は、エンジンの取り込みと骨格の計算にも通した。

顔が似ているか、きれいに見えるかは試験できない。作者が `check.png` を見て決める。

## まだないもの

- ブラウザーと Android での、トゥーンの影と輪郭線。Windows では、エンジンの[トゥーンの材質](../../視覚効果/トゥーン/lv2.md)で描ける。
- 指、表情、揺れる髪の骨の自動設定。
- Studio の画面からの操作。

## 配布の前に

この道具は Blender の Python を使う。扱いは[配布の条件](../lv1.md)の項に従い、エンジンとは別のプログラムとして保つ。

## テンプレートの人形「ヒナガタ」

TopDown・ThirdPerson・FirstPerson の主人公は、このエンジン独自の人形である。形は [`tools/TemplateCharacter`](../../../tools/TemplateCharacter/Hinagata.cs) が式から作る。Blender は使わない。色は `Paints`、形は部品ごとのメソッドで変える。

```powershell
dotnet run --project tools/TemplateCharacter -c Release -- <骨を読む GLB> <書き出す GLB> 確認.png
```

- 骨を読む GLB には、今の `Hinagata.glb` を渡せる。使うのは骨の名前・親子・位置だけで、形は読まない。書き出し先は別のファイルにする。
- 骨の名前と位置は、動きの素材に合わせてある。変えると、歩きや走りの姿がずれる。
- 一人称のカメラは頭の中に入る。頭に部品を足すときは、頭の内側に隠れる面を除く（`InsideHead`）。
- 直したら `確認.png` だけでなく、ゲームで走る姿と、一人称で下を向いた絵も見る。
