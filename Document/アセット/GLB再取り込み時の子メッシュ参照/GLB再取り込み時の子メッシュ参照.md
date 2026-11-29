# GLB再取り込み時の子メッシュ参照

Studio のアセットウィンドウから箱をシーン部品に保存して二か所に置き、一方の R 座標を 8 に変えて保存します。元 GLB にある二つの名前付きメッシュの順序を入れ替えると、両 Entity の ID、位置、メッシュ参照、実際に表示する子メッシュが維持されます。参照先の子を削除した場合は配置ごとに「確認待ち」を表示します。「変更しない」を選ぶと最後に取り込んだ形状を引き続き利用できます。[Studio 操作試験](../../../tests/StudioDesktopProbe/AssetReferenceProbe.cs)

メッシュ名が同じ場合や空の場合は、そのメッシュを使う glTF ノードの一意な名前を照合します。子の並び順だけを変えた二つの再現では、修正前に選択メッシュのファイル参照が入れ替わりました。どのノード名でも子を識別できない場合は、元データの内容が変わると新しい子として取り込み、配置済みの GLB を保持します。一意のメッシュ名を持つ既存アセットは従来の ID を使います。[インポーター](../../../Authoring/AssetGltf.cs)・[同名、無名、識別不能の回帰試験](../../../tests/AuthoringTests/GameWorkspace.cs)

`dotnet run --project tests/StudioDesktopProbe -- --asset-references` の終了後、表示されたゲームフォルダーを `--asset-reference-reopen --games "<フォルダー>"` に渡して再起動します。Windows 上のヘッドレス Studio を別プロセスで開き直し、保存時と同じ二つの Entity が階層に存在し、それぞれの位置、参照先、保持した GLB ファイルを確認しました。[操作ログ](../../../.artifacts/verification/round2/glb-ui.log)・[再起動ログ](../../../.artifacts/verification/round2/glb-reopen.log)・[ワークスペース回帰6件](../../../.artifacts/verification/round2/glb-unit.log)

[親機能の操作と仕様](../取り込みと参照/取り込みと参照.md)
